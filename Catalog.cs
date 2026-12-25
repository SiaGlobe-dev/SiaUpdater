/* MIT License · Copyright (c) 2026 Elena Me, SiaGlobe, SiaPLC. Source: http://siaplc.ru · Part of SIA GLOBE Ecosystem. · MANIFEST-CODE-MIT */
using System;
using System.Linq;
using System.Text.Json.Nodes;

namespace SiaUpdater;

/// Запись каталога магазина: что и откуда качать.
public sealed record Artifact(string Channel, string Version, string File, string Built, string Url, string Sha);

/// Каталог магазина programs.json.
public static class Catalog
{
    public static JsonObject Load(string store)
    {
        // Короткое ожидание: в шагах обновления мёртвый магазин должен падать быстро,
        // а не держать процесс на системном ожидании TCP.
        var url = store.TrimEnd('/') + "/programs.json";
        Log.Write($"каталог: читаю {url}");
        var text = Net.GetStringQuick(url);
        return JsonNode.Parse(text) as JsonObject
               ?? throw new InvalidOperationException("каталог магазина не разобран");
    }

    public static JsonObject? Entry(JsonObject root, string id)
    {
        if (string.IsNullOrWhiteSpace(id)) return null;
        var list = root["programs"] as JsonArray;
        return list?.OfType<JsonObject>()
            .FirstOrDefault(p => string.Equals(p["id"]?.GetValue<string>(), id, StringComparison.OrdinalIgnoreCase));
    }

    /// Артефакт релиза: активный канал, второй канал в other, либо старый формат release.
    public static Artifact? Release(JsonObject entry)
    {
        var channel = entry["channel"]?.GetValue<string>() ?? "";

        JsonObject? rel = null;
        if (entry["other"] is JsonObject other && other["channel"]?.GetValue<string>() == "release") rel = other;
        else if (channel == "release") rel = entry;
        else if (entry["release"] is JsonObject legacy) rel = legacy;

        if (rel is null) return null;

        var file = rel["file"]?.GetValue<string>() ?? "";
        if (string.IsNullOrWhiteSpace(file)) return null;

        return new Artifact(
            rel["channel"]?.GetValue<string>() ?? "release",
            rel["version"]?.GetValue<string>() ?? entry["version"]?.GetValue<string>() ?? "",
            file,
            rel["built"]?.GetValue<string>() ?? "",
            rel["url"]?.GetValue<string>() ?? "",
            rel["sha256"]?.GetValue<string>() ?? "");
    }

    /// Артефакт debug (ставится только вручную, если он есть в каталоге).
    public static Artifact? Debug(JsonObject entry)
    {
        var channel = entry["channel"]?.GetValue<string>() ?? "";
        var obj = channel == "debug" ? entry : entry["other"] as JsonObject;
        if (obj is null || obj["channel"]?.GetValue<string>() != "debug") return null;

        var file = obj["file"]?.GetValue<string>() ?? "";
        if (string.IsNullOrWhiteSpace(file)) return null;

        return new Artifact("debug",
            obj["version"]?.GetValue<string>() ?? "",
            file,
            obj["built"]?.GetValue<string>() ?? "",
            obj["url"]?.GetValue<string>() ?? "",
            obj["sha256"]?.GetValue<string>() ?? "");
    }

    /// Артефакт под режим программы: debug-сборка обновляется debug-архивом
    /// (локальный магазин), release — релизом. Если нужного канала нет —
    /// берём тот, что есть (прежнее поведение).
    public static Artifact? ForMode(JsonObject entry, string mode)
    {
        var isDebug = string.Equals(mode, "debug", StringComparison.OrdinalIgnoreCase);
        return isDebug
            ? Debug(entry) ?? Release(entry)
            : Release(entry) ?? Debug(entry);
    }

    /// Канал берём из имени архива: «SiaNumLockOn-0.1.20-release_03.11.2026.zip» → release.
    public static string ChannelOfFile(string file)
    {
        var name = System.IO.Path.GetFileName(file);
        if (name.Contains("-debug", StringComparison.OrdinalIgnoreCase)) return "debug";
        if (name.Contains("-release", StringComparison.OrdinalIgnoreCase)) return "release";
        return "";
    }

    /// Адрес архива. Для debug-сборок архив лежит только в локальной сети, поэтому
    /// база — найденный локальный магазин (в каталоге адреса больше нет, только имя ПК).
    /// Для release — магазин, который передали ключом --store (публичный https).
    public static string UrlFor(string store, Artifact a, JsonObject? catalog = null)
    {
        if (a.File.StartsWith("http", StringComparison.OrdinalIgnoreCase)) return a.File;

        var baseUrl = Base(store, a, catalog);
        if (string.IsNullOrWhiteSpace(baseUrl)) return a.Url;

        return baseUrl + (a.File.StartsWith('/') ? "" : "/") + a.File;
    }

    /// Единая ссылка скачивания: /download/<id>?src=updater.
    /// Сервер сам находит актуальный файл в programs.json и пишет источник.
    public static string UrlForProgram(string store, string id, Artifact a, JsonObject? catalog = null)
    {
        var baseUrl = Base(store, a, catalog);
        if (string.IsNullOrWhiteSpace(baseUrl) || string.IsNullOrWhiteSpace(id))
            return UrlFor(store, a, catalog);

        return baseUrl + "/download/" + Uri.EscapeDataString(id) + "?src=updater";
    }

    /// Откуда качать этот артефакт.
    private static string Base(string store, Artifact a, JsonObject? catalog)
    {
        var storeBase = (store ?? "").TrimEnd('/');
        if (!IsDebug(a)) return storeBase;

        var lan = LanStore.Find(catalog);
        if (!string.IsNullOrWhiteSpace(lan)) return lan.TrimEnd('/');

        // Каталог старого вида ещё несёт локальный адрес — берём его, чтобы не остаться без debug.
        if (Uri.TryCreate(a.Url, UriKind.Absolute, out var uri))
            return uri.GetLeftPart(UriPartial.Authority).TrimEnd('/');

        // Локальный магазин не нашли (дом, другая контора, другая подсеть) — берём обычный магазин.
        // Debug он отдаёт только локальным адресам, а ВПН и есть локалка: архив доедет и без поиска.
        if (storeBase.Length > 0)
        {
            // Есть ключ доступа — магазин отдаст debug по ключу и с чужого адреса.
            Log.Write(UpdateKey.IsSet
                ? "локальный магазин не найден — debug-архив качаю через магазин по ключу доступа"
                : "локальный магазин не найден — debug-архив качаю через магазин (ключ доступа не задан)");
            return storeBase;
        }

        Log.Write("локальный магазин не найден и магазин не задан — debug-архив скачать неоткуда");
        return "";
    }

    /// Это debug-архив (или beta): такие живут только в локальной сети.
    public static bool IsDebug(Artifact a) =>
        a.Channel.Equals("debug", StringComparison.OrdinalIgnoreCase)
        || a.File.Contains("-debug", StringComparison.OrdinalIgnoreCase)
        || a.File.Contains("-beta", StringComparison.OrdinalIgnoreCase);

    /// Сравнение версий по числам: 1.0.10 больше 1.0.9.
    public static bool VersionGreater(string a, string b)
    {
        static long[] Parse(string s) => s.Split(new[] { '.', '-', '+', ' ' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(x => long.TryParse(new string(x.TakeWhile(char.IsDigit).ToArray()), out var v) ? v : 0)
            .ToArray();

        var pa = Parse(a);
        var pb = Parse(b);
        for (var i = 0; i < Math.Max(pa.Length, pb.Length); i++)
        {
            var x = i < pa.Length ? pa[i] : 0;
            var y = i < pb.Length ? pb[i] : 0;
            if (x != y) return x > y;
        }
        return false;
    }

    /// «03.11.2026 18:23» → число для сравнения; 0 — если разобрать нельзя.
    public static long StampKey(string stamp)
    {
        if (string.IsNullOrWhiteSpace(stamp)) return 0;
        return DateTime.TryParseExact(stamp.Trim(), new[] { "dd.MM.yyyy HH:mm", "dd.MM.yyyy H:mm" },
            System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var dt)
            ? dt.Ticks
            : 0;
    }
}
