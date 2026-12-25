/* MIT License · Copyright (c) 2026 Elena Me, SiaGlobe, SiaPLC. Source: http://siaplc.ru · Part of SIA GLOBE Ecosystem. · MANIFEST-CODE-MIT */
using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace SiaUpdater;

/// Шаги обновления: скачать, распаковать, заменить, запустить — как в прежней версии.
public static class Updater
{
    public const int StepCount = 5;

    public static async Task RunAsync(
        Args a, string url, string sha,
        Action<int, int> onStep,       // индекс шага, состояние: 0 ждёт, 1 идёт, 2 готово, 3 ошибка
        Action<int> onPercent,
        Action<string> onAction,
        Action<int>? onDownloadPercent = null, // 0..100 только получение ZIP, отдельно от общего прогресса
        CancellationToken ct = default,
        string expectedVersion = "",
        string backupUrl = "")
    {
        // Всё временное — только в своей папке temp, чтобы не мешать другим копиям SiaUpdater.
        var zip = Path.Combine(Upd.TempDir, "update_" + Environment.ProcessId + "_" + Guid.NewGuid().ToString("N")[..8] + ".zip");
        var stage = Path.Combine(Upd.TempDir, "stage_" + Environment.ProcessId + "_" + Guid.NewGuid().ToString("N")[..8]);
        var currentExe = Path.Combine(a.Dir, a.Exe);
        if (File.Exists(currentExe))
        {
            var before = ExeInspector.VersionOf(currentExe);
            if (!string.IsNullOrWhiteSpace(before)) Upd.InstalledBefore = before;
        }
        expectedVersion = (expectedVersion ?? "").Trim();
        if (expectedVersion.Length == 0) expectedVersion = (Upd.ExpectedVersion ?? "").Trim();
        Upd.DownloadZipPath = zip;
        Upd.ExtractDir = stage;
        Upd.ZipExeVersion = "";
        Upd.FilesReplaced = false;
        Log.Write("=== ПЕРЕД ЗАГРУЗКОЙ ===");
        Log.Write($"версия ДО: установлено {Upd.InstalledBefore}; ожидается к установке {expectedVersion}; источник {Upd.DownloadSource}; ZIP {Upd.DownloadFile}");
        Log.Write($"пути: скачивание → {zip}; распаковка → {stage}; установка → {a.Dir}; exe {a.Exe}");

        try
        {
            // Место проверяем ДО скачивания: при нехватке обновление даже не начинается.
            DiskSpace.Ensure(a.Dir);

            // ── Шаг 1. Скачивание (0..60 %)
            onStep(0, 1);
            onAction("Скачивание обновления…");
            await Net.DownloadAsync(url, zip, p =>
            {
                onDownloadPercent?.Invoke(Math.Clamp(p, 0, 100));
                onPercent(Math.Min(60, p * 60 / 100));
            }, ct, backupUrl, expectedSha: sha);
            onDownloadPercent?.Invoke(100);
            Log.Write($"скачано: {new FileInfo(zip).Length} байт");

            // Сверка контрольной суммы ДО распаковки: хэш взят из каталога магазина
            // (публичный https), поэтому подмена архива в сети не пройдёт.
            VerifySha(zip, sha, url);
            // Архив мог прийти с меткой «из интернета» — снимаем, чтобы она не ползла дальше.
            Unblock(zip);
            onStep(0, 2);
            onPercent(60);

            // ── Шаг 2. Комплект это или программа? (60..70 %)
            onStep(1, 1);

            // Перед распаковкой — ещё раз: архив уже лёг на диск и сам занял место.
            DiskSpace.Ensure(a.Dir);

            // Комплект (например SiaDesk): внутри архива нет одного exe, там папки программ.
            // Такой архив НЕ распаковываем: просто кладём рядом с папкой — человек сам решит,
            // что с ним делать. Программы внутри комплекта обновляются сами по своим записям.
            // Новый формат: одна папка программы в корне, файлы внутри неё.
            // Сравнивать надо имя файла, а не полный путь: с полным путём любой
            // архив выглядел «комплектом».
            var exeName = Path.GetFileName(a.Exe);
            var rootFolder = SingleRootFolder(zip, exeName);
            if (rootFolder is null && !HasRootFile(zip, exeName))
            {
                // Складываем в отдельную папку «<Имя>_zip» рядом: SiaDesk → SiaDesk_zip.
                var folderName = (string.IsNullOrWhiteSpace(a.Id) ? a.Name : a.Id) + "_zip";
                var folder = Path.Combine(a.Dir, folderName);

                // Единая ссылка /download/<id> не содержит имени ZIP — берём имя
                // из пути URL, query-string отбрасываем; без .zip добавляем его.
                var archiveName = "";
                if (Uri.TryCreate(url, UriKind.Absolute, out var archiveUri))
                    archiveName = Path.GetFileName(archiveUri.LocalPath);
                if (string.IsNullOrWhiteSpace(archiveName)
                    || archiveName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                {
                    archiveName = "update.zip";
                }
                if (!archiveName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                    archiveName += ".zip";
                var saved = Path.Combine(folder, archiveName);

                try
                {
                    Directory.CreateDirectory(folder);
                    if (File.Exists(saved)) File.Delete(saved);
                    File.Copy(zip, saved, true);
                }
                catch (Exception e)
                {
                    throw new InvalidOperationException("не удалось сохранить архив комплекта: " + e.Message);
                }

                Log.Write($"это комплект, а не программа: архив сохранён {saved}");
                onAction("Скачан комплект — архив рядом");

                onStep(1, 2);
                onPercent(100);
                onStep(2, 2);
                onStep(3, 2);
                onStep(4, 2);

                Cleanup(zip, stage, a);
                return;
            }

            onAction("Распаковка архива…");
            if (Directory.Exists(stage)) Directory.Delete(stage, true);
            Directory.CreateDirectory(stage);
            ZipFile.ExtractToDirectory(zip, stage, true);
            var source = rootFolder is null ? stage : Path.Combine(stage, rootFolder);

            // Защита от старого/внешнего вида аргумента: внутри stage всегда
            // только имя файла, независимо от того, что пришло в --exe.
            var stagedExe = Path.Combine(source, Path.GetFileName(a.Exe));
            if (!File.Exists(stagedExe))
                throw new InvalidOperationException($"в обновлении нет файла {a.Exe}");

            Log.Write(rootFolder is null
                ? $"распаковано, есть {a.Exe}"
                : $"распаковано из папки {rootFolder}, есть {a.Exe}");
            var zipVersion = ExeInspector.VersionOf(stagedExe);
            Upd.ZipExeVersion = zipVersion;
            Log.Write($"распаковано: {zip} → {stage}; рабочая папка {source}; проверяемый файл {stagedExe}");
            Log.Write($"версия В ZIP: {zipVersion}; exe из архива {stagedExe}; ожидалось {expectedVersion}");
            if (expectedVersion.Length > 0 && zipVersion.Length > 0 && zipVersion != "0.0.0" && !VersionGuard.Same(zipVersion, expectedVersion))
            {
                var mismatch = $"ожидалась версия {expectedVersion}, а внутри ZIP {Path.GetFileName(url)} — {zipVersion}";
                Log.Write("ВЕРСИИ НЕ СОВПАЛИ (ZIP): " + mismatch);
                throw new VersionMismatchException(mismatch, afterInstall: false);
            }
            onStep(1, 2);
            onPercent(70);

            // ── Служба (если программа-служба держит exe)
            // Службу нельзя «закрыть»: пока она работает, файл занят и копирование виснет.
            // Ищем её по пути к exe (или берём имя из --service) и останавливаем по-настоящему.
            var service = string.IsNullOrWhiteSpace(a.Service)
                ? Services.FindByPath(Path.Combine(a.Dir, a.Exe))
                : a.Service;

            if (!string.IsNullOrWhiteSpace(service))
            {
                Log.Write($"программу держит служба {service}");

                // 1) Мягкий путь: просим службу остановиться её же API. Служба под
                //    SYSTEM гасит свой рабочий процесс сама — админ не нужен.
                if (Services.IsRunning(service) && await Services.StopViaApiAsync(a.Dir, ct))
                {
                    for (var i = 0; i < 60 && Services.IsRunning(service); i++)
                        await Task.Delay(250, ct);
                }

                // 2) Если не встала — обычный sc stop (работает под администратором).
                if (Services.IsRunning(service)) await Services.StopAsync(service, ct);

                // 3) Рабочий процесс службы (--worker) держит тот же exe: добиваем остатки,
                //    иначе копирование повиснет на «файл занят».
                Proc.KillByName(a.Exe);
                Proc.WaitGone(a.Exe, 8000);
            }

            await StopServiceAsync(a);

            // ── Закрытие программы
            onAction("Закрытие программы…");
            if (!string.IsNullOrWhiteSpace(a.Kill)) Proc.KillByName(a.Kill);
            Proc.WaitExit(a.Pid, 30000);
            if (!string.IsNullOrWhiteSpace(a.Kill)) Proc.WaitGone(a.Kill, 10000);
            Log.Write("программа закрыта");

            // ── Шаг 3. Файлы программы (80..95 %)
            onStep(2, 1);
            onAction($"Обновление {a.Name}…");

            // Трей-программы и сторожа могут держать exe даже после «закрытия»:
            // перед заменой добиваем по имени и повторяем копирование.
            ReleaseProgramFiles(a);

            // Пауза после завершения: Windows отпускает файлы не мгновенно.
            await Task.Delay(1500, ct);

            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    CopyDir(source, a.Dir, new[] { "SiaUpdater.exe", "SiaUpdater.old.exe" });
                    break;
                }
                catch (Exception copyError) when (attempt < 12 && IsFileBusy(copyError))
                {
                    Log.Write($"файлы заняты (попытка {attempt}): {copyError.Message} — завершаю программу и повторяю");
                    ReleaseProgramFiles(a);
                    await Task.Delay(1500, ct);
                }
            }
            var afterVersion = ExeInspector.VersionOf(currentExe);
            Upd.InstalledAfter = afterVersion;
            Upd.FilesReplaced = true;
            Log.Write($"файлы программы установлены: {source} → {a.Dir}; установленный exe {currentExe}");
            Log.Write($"версии ПОСЛЕ КОПИРОВАНИЯ: было {Upd.InstalledBefore}; в ZIP {zipVersion}; после установки {afterVersion}; ожидалось {expectedVersion}; ZIP {Upd.DownloadFile}");
            if (expectedVersion.Length > 0 && afterVersion.Length > 0 && afterVersion != "0.0.0" && !VersionGuard.Same(afterVersion, expectedVersion))
            {
                var mismatch = $"после копирования установлена версия {afterVersion}, ожидалась {expectedVersion} (в ZIP {zipVersion})";
                Log.Write("ВЕРСИИ НЕ СОВПАЛИ (УСТАНОВКА): " + mismatch);
                throw new VersionMismatchException(mismatch, afterInstall: true);
            }
            onStep(2, 2);
            onPercent(95);

            // Пауза перед запуском: файлы должны лечь на диск полностью.
            await Task.Delay(800, ct);

            // ── Шаг 4. Запуск и проверка
            onStep(3, 1);

            if (a.NoRun)
            {
                // Службу поднимает её «хозяин»: сами процесс не запускаем,
                // иначе рядом со службой появится лишний процесс.
                Log.Write("запуск пропущен (--no-run): программу поднимет вызывающий");

                // Но если мы сами и останавливали службу — вернуть её обязаны мы:
                // иначе ПК останется без управления, если вызывающий не дойдёт до запуска.
                if (!string.IsNullOrWhiteSpace(service))
                {
                    Services.Start(service);

                    for (var i = 0; i < 40 && !Services.IsRunning(service); i++)
                        await Task.Delay(300, ct);

                    Log.Write(Services.IsRunning(service)
                        ? $"служба {service}: снова работает"
                        : $"служба {service}: не поднялась сама — её поднимет вызывающий");
                }

                onStep(3, 2);
                onPercent(100);
                onStep(4, 2);
                Cleanup(zip, stage, a);
                return;
            }

            onAction($"Запуск {a.Name}…");
            var exe = Path.Combine(a.Dir, a.Exe);

            // Запускаем напрямую (CreateProcess), а не через оболочку: иначе Windows
            // показывает «Не удаётся проверить издателя» и обновление встаёт на этом окне.
            try
            {
                Process.Start(new ProcessStartInfo(exe) { WorkingDirectory = a.Dir, UseShellExecute = false });
            }
            catch (Exception launchError)
            {
                Log.Write("запуск напрямую не удался, пробую через оболочку: " + launchError.Message);
                Process.Start(new ProcessStartInfo(exe) { WorkingDirectory = a.Dir, UseShellExecute = true });
            }

            Log.Write("запуск: " + exe);

            if (!await WaitRunningAsync(a.Exe, 25000, ct))
                throw new InvalidOperationException($"{a.Name} не запустилась (процесс не найден)");

            Log.Write($"{a.Exe} запущена и работает");
            var runningVersion = ExeInspector.VersionOf(currentExe);
            Log.Write($"версия ПОСЛЕ ЗАПУСКА: установленный exe {currentExe} — {runningVersion}; было {Upd.InstalledBefore}; ожидалось {expectedVersion}; ZIP {Upd.DownloadFile}");
            onStep(3, 2);
            onPercent(100);
            onStep(4, 2);

            Cleanup(zip, stage, a);
        }
        catch (OperationCanceledException)
        {
            Log.Write($"обновление ОСТАНОВЛЕНО пользователем: файл получен на {Upd.DownloadProgress}%; было {Upd.InstalledBefore}; ожидалось {expectedVersion}; ZIP {Upd.DownloadFile}; временные {zip} и {stage} удаляются");
            Cleanup(zip, stage, a);
            throw;
        }
        catch (Exception e)
        {
            Log.Write("обновление: ОШИБКА — " + Net.FaultOf(e) + " · " + e);
            onStep(4, 3);
            Cleanup(zip, stage, a);
            throw;
        }
    }

    /// Проверить sha256 скачанного архива по хэшу из каталога.
    /// Хэша в каталоге нет (старый формат или ручная ссылка) — пропускаем с записью в журнал.
    internal static void VerifySha(string zip, string expected, string url)
    {
        expected = (expected ?? "").Trim();
        if (expected.Length == 0)
        {
            Log.Write("sha256: в каталоге хэша нет — проверка пропущена");
            return;
        }

        string actual;
        using (var stream = File.OpenRead(zip))
            actual = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(stream)).ToLowerInvariant();

        if (!actual.Equals(expected, StringComparison.OrdinalIgnoreCase))
        {
            Log.Write($"sha256: НЕ СОВПАЛ — {url}: в каталоге {expected}, у файла {actual}");
            throw new InvalidOperationException("архив не совпал по контрольной сумме SHA-256");
        }

        Log.Write($"sha256: сошёлся — {actual}");
    }

    /// Архив нового формата: одна папка в корне, внутри неё файлы программы.
    /// Возвращает имя папки; старый формат (exe в корне) и комплект (несколько папок) — null.
    /// Универсальная раскладка (папка + копии в корне): папка важнее — из неё и ставим.
    internal static string? SingleRootFolder(string zipPath, string exeName)
    {
        try
        {
            using var zip = ZipFile.OpenRead(zipPath);
            string? root = null;
            var found = false;
            foreach (var entry in zip.Entries)
            {
                if (string.IsNullOrEmpty(entry.Name)) continue;              // папка
                var full = entry.FullName.Replace('\\', '/');
                var slash = full.IndexOf('/');
                if (slash <= 0) continue;                                    // копия в корне — не мешает
                var top = full[..slash];
                if (root is null) root = top;
                else if (!string.Equals(root, top, StringComparison.OrdinalIgnoreCase)) return null; // комплект
                if (string.Equals(entry.Name, exeName, StringComparison.OrdinalIgnoreCase)
                    && full.Length == slash + 1 + entry.Name.Length) found = true;
            }
            return found ? root : null;
        }
        catch (Exception e)
        {
            Log.Write("проверка папки архива: " + e.Message);
            return null;
        }
    }

    /// Есть ли в архиве файл с таким именем в самом корне.
    /// По нему отличаем программу (exe лежит сверху) от комплекта (внутри только папки).
    private static bool HasRootFile(string zipPath, string name)
    {
        try
        {
            using var zip = ZipFile.OpenRead(zipPath);
            foreach (var entry in zip.Entries)
            {
                if (string.IsNullOrEmpty(entry.Name)) continue;              // папка
                if (entry.FullName.Contains('/') || entry.FullName.Contains('\\')) continue; // внутри папки

                if (string.Equals(entry.Name, name, StringComparison.OrdinalIgnoreCase)) return true;
            }
        }
        catch (Exception e)
        {
            Log.Write("проверка архива: " + e.Message);
        }

        return false;
    }
    private static void SelfUpdate(Args a, string stage)
    {
        var src = Path.Combine(stage, "SiaUpdater.exe");
        if (!File.Exists(src))
        {
            // Новый формат: exe лежит в единственной папке внутри распаковки.
            var dirs = Directory.GetDirectories(stage);
            if (dirs.Length == 1) src = Path.Combine(dirs[0], "SiaUpdater.exe");
        }
        if (!File.Exists(src))
        {
            Log.Write("в архиве нет SiaUpdater.exe — пропуск");
            return;
        }

        var installed = Path.Combine(a.Dir, "SiaUpdater.exe");
        var stagedVersion = FileVersion(src);
        var installedVersion = File.Exists(installed) ? FileVersion(installed) : null;

        var should = installedVersion is null || (stagedVersion is not null && stagedVersion > installedVersion);
        if (!should)
        {
            Log.Write("SiaUpdater.exe в архиве не новее — оставляю текущий");
            return;
        }

        // Запущенный файл перезаписать нельзя, а переименовать — можно.
        try
        {
            var self = Environment.ProcessPath;
            if (self is not null && string.Equals(self, installed, StringComparison.OrdinalIgnoreCase))
            {
                var old = Path.Combine(a.Dir, "SiaUpdater.old.exe");
                if (File.Exists(old)) File.Delete(old);
                File.Move(self, old);
            }
        }
        catch (Exception e) { Log.Write("самообновление: не удалось освободить файл — " + e.Message); }

        try
        {
            File.Copy(src, installed, true);
            Log.Write("SiaUpdater.exe обновлён");
        }
        catch (Exception e) { Log.Write("самообновление: копия не удалась — " + e.Message); }
    }

    private static Version? FileVersion(string path)
    {
        try
        {
            var v = FileVersionInfo.GetVersionInfo(path);
            return Version.TryParse(v.FileVersion ?? v.ProductVersion, out var parsed) ? parsed : null;
        }
        catch { return null; }
    }

    /// Освободить файлы программы: завершить все процессы с её именем и подождать.
    private static void ReleaseProgramFiles(Args a)
    {
        try
        {
            if (Proc.IsRunning(a.Exe))
            {
                Log.Write($"программа ещё работает — завершаю {a.Exe}");
                Proc.KillByName(a.Exe);
                Proc.WaitGone(a.Exe, 8000);
            }

            if (!string.IsNullOrWhiteSpace(a.Kill))
            {
                Proc.KillByName(a.Kill);
                Proc.WaitGone(a.Kill, 5000);
            }
        }
        catch (Exception e)
        {
            Log.Write("освобождение файлов: " + e.Message);
        }
    }

    /// Похоже ли, что файл занят другим процессом.
    private static bool IsFileBusy(Exception e) =>
        e is IOException || e is UnauthorizedAccessException;
    internal static void CopyDir(string from, string to, string[] skip)
    {
        Directory.CreateDirectory(to);

        foreach (var dir in Directory.GetDirectories(from, "*", SearchOption.AllDirectories))
            Directory.CreateDirectory(Path.Combine(to, Path.GetRelativePath(from, dir)));

        foreach (var file in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
        {
            var name = Path.GetFileName(file);
            if (skip.Contains(name, StringComparer.OrdinalIgnoreCase)) continue;

            var target = Path.Combine(to, Path.GetRelativePath(from, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target, true);
            Unblock(target);
        }
    }

    /// Снять метку «файл из интернета»: иначе Windows спрашивает про издателя.
    private static void Unblock(string path) => Proc.Unblock(path);

    private static async Task StopServiceAsync(Args a)
    {
        if (string.IsNullOrWhiteSpace(a.Id)) return;

        try
        {
            var root = Catalog.Load(a.Store);
            var entry = Catalog.Entry(root, a.Id);
            if (entry is null) return;

            string Get(string key) => entry[key]?.GetValue<string>()?.Trim() ?? "";

            var service = Get("service");
            var api = Get("service_api");
            var action = Get("service_action");
            var shutdown = Get("service_shutdown_api");
            if (string.IsNullOrWhiteSpace(action)) action = "uninstall";

            if (string.IsNullOrWhiteSpace(service) && string.IsNullOrWhiteSpace(api)) return;

            if (!string.IsNullOrWhiteSpace(api))
            {
                try
                {
                    await Net.PostJsonAsync(api, $"{{\"action\":\"{action}\"}}");
                    if (!string.IsNullOrWhiteSpace(shutdown)) await Net.PostJsonAsync(shutdown, "{}");
                    await Task.Delay(3500);
                }
                catch (Exception e) { Log.Write("служба: API не ответил — " + e.Message); }
            }

            if (!string.IsNullOrWhiteSpace(service))
            {
                Run("sc.exe", $"stop \"{service}\"");
                await Task.Delay(1500);
                Run("sc.exe", $"delete \"{service}\"");
                await Task.Delay(1200);
            }

            Log.Write("служба снята (переустановится при следующем запуске программы)");
        }
        catch (Exception e)
        {
            Log.Write("служба: " + e.Message);
        }
    }

    private static void Run(string exe, string args)
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo(exe, args)
            {
                UseShellExecute = false,
                CreateNoWindow = true
            });
            p?.WaitForExit(5000);
        }
        catch { }
    }

    private static async Task<bool> WaitRunningAsync(string exe, int timeoutMs, CancellationToken ct)
    {
        var bare = Path.GetFileNameWithoutExtension(exe);
        var until = Environment.TickCount64 + timeoutMs;
        while (Environment.TickCount64 < until)
        {
            if (Process.GetProcessesByName(bare).Length > 0) return true;
            await Task.Delay(300, ct);
        }
        return false;
    }

    private static void Cleanup(string zip, string stage, Args a)
    {
        try { File.Delete(zip); } catch { }
        try { if (Directory.Exists(stage)) Directory.Delete(stage, true); } catch { }
        try { File.Delete(Path.Combine(a.Dir, "SiaUpdater.old.exe")); } catch { }
    }
}
