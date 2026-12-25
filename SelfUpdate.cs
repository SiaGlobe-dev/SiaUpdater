/* MIT License · Copyright (c) 2026 Elena Me, SiaGlobe, SiaPLC. Source: http://siaplc.ru · Part of SIA GLOBE Ecosystem. · MANIFEST-CODE-MIT */
using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Threading;
using System.Threading.Tasks;

namespace SiaUpdater;

/// Самообновление SiaUpdater: видимое, с прогрессом на форме.
/// Сначала проверяем магазин, потом качаем архив, распаковываем, подменяем свой exe.
public static class SelfUpdate
{
    /// Что нашлось в каталоге: адрес архива (null — ставить нечего) и номер версии.
    public sealed record Offer(string? Url, string Version, string Sha);

    public static string? AvailableVersion { get; internal set; }
    public static string? PendingUrl { get; private set; }
    public static string? PendingSha { get; private set; }

    /// Есть ли в каталоге SiaUpdater новее нашего. Каталог уже прочитан — сеть не нужна.
    public static Offer Find(System.Text.Json.Nodes.JsonObject root, Args a)
    {
        try
        {
            var entry = Catalog.Entry(root, "SiaUpdater");
            if (entry is null) return new Offer(null, "", "");

            var release = Catalog.Release(entry);
            if (release is null) return new Offer(null, "", "");

            Log.Write($"самообновление SiaUpdater: у нас {Upd.Version}, в магазине {release.Version}");

            if (!Catalog.VersionGreater(release.Version, Upd.Version)) return new Offer(null, release.Version, release.Sha ?? "");

            AvailableVersion = release.Version;
            PendingUrl = Catalog.UrlForProgram(a.Store, "SiaUpdater", release);
            PendingSha = release.Sha ?? "";
            return new Offer(PendingUrl, release.Version, PendingSha);
        }
        catch (Exception e)
        {
            Log.Write("самообновление: проверка не удалась — " + e.Message);
            return new Offer(null, "", "");
        }
    }

    /// Скачать и установить новую версию себя. true — файл подменён, нужен перезапуск.
    public static async Task<bool> InstallAsync(Args a, string url, Action<int> progress, Action<string> status,
        CancellationToken ct = default, string expectedSha = "", string? backupUrl = null)
    {
        var zip = Path.Combine(Upd.TempDir, "self_" + Environment.ProcessId + ".zip");
        var stage = Path.Combine(Upd.TempDir, "self_stage_" + Environment.ProcessId);

        try
        {
            status("Скачивание SiaUpdater…");
            await Net.DownloadAsync(url, zip, progress, ct, backupUrl, expectedSha);

            // Для GitHub-архива SHA известен из HTTPS-ответа GitHub Releases.
            // Резервный HTTP-адрес обязан отдать тот же самый файл байт в байт.
            if (expectedSha.Length > 0)
            {
                string actual;
                using (var hashInput = File.OpenRead(zip))
                    actual = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(hashInput)).ToLowerInvariant();
                if (!actual.Equals(expectedSha, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("архив SiaUpdater не совпал по SHA-256 с GitHub-релизом");
                Log.Write("sha256 самообновления: сошёлся — " + actual);
            }

            status("Распаковка…");
            if (Directory.Exists(stage)) Directory.Delete(stage, true);
            Directory.CreateDirectory(stage);
            ZipFile.ExtractToDirectory(zip, stage, true);

            var root = Updater.SingleRootFolder(zip, "SiaUpdater.exe");
            var source = root is null ? stage : Path.Combine(stage, root);
            var fresh = Path.Combine(source, "SiaUpdater.exe");
            if (!File.Exists(fresh)) throw new InvalidOperationException("в архиве нет SiaUpdater.exe");

            // Версию сравниваем с ТЕКУЩЕЙ сборкой, а не с файлом на диске:
            // файл мог быть уже заменён публикацией, пока работает старый процесс.
            var me = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "SiaUpdater.exe");

            status("Установка новой версии…");
            var installDir = AppContext.BaseDirectory;
            // Сначала кладём рядом с EXE все ресурсы из архива (themes_SiaUpdater, lang_SiaUpdater и др.),
            // кроме самого исполняемого файла: его заменяем отдельно, потому что он сейчас запущен.
            // Раньше здесь копировался только SiaUpdater.exe, и папки тем/переводов не доезжали до установки.
            Updater.CopyDir(source, installDir, new[] { "SiaUpdater.exe", "SiaUpdater.old.exe" });

            var old = Path.Combine(installDir, "SiaUpdater.old.exe");
            try { File.Delete(old); } catch { }
            File.Move(me, old);
            try { File.Copy(fresh, me); }
            catch
            {
                try { if (!File.Exists(me) && File.Exists(old)) File.Move(old, me); } catch { }
                throw;
            }

            Log.Write($"SiaUpdater.exe и ресурсы обновлены до {AvailableVersion} (перезапуск); источник: {(root ?? "корень архива")}; установка: {installDir}");
            progress(100);
            return true;
        }
        catch (Exception e)
        {
            status("Не удалось обновить SiaUpdater: " + e.Message);
            Log.Write("самообновление: " + e.Message);
            return false;
        }
        finally
        {
            try { File.Delete(zip); } catch { }
            try { if (Directory.Exists(stage)) Directory.Delete(stage, true); } catch { }
        }
    }

    /// Перезапустить себя уже новым файлом. Вызывать после InstallAsync.
    public static void Relaunch(string[] args)
    {
        var me = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "SiaUpdater.exe");
        var list = System.Linq.Enumerable.ToList(System.Linq.Enumerable.Where(args, x => x != "--no-self"));
        list.Add("--no-self");

        string Quote(string value) => value.Contains(' ') ? $"\"{value}\"" : value;

        try
        {
            Process.Start(new ProcessStartInfo(me, string.Join(" ", System.Linq.Enumerable.Select(list, Quote)))
            {
                UseShellExecute = false
            });
            Log.Write("самообновление: перезапуск с --no-self");
        }
        catch (Exception e)
        {
            Log.Write("самообновление: перезапуск не удался — " + e.Message);
        }
    }
}
