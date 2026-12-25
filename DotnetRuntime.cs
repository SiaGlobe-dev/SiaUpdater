/* MIT License · Copyright (c) 2026 Elena Me, SiaGlobe, SiaPLC. Source: http://siaplc.ru · Part of SIA GLOBE Ecosystem. · MANIFEST-CODE-MIT */
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json.Nodes;
using System.Threading.Tasks;

namespace SiaUpdater;

/// Пакет .NET 10 Desktop Runtime: проверка и тихая установка.
/// SiaUpdater сам остаётся на .NET 8 — этот пакет нужен новым программам,
/// собранным под .NET 10, и ставится один раз на компьютер.
public static class DotnetRuntime
{
    public const string Id = "NET10DesktopRuntime";
    public const string FileName = "windowsdesktop-runtime-10.0.15-win-x64.exe";

    /// Тот же установщик у Microsoft: публичный сертификат, проверять наши
    /// сертификаты не нужно. Спасает ПК, где https нашего склада ещё не открывается.
    private const string OfficialUrl =
        "https://aka.ms/dotnet/10.0/windowsdesktop-runtime-win-x64.exe";

    /// Какая версия .NET 10 Desktop уже стоит. Пусто — не стоит.
    public static string Installed()
    {
        try
        {
            var root = Environment.GetEnvironmentVariable("DOTNET_ROOT");
            if (string.IsNullOrWhiteSpace(root)) root = @"C:\Program Files\dotnet";

            var shared = Path.Combine(root, "shared", "Microsoft.WindowsDesktop.App");
            if (!Directory.Exists(shared)) return "";

            return Directory.GetDirectories(shared)
                .Select(d => Path.GetFileName(d) ?? "")
                .Where(n => n.StartsWith("10.", StringComparison.Ordinal))
                .OrderByDescending(n => n, StringComparer.OrdinalIgnoreCase)
                .FirstOrDefault() ?? "";
        }
        catch
        {
            return "";
        }
    }

    /// Адрес установщика на нашем складе: каталог магазина, затем прямой путь.
    /// В каталоге лежит ОБЫЧНЫЙ ZIP (как у всех программ), внутри — установщик.
    private static (string url, string file) EntryFor(string store)
    {
        var baseUrl = (store ?? "").TrimEnd('/');
        if (baseUrl.Length == 0) return ("", "");

        try
        {
            var root = Catalog.Load(baseUrl);
            if (root["programs"] is JsonArray list)
            {
                foreach (var item in list)
                {
                    if (item?["id"]?.ToString() != Id) continue;

                    var direct = item["url"]?.ToString();
                    if (!string.IsNullOrWhiteSpace(direct))
                        return (direct!, item["file"]?.ToString() ?? "");

                    var file = item["file"]?.ToString();
                    if (!string.IsNullOrWhiteSpace(file))
                        return (baseUrl + (file!.StartsWith('/') ? "" : "/") + file, file!);
                }
            }
        }
        catch (Exception ex)
        {
            Log.Write("рантайм: каталог не прочитался — " + ex.Message);
        }

        var plain = "/programs/" + Id + "/" + FileName;
        return (baseUrl + plain, plain);
    }

    /// Откуда пробуем скачать по порядку: наш склад (как есть), тот же файл по адресу
    /// магазина из ключа (локалка без сертификата), затем официальный адрес Microsoft.
    private static List<(string url, bool zip)> UrlsFor(string store)
    {
        var list = new List<(string url, bool zip)>();

        var (catalogUrl, file) = EntryFor(store);
        if (!string.IsNullOrWhiteSpace(catalogUrl))
            list.Add((catalogUrl, catalogUrl.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)));

        // Каталог хранит публичный адрес. Если магазин задан ключом (например,
        // локалка по http), тот же файл лежит и там — сертификат не нужен.
        var baseUrl = (store ?? "").TrimEnd('/');
        if (!string.IsNullOrWhiteSpace(file) && !string.IsNullOrWhiteSpace(baseUrl))
        {
            var local = baseUrl + (file.StartsWith('/') ? "" : "/") + file;
            if (!list.Any(x => string.Equals(x.url, local, StringComparison.OrdinalIgnoreCase)))
                list.Add((local, local.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)));
        }

        if (!list.Any(x => string.Equals(x.url, OfficialUrl, StringComparison.OrdinalIgnoreCase)))
            list.Add((OfficialUrl, false));

        return list;
    }

    /// Скачать и поставить тихо. Возвращает (получилось, текст для окна).
    public static async Task<(bool ok, string text)> InstallAsync(
        string store, IProgress<(int percent, string note)> progress)
    {
        var already = Installed();
        if (already.Length > 0)
            return (true, ".NET 10 уже установлен: " + already + " — ставить не нужно.");

        var candidates = UrlsFor(store);
        if (candidates.Count == 0)
            return (false, "Не знаю, откуда скачивать пакет .NET 10: адрес магазина пуст.");

        var folder = Path.Combine(Path.GetTempPath(), "sia_dotnet10");
        Directory.CreateDirectory(folder);

        progress.Report((0, "Скачиваю пакет .NET 10…"));

        // Наш склад может не открыться: на новом ПК ещё нет сертификата Минцифры,
        // и https отвечает ошибкой. Тогда пробуем локалку, затем официальный адрес Microsoft.
        var file = "";
        Exception? last = null;
        foreach (var (url, zip) in candidates)
        {
            try
            {
                file = await FetchAsync(url, zip, folder, progress);
                last = null;
                Log.Write("рантайм: скачан с " + url);
                break;
            }
            catch (Exception ex)
            {
                last = ex;
                Log.Write("рантайм: " + url + " — " + ex.Message);
            }
        }

        if (last is not null || file.Length == 0)
            return (false, "Не удалось скачать пакет .NET 10: " + (last?.Message ?? "файл не скачался"));

        if (!File.Exists(file) || new FileInfo(file).Length < 20 * 1024 * 1024)
            return (false, "Пакет .NET 10 скачался не полностью — повторите ещё раз.");

        progress.Report((100, "Ставлю .NET 10 — Windows спросит разрешение администратора…"));

        var log = Path.Combine(folder, "dotnet10-install.log");
        try { File.Delete(log); } catch { }

        try
        {
            // Тихая установка: без окон, с журналом, и /norestart — последним ключом.
            var info = new ProcessStartInfo(file, "/install /quiet /log \"" + log + "\" /norestart")
            {
                UseShellExecute = true
            };

            using (var process = Process.Start(info))
            {
                if (process is null)
                    return (false, "Установщик не запустился.");

                // Установка идёт с повышением прав, код возврата оттуда не всегда
                // доходит — поэтому ждём завершения и проверяем, что .NET 10 появился.
                await Task.Run(() => process.WaitForExit(15 * 60 * 1000));
            }

            for (var i = 0; i < 10; i++)
            {
                var now = Installed();
                if (now.Length > 0) return (true, ".NET 10 установлен: " + now);
                await Task.Delay(1000);
            }

            return (false, "Установка не подтвердилась. Журнал: " + log);
        }
        catch (Exception ex)
        {
            Log.Write("рантайм: " + ex.Message);
            return (false, "Не удалось поставить .NET 10: " + ex.Message);
        }
    }

    /// Скачать пакет и вернуть путь к установщику: из магазина приходит обычный ZIP,
    /// как у всех программ, внутри — установщик .NET.
    private static async Task<string> FetchAsync(string url, bool zip, string folder,
        IProgress<(int percent, string note)> progress)
    {
        var name = Path.GetFileName(new Uri(url).AbsolutePath);
        if (name.Length == 0) name = zip ? FileName + ".zip" : FileName;

        var target = Path.Combine(folder, name);
        await DownloadAsync(url, target, progress);

        if (!zip) return target;

        var unpack = Path.Combine(folder, "unpacked");
        try { if (Directory.Exists(unpack)) Directory.Delete(unpack, true); } catch { }
        Directory.CreateDirectory(unpack);

        System.IO.Compression.ZipFile.ExtractToDirectory(target, unpack, true);

        var wanted = Path.Combine(unpack, FileName);
        if (File.Exists(wanted)) return wanted;

        var any = Directory.GetFiles(unpack, "*.exe", SearchOption.AllDirectories).FirstOrDefault();
        if (any is null) throw new FileNotFoundException("в архиве нет установщика", target);

        return any;
    }

    /// Скачивание с отчётом о ходе: адрес бывает и наш, и официальный.
    private static async Task DownloadAsync(string url, string file,
        IProgress<(int percent, string note)> progress)
    {
        if (File.Exists(file) && new FileInfo(file).Length > 20 * 1024 * 1024) return;

        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(20) };
        using var reply = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead);
        reply.EnsureSuccessStatusCode();

        var total = reply.Content.Headers.ContentLength ?? 0;
        await using var source = await reply.Content.ReadAsStreamAsync();
        await using var target = File.Create(file);

        var buffer = new byte[81920];
        long done = 0;
        int read;
        while ((read = await source.ReadAsync(buffer, 0, buffer.Length)) > 0)
        {
            await target.WriteAsync(buffer, 0, read);
            done += read;
            if (total > 0)
                progress.Report(((int)(done * 100 / total), "Скачиваю пакет .NET 10: " + done * 100 / total + "%"));
        }
    }
}
