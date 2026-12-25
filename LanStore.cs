/* MIT License · Copyright (c) 2026 Elena Me, SiaGlobe, SiaPLC. Source: http://siaplc.ru · Part of SIA GLOBE Ecosystem. · MANIFEST-CODE-MIT */
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace SiaUpdater;

/// Где наш магазин в локальной сети.
///
/// В каталоге адреса больше нет — только имя ПК (подсказка `lan`), поэтому адрес
/// ищется на месте: кэш → этот ПК → имя из каталога → типовые адреса → скан своей
/// подсети. Офисная сеть и домашний ВПН — одна локалка, имя машины резолвится
/// «из коробки», поэтому первые два шага обычно и решают.
///
/// Зачем: debug-архивы лежат только в локальной сети, а публиковать свой IP
/// в открытом programs.json нельзя.
public static class LanStore
{
    private const int DefaultPort = 80;

    /// Короткое ожидание: локальная сеть отвечает мгновенно, а мёртвый адрес — нет.
    private const int ProbeMs = 700;

    /// Через сколько дней заново искать адрес, если он всё ещё отвечает.
    private const int CacheDays = 7;

    private static readonly HttpClient Local = new(new SocketsHttpHandler
    {
        ConnectTimeout = TimeSpan.FromMilliseconds(ProbeMs),
        UseProxy = false
    })
    { Timeout = TimeSpan.FromMilliseconds(ProbeMs) };

    private static string? _found;
    private static bool _searched;
    private static string _note = "";

    /// Адрес, введённый руками: в другой сети (дом, другая контора) поиск не поможет,
    /// а человек знает адрес магазина. Хранится в config.json рядом с SiaUpdater.
    public static string Manual => ReadConfig("lan_store");

    /// Найденный адрес магазина (например http://192.168.100.128), null — не нашли.
    public static string? Found => _found;

    /// Как нашли и за сколько — для журнала и окна.
    public static string Note => _note;

    /// Запомнить адрес, введённый руками (пусто — снять).
    public static string SetManual(string value)
    {
        var url = Normalize(value);

        if (url.Length == 0)
        {
            WriteConfig("lan_store", "");
            _found = null;
            _searched = false;
            _note = "адрес локального магазина снят";
            Log.Write("локальный магазин: " + _note);
            return "";
        }

        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            return "Ошибка: нужен адрес вида http://192.168.100.128";
        }

        WriteConfig("lan_store", url);
        _found = null;
        _searched = false;   // следующий поиск начнёт с этого адреса и проверит его
        _note = url + " (введён вручную)";
        Log.Write("локальный магазин: " + _note);
        return "";
    }

    /// «192.168.100.128» → «http://192.168.100.128»; пусто остаётся пустым.
    private static string Normalize(string? value)
    {
        var text = (value ?? "").Trim().TrimEnd('/');
        if (text.Length == 0) return "";

        if (!text.Contains("://", StringComparison.Ordinal)) text = "http://" + text;
        return text;
    }

    /// Найти локальный магазин. catalog нужен ради подсказки `lan` (имя ПК и порт).
    public static string? Find(JsonObject? catalog = null, bool force = false)
    {
        if (_searched && !force) return _found;

        _searched = true;
        _found = null;

        var port = Port(catalog);
        var clock = Stopwatch.StartNew();
        var tried = new List<string>();

        // 0) Адрес, который человек ввёл руками: в чужой сети он вернее любого поиска.
        var manual = Normalize(Manual);
        if (manual.Length > 0 && Probe(manual, tried)) return Remember(manual, "введён вручную", clock, tried);

        // 1) Кэш прошлого удачного поиска: адрес почти всегда тот же.
        foreach (var cached in ReadCache(port))
            if (Probe(cached, tried)) return Remember(cached, "кэш", clock, tried);

        // 2) Магазин на этом же ПК: петля и свой адрес в сети.
        foreach (var own in new[] { "127.0.0.1", Net.LanAddress() })
        {
            if (own.Length == 0) continue;

            var url = Address(own, port);
            if (Probe(url, tried)) return Remember(url, "этот ПК", clock, tried);
        }

        // 3) Имя ПК из каталога: сначала превращаем имя в IP — Win11 нередко не пускает
        //    по имени, а по адресу пускает. Имя остаётся запасным путём.
        var host = Hint(catalog, "host");
        if (host.Length > 0)
        {
            foreach (var ip in Resolve(host))
                if (Probe(Address(ip, port), tried)) return Remember(Address(ip, port), "IP вместо имени", clock, tried);

            var url = Address(host, port);
            if (Probe(url, tried)) return Remember(url, "имя из каталога", clock, tried);
        }

        // 4) Типовые адреса рядом: шлюз и обычные «.1 .10 .100».
        foreach (var ip in Typical(port))
            if (Probe(Address(ip, port), tried)) return Remember(Address(ip, port), "рядом", clock, tried);

        // С ключом доступа скан не нужен: debug-архив открыт из обычного магазина,
        // а скан — это несколько секунд и сотни брошенных соединений.
        if (UpdateKey.IsSet)
        {
            _note = "подсеть не сканирую: есть ключ доступа";
            Log.Write("локальный магазин: " + _note);
            return null;
        }

        // 5) Запасной путь — своя подсеть /24: сначала TCP-проба, потом визитка.
        foreach (var ip in ScanSubnet(port))
            if (Probe(Address(ip, port), tried)) return Remember(Address(ip, port), "подсеть", clock, tried);

        _note = $"не найден за {clock.ElapsedMilliseconds} мс, проверено адресов: {tried.Count}";
        Log.Write("локальный магазин: " + _note);
        return null;
    }

    /// Сбросить найденное (адрес перестал отвечать) — следующий раз ищем заново.
    public static void Forget()
    {
        _found = null;
        _searched = false;
        _note = "";
        try { File.Delete(CachePath); } catch { }
    }

    // ─────────────────────────── шаги поиска ───────────────────────────

    /// Наш ли это магазин: сайт отвечает визиткой /lan с адресом.
    private static bool Probe(string baseUrl, List<string> tried)
    {
        var url = baseUrl.TrimEnd('/');
        tried.Add(url);

        try
        {
            var text = Local.GetStringAsync(url + "/lan").GetAwaiter().GetResult();
            return text.Contains("\"ip\"", StringComparison.Ordinal)
                   || text.Contains("\"url\"", StringComparison.Ordinal);
        }
        catch
        {
            return false;
        }
    }

    private static string Remember(string baseUrl, string how, Stopwatch clock, List<string> tried)
    {
        // В кэш и в адрес скачивания кладём IP, а не имя ПК: по имени Windows 11
        // может не пустить, и тогда «магазин есть», а архив не качается.
        _found = PreferIp(baseUrl.TrimEnd('/'));
        _note = $"{_found} ({how}, {clock.ElapsedMilliseconds} мс)";
        WriteCache(_found);
        Log.Write("локальный магазин: " + _note);
        return _found;
    }

    /// Имя ПК → адрес того же магазина. Не разрешилось — оставляем как есть.
    private static string PreferIp(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return url;
        if (IPAddress.TryParse(uri.Host, out _)) return url;

        var ip = Resolve(uri.Host).FirstOrDefault();
        return ip is null ? url : new UriBuilder(uri) { Host = ip }.Uri.GetLeftPart(UriPartial.Authority);
    }

    /// Адреса IPv4 по имени ПК: сначала свои (192.168.*, 10.*, 172.16–31.*).
    /// DNS может думать долго — ждём не больше полутора секунд.
    internal static List<string> Resolve(string host)
    {
        var result = new List<string>();
        if (string.IsNullOrWhiteSpace(host)) return result;

        if (IPAddress.TryParse(host, out var literal))
        {
            if (literal.AddressFamily == AddressFamily.InterNetwork) result.Add(literal.ToString());
            return result;
        }

        try
        {
            var lookup = Task.Run(() => Dns.GetHostAddresses(host));
            if (!lookup.Wait(1500)) return result;

            result.AddRange(lookup.Result
                .Where(a => a.AddressFamily == AddressFamily.InterNetwork)
                .Select(a => a.ToString())
                .Where(a => !a.StartsWith("169.254.", StringComparison.Ordinal))
                .OrderByDescending(IsPrivate));
        }
        catch (Exception e)
        {
            Log.Write($"локальный магазин: имя {host} не разрешилось — {e.Message}");
        }

        return result.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// Свой диапазон сети: такие адреса магазина важнее любых публичных.
    private static bool IsPrivate(string ip)
    {
        var parts = ip.Split('.');
        if (parts.Length != 4 || !byte.TryParse(parts[0], out var a) || !byte.TryParse(parts[1], out var b))
            return false;

        return a == 10 || (a == 192 && b == 168) || (a == 172 && b >= 16 && b <= 31);
    }

    private static string Address(string host, int port) =>
        port == DefaultPort ? $"http://{host}" : $"http://{host}:{port}";

    /// Порт магазина из подсказки каталога (по умолчанию 80).
    private static int Port(JsonObject? catalog)
    {
        var text = Hint(catalog, "port");
        return int.TryParse(text, out var port) && port > 0 && port < 65536 ? port : DefaultPort;
    }

    private static string Hint(JsonObject? catalog, string key)
    {
        var node = catalog?["lan"]?[key];
        if (node is null) return "";

        try
        {
            return (node.GetValue<string>() ?? "").Trim();
        }
        catch
        {
            // Порт в каталоге — число: как текст он тоже годится.
            return node.ToJsonString().Trim('"');
        }
    }

    /// Шлюз и обычные адреса в своей подсети — быстрая проверка перед сканом.
    private static IEnumerable<string> Typical(int port)
    {
        var result = new List<string>();

        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up) continue;
                if (nic.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;

                foreach (var gateway in nic.GetIPProperties().GatewayAddresses)
                    if (gateway.Address.AddressFamily == AddressFamily.InterNetwork)
                        result.Add(gateway.Address.ToString());
            }
        }
        catch { }

        var prefix = Prefix(Net.LanAddress());
        if (prefix.Length > 0) result.AddRange(new[] { prefix + "1", prefix + "10", prefix + "100" });

        return result.Distinct(StringComparer.OrdinalIgnoreCase);
    }

    /// Своя подсеть /24: кто открыл порт — у того спрашиваем визитку.
    private static List<string> ScanSubnet(int port)
    {
        var hits = new List<string>();
        var prefix = Prefix(Net.LanAddress());
        if (prefix.Length == 0) return hits;

        var own = Net.LanAddress();
        var gate = new SemaphoreSlim(48);
        var tasks = new List<Task>();

        for (var i = 1; i <= 254; i++)
        {
            var ip = prefix + i;
            if (ip == own) continue;

            tasks.Add(Task.Run(async () =>
            {
                await gate.WaitAsync().ConfigureAwait(false);
                try
                {
                    using var client = new TcpClient();
                    var connect = client.ConnectAsync(ip, port);

                    if (await Task.WhenAny(connect, Task.Delay(200)).ConfigureAwait(false) == connect && client.Connected)
                        lock (hits) hits.Add(ip);
                    else
                        Observe(connect);
                }
                catch { }
                finally { gate.Release(); }
            }));
        }

        try { Task.WaitAll(tasks.ToArray()); } catch { }
        Log.Write($"локальный магазин: подсеть проверена, ответили: {hits.Count}");
        return hits;
    }

    /// Брошенное соединение завершится ошибкой 995 «операция прервана» — исключение
    /// забираем сами. Иначе его поднимет финализатор, и журнал заливает «СБОЙ (задача)».
    private static void Observe(Task task)
    {
        _ = task.ContinueWith(
            t => { _ = t.Exception; },
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously);
    }

    private static string Prefix(string ip)
    {
        var parts = ip.Split('.');
        return parts.Length == 4 ? parts[0] + "." + parts[1] + "." + parts[2] + "." : "";
    }

    // ─────────────────────────── свой config.json ───────────────────────────

    private static string ConfigPath => Path.Combine(AppContext.BaseDirectory, "config.json");

    /// Строка из config.json — для ключа доступа: тот же файл, те же ключи.
    internal static string ReadSetting(string key) => ReadConfig(key);

    /// Записать строку в config.json — для ключа доступа.
    internal static void WriteSetting(string key, string value) => WriteConfig(key, value);

    /// Прочитать строку из config.json рядом с SiaUpdater (файла нет — пусто).
    private static string ReadConfig(string key)
    {
        try
        {
            if (!File.Exists(ConfigPath)) return "";

            var node = JsonNode.Parse(File.ReadAllText(ConfigPath)) as JsonObject;
            return node?[key]?.GetValue<string>()?.Trim() ?? "";
        }
        catch
        {
            return "";
        }
    }

    /// Записать строку в config.json, не трогая остальные ключи (port, store, theme…).
    private static void WriteConfig(string key, string value)
    {
        try
        {
            var node = File.Exists(ConfigPath)
                ? JsonNode.Parse(File.ReadAllText(ConfigPath)) as JsonObject ?? new JsonObject()
                : new JsonObject();

            node[key] = value;
            File.WriteAllText(ConfigPath,
                node.ToJsonString(new JsonSerializerOptions { WriteIndented = true }),
                new UTF8Encoding(false));
        }
        catch (Exception e)
        {
            Log.Write($"config.json: не записал {key} — {e.Message}");
        }
    }

    // ─────────────────────────── кэш адреса ───────────────────────────
    private static string CachePath
    {
        get
        {
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (string.IsNullOrWhiteSpace(local)) local = Path.GetTempPath();
            return Path.Combine(local, "SiaGlobe", "SiaUpdater", "lan.json");
        }
    }

    private static List<string> ReadCache(int port)
    {
        var result = new List<string>();

        try
        {
            if (!File.Exists(CachePath)) return result;

            var node = JsonNode.Parse(File.ReadAllText(CachePath));
            var saved = node?["base"]?.GetValue<string>()?.Trim() ?? "";
            var found = node?["found"]?.GetValue<string>() ?? "";
            if (saved.Length == 0) return result;

            if (DateTime.TryParse(found, out var when) && (DateTime.Now - when).TotalDays > CacheDays) return result;

            // Порт мог измениться в каталоге — берём актуальный, адрес оставляем.
            if (Uri.TryCreate(saved, UriKind.Absolute, out var uri) && uri.Port != port)
                saved = new UriBuilder(uri) { Port = port }.Uri.GetLeftPart(UriPartial.Authority);

            // Старый кэш мог запомнить имя ПК: пробуем его адрес — по IP магазин вернее.
            if (Uri.TryCreate(saved, UriKind.Absolute, out var cached) && !IPAddress.TryParse(cached.Host, out _))
            {
                foreach (var ip in Resolve(cached.Host))
                    result.Add(new UriBuilder(cached) { Host = ip }.Uri.GetLeftPart(UriPartial.Authority));
            }

            result.Add(saved);
        }
        catch { }

        return result;
    }

    private static void WriteCache(string baseUrl)
    {
        try
        {
            var file = CachePath;
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);

            var node = new JsonObject
            {
                ["base"] = baseUrl.TrimEnd('/'),
                ["found"] = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")
            };
            File.WriteAllText(file, node.ToJsonString(), System.Text.Encoding.UTF8);
        }
        catch (Exception e)
        {
            Log.Write("локальный магазин: кэш не записан — " + e.Message);
        }
    }
}
