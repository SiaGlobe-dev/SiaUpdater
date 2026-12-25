/* MIT License · Copyright (c) 2026 Elena Me, SiaGlobe, SiaPLC. Source: http://siaplc.ru · Part of SIA GLOBE Ecosystem. · MANIFEST-CODE-MIT */
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace SiaUpdater;

/// Каталог магазина — один короткий заход в сеть на всех.
///
/// Почему так, а не просто «прочитать programs.json»:
/// выключенный ПК магазина, отсутствующий ВПН и мёртвая сеть для программы
/// выглядят одинаково — соединение просто не устанавливается. Раньше это тянулось
/// по 20–40 секунд и заканчивалось неверным «программа не найдена в каталоге».
/// Теперь адрес проверяется коротко и параллельно, а итог — «доступен» или «нет доступа».
public static class Store
{
    /// Сколько держим ответ, чтобы окно и самообновление не ходили в сеть дважды.
    private const int CacheSeconds = 20;

    /// Итог проверки: каталог есть либо его нет, и почему.
    public sealed record Check(bool Ok, JsonObject? Root, string Url, string Problem, long Ms, string[] Tried);

    private sealed record Probe(string Url, JsonObject? Root, string Problem);

    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static Check? _cached;
    private static long _cachedAt;
    private static string _cachedStore = "";

    /// Прочитать каталог магазина. force — кнопка «Обновить»: мимо кэша.
    public static async Task<Check> LoadAsync(string store, bool force = false)
    {
        await Gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!force && _cached is not null
                && Environment.TickCount64 - _cachedAt < CacheSeconds * 1000L
                && string.Equals(_cachedStore, store, StringComparison.OrdinalIgnoreCase))
                return _cached;

            var check = await ProbeAsync(store).ConfigureAwait(false);
            _cached = check;
            _cachedAt = Environment.TickCount64;
            _cachedStore = store;

            Log.Write(check.Ok
                ? $"магазин: доступен за {check.Ms} мс — {check.Url}"
                : $"магазин: НЕТ ДОСТУПА за {check.Ms} мс — {check.Problem}");

            return check;
        }
        finally
        {
            Gate.Release();
        }
    }

    /// Адреса каталога: сам магазин и его локальный «двойник» (127.0.0.1 ↔ адрес сети).
    public static string[] Candidates(string store)
    {
        var root = (store ?? "").Trim().TrimEnd('/');
        if (root.Length == 0) root = "https://siaplc.ru";

        var list = new List<string> { root + "/programs.json" };
        foreach (var alt in Net.LocalCandidates(root))
        {
            var url = alt.TrimEnd('/') + "/programs.json";
            if (!list.Contains(url, StringComparer.OrdinalIgnoreCase)) list.Add(url);
        }

        return list.ToArray();
    }

    private static async Task<Check> ProbeAsync(string store)
    {
        var clock = Stopwatch.StartNew();
        var candidates = Candidates(store);

        // Все адреса проверяем сразу: ожидание — не сумма, а самый долгий из них.
        var probes = candidates.Select(url => Task.Run<Probe>(() =>
        {
            try
            {
                return JsonNode.Parse(Net.GetStringQuick(url)) is JsonObject root
                    ? new Probe(url, root, "")
                    : new Probe(url, null, "каталог магазина не разобран");
            }
            catch (Exception e)
            {
                return new Probe(url, null, Net.FaultOf(e));
            }
        })).ToArray();

        var done = await Task.WhenAll(probes).ConfigureAwait(false);
        clock.Stop();

        var good = done.FirstOrDefault(p => p.Root is not null);
        if (good is not null)
            return new Check(true, good.Root, good.Url, "", clock.ElapsedMilliseconds, candidates);

        var hosts = done.Select(p => HostOf(p.Url)).Distinct().ToArray();
        var reasons = done.Select(p => p.Problem).Where(p => p.Length > 0).Distinct().ToArray();

        var problem = (hosts.Length > 0 ? string.Join(", ", hosts) + " — " : "")
                      + (reasons.Length > 0 ? string.Join("; ", reasons) : "нет ответа");

        return new Check(false, null, "", problem, clock.ElapsedMilliseconds, candidates);
    }

    /// Короткий адрес для показа: «http://192.168.100.128/programs.json» → «192.168.100.128».
    private static string HostOf(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) ? uri.Host : url;
}
