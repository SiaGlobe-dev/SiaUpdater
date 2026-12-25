/* MIT License · Copyright (c) 2026 Elena Me, SiaGlobe, SiaPLC. Source: http://siaplc.ru · Part of SIA GLOBE Ecosystem. · MANIFEST-CODE-MIT */
using System;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace SiaUpdater;

/// Свободное место на диске перед скачиванием и распаковкой обновления.
///
/// Порог — config.json рядом с SiaUpdater: minFreeSpaceMb (мегабайты).
/// Ключа нет, значение не число или ≤ 0 — берём 1024 МБ. Проверка идёт по диску
/// папки установки, а не по временной: место нужно там, где лягут файлы программы.
public static class DiskSpace
{
    public const int DefaultMinFreeSpaceMb = 5120; // 5 ГБ

    public static int MinFreeSpaceMb
    {
        get
        {
            var value = ReadSetting();
            return value is > 0 ? value.Value : DefaultMinFreeSpaceMb;
        }
    }

    /// Проверить место до скачивания/распаковки. Мало места — исключение:
    /// обновление не начинается, рабочие файлы остаются нетронутыми.
    public static void Ensure(string targetPath)
    {
        var problem = Problem(targetPath, out var freeMb, out var requiredMb);
        if (problem is null) return;

        Log.Write($"место на диске: МАЛО — свободно {freeMb} МБ, нужно {requiredMb} МБ ({targetPath})");
        throw new NotEnoughSpaceException(problem);
    }

    /// Текст для человека или null, если места достаточно.
    public static string? Problem(string targetPath, out long freeMb, out int requiredMb)
    {
        freeMb = 0;
        requiredMb = MinFreeSpaceMb;

        try
        {
            var full = Path.GetFullPath(targetPath);
            var root = Path.GetPathRoot(full);
            if (string.IsNullOrWhiteSpace(root)) return null;

            var drive = new DriveInfo(root);
            if (!drive.IsReady) return null;

            freeMb = drive.AvailableFreeSpace / (1024L * 1024L);
            if (freeMb >= requiredMb) return null;

            return $"Недостаточно места на диске {drive.Name.TrimEnd('\\')}\\ — свободно {FormatMb(freeMb)}, " +
                   $"требуется минимум {FormatMb(requiredMb)}. Освободите место и повторите обновление";
        }
        catch (Exception e)
        {
            // Диск не проверить (сетевой путь, права) — не мешаем обновлению.
            Log.Write("место на диске: проверить не удалось — " + e.Message);
            return null;
        }
    }

    private static string FormatMb(long megabytes) =>
        megabytes >= 1024
            ? $"{megabytes / 1024.0:0.#} ГБ"
            : $"{megabytes} МБ";

    /// Записать порог в config.json рядом с SiaUpdater; остальные ключи сохраняются.
    public static bool SetMinFreeSpaceMb(int megabytes)
    {
        try
        {
            var path = Path.Combine(AppContext.BaseDirectory, "config.json");
            var root = File.Exists(path)
                ? JsonNode.Parse(File.ReadAllText(path)) as JsonObject ?? new JsonObject()
                : new JsonObject();
            root["minFreeSpaceMb"] = Math.Clamp(megabytes, 256, 1000 * 1024);
            File.WriteAllText(
                path,
                root.ToJsonString(new JsonSerializerOptions { WriteIndented = true }),
                new UTF8Encoding(false));
            return true;
        }
        catch (Exception e)
        {
            Log.Write("место на диске: порог не сохранён — " + e.Message);
            return false;
        }
    }

    private static int? ReadSetting()    {
        try
        {
            var path = Path.Combine(AppContext.BaseDirectory, "config.json");
            if (!File.Exists(path)) return null;

            var root = JsonNode.Parse(File.ReadAllText(path)) as JsonObject;
            var node = root?["minFreeSpaceMb"];
            if (node is not JsonValue value) return null;

            if (value.TryGetValue<int>(out var number)) return number;
            if (value.TryGetValue<string>(out var text) && int.TryParse(text.Trim(), out var parsed)) return parsed;
            return null;
        }
        catch
        {
            return null;
        }
    }
}

/// Мало свободного места: обновление не начиналось и файлы программы не тронуты.
public sealed class NotEnoughSpaceException : InvalidOperationException
{
    public NotEnoughSpaceException(string message) : base(message) { }
}
