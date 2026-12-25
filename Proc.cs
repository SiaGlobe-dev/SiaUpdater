/* MIT License · Copyright (c) 2026 Elena Me, SiaGlobe, SiaPLC. Source: http://siaplc.ru · Part of SIA GLOBE Ecosystem. · MANIFEST-CODE-MIT */
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace SiaUpdater;

/// Процессы и метки целостности — как в прежней версии SiaUpdater.
public static class Proc
{
    // ---------------------------------------------------------------- процессы

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct PROCESSENTRY32W
    {
        public uint dwSize;
        public uint cntUsage;
        public uint th32ProcessID;
        public IntPtr th32DefaultHeapID;
        public uint th32ModuleID;
        public uint cntThreads;
        public uint th32ParentProcessID;
        public int pcPriClassBase;
        public uint dwFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szExeFile;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint processId);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern bool Process32FirstW(IntPtr snapshot, ref PROCESSENTRY32W entry);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern bool Process32NextW(IntPtr snapshot, ref PROCESSENTRY32W entry);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool TerminateProcess(IntPtr process, uint code);

    private const uint Th32CsSnapProcess = 0x00000002;
    private const uint ProcessTerminate = 0x0001;

    /// Есть ли процесс с таким именем образа (например «SiaDesk.exe»).
    public static bool IsRunning(string exeName)
    {
        var wanted = exeName.Trim();
            if (!wanted.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) wanted += ".exe";

            foreach (var p in Process.GetProcesses())
            {
                try
                {
                    var name = p.ProcessName + ".exe";
                    if (string.Equals(name, wanted, StringComparison.OrdinalIgnoreCase)) return true;
                }
                catch { }
                finally { p.Dispose(); }
            }
            return false;
    }

    /// Завершить программу перед заменой файлов: сам процесс и его дети,
    /// но НЕ себя и не своих родителей — SiaUpdater запущен самой программой.
    public static void KillByName(string exeName)
    {
        var wanted = exeName.Trim();
        if (!wanted.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) wanted += ".exe";

        var snap = CreateToolhelp32Snapshot(Th32CsSnapProcess, 0);
        if (snap == IntPtr.Zero || snap == new IntPtr(-1)) return;

        var parents = new List<(uint pid, uint parent)>();
        var targets = new List<uint>();

        try
        {
            var entry = new PROCESSENTRY32W { dwSize = (uint)Marshal.SizeOf<PROCESSENTRY32W>() };
            var ok = Process32FirstW(snap, ref entry);
            while (ok)
            {
                parents.Add((entry.th32ProcessID, entry.th32ParentProcessID));
                if (string.Equals(entry.szExeFile, wanted, StringComparison.OrdinalIgnoreCase))
                    targets.Add(entry.th32ProcessID);
                ok = Process32NextW(snap, ref entry);
            }
        }
        finally
        {
            CloseHandle(snap);
        }

        if (targets.Count == 0) return;

        var me = (uint)Environment.ProcessId;

        bool InSelfTree(uint pid)
        {
            var current = pid;
            for (var i = 0; i < 64; i++)
            {
                if (current == me) return true;
                var found = parents.Find(x => x.pid == current);
                if (found.pid == 0 && found.parent == 0) return false;
                current = found.parent;
            }
            return false;
        }

        // Дети целей — тоже (эквивалент taskkill /T).
        var kill = new List<uint>(targets);
        while (true)
        {
            var added = false;
            foreach (var (pid, parent) in parents)
            {
                if (kill.Contains(pid) || !kill.Contains(parent)) continue;
                kill.Add(pid);
                added = true;
            }
            if (!added) break;
        }

        kill.RemoveAll(InSelfTree);

        foreach (var pid in kill)
        {
            var handle = OpenProcess(ProcessTerminate, false, pid);
            if (handle == IntPtr.Zero) continue;

            try
            {
                if (TerminateProcess(handle, 1)) Log.Write($"завершён процесс: {wanted} (pid {pid})");
            }
            catch { }
            finally { CloseHandle(handle); }
        }
    }

    /// Подождать выхода процесса по pid (до timeout).
    public static void WaitExit(int pid, int timeoutMs)
    {
        if (pid <= 0) return;
        try
        {
            using var p = Process.GetProcessById(pid);
            p.WaitForExit(timeoutMs);
        }
        catch { }
    }

    /// Подождать, пока процессы с таким именем исчезнут.
    public static void WaitGone(string exeName, int timeoutMs)
    {
        var until = Environment.TickCount64 + timeoutMs;
        while (Environment.TickCount64 < until)
        {
            if (!IsRunning(exeName)) return;
            Thread.Sleep(250);
        }
    }

    // ---------------------------------------------------------------- метка «из интернета»

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool DeleteFileW(string lpFileName);

    /// Снять метку «файл из интернета» (Zone.Identifier) — это кнопка «Разблокировать» в свойствах.
    /// Важно: File.Exists потоки NTFS не видит, поэтому удаляем поток напрямую.
    public static bool Unblock(string path)
    {
        try
        {
            if (DeleteFileW(path + ":Zone.Identifier")) return true;
        }
        catch { }

        return false;
    }

    /// Есть ли у файла метка «из интернета».
    public static bool HasZoneMark(string path)
    {
        try
        {
            using var stream = new FileStream(path + ":Zone.Identifier", FileMode.Open, FileAccess.Read);
            return true;
        }
        catch { return false; }
    }

    /// Снять метку у папки целиком (все файлы и подпапки). Возвращает число снятых меток.
    /// Недоступные папки (документы, «Мои видеозаписи», системные) пропускаем молча:
    /// из-за них раньше падало всё окно с UnauthorizedAccessException.
    public static int UnblockTree(string dir)
    {
        var count = 0;

        if (File.Exists(dir))
            return Unblock(dir) ? 1 : 0;

        if (!Directory.Exists(dir)) return 0;

        var options = new EnumerationOptions
        {
            RecurseSubdirectories = false,
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.ReparsePoint
        };

        var pending = new Stack<string>();
        pending.Push(dir);

        while (pending.Count > 0)
        {
            var current = pending.Pop();

            try
            {
                foreach (var file in Directory.GetFiles(current, "*", options))
                {
                    try { if (Unblock(file)) count++; }
                    catch { }
                }
            }
            catch { }

            try
            {
                foreach (var sub in Directory.GetDirectories(current, "*", options))
                    pending.Push(sub);
            }
            catch { }
        }

        return count;
    }

    // ---------------------------------------------------------------- метки целостности

    /// «Наша» кнопка icacls: папка, подпапки и каждый файл получают метку Medium (M).
    /// Каталог получает наследуемую метку, а файлы обходятся отдельно: icacls /T с (OI)(CI)
    /// меняет только каталоги и оставляет явную Low-метку на самих файлах.
    public static (bool ok, string message) FixIntegrity(string dir)
    {
        var result = FixIntegrityTree(dir);
        return (result.ok, result.message);
    }

    /// Полный обход дерева: сначала каталоги, затем каждый файл явно получает Medium.
    public static (bool ok, string message, int files, int failed) FixIntegrityTree(string dir)
    {
        Log.Write($"icacls: запуск для {dir}");
        if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
        {
            Log.Write("icacls: папка не найдена");
            return (false, "папка не найдена", 0, 1);
        }

        // Наследуемая Medium-метка на каталоги и подпапки.
        var directoryPass = RunIcacls(new[] { dir, "/setintegritylevel", "(OI)(CI)Medium", "/T", "/C", "/Q" }, 180_000);
        if (!directoryPass.ok)
        {
            Log.Write("icacls: каталоги — ОШИБКА: " + directoryPass.error);
            return (false, directoryPass.error, 0, 1);
        }
        Log.Write("icacls: каталоги — " + directoryPass.last);

        int files = 0;
        int failed = 0;
        string firstError = "";
        var pending = new Stack<string>();
        pending.Push(Path.GetFullPath(dir));

        while (pending.Count > 0)
        {
            var current = pending.Pop();
            List<string> entries;
            try
            {
                entries = Directory.EnumerateFileSystemEntries(current).ToList();
            }
            catch (Exception e)
            {
                failed++;
                if (firstError.Length == 0) firstError = current + ": " + e.Message;
                Log.Write("icacls: обход — " + current + ": " + e.Message);
                continue;
            }

            foreach (var entry in entries)
            {
                try
                {
                    var attributes = File.GetAttributes(entry);
                    if ((attributes & FileAttributes.Directory) != 0)
                    {
                        // Не заходим в символические ссылки и junction-точки: обход должен оставаться внутри выбранной папки.
                        if ((attributes & FileAttributes.ReparsePoint) == 0) pending.Push(entry);
                        continue;
                    }

                    files++;
                    var fileResult = RunIcacls(new[] { entry, "/setintegritylevel", "Medium", "/Q" }, 30_000);
                    if (!fileResult.ok)
                    {
                        failed++;
                        if (firstError.Length == 0) firstError = Path.GetFileName(entry) + ": " + fileResult.error;
                        Log.Write("icacls: файл — " + entry + ": " + fileResult.error);
                    }
                }
                catch (Exception e)
                {
                    failed++;
                    if (firstError.Length == 0) firstError = entry + ": " + e.Message;
                    Log.Write("icacls: файл — " + entry + ": " + e.Message);
                }
            }
        }

        var processed = Math.Max(0, files - failed);
        var summary = $"файлов обработано: {processed} из {files}, ошибок: {failed}";
        Log.Write("icacls: " + summary);
        if (failed > 0)
            return (false, summary + (firstError.Length > 0 ? "; " + firstError : ""), files, failed);
        return (true, summary, files, 0);
    }

    private static (bool ok, string last, string error) RunIcacls(IEnumerable<string> arguments, int timeoutMs)
    {
        var psi = new ProcessStartInfo("icacls")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };

        try
        {
            var oem = Encoding.GetEncoding(866);
            psi.StandardOutputEncoding = oem;
            psi.StandardErrorEncoding = oem;
        }
        catch { }
        foreach (var argument in arguments) psi.ArgumentList.Add(argument);

        try
        {
            using var p = Process.Start(psi)!;
            var stdout = p.StandardOutput.ReadToEnd();
            var stderr = p.StandardError.ReadToEnd();
            p.WaitForExit(timeoutMs);

            var lines = (stdout + Environment.NewLine + stderr)
                .Split('\n')
                .Select(x => x.Trim())
                .Where(x => x.Length > 0)
                .ToList();

            if (p.ExitCode == 0)
                return (true, lines.LastOrDefault() ?? "готово", "");

            var first = lines.FirstOrDefault() ?? "";
            return (false, "", $"код {p.ExitCode}: {first}");
        }
        catch (Exception e)
        {
            return (false, "", "icacls не запустился: " + e.Message);
        }
    }

    /// Запустить себя с правами администратора: одна операция и выход.
    public static bool RunElevated(string command)
    {
        try
        {
            var exe = Environment.ProcessPath;
            if (string.IsNullOrEmpty(exe)) return false;

            var psi = new ProcessStartInfo(exe, command)
            {
                UseShellExecute = true,
                Verb = "runas"
            };
            Process.Start(psi);
            return true;
        }
        catch
        {
            // человек отказался от UAC — это не ошибка программы
            return false;
        }
    }

    /// Показать окно PowerShell с командой icacls (как делала прежняя версия).
    public static void OpenPowerShellWithIcacls(string dir)
    {
        var command = $"icacls \"{dir}\" /setintegritylevel \"(OI)(CI)Medium\" /T /C /Q";
        var script = $"Write-Host '{command.Replace("'", "''")}'; {command}";

        try
        {
            Process.Start(new ProcessStartInfo("powershell")
            {
                ArgumentList = { "-NoLogo", "-NoExit", "-Command", script },
                UseShellExecute = true
            });
            Log.Write("админ: окно PowerShell открыто");
        }
        catch (Exception e)
        {
            Log.Write("админ: не удалось открыть PowerShell: " + e.Message);
        }
    }
}
