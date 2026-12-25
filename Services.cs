/* MIT License · Copyright (c) 2026 Elena Me, SiaGlobe, SiaPLC. Source: http://siaplc.ru · Part of SIA GLOBE Ecosystem. · MANIFEST-CODE-MIT */
using System;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SiaUpdater;

/// Служба Windows, которая держит обновляемый exe.
/// Службу нельзя просто «закрыть»: пока она работает, файл занят, и копирование виснет.
/// Поэтому перед заменой останавливаем её, а после — поднимаем (если не попросили иначе).
internal static class Services
{
    /// Найти службу, которая запускает этот exe (по пути в ImagePath).
    public static string? FindByPath(string exePath)
    {
        try
        {
            var wanted = Path.GetFullPath(exePath);

            using var root = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services");
            if (root is null) return null;

            foreach (var name in root.GetSubKeyNames())
            {
                using var key = root.OpenSubKey(name);
                if (key?.GetValue("ImagePath") is not string image) continue;

                var path = ImagePath(image);
                if (path.Length == 0) continue;

                if (string.Equals(path, wanted, StringComparison.OrdinalIgnoreCase))
                    return name;
            }
        }
        catch (Exception e)
        {
            Log.Write("поиск службы: " + e.Message);
        }

        return null;
    }

    /// Путь к exe из ImagePath: «"C:\...\x.exe" --service» → C:\...\x.exe.
    private static string ImagePath(string image)
    {
        image = image.Trim();

        if (image.StartsWith('"'))
        {
            var end = image.IndexOf('"', 1);
            if (end > 1) image = image.Substring(1, end - 1);
        }
        else
        {
            var space = image.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
            if (space > 0) image = image.Substring(0, space + 4);
        }

        image = image.Trim();
        if (image.StartsWith(@"\??\")) image = image.Substring(4);
        if (image.Contains('%'))
            image = Environment.ExpandEnvironmentVariables(image);

        return image;
    }

    /// Остановить службу и дождаться, пока она действительно встанет.
    public static async Task<bool> StopAsync(string name, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(name)) return false;

        Run($"stop \"{name}\"");
        Log.Write($"служба {name}: просим остановиться");

        for (var i = 0; i < 40; i++)
        {
            if (!IsRunning(name))
            {
                Log.Write($"служба {name}: остановлена");
                return true;
            }

            await Task.Delay(500, ct);
        }

        Log.Write($"служба {name}: не остановилась за 20 секунд");
        return false;
    }

    /// Поднять службу обратно.
    public static void Start(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return;

        Run($"start \"{name}\"");
        Log.Write($"служба {name}: просим запуститься");
    }

    /// Остановить службу ЕЁ ЖЕ API. Служба работает под SYSTEM, поэтому сама гасит
    /// свой рабочий процесс — и права администратора для этого не нужны.
    /// Порт берём из config.json рядом с exe: он у каждой программы свой.
    /// Возвращает true, если служба приняла команду.
    public static async Task<bool> StopViaApiAsync(string dir, CancellationToken ct = default)
    {
        var port = PortFromConfig(dir);
        if (port <= 0) return false;

        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(25) };
            using var body = new StringContent("{\"action\":\"stop\"}", Encoding.UTF8, "application/json");
            using var reply = await http.PostAsync($"http://127.0.0.1:{port}/api/manage/service", body, ct);

            var text = await reply.Content.ReadAsStringAsync(ct);
            Log.Write($"служба: ответ API {port} — {(int)reply.StatusCode} {text}");

            return reply.IsSuccessStatusCode;
        }
        catch (HttpRequestException)
        {
            // Служба гасит себя и рвёт связь, не успев ответить, — это её нормальное
            // поведение при остановке. Что она действительно встала, проверит вызывающий.
            Log.Write($"служба: закрыла связь при остановке (порт {port}) — проверяем состояние");
            return true;
        }
        catch (TaskCanceledException)
        {
            Log.Write($"служба: не ответила за 25 секунд (порт {port})");
            return false;
        }
        catch (Exception e)
        {
            Log.Write("служба: API не ответил — " + e.Message);
            return false;
        }
    }

    /// Порт программы из config.json рядом с её exe (0 — не нашли).
    private static int PortFromConfig(string dir)
    {
        try
        {
            var file = Path.Combine(dir, "config.json");
            if (!File.Exists(file)) return 0;

            var node = JsonNode.Parse(File.ReadAllText(file)) as JsonObject;
            return node?["port"]?.GetValue<int>() ?? 0;
        }
        catch
        {
            return 0;
        }
    }

    public static bool IsRunning(string name)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo("sc.exe", $"query \"{name}\"")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true
            });

            if (process is null) return false;

            var text = process.StandardOutput.ReadToEnd();
            process.WaitForExit(5000);

            return text.Contains("RUNNING", StringComparison.Ordinal);
        }
        catch
        {
            return false;
        }
    }

    private static void Run(string args)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo("sc.exe", args)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            });

            process?.WaitForExit(15000);
        }
        catch (Exception e)
        {
            Log.Write("служба: " + e.Message);
        }
    }
}
