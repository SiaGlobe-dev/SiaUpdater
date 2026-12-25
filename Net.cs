/* MIT License · Copyright (c) 2026 Elena Me, SiaGlobe, SiaPLC. Source: http://siaplc.ru · Part of SIA GLOBE Ecosystem. · MANIFEST-CODE-MIT */
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Security;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Threading;
using System.Threading.Tasks;

namespace SiaUpdater;

/// Сеть: HTTPS с доверием к сертификатам нашего сайта (русский доверенный центр).
/// Если цепочка не принята — для siaplc.ru пробуем тот же адрес по http, как раньше.
///
/// Ожидания короткие. Выключенный ПК магазина и выключенный ВПН для сети неразличимы:
/// системное ожидание TCP на мёртвом адресе — 20+ секунд, а нам нужно 2–3, чтобы
/// окно сразу сказало «магазин недоступен», вместо того чтобы просто долго открываться.
public static class Net
{
    /// Сколько ждём соединения. Дольше — уже не проверка, а зависание.
    private const int ConnectMs = 2500;

    /// Сколько ждём ответа каталога целиком (вместе с поиском адреса в DNS).
    private const int CatalogMs = 5000;

    private static HttpClient? _client;
    private static HttpClient? _probe;
    private static readonly TlsObservation ClientTls = new();
    private static readonly TlsObservation ProbeTls = new();

    /// Клиент для скачивания архива: ответа ждёт долго (архив большой), соединяется быстро.
    public static HttpClient Client => _client ??= Build(TimeSpan.FromSeconds(120), ClientTls);

    /// Клиент для проверки: и соединение, и ответ — коротко.
    private static HttpClient Probe => _probe ??= Build(TimeSpan.FromMilliseconds(CatalogMs), ProbeTls);

    private static readonly Lazy<X509Certificate2> RootCert = new(() => Load("root_ca.pem"));
    private static readonly Lazy<X509Certificate2> SubCert = new(() => Load("sub_ca.pem"));
    // Публичные корни Let's Encrypt. Новый сертификат сайта выпущен под цепочкой ISRG,
    // которой может не быть в хранилище Windows на другой машине. Доверяем только
    // самим корням ISRG (не промежуточным сертификатам) и только как запасному пути,
    // когда обычная проверка Windows уже не прошла.
    private static readonly Lazy<X509Certificate2> IsrgRootX1 = new(() => Load("isrg_root_x1.pem"));
    private static readonly Lazy<X509Certificate2> IsrgRootX2 = new(() => Load("isrg_root_x2.pem"));

    private static X509Certificate2 Load(string token)
    {
        var asm = typeof(Net).Assembly;
        var name = asm.GetManifestResourceNames()
                       .FirstOrDefault(x => x.EndsWith(token, StringComparison.OrdinalIgnoreCase))
                   ?? throw new InvalidOperationException(
                       "нет встроенного сертификата " + token + " (есть: " + string.Join(", ", asm.GetManifestResourceNames()) + ")");

        using var stream = asm.GetManifestResourceStream(name)!;
        using var reader = new StreamReader(stream);
        var pem = reader.ReadToEnd();

        // Часть файлов русского УЦ не разбирается строгим PEM-парсером .NET,
        // поэтому декодируем base64 сами — так читается любой сертификат.
        try
        {
            return X509Certificate2.CreateFromPem(pem);
        }
        catch
        {
            var base64 = string.Concat(pem
                .Split('\n')
                .Select(line => line.Trim())
                .Where(line => !line.StartsWith("-----", StringComparison.Ordinal)));

            var der = Convert.FromBase64String(base64);
            return new X509Certificate2(der);
        }
    }

    /// Последнее решение проверки сертификата для конкретного HttpClient.
    /// Это позволяет отличить отказ цепочки (SslPolicyErrors) от TLS alert/сброса,
    /// когда сертификат вообще не дошёл до callback или уже был принят.
    private sealed class TlsObservation
    {
        private readonly object _gate = new();
        private long _version;
        private bool _seen;
        private bool _accepted;
        private SslPolicyErrors _errors;
        private X509ChainStatusFlags _flags = X509ChainStatusFlags.NoError;
        private string _subject = "";

        public void Reset()
        {
            lock (_gate)
            {
                _version++;
                _seen = false;
                _accepted = false;
                _errors = SslPolicyErrors.None;
                _flags = X509ChainStatusFlags.NoError;
                _subject = "";
            }
        }

        public void Record(X509Certificate? cert, SslPolicyErrors errors, bool accepted, X509ChainStatusFlags flags)
        {
            lock (_gate)
            {
                _version++;
                _seen = true;
                _accepted = accepted;
                _errors = errors;
                _flags = flags;
                try { _subject = cert is null ? "" : new X509Certificate2(cert).Subject; } catch { _subject = ""; }
            }
        }

        public TlsSnapshot Snapshot()
        {
            lock (_gate)
                return new TlsSnapshot
                {
                    Version = _version, Seen = _seen, Accepted = _accepted,
                    Errors = _errors, ChainFlags = _flags, Subject = _subject
                };
        }
    }

    private sealed class TlsSnapshot
    {
        public long Version { get; init; }
        public bool Seen { get; init; }
        public bool Accepted { get; init; }
        public SslPolicyErrors Errors { get; init; }
        public X509ChainStatusFlags ChainFlags { get; init; }
        public string Subject { get; init; } = "";
    }

    private static HttpClient Build(TimeSpan timeout, TlsObservation observation)
    {
        var handler = new SocketsHttpHandler
        {
            // Главное для быстрого старта: мёртвый адрес отвечает «не дозвонились»
            // за 2,5 с, а не держит программу всё системное ожидание TCP.
            ConnectTimeout = TimeSpan.FromMilliseconds(ConnectMs),
            AutomaticDecompression = System.Net.DecompressionMethods.All,

            // Обычная проверка Windows + наша цепочка русских корневых сертификатов.
            SslOptions = new System.Net.Security.SslClientAuthenticationOptions
            {
                RemoteCertificateValidationCallback = (_, cert, chain, errors) => Accept(cert, errors, chain, observation)
            }
        };

        var client = new HttpClient(handler) { Timeout = timeout };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0 Safari/537.36 SiaUpdater/2.0");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/zip,application/octet-stream,*/*");
        client.DefaultRequestHeaders.AcceptLanguage.ParseAdd("ru-RU,ru;q=0.9,en;q=0.8");
        return client;
    }

    /// Сертификат наш: обычная цепочка Windows либо русский доверенный центр.
    private static bool Accept(X509Certificate? cert, System.Net.Security.SslPolicyErrors errors,
        X509Chain? presented, TlsObservation observation)
    {
        if (errors == System.Net.Security.SslPolicyErrors.None)
        {
            observation.Record(cert, errors, true, X509ChainStatusFlags.NoError);
            return true;
        }
        if (cert is null)
        {
            observation.Record(null, errors, false, X509ChainStatusFlags.NotSignatureValid);
            return false;
        }

        try
        {
            var leaf = cert as X509Certificate2 ?? new X509Certificate2(cert);
            using var chain = new X509Chain();
            var customFlags = X509ChainStatusFlags.NoError;
            chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
            chain.ChainPolicy.CustomTrustStore.Add(RootCert.Value);
            chain.ChainPolicy.CustomTrustStore.Add(SubCert.Value);
            chain.ChainPolicy.CustomTrustStore.Add(IsrgRootX1.Value);
            chain.ChainPolicy.CustomTrustStore.Add(IsrgRootX2.Value);
            chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;

            // При ошибке системной проверки Windows может не показать промежуточные
            // сертификаты из рукопожатия. Переносим их в ExtraStore, чтобы построить
            // цепочку до встроенного корня ISRG и там, где системного корня нет.
            if (presented is not null)
            {
                foreach (var element in presented.ChainElements)
                {
                    var candidate = element.Certificate;
                    if (candidate is not null && !candidate.RawData.AsSpan().SequenceEqual(leaf.RawData))
                        chain.ChainPolicy.ExtraStore.Add(candidate);
                }
            }

            var accepted = chain.Build(leaf);
            if (!accepted)
                foreach (var status in chain.ChainStatus) customFlags |= status.Status;
            observation.Record(cert, errors, accepted, customFlags);
            return accepted;
        }
        catch
        {
            observation.Record(cert, errors, false, X509ChainStatusFlags.NotSignatureValid);
            return false;
        }
    }

    /// Тот же адрес, но с другим локальным хостом (127.0.0.1 ↔ 192.168.*.*).
    public static IEnumerable<string> LocalCandidates(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) yield break;

        var host = uri.Host;
        if (host is "127.0.0.1" or "localhost")
        {
            var lan = LanAddress();
            if (lan.Length > 0) yield return new UriBuilder(uri) { Host = lan }.Uri.ToString();
            yield break;
        }

        if (host.StartsWith("192.168."))
            yield return new UriBuilder(uri) { Host = "127.0.0.1" }.Uri.ToString();
    }

    /// Запрос с подменой локального адреса: 127.0.0.1 <-> 192.168.*.*
    private static async Task<HttpResponseMessage> DownloadResponse(string url, CancellationToken ct)
    {
        var candidates = new List<string> { url };
        candidates.AddRange(LocalCandidates(url));

        Exception? last = null;
        for (var i = 0; i < candidates.Count; i++)
        {
            var candidate = candidates[i];
            try
            {
                var response = await GetArchiveAsync(candidate, ct);
                if (response.IsSuccessStatusCode || i == candidates.Count - 1) return response;

                Log.Write($"сеть: {candidate} ответил {(int)response.StatusCode} — пробую второй локальный адрес");
                response.Dispose();
            }
            catch (Exception e)
            {
                last = e;
                if (i == candidates.Count - 1) break;
                Log.Write($"сеть: {candidate} — {FaultOf(e)} — пробую второй локальный адрес");
            }
        }

        throw last ?? new HttpRequestException("нет ответа: " + url);
    }

    /// Запрос архива. Debug-архив закрыт ключом доступа: ключ идёт заголовком
    /// X-Sia-Key — в адресе он осел бы в журналах и истории браузера.
    private static async Task<HttpResponseMessage> GetArchiveAsync(string url, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);

        // Ключ шлём всегда, когда он задан: адрес скачивания — /download/<id>,
        // канала в нём нет, а сайт сам решает, нужен ли ключ этому архиву.
        if (UpdateKey.IsSet)
            request.Headers.TryAddWithoutValidation("X-Sia-Key", UpdateKey.Value);

        return await Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
    }

    /// Скачать адрес в файл, отдавая проценты 0..100. Если основной GitHub-адрес
    /// не сработал, backupUrl — наш запасной адрес (HTTPS, затем HTTP и HTTP по IP).
    /// HTTP-резерв допустим только по явному backupUrl и только с проверкой SHA
    /// из основного HTTPS-источника; произвольные http-ссылки EnsureAllowed не пускает.
    public static async Task DownloadAsync(string url, string path, Action<int> progress,
        CancellationToken ct = default, string? backupUrl = null, string expectedSha = "")
    {
        var expected = (expectedSha ?? "").Trim();
        var hasReferenceSha = IsSha256Hex(expected);
        var candidates = new List<(string Url, string Label)>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Add(string? candidate, string label)
        {
            var value = (candidate ?? "").Trim();
            if (value.Length == 0 || !seen.Add(value)) return;
            candidates.Add((value, label));
        }

        var primaryGithub = url.Contains("github", StringComparison.OrdinalIgnoreCase);
        Add(url, primaryGithub ? "GitHub" : "основной источник");
        var backup = (backupUrl ?? "").Trim();
        if (backup.Length > 0 && !backup.Equals(url, StringComparison.OrdinalIgnoreCase))
        {
            Add(backup, "Sia Store (резерв HTTPS)");
            if (hasReferenceSha && Uri.TryCreate(backup, UriKind.Absolute, out var backupUri)
                && backupUri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
                && (backupUri.Host.Equals("siaplc.ru", StringComparison.OrdinalIgnoreCase)
                    || backupUri.Host.Equals("store.siaplc.ru", StringComparison.OrdinalIgnoreCase)))
            {
                // Проверенные адреса нашего сервера: обычный HTTP по IP без имени и SNI.
                // Затем HTTP по имени. Только как резерв после GitHub HTTPS и Store HTTPS.
                try
                {
                    foreach (var address in System.Net.Dns.GetHostAddresses(backupUri.Host))
                        if (address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)
                            Add(new UriBuilder(backupUri) { Scheme = Uri.UriSchemeHttp, Port = 80, Host = address.ToString() }.Uri.ToString(),
                                "Sia Store (резерв HTTP по IP)");
                }
                catch { }
                try
                {
                    Add(new UriBuilder(backupUri) { Scheme = Uri.UriSchemeHttp, Port = 80 }.Uri.ToString(),
                        "Sia Store (резерв HTTP по имени)");
                }
                catch { }
            }
            else if (!hasReferenceSha)
            {
                Log.Write("сеть: HTTP-резерв Sia Store не добавлен — нет корректного эталонного SHA-256 из programs.json");
            }
        }

        Exception? last = null;
        var publicHttpAttempted = false;
        for (var i = 0; i < candidates.Count; i++)
        {
            var candidate = candidates[i];
            var isPublicHttp = IsPublicSiteHttp(candidate.Url);
            try
            {
                if (isPublicHttp)
                {
                    publicHttpAttempted = true;
                    if (!hasReferenceSha)
                    {
                        try { if (File.Exists(path)) File.Delete(path); } catch { }
                        throw new ArchiveIntegrityException("HTTP-резерв Sia Store запрещён: в programs.json нет корректного эталонного SHA-256. Архив не загружен, операция прервана.");
                    }
                }
                // Политика HTTPS/local проверяется для обычных адресов. Явно
                // подготовленный резерв уже прошёл эту политику выше.
                ClientTls.Reset();
                await DownloadOneAsync(candidate.Url, path, progress, ct, enforcePolicy: i == 0 || candidate.Url.StartsWith("https://", StringComparison.OrdinalIgnoreCase));
                if (isPublicHttp)
                    VerifyHttpReferenceSha(path, expected, candidate.Url);
                if (i > 0)
                {
                    Upd.DownloadSource = candidate.Url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
                        ? "Sia Store (резерв HTTPS)"
                        : "Sia Store (резерв HTTP)";
                    Upd.DownloadUrl = candidate.Url;
                    Upd.DownloadOrigin = candidate.Label;
                    Log.Write(isPublicHttp
                        ? $"сеть: ПЕРЕКЛЮЧИЛСЯ НА РЕЗЕРВ — {candidate.Label}; SHA-256 архива из HTTP сверен с эталоном programs.json — файл принят"
                        : $"сеть: ПЕРЕКЛЮЧИЛСЯ НА РЕЗЕРВ — {candidate.Label}; файл дальше проверяется по SHA-256 основного источника");
                }
                return;
            }
            catch (ArchiveIntegrityException)
            {
                try { if (File.Exists(path)) File.Delete(path); } catch { }
                throw;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception e)
            {
                last = e;
                Log.Write($"сеть: {candidate.Label} — {DescribeFailure(e, ClientTls.Snapshot())} · {e.Message}");
                try { if (File.Exists(path)) File.Delete(path); } catch { }

                // Прямая загрузка из Sia Store: HTTPS не установил соединение —
                // только теперь и только для siaplc.ru пробуем тот же путь по http.
                // Без корректного эталонного SHA-256 HTTP запрещён; проверка будет
                // выполнена до возврата файла вызывающему коду.
                if (IsPublicSite(candidate.Url) && IsTransportFailure(e))
                {
                    if (!hasReferenceSha)
                    {
                        Log.Write("сеть: HTTP-резерв запрещён — HTTPS не установлен, а эталонного SHA-256 из programs.json нет. Архив не загружен.");
                        throw new ArchiveIntegrityException("HTTPS-соединение с Sia Store не установлено, а безопасный HTTP-резерв запрещён: в programs.json нет эталонного SHA-256. Архив не загружен; файлы не изменены.", e);
                    }
                    var publicHttp = "http://" + candidate.Url.Substring("https://".Length);
                    if (seen.Add(publicHttp))
                    {
                        candidates.Add((publicHttp, "Sia Store (резерв HTTP по имени)"));
                        Log.Write($"сеть: HTTPS/TLS не установлен — пробую {publicHttp}; обязательна сверка SHA-256 с эталоном {expected}");
                    }
                }
                if (i + 1 < candidates.Count)
                    Log.Write($"сеть: {candidate.Label} не сработал — пробую резерв: {candidates[i + 1].Label}");
            }
        }

        if (last is not null)
        {
            if (publicHttpAttempted)
                throw new ArchiveIntegrityException("HTTPS-загрузка не удалась, и резервный HTTP-адрес Sia Store тоже не сработал. Архив не загружен; повторите позже или выберите другой источник.", last);
            throw last;
        }
        throw new HttpRequestException("нет адресов для скачивания: " + url);
    }

    private static async Task DownloadOneAsync(string url, string path, Action<int> progress, CancellationToken ct, bool enforcePolicy)
    {
        if (enforcePolicy) EnsureAllowed(url);

        // В журнале сразу видно, ЧТО просили и КУДА положили бы: без этого
        // «403 без заголовков» ничего не говорит ни человеку, ни ИИ.
        Log.Write($"сеть: качаю {url} → {path}");

        // Локальный магазин доступен и как 127.0.0.1 (на этом ПК), и как IP в сети.
        // Если один адрес не ответил — пробуем второй, прежде чем ругаться.
        var resp = await DownloadResponse(url, ct);
        if (!resp.IsSuccessStatusCode)
        {
            Log.Write($"сеть: ОШИБКА качания {url} → {path}: HTTP {(int)resp.StatusCode} {resp.ReasonPhrase} — {Describe(resp)}");
            throw new HttpRequestException($"{(int)resp.StatusCode} {resp.ReasonPhrase}: {Describe(resp)}", null, resp.StatusCode);
        }

        Log.Write($"сеть: ответ {resp.StatusCode} от {resp.RequestMessage?.RequestUri} — пишу в {path}");

        var total = resp.Content.Headers.ContentLength ?? 0;
        await using var source = await resp.Content.ReadAsStreamAsync(ct);
        await using var file = File.Create(path);

        var buffer = new byte[65536];
        long got = 0;
        var last = -1;
        while (true)
        {
            var n = await source.ReadAsync(buffer, ct);
            if (n == 0) break;
            await file.WriteAsync(buffer.AsMemory(0, n), ct);
            got += n;
            if (total > 0)
            {
                var pct = (int)(got * 100 / total);
                if (pct != last)
                {
                    last = pct;
                    progress(Math.Clamp(pct, 0, 100));
                }
            }
        }

        await file.FlushAsync(ct);
        if (total > 0 && got != total)
        {
            Log.Write($"сеть: ОШИБКА недокачано в {path}: {got} из {total} байт");
            throw new InvalidOperationException($"архив скачан не полностью: {got} из {total} байт");
        }

        Log.Write($"сеть: сохранено {path} — {got} байт");
        progress(100);
    }

    /// Свой адрес в локальной сети (без сети — пусто).
    public static string LanAddress()
    {
        try
        {
            using var s = new System.Net.Sockets.Socket(System.Net.Sockets.AddressFamily.InterNetwork, System.Net.Sockets.SocketType.Dgram, System.Net.Sockets.ProtocolType.Udp);
            s.Connect("8.8.8.8", 80);
            return (s.LocalEndPoint as System.Net.IPEndPoint)?.Address.ToString() ?? "";
        }
        catch { return ""; }
    }

    /// Короткое описание ответа: видно, кто вернул отказ (сервер, прокси, антивирус).
    private static string Describe(HttpResponseMessage resp)
    {
        var parts = new List<string>();
        foreach (var name in new[] { "Server", "Via", "X-Powered-By", "CF-Ray", "X-Cache", "Content-Type" })
        {
            if (resp.Headers.TryGetValues(name, out var values)) parts.Add(name + ": " + string.Join(",", values));
            else if (resp.Content.Headers.TryGetValues(name, out var contentValues)) parts.Add(name + ": " + string.Join(",", contentValues));
        }

        try
        {
            var body = resp.Content.ReadAsStringAsync().GetAwaiter().GetResult().Trim();
            if (body.Length > 0) parts.Add("тело: " + (body.Length > 300 ? body.Substring(0, 300) + "…" : body));
        }
        catch { }

        return parts.Count == 0 ? "без заголовков" : string.Join(" · ", parts);
    }

    /// Магазин работает только по https; http разрешён лишь для локальной сети.
    public static void EnsureAllowed(string url)
    {
        if (url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) return;

        var host = url.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            ? url.Substring(7).Split('/')[0].Split(':')[0]
            : "";

        var local = host is "127.0.0.1" or "localhost"
                    || host.StartsWith("192.168.")
                    || host.StartsWith("10.")
                    || host.StartsWith("172.16.")
                    // Имя ПК без домена (WIN-…) — это машина своей сети, а не интернет.
                    || (host.Length > 0 && !host.Contains('.') && !host.Contains(':'));

        if (!local) throw new InvalidOperationException($"адрес не по HTTPS: {url} (магазин работает только по https)");
    }

    /// Быстро прочитать адрес (каталог магазина): сеть проверяется, а не ожидается.
    public static string GetStringQuick(string url)
    {
        EnsureAllowed(url);
        try
        {
            return Probe.GetStringAsync(url).GetAwaiter().GetResult();
        }
        catch (Exception first)
        {
            // Второй заход по http — только ради сертификата нашего сайта.
            // На любую другую ошибку второй заход лишь удвоил бы ожидание.
            if (!IsCertificateProblem(first) || !IsPublicSite(url)) throw;

            var http = "http://" + url.Substring("https://".Length);
            Log.Write($"сеть: HTTPS/TLS не установлен ({FaultOf(first)}) — пробую {http}");
            return Probe.GetStringAsync(http).GetAwaiter().GetResult();
        }
    }

    /// Чтение адреса без коротких ожиданий — для шагов обновления, а не для проверки.
    public static string GetString(string url)
    {
        EnsureAllowed(url);
        try
        {
            return Client.GetStringAsync(url).GetAwaiter().GetResult();
        }
        catch (Exception first) when (url.StartsWith("https://siaplc.ru/") || url.StartsWith("https://store.siaplc.ru/"))
        {
            var http = "http://" + url.Substring("https://".Length);
            Log.Write($"сеть: HTTPS/TLS не установлен ({FaultOf(first)}; {first.Message}) — пробую {http}");
            return Client.GetStringAsync(http).GetAwaiter().GetResult();
        }
    }

    public static Task<string> PostJsonAsync(string url, string body)
    {
        var content = new StringContent(body, System.Text.Encoding.UTF8, "application/json");
        return Client.PostAsync(url, content).ContinueWith(t => t.Result.Content.ReadAsStringAsync().Result);
    }

    /// Наш публичный сайт: только для него имеет смысл запасной http-адрес.
    private static bool IsPublicSite(string url) =>
        url.StartsWith("https://siaplc.ru/", StringComparison.OrdinalIgnoreCase)
        || url.StartsWith("https://store.siaplc.ru/", StringComparison.OrdinalIgnoreCase);

    private static bool IsPublicSiteHttp(string url) =>
        url.StartsWith("http://siaplc.ru/", StringComparison.OrdinalIgnoreCase)
        || url.StartsWith("http://store.siaplc.ru/", StringComparison.OrdinalIgnoreCase);

    public static bool IsSha256Hex(string? sha)
    {
        var value = (sha ?? "").Trim();
        return value.Length == 64 && value.All(Uri.IsHexDigit);
    }

    private static string Sha256Of(string path)
    {
        using var input = File.OpenRead(path);
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(input)).ToLowerInvariant();
    }

    /// <summary>HTTP-архив принимается только при точном совпадении с эталонным SHA-256 каталога.</summary>
    private static void VerifyHttpReferenceSha(string path, string expected, string url)
    {
        if (!IsSha256Hex(expected))
        {
            try { if (File.Exists(path)) File.Delete(path); } catch { }
            throw new ArchiveIntegrityException("HTTP-резерв Sia Store запрещён: отсутствует эталонный SHA-256 из programs.json. Файл удалён, операция прервана.");
        }
        var actual = Sha256Of(path);
        if (!actual.Equals(expected, StringComparison.OrdinalIgnoreCase))
        {
            try { if (File.Exists(path)) File.Delete(path); } catch { }
            Log.Write($"сеть: HTTP-резерв {url} — SHA-256 НЕ СОВПАЛ: эталон {expected}, получено {actual}. Файл удалён, установка/сохранение прерваны.");
            throw new ArchiveIntegrityException($"SHA-256 архива, полученного по HTTP из Sia Store, не совпал с эталоном programs.json. Файл удалён, операция прервана. Ожидалось {expected}, получено {actual}.");
        }
        Log.Write($"сеть: HTTP-резерв {url} — эталонный SHA-256 сошёлся: {actual}; файл принят");
    }

    /// <summary>Сбой до получения HTTP-ответа: TLS alert/рукопожатие, обрыв или отказ транспорта.</summary>
    private static bool IsTransportFailure(Exception error)
    {
        for (Exception? e = error; e is not null; e = e.InnerException)
        {
            if (e is AuthenticationException) return true;
            if (e is HttpRequestException http && http.StatusCode is null) return true;
            if (e is IOException || e is System.Net.Sockets.SocketException) return true;
        }
        return false;
    }

    /// Ошибка именно в сертификате, а не в сети.
    private static bool IsCertificateProblem(Exception error)
    {
        for (Exception? e = error; e is not null; e = e.InnerException)
            if (e is AuthenticationException) return true;

        return false;
    }

    /// <summary>Это сбой защищённого соединения TLS/SSL (включая HandshakeFailure), а не HTTP-ошибка сайта.</summary>
    public static bool IsTlsFailure(Exception error) => ClassifyTlsFailure(error) != TlsFailureKind.None;

    /// <summary>Точная категория для окна: отказ цепочки по SslPolicyErrors отдельно от TLS alert/сетевого обрыва.</summary>
    public static TlsFailureKind ClassifyTlsFailure(Exception error)
    {
        var tlsSignal = false;
        var transport = false;
        for (Exception? e = error; e is not null; e = e.InnerException)
        {
            if (e is AuthenticationException) tlsSignal = true;
            if (e is IOException || e is System.Net.Sockets.SocketException) transport = true;
            var msg = e.Message ?? "";
            if (msg.IndexOf("TLS alert", StringComparison.OrdinalIgnoreCase) >= 0
                || msg.IndexOf("HandshakeFailure", StringComparison.OrdinalIgnoreCase) >= 0
                || msg.IndexOf("SSL connection could not be established", StringComparison.OrdinalIgnoreCase) >= 0)
                tlsSignal = true;
        }
        if (!tlsSignal && !transport) return TlsFailureKind.None;
        var tls = ClientTls.Snapshot();
        if (tls.Seen && !tls.Accepted) return TlsFailureKind.CertificateChain;
        return TlsFailureKind.HandshakeOrNetwork;
    }

    /// <summary>Подробная строка для siaupdater.log: SslPolicyErrors либо HandshakeFailure/обрыв без обвинения сертификата.</summary>
    public static string TlsDiagnosis(Exception error) => DescribeFailure(error, ClientTls.Snapshot());

    private static string TlsAlertOf(Exception error)
    {
        for (Exception? e = error; e is not null; e = e.InnerException)
        {
            var msg = e.Message ?? "";
            if (msg.IndexOf("HandshakeFailure", StringComparison.OrdinalIgnoreCase) >= 0) return "HandshakeFailure";
            var marker = "TLS alert:";
            var at = msg.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
            if (at >= 0) return msg.Substring(at + marker.Length).Trim().Trim('\'', '“', '”', ' ');
        }
        return "";
    }

    /// <summary>Лог Get/Download: отличить отказ цепочки (SslPolicyErrors) от TLS alert/сетевого обрыва.</summary>
    private static string DescribeFailure(Exception error, TlsSnapshot tls)
    {
        var tlsSignal = false;
        for (Exception? e = error; e is not null; e = e.InnerException)
        {
            var msg = e.Message ?? "";
            if (e is AuthenticationException
                || msg.IndexOf("TLS alert", StringComparison.OrdinalIgnoreCase) >= 0
                || msg.IndexOf("HandshakeFailure", StringComparison.OrdinalIgnoreCase) >= 0
                || msg.IndexOf("SSL connection could not be established", StringComparison.OrdinalIgnoreCase) >= 0)
                tlsSignal = true;
        }
        if (!tlsSignal)
        {
            for (Exception? e = error; e is not null; e = e.InnerException)
                if (e is IOException || e is System.Net.Sockets.SocketException)
                    return "TLS-рукопожатие/сетевое соединение не удалось (" + FaultOf(error) + ") — сертификат не отклонялся";
            return FaultOf(error);
        }

        var alert = TlsAlertOf(error);
        var alertText = alert.Length > 0 ? alert : "TLS alert/обрыв рукопожатия";
        if (tls.Seen && !tls.Accepted)
            return $"СЕРТИФИКАТ/ЦЕПОЧКА НЕ ПРИНЯТЫ: SslPolicyErrors={tls.Errors}; CustomRootTrust={tls.ChainFlags}; Subject={tls.Subject}";
        if (tls.Seen && tls.Accepted)
            return $"TLS-рукопожатие/соединение не удалось ({alertText}) — сертификат прошёл проверку, отказ не в цепочке сертификата";
        return $"TLS-рукопожатие/соединение не удалось ({alertText}) — ошибка не в цепочке сертификата (SslPolicyErrors не было)";
    }

    /// Человеческое объяснение, почему адрес не ответил: сеть, ВПН, сертификат или HTTP.
    public static string FaultOf(Exception error)
    {
        for (Exception? e = error; e is not null; e = e.InnerException)
        {
            switch (e)
            {
                case System.Net.Sockets.SocketException socket:
                    return socket.SocketErrorCode switch
                    {
                        System.Net.Sockets.SocketError.ConnectionRefused => "соединение отклонено — служба на этом адресе не работает",
                        System.Net.Sockets.SocketError.HostNotFound => "адрес не найден — нет сети или ВПН",
                        System.Net.Sockets.SocketError.NoData => "адрес не найден — нет сети или ВПН",
                        System.Net.Sockets.SocketError.HostUnreachable => "хост недоступен — нет сети или ВПН",
                        System.Net.Sockets.SocketError.NetworkUnreachable => "нет связи с сетью — ВПН не включён",
                        System.Net.Sockets.SocketError.TimedOut => "нет ответа — сеть или ВПН",
                        System.Net.Sockets.SocketError.ConnectionReset => "соединение сброшено — сбой сети или TLS-рукопожатия",
                        System.Net.Sockets.SocketError.ConnectionAborted => "соединение прервано — сбой сети или TLS-рукопожатия",
                        _ => "сеть: " + socket.SocketErrorCode
                    };

                case OperationCanceledException:
                case TimeoutException:
                    return "нет ответа — сеть или ВПН";

                case IOException:
                    return "соединение или поток данных оборван — сбой сети либо TLS-рукопожатия";

                case AuthenticationException:
                    var alert = TlsAlertOf(error);
                    return alert.Length > 0
                        ? $"TLS-рукопожатие не удалось ({alert}) — ошибка не в цепочке сертификата"
                        : "не удалось установить защищённое TLS-соединение (цепочка сертификата или рукопожатие)";

                case HttpRequestException http when http.StatusCode is not null:
                    return "ответ HTTP " + (int)http.StatusCode + " " + http.StatusCode;
            }
        }

        return error.Message;
    }
}

/// <summary>HTTP-архив не доказан эталонным SHA-256: файл уже удалён, операцию продолжать нельзя.</summary>
public enum TlsFailureKind
{
    None,
    CertificateChain,
    HandshakeOrNetwork
}

public sealed class ArchiveIntegrityException : InvalidOperationException
{
    public ArchiveIntegrityException(string message) : base(message) { }
    public ArchiveIntegrityException(string message, Exception inner) : base(message, inner) { }
}

/// Журнал: пишем всегда рядом с программой, как делала прежняя версия.
public static class Log
{
    private static readonly object Gate = new();
    private static string _path = Path.Combine(AppContext.BaseDirectory, "siaupdater.log");

    public static void Init(string dir)
    {
        try { _path = Path.Combine(dir, "siaupdater.log"); } catch { }
    }

    public static string Path_ => _path;

    public static void Write(string message)
    {
        try
        {
            lock (Gate)
                File.AppendAllText(_path, $"[{DateTime.Now:HH:mm:ss}] {message}{Environment.NewLine}", System.Text.Encoding.UTF8);
        }
        catch { }
    }
}
