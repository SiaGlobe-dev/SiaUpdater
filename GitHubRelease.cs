/* MIT License · Copyright (c) 2026 Elena Me, SiaGlobe, SiaPLC. Source: https://siaplc.ru · Part of SIA GLOBE Ecosystem. · MANIFEST-CODE-MIT */
using System;
using System.Linq;
using System.Text.Json.Nodes;

namespace SiaUpdater;

/// <summary>Опубликованный на GitHub релиз: ZIP-архив и его контрольная сумма из SHA256SUMS.txt.</summary>
public sealed record GitHubOffer(
    string Repo,
    string Tag,
    string Version,
    string Published,
    string FileName,
    string Url,
    string Sha,
    string PageUrl,
    long Size);

public sealed record GitHubLookup(GitHubOffer? Offer, string Error);

/// <summary>
/// Запасной источник обновлений — публичные GitHub Releases организации SiaGlobe.
/// Это отдельный явный выбор: обычная кнопка «Обновить» по-прежнему берёт архив из Sia Store.
/// </summary>
public static class GitHubSource
{
    private const string Owner = "SiaGlobe-dev";

    /// <summary>Репозиторий программы. Явный --github-repo важнее соглашения по id.</summary>
    public static string RepoSlug(Args args)
    {
        var explicitRepo = ParseRepo(args.GitHubRepo);
        if (explicitRepo.Length > 0) return explicitRepo;
        var id = (args.Id ?? "").Trim();
        return id.Length > 0 ? Owner + "/" + id : "";
    }

    private static string ParseRepo(string raw)
    {
        var text = (raw ?? "").Trim().TrimEnd('/');
        if (text.Length == 0) return "";
        if (Uri.TryCreate(text, UriKind.Absolute, out var uri) && uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase))
        {
            var parts = uri.AbsolutePath.Trim('/').Split('/', StringSplitOptions.RemoveEmptyEntries);
            return parts.Length >= 2 ? parts[0] + "/" + parts[1] : "";
        }
        var slash = text.IndexOf('/');
        return slash > 0 && slash < text.Length - 1 && text.IndexOf('/', slash + 1) < 0 ? text : "";
    }

    /// <summary>Прочитать последний стабильный релиз и проверить, что для ZIP есть SHA-256.</summary>
    public static GitHubLookup Resolve(string repoSlug)
    {
        if (string.IsNullOrWhiteSpace(repoSlug)) return new GitHubLookup(null, "GitHub-репозиторий не задан");
        try
        {
            var api = "https://api.github.com/repos/" + repoSlug + "/releases/latest";
            var root = JsonNode.Parse(Net.GetStringQuick(api)) as JsonObject
                       ?? throw new InvalidOperationException("ответ GitHub Releases не разобран");
            var tag = root["tag_name"]?.GetValue<string>()?.Trim() ?? "";
            var version = tag.TrimStart('v', 'V');
            var publishedRaw = root["published_at"]?.GetValue<string>() ?? "";
            var published = DateTimeOffset.TryParse(publishedRaw, out var when)
                ? when.ToLocalTime().ToString("dd.MM.yyyy HH:mm")
                : "";
            var page = root["html_url"]?.GetValue<string>() ?? "https://github.com/" + repoSlug + "/releases";
            var assets = root["assets"] as JsonArray ?? throw new InvalidOperationException("у релиза GitHub нет assets");
            var zip = assets.OfType<JsonObject>().FirstOrDefault(a =>
                (a["name"]?.GetValue<string>() ?? "").EndsWith(".zip", StringComparison.OrdinalIgnoreCase));
            if (zip is null) return new GitHubLookup(null, "в последнем релизе GitHub нет ZIP-архива");
            var name = zip["name"]?.GetValue<string>() ?? "";
            var url = zip["browser_download_url"]?.GetValue<string>() ?? "";
            long size = 0;
            try { size = zip["size"]?.GetValue<long>() ?? 0; } catch { }
            if (url.Length == 0) return new GitHubLookup(null, "у ZIP-архива GitHub нет ссылки на скачивание");

            var sumsAsset = assets.OfType<JsonObject>().FirstOrDefault(a =>
                string.Equals(a["name"]?.GetValue<string>(), "SHA256SUMS.txt", StringComparison.OrdinalIgnoreCase));
            if (sumsAsset is null) return new GitHubLookup(null, "в релизе GitHub нет SHA256SUMS.txt");
            var sumsUrl = sumsAsset["browser_download_url"]?.GetValue<string>() ?? "";
            var sha = ParseSha(Net.GetStringQuick(sumsUrl), name);
            if (sha.Length != 64) return new GitHubLookup(null, "в SHA256SUMS.txt GitHub не найден хэш для " + name);

            return new GitHubLookup(new GitHubOffer(repoSlug, tag.Length > 0 ? tag : "v" + version, version, published, name, url, sha, page, size), "");
        }
        catch (Exception e)
        {
            return new GitHubLookup(null, Net.FaultOf(e));
        }
    }

    private static string ParseSha(string sums, string fileName)
    {
        foreach (var raw in (sums ?? "").Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0) continue;
            var parts = line.Split(new[] { ' ', '\t' }, 2, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length != 2) continue;
            var name = parts[1].Trim().TrimStart('*');
            if (!name.Equals(fileName, StringComparison.OrdinalIgnoreCase)) continue;
            var sha = parts[0].Trim();
            if (sha.Length == 64 && sha.All(Uri.IsHexDigit)) return sha.ToLowerInvariant();
        }
        return "";
    }
}
