/* MIT License · Copyright (c) 2026 Elena Me, SiaGlobe, SiaPLC. Source: http://siaplc.ru · Part of SIA GLOBE Ecosystem. · MANIFEST-CODE-MIT */
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace SiaUpdater;

internal static class Program
{
    private static Mutex? _single;

    [STAThread]
    public static void Main(string[] args)
    {
        // Кодировка консольного вывода icacls — cp866, без регистрации провайдера .NET её не знает.
        System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);
        // Один экземпляр НА ПАПКУ: разные копии SiaUpdater в разных папках работают
        // параллельно и не мешают друг другу, а две копии из одной папки — ждут.
        var folderKey = Math.Abs(AppContext.BaseDirectory.TrimEnd('\\').ToLowerInvariant().GetHashCode());
        _single = new Mutex(true, $@"Local\SiaUpdater_{folderKey}", out var first);
        if (!first)
        {
            // Возможно, это наше же самообновление ещё завершается — подождём немного.
            if (!_single.WaitOne(TimeSpan.FromSeconds(8))) return;
        }

        var parsed = Args.Parse(args);
        var selfDir = AppContext.BaseDirectory;
        Log.Init(selfDir);

        // Ключ доступа к debug-архивам: расшифровываем один раз при старте.
        // Открытым он живёт только в памяти — в журнал и в config.json не попадает.
        UpdateKey.Load();

        // Служебные режимы: исправить метку целостности папки (Low → Medium).
        var fixIndex = Array.IndexOf(args, "--fix-integrity");
        if (fixIndex >= 0 && fixIndex + 1 < args.Length)
        {
            var (ok, message) = Proc.FixIntegrity(args[fixIndex + 1]);
            Log.Write($"метка: {(ok ? "ГОТОВО" : "ОШИБКА")} — {message}");
            return;
        }

        // Служебный режим: папка целиком — разблокировать и поставить метку Medium.
        var fixAllIndex = Array.IndexOf(args, "--fix-all");
        if (fixAllIndex >= 0 && fixAllIndex + 1 < args.Length)
        {
            var target = args[fixAllIndex + 1];
            var unblocked = Proc.UnblockTree(target);
            var (ok, message) = Proc.FixIntegrity(target);
            Log.Write($"всё сразу: разблокировано {unblocked}, icacls {(ok ? "ГОТОВО" : "ОШИБКА")} — {message}");
            return;
        }

        // Служебный режим: снять метку «файл из интернета» (Zone.Identifier) у папки или файла.
        var unblockIndex = Array.IndexOf(args, "--unblock");
        if (unblockIndex >= 0 && unblockIndex + 1 < args.Length)
        {
            var target = args[unblockIndex + 1];
            var count = Proc.UnblockTree(target);
            Log.Write($"разблокировано файлов: {count} — {target}");
            return;
        }

        var adminIndex = Array.IndexOf(args, "--fix-admin");
        if (adminIndex >= 0 && adminIndex + 1 < args.Length)
        {
            Proc.OpenPowerShellWithIcacls(args[adminIndex + 1]);
            return;
        }

        // Служебный режим: найти локальный магазин в сети и записать результат в журнал.
        // Сперва ищем без каталога (это и нужно, когда магазин недоступен): подсказка
        // с именем ПК читается из каталога только если адрес так и не нашёлся.
        if (parsed.Lan)
        {
            var lan = LanStore.Find(null, force: true);
            if (lan is null)
            {
                JsonObject? catalog = null;
                try
                {
                    var check = Store.LoadAsync(parsed.Store).GetAwaiter().GetResult();
                    if (check.Ok) catalog = check.Root;
                }
                catch (Exception e)
                {
                    Log.Write("поиск локального магазина: каталог не прочитан — " + e.Message);
                }

                if (catalog is not null) lan = LanStore.Find(catalog, force: true);
            }

            Log.Write("локальный магазин: " + (lan ?? "не найден"));
            return;
        }

        Upd.SelfDir = selfDir;
        Directory.CreateDirectory(Upd.TempDir);
        // Ручной запуск (без аргументов) запоминаем до того, как подставим id и exe из папки.
        Upd.Manual = parsed.Manual;
        Upd.A = parsed.NormalizeForSelf(selfDir);
        Log.Write($"=== SiaUpdater {Upd.Version} старт: папка '{Upd.A.Dir}', id '{Upd.A.Id}' ===");
        Log.Write($"режим: manual={Upd.A.Manual} check={Upd.A.Check} id='{Upd.A.Id}' exe='{Upd.A.Exe}' dir='{Upd.A.Dir}'");

        // Прямая ссылка на архив: обновление запускается сразу по кнопке.
        // Хэша в этом случае нет — считаем такую ссылку доверенной вручную.
        if (!string.IsNullOrWhiteSpace(Upd.A.Url))
        {
            Upd.UpdateUrl = Upd.A.Url;
            Upd.UpdateSha = "";
        }

        StartApi(Upd.A.ApiPort);

        // Хвост прошлого самообновления убираем сразу: файл уже свободен.
        try { File.Delete(Path.Combine(selfDir, "SiaUpdater.old.exe")); } catch { }

        // Тихая проверка перед окном — только когда окна не просили (--check без --show).
        // С --show окно открывается сразу и мгновенно, а магазин оно проверяет уже в окне:
        // запуск больше не зависит от того, включён ли ВПН и жив ли сайт.
        if (Upd.A.Check && !Upd.A.Show && !SilentCheck(Upd.A))
        {
            Log.Write("проверка: ставить нечего — выходим без окна");
            return;
        }

        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Write("СБОЙ: " + e.ExceptionObject);
        // Брошенные сетевые задачи не должны заливать журнал одинаковыми строками:
        // один вид сбоя — одна запись, остальное считаем молча.
        var loggedTaskFaults = new HashSet<string>(StringComparer.Ordinal);
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            var inner = e.Exception?.InnerException ?? e.Exception;
            var signature = (inner?.GetType().Name ?? "?") + ": " + (inner?.Message ?? "");
            lock (loggedTaskFaults)
            {
                if (!loggedTaskFaults.Add(signature)) return;
            }

            Log.Write("СБОЙ (задача): " + e.Exception);
        };

        // Ошибка в обработчике кнопки не должна превращаться в окно «Прекращена работа
        // программы» с JIT-стеком: пишем в журнал и продолжаем работу.
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) =>
            Log.Write("СБОЙ окна (обработчик): " + e.Exception.GetType().Name + ": " + e.Exception.Message);

        try
        {
            ResourceBootstrap.Ensure();
            ConfigStore.Load();
            ThemeManager.LoadAll();
            L.Load(ConfigStore.Language);
            ThemeManager.SetTheme(ConfigStore.Theme);
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm());
        }
        catch (Exception e)
        {
            Log.Write("СБОЙ окна: " + e);
            throw;
        }
    }

    /// Тихая проверка без окна: есть ли что ставить.
    /// true — есть; окно откроется и покажет прогресс. false — выходим сразу.
    /// Магазин читается коротко (2–3 с): выключенный ПК сайта не держит запуск программы.
    private static bool SilentCheck(Args a)
    {
        if (string.IsNullOrWhiteSpace(a.Id))
        {
            Log.Write("проверка: не задан id программы — проверять нечего");
            return false;
        }

        // GitHub — основной канал. Спрашиваем его первым и при наличии более
        // нового релиза сразу открываем окно; Sia Store остаётся резервом.
        var github = GitHubSource.Resolve(GitHubSource.RepoSlug(a));
        if (github.Offer is not null)
        {
            var offer = github.Offer;
            Upd.GitHubOffer = offer;
            var githubOurs = a.Version.Trim();
            var ghNewer = githubOurs.Length == 0 || Catalog.VersionGreater(offer.Version, githubOurs);
            Log.Write($"проверка GitHub {a.Name}: у нас {githubOurs}, в GitHub {offer.Version} → {(ghNewer ? "обновление есть — берём GitHub" : "обновлений нет")}");
            if (ghNewer)
            {
                Upd.AvailableVersion = offer.Version;
                return true;
            }
        }
        else
        {
            Log.Write("проверка GitHub: " + github.Error + " — переключаюсь на Sia Store");
        }

        var check = Store.LoadAsync(a.Store, force: true).GetAwaiter().GetResult();
        if (!check.Ok)
        {
            Log.Write($"проверка: {check.Problem} ({check.Ms} мс) — выходим без окна");
            return false;
        }

        var entry = Catalog.Entry(check.Root!, a.Id);
        if (entry is null)
        {
            Log.Write($"проверка: в каталоге магазина нет программы {a.Id}");
            return false;
        }

        var release = Catalog.ForMode(entry, a.Mode);
        if (release is null)
        {
            Log.Write("проверка: в каталоге нет подходящей сборки");
            return false;
        }

        Upd.AvailableVersion = release.Version;
        Upd.AvailableBuilt = release.Built;

        var newer = false;
        var ours = a.Version.Trim();

        // Версию не передали — читаем её из самого exe: она теперь есть и у Rust-программ
        // (ресурс VERSIONINFO), и врать «у нас 0.0.0» незачем.
        if (ours.Length == 0)
        {
            try { ours = ExeInspector.VersionOf(Path.Combine(a.Dir, a.Exe)); }
            catch { ours = ""; }
        }

        newer = !string.IsNullOrWhiteSpace(ours)
            ? Catalog.VersionGreater(release.Version, ours)
            : Catalog.StampKey(release.Built) > Catalog.StampKey(a.Built);

        Log.Write($"проверка {a.Name}: режим {a.Mode}, у нас {ours}, в магазине {release.Version} ({release.Channel}) → {(newer ? "обновление есть" : "обновлений нет")}");
        if (!newer) return false;

        var url = Catalog.UrlForProgram(a.Store, a.Id, release, check.Root);

        // Память попыток — только про НАСТОЯЩУЮ установку: запись делает тот, кто начал качать.
        // Проверка сама по себе попытку не расходует, иначе авто-проверки блокировали бы друг друга.
        if (Attempts.TryGet(url, out var attemptedAt))
        {
            var minutes = Math.Max(0, (int)(DateTimeOffset.UtcNow - attemptedAt).TotalMinutes);
            Log.Write($"проверка: этот же архив уже пробовали ставить в {attemptedAt.ToLocalTime():HH:mm} ({minutes} мин назад) — второй раз не качаем");
            return false;
        }

        Upd.AttemptRecorded = false;
        Upd.UpdateUrl = url;
        Upd.UpdateSha = release.Sha;
        Upd.StoreFileName = Path.GetFileName(release.File ?? "");
        return true;
    }

    /// Локальное API диагностики: любой путь отдаёт состояние (как раньше на порту 48809).
    private static void StartApi(int port)
    {
        Task.Run(async () =>
        {
            try
            {
                // Несколько копий SiaUpdater в разных папках не должны спорить за порт:
                // берём первый свободный рядом с заказанным.
                HttpListener? listener = null;
                for (var candidate = port; candidate < port + 20 && listener is null; candidate++)
                {
                    try
                    {
                        var probe = new HttpListener();
                        probe.Prefixes.Add($"http://127.0.0.1:{candidate}/");
                        probe.Start();
                        listener = probe;
                        port = candidate;
                    }
                    catch { }
                }

                if (listener is null)
                {
                    Log.Write("API: свободного порта рядом с " + port + " нет — пропускаю");
                    return;
                }

                Log.Write($"API: http://127.0.0.1:{port}/");

                while (listener.IsListening)
                {
                    var ctx = await listener.GetContextAsync();
                    try
                    {
                        var body = Upd.StateJson().ToJsonString();
                        var bytes = Encoding.UTF8.GetBytes(body);
                        ctx.Response.StatusCode = 200;
                        ctx.Response.ContentType = "application/json; charset=utf-8";
                        ctx.Response.Headers.Add("Access-Control-Allow-Origin", "*");
                        await ctx.Response.OutputStream.WriteAsync(bytes);
                        ctx.Response.Close();
                    }
                    catch { try { ctx.Response.Abort(); } catch { } }
                }
            }
            catch (Exception e)
            {
                Log.Write("API: " + e.Message);
            }
        });
    }
}

/// Общее состояние программы для окна и API.
public static class Upd
{
    public static Args A = new();
    public static string SelfDir = AppContext.BaseDirectory;

    /// Временная папка — только своя, рядом с программой (не общая %TEMP%).
    public static string TempDir
    {
        get
        {
            var dir = Path.Combine(SelfDir, "temp");
            try
            {
                Directory.CreateDirectory(dir);
                return dir;
            }
            catch
            {
                return Path.GetTempPath();
            }
        }
    }

    public static string? UpdateUrl;

    /// sha256 архива из каталога: сверяем перед распаковкой, чтобы подмена файла не прошла.
    public static string UpdateSha = "";
    public static bool NoUpdate;
    public static bool Manual;
    public static string AvailableVersion = "";
    public static string AvailableBuilt = "";
    /// <summary>Что именно качается и откуда — для информационного блока под этапами.</summary>
    public static string DownloadFile = "";
    public static string DownloadSource = "";
    public static string DownloadUrl = "";
    public static string DownloadOrigin = "";
    public static int DownloadProgress;
    /// <summary>Факты для журнала и предупреждений: что было, что ожидалось, что оказалось в архиве/на диске.</summary>
    public static string InstalledBefore = "";
    public static string ExpectedVersion = "";
    public static string InstalledAfter = "";
    public static string ZipExeVersion = "";
    public static string DownloadZipPath = "";
    public static string ExtractDir = "";
    public static bool FilesReplaced;
    /// <summary>Последний релиз GitHub; null, пока не проверен или у программы нет GitHub-репозитория.</summary>
    public static GitHubOffer? GitHubOffer;
    public static string GitHubProblem = "";
    /// <summary>Имя ZIP из каталога Sia Store — нужно, чтобы вернуть описание после GitHub.</summary>
    public static string StoreFileName = "";
    public static int Progress;
    public static string Action = "";
    public static string State = "ожидание";

    /// Итог проверки магазина: доступен ли он и за сколько это выяснилось.
    public static bool StoreOk;
    public static string StoreProblem = "";
    public static long CheckMs;

    /// Попытку уже записали до окна (тихая проверка) — второй раз не пишем.
    public static bool AttemptRecorded;


    /// Версия и режим — из своего exe, а не из конфига.
    public static string Version
    {
        get
        {
            try
            {
                var path = Environment.ProcessPath;
                if (!string.IsNullOrEmpty(path) && File.Exists(path))
                {
                    var info = System.Diagnostics.FileVersionInfo.GetVersionInfo(path);
                    var text = info.ProductVersion ?? info.FileVersion ?? "0.0.0";

                    // «0.1.131+Release» → «0.1.131»: в сборке режим дописан к версии,
                    // а сравнивать и показывать нужно чистый номер.
                    var plus = text.IndexOf('+');
                    return plus > 0 ? text.Substring(0, plus) : text;
                }
            }
            catch { }
            return "0.0.0";
        }
    }

    /// Режим сборки: в release-сборке иначе, чем в debug.
    public static string Mode =>
#if DEBUG
        "debug";
#else
        "release";
#endif

    /// Дата и время сборки своего exe — показываем рядом с версией.
    public static string Build
    {
        get
        {
            try
            {
                var path = Environment.ProcessPath ?? "";
                return File.GetLastWriteTime(path).ToString("dd.MM.yyyy HH:mm");
            }
            catch { return "неизвестно"; }
        }
    }

    public static JsonObject StateJson() => new()
    {
        ["app"] = "SiaUpdater",
        ["version"] = Version,
        ["pid"] = Environment.ProcessId,
        ["manual"] = A.Manual,
        ["id"] = A.Id,
        ["store"] = A.Store,
        ["exe"] = A.Exe,
        ["dir"] = A.Dir,
        ["update_url"] = UpdateUrl ?? "",
        ["download_file"] = DownloadFile,
        ["download_source"] = DownloadSource,
        ["download_url"] = DownloadUrl,
        ["download_origin"] = DownloadOrigin,
        ["download_progress"] = DownloadProgress,
        ["installed_before"] = InstalledBefore,
        ["expected_version"] = ExpectedVersion,
        ["installed_after"] = InstalledAfter,
        ["zip_exe_version"] = ZipExeVersion,
        ["download_zip_path"] = DownloadZipPath,
        ["extract_dir"] = ExtractDir,
        ["files_replaced"] = FilesReplaced,
        ["github_available"] = GitHubOffer is not null,
        ["github_version"] = GitHubOffer?.Version ?? "",
        ["github_tag"] = GitHubOffer?.Tag ?? "",
        ["github_file"] = GitHubOffer?.FileName ?? "",
        ["github_url"] = GitHubOffer?.Url ?? "",
        ["github_sha256"] = GitHubOffer?.Sha ?? "",
        ["github_repo"] = GitHubOffer?.Repo ?? "",
        ["github_problem"] = GitHubProblem,
        ["available_version"] = AvailableVersion,
        ["available_built"] = AvailableBuilt,
        ["progress"] = Progress,
        ["action"] = Action,
        ["state"] = State,
        ["store_ok"] = StoreOk,
        ["store_problem"] = StoreProblem,
        ["check_ms"] = CheckMs,
        ["error"] = StoreProblem
    };
}

/// Память попыток: один и тот же архив не качаем по кругу.
/// Запись — только когда установка действительно началась (в MainForm), не на проверке.
internal static class Attempts
{
    private static string File_ => Path.Combine(Path.GetTempPath(), "sia_updater_last.txt");

    /// Была ли уже попытка поставить этот архив и когда именно.
    public static bool TryGet(string url, out DateTimeOffset when)
    {
        when = default;
        try
        {
            var lines = File.ReadAllLines(File_);
            if (lines.Length >= 2 && lines[0].Trim() == url &&
                long.TryParse(lines[1].Trim(), out var ts))
            {
                when = DateTimeOffset.FromUnixTimeSeconds(ts);
                return true;
            }
        }
        catch { }
        return false;
    }

    /// Попытку ставили меньше 15 минут назад — повторно не качаем.
    public static bool Recently(string url) =>
        TryGet(url, out var when) &&
        DateTimeOffset.UtcNow.ToUnixTimeSeconds() - when.ToUnixTimeSeconds() < 900;

    public static void Record(string url)
    {
        try { File.WriteAllText(File_, $"{url}{Environment.NewLine}{DateTimeOffset.UtcNow.ToUnixTimeSeconds()}"); } catch { }
    }
}
