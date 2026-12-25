/* MIT License · Copyright (c) 2026 Elena Me, SiaGlobe, SiaPLC. Source: http://siaplc.ru · Part of SIA GLOBE Ecosystem. · MANIFEST-CODE-MIT */
using System;
using System.IO;
using System.Linq;

namespace SiaUpdater;

/// Аргументы командной строки — те же, что были у прежней версии SiaUpdater.
public sealed class Args
{
    public string Url { get; init; } = "";
    public string Dir { get; init; } = "";
    public string Exe { get; init; } = "";
    public int Pid { get; init; }
    public string Name { get; init; } = "Программа";
    public string Kill { get; init; } = "";
    public bool Log { get; init; }
    public string Id { get; init; } = "";
    public string Store { get; init; } = "https://siaplc.ru";
    public bool Check { get; init; }
    public string Version { get; init; } = "";
    public string Built { get; init; } = "";
    public string Mode { get; init; } = "debug";

    /// Программа явно сказала, какая у неё сборка (флаг --mode), а не подставилось значение по умолчанию.
    public bool ModeGiven { get; init; }
    public bool Show { get; init; }
    public bool NoSelf { get; init; }
    public bool Auto { get; init; }

    /// Необязательный GitHub-репозиторий (owner/name или ссылка) для запасной кнопки.
    /// Пусто — берём публичный репозиторий организации по id программы.
    public string GitHubRepo { get; init; } = "";

    /// Служебный режим: найти локальный магазин и записать в журнал, окно не открывать.
    public bool Lan { get; init; }

    /// Не запускать программу после подмены файлов: службу поднимает её «хозяин»
    /// (или сам Windows), иначе рядом со службой остаётся лишний процесс.
    public bool NoRun { get; init; }

    /// Имя службы Windows, которая держит exe (например SiaDeskService).
    /// Не указано — апдейтер найдёт её сам по пути к файлу.
    public string Service { get; init; } = "";
    public int ApiPort { get; init; }

    /// Запуск без программы: показать окно и обновить ту программу, рядом с которой лежим.
    public bool Manual => string.IsNullOrWhiteSpace(Url) && string.IsNullOrWhiteSpace(Id) && !Check;

    public static Args Parse(string[] a)
    {
        string get(string key)
        {
            var i = Array.IndexOf(a, key);
            return i >= 0 && i + 1 < a.Length ? a[i + 1] : "";
        }

        bool flag(string key) => a.Contains(key);

        var port = 0;
        var portText = get("--api-port");
        if (int.TryParse(portText, out var p)) port = p;
        if (port <= 0)
        {
            var env = Environment.GetEnvironmentVariable("SIA_UPDATER_API_PORT");
            if (int.TryParse(env, out var e)) port = e;
        }

        return new Args
        {
            Url = get("--url"),
            Dir = get("--dir"),
            Exe = get("--exe"),
            Pid = int.TryParse(get("--pid"), out var pid) ? pid : 0,
            Name = string.IsNullOrWhiteSpace(get("--name")) ? "Программа" : get("--name"),
            Kill = get("--kill"),
            Log = flag("--log"),
            Id = get("--id"),
            Store = string.IsNullOrWhiteSpace(get("--store")) ? "https://siaplc.ru" : get("--store"),
            Check = flag("--check"),
            Version = get("--version"),
            Built = get("--built"),
            Mode = string.IsNullOrWhiteSpace(get("--mode")) ? "debug" : get("--mode"),
            ModeGiven = !string.IsNullOrWhiteSpace(get("--mode")),
            Show = flag("--show"),
            GitHubRepo = get("--github-repo"),
            NoSelf = flag("--no-self"),
            Auto = flag("--auto"),
            Lan = flag("--lan"),
            NoRun = flag("--no-run"),
            Service = get("--service"),
            ApiPort = port > 0 ? port : 48809
        };
    }

    /// Если программа не передала папку/имя/exe — берём из её config.json рядом.
    public Args NormalizeForSelf(string selfDir)
    {
        var dir = string.IsNullOrWhiteSpace(Dir) || Dir == "." ? selfDir : Dir;
        var id = Id;
        // --exe у части программ приходит полным путём к установленному файлу.
        // Для распаковки и проверки версии нужно только имя EXE: иначе
        // Path.Combine(stage, Exe) вернёт старый установленный файл вне stage.
        var exe = string.IsNullOrWhiteSpace(Exe) ? "" : Path.GetFileName(Exe.Trim().Trim('"'));
        var name = Name;

        // Паспорт программы берём из папки, а не из config.json: конфиг его больше не хранит.
        if (string.IsNullOrWhiteSpace(id)) id = Path.GetFileName(dir.TrimEnd('\\', '/'));
        if (string.IsNullOrWhiteSpace(exe)) exe = id + ".exe";
        if (string.IsNullOrWhiteSpace(name) || name == "Программа") name = id;

        return new Args
        {
            Url = Url, Dir = dir, Exe = exe, Pid = Pid, Name = name, Kill = Kill, Log = Log,
            Id = id, Store = Store, Check = Check, Version = Version, Built = Built, Mode = Mode,
            ModeGiven = ModeGiven,
            Show = Show, NoSelf = NoSelf, Auto = Auto, NoRun = NoRun, Service = Service, ApiPort = ApiPort,
            Lan = Lan, GitHubRepo = GitHubRepo
        };
    }
}
