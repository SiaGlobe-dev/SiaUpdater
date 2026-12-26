/* MIT License · Copyright (c) 2026 Elena Me, SiaGlobe, SiaPLC. Source: https://siaplc.ru · Part of SIA GLOBE Ecosystem. · MANIFEST-CODE-MIT */
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Drawing;
using Microsoft.Win32;

namespace SiaUpdater;

/// <summary>Оформление из themes_SiaUpdater\*.json по схеме SiaPLC-Flasher: цвета, шрифты, радиусы, подписи.</summary>
public sealed class UpdTheme
{
    public string Id { get; init; } = "luma-1";
    public string DisplayName { get; init; } = "LUMA-1";
    public int Order { get; init; }
    public bool Hud { get; init; }
    public Dictionary<string, string> Colors { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, string> Geometry { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, string> Labels { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public string FontUi { get; init; } = "Segoe UI";
    public string FontMono { get; init; } = "Cascadia Mono, Consolas, Segoe UI";
    public int CardRadius { get; init; } = 14;
    public int ButtonRadius { get; init; } = 12;
    public float CardBorder { get; init; } = 2f;

    public Color Col(string key, Color fallback)
    {
        return Colors.TryGetValue(key, out var hex) ? ThemeManager.ParseColor(hex, fallback) : fallback;
    }

    public string Label(string key, string lang)
    {
        if (Labels.TryGetValue(lang + "." + key, out var v) && !string.IsNullOrWhiteSpace(v)) return v;
        if (Labels.TryGetValue("ru." + key, out v) && !string.IsNullOrWhiteSpace(v)) return v;
        return "";
    }
}

public static class ThemeManager
{
    private static readonly List<UpdTheme> All = new();
    public static UpdTheme Current { get; private set; } = Fallback();
    public static event Action? Changed;

    public static IReadOnlyList<UpdTheme> Themes => All;
    public static IEnumerable<string> Ids => All.Select(t => t.Id);

    public static Color ParseColor(string? hex, Color fallback)
    {
        if (string.IsNullOrWhiteSpace(hex)) return fallback;
        var s = hex.Trim();
        if (s.StartsWith("#")) s = s[1..];
        if (s.Length == 8 && int.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var argb))
        {
            return Color.FromArgb((argb >> 24) & 255, (argb >> 16) & 255, (argb >> 8) & 255, argb & 255);
        }
        try { return ColorTranslator.FromHtml("#" + s); } catch { return fallback; }
    }

    public static void LoadAll()
    {
        All.Clear();
        try
        {
            var dir = Path.Combine(AppContext.BaseDirectory, "themes_SiaUpdater");
            if (Directory.Exists(dir))
            {
                foreach (var file in Directory.GetFiles(dir, "*.json").OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
                {
                    try
                    {
                        if (JsonNode.Parse(File.ReadAllText(file, Encoding.UTF8)) is JsonObject o) All.Add(Parse(o));
                    }
                    catch (Exception ex) { Log.Write("тема " + Path.GetFileName(file) + ": " + ex.Message); }
                }
            }
        }
        catch (Exception ex) { Log.Write("темы: " + ex.Message); }
        if (All.Count == 0) All.Add(Fallback());
        All.Sort((a, b) => a.Order.CompareTo(b.Order));
        Current = All[0];
    }

    private static UpdTheme Parse(JsonObject o)
    {
        var colors = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (o["colors"] is JsonObject c) foreach (var p in c) if (p.Value is not null) colors[p.Key] = p.Value.ToString();
        var labels = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (o["labels"] is JsonObject lb)
        {
            foreach (var lang in lb)
            {
                if (lang.Value is JsonObject strs)
                {
                    foreach (var p in strs) if (p.Value is not null) labels[lang.Key + "." + p.Key] = p.Value.ToString();
                }
            }
        }
        var geo = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (o["geometry"] is JsonObject g) foreach (var p in g) if (p.Value is not null) geo[p.Key] = p.Value.ToString();
        int I(string key, int def) => geo.TryGetValue(key, out var s) && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? (int)Math.Round(d) : def;
        float F(string key, float def) => geo.TryGetValue(key, out var s) && float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : def;
        var fonts = o["fonts"] as JsonObject;
        return new UpdTheme
        {
            Id = o["id"]?.ToString() ?? "theme",
            DisplayName = o["display_name"]?.ToString() ?? o["id"]?.ToString() ?? "THEME",
            Order = int.TryParse(o["order"]?.ToString(), out var ord) ? ord : 0,
            Hud = o["hud"]?.ToString().Equals("true", StringComparison.OrdinalIgnoreCase) == true,
            Colors = colors,
            Labels = labels,
            FontUi = fonts?["ui"]?.ToString() ?? "Segoe UI",
            FontMono = fonts?["monospace"]?.ToString() ?? "Cascadia Mono, Consolas, Segoe UI",
            CardRadius = I("card_radius", 14),
            ButtonRadius = I("button_radius", 12),
            CardBorder = F("card_border_thickness", 1.5f)
        };
    }

    private static UpdTheme Fallback() => new()
    {
        Id = "luma-1", DisplayName = "LUMA-1", Order = 10, CardRadius = 14, ButtonRadius = 12, CardBorder = 2f,
        Colors = new(StringComparer.OrdinalIgnoreCase)
        {
            ["bg"] = "#FFF8EE", ["panel"] = "#FFFFFF", ["panel_alt"] = "#FFF3E4", ["line"] = "#F0DFC4",
            ["line_strong"] = "#E6CFA8", ["text"] = "#3A2E22", ["muted"] = "#7B6853", ["accent"] = "#FF8A3D",
            ["accent_hover"] = "#E67628", ["accent_soft"] = "#FFF0E0", ["accent_text"] = "#FFFFFF",
            ["green"] = "#3FA66B", ["green_soft"] = "#E7F6EE", ["warn"] = "#C99700", ["alarm"] = "#E5534B",
            ["alarm_soft"] = "#FDE8E7", ["header"] = "#FFFFFF", ["header_text"] = "#3A2E22", ["input_bg"] = "#FFF8EE",
            ["primary_bg"] = "#FF8A3D", ["primary_fg"] = "#FFFFFF", ["primary_border"] = "#FF8A3D",
            ["primary_hover_bg"] = "#E67628", ["primary_hover_border"] = "#E67628", ["logo_fg"] = "#FFFFFF"
        }
    };

    public static bool SetTheme(string id)
    {
        var key = (id ?? "").Trim().ToLowerInvariant();
        var found = All.FirstOrDefault(t => t.Id.Equals(key, StringComparison.OrdinalIgnoreCase))
                    ?? All.FirstOrDefault(t => t.DisplayName.Replace("-", "").Equals(key.Replace("-", ""), StringComparison.OrdinalIgnoreCase));
        if (found is null) return false;
        Current = found;
        Changed?.Invoke();
        return true;
    }
}

/// <summary>Локализация из lang_SiaUpdater\*.json. Ни одной пользовательской строки в коде интерфейса.</summary>
public static class L
{
    private static readonly Dictionary<string, string> Map = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, string> Fallback = new(StringComparer.OrdinalIgnoreCase);
    public static string Lang { get; private set; } = "ru";
    public static event Action? Changed;
    public static readonly string[] Languages = { "ru", "en", "zh" };

    public static void Load(string lang)
    {
        var code = Normalize(lang);
        string text;
        try
        {
            var root = AppContext.BaseDirectory;
            var langDir = Path.Combine(root, "lang_SiaUpdater");
            var ru = Path.Combine(langDir, "ru.json");
            if (Fallback.Count == 0) ReadFile(ru, Fallback);
            var path = Path.Combine(langDir, code + ".json");
            text = File.ReadAllText(path, Encoding.UTF8);
        }
        catch (Exception ex)
        {
            Log.Write("язык " + lang + ": " + ex.Message);
            code = Fallback.Count > 0 ? code : "ru";
            text = "";
        }
        Map.Clear();
        if (text.Length > 0) ReadJson(text, Map);
        if (Map.Count == 0) foreach (var p in Fallback) Map[p.Key] = p.Value;
        Lang = code;
        Changed?.Invoke();
    }

    private static void ReadFile(string path, Dictionary<string, string> target)
    {
        try
        {
            if (!File.Exists(path)) return;
            var raw = File.ReadAllText(path, Encoding.UTF8);
            if (JsonNode.Parse(raw) is not JsonObject o || o["strings"] is not JsonObject st) return;
            foreach (var p in st) if (p.Value is not null) target[p.Key] = p.Value.ToString();
        }
        catch (Exception ex) { Log.Write("lang " + Path.GetFileName(path) + ": " + ex.Message); }
    }

    private static void ReadJson(string raw, Dictionary<string, string> target)
    {
        try
        {
            if (JsonNode.Parse(raw) is not JsonObject o || o["strings"] is not JsonObject st) return;
            foreach (var p in st) if (p.Value is not null) target[p.Key] = p.Value.ToString();
        }
        catch { }
    }

    public static string Normalize(string? lang)
    {
        var l = (lang ?? "").Trim().ToLowerInvariant();
        if (l.StartsWith("zh")) return "zh";
        if (l.StartsWith("en")) return "en";
        if (l.StartsWith("ru")) return "ru";
        return "ru";
    }

    public static string T(string key)
    {
        if (Map.TryGetValue(key, out var v) && v.Length > 0) return v;
        if (Fallback.TryGetValue(key, out v) && v.Length > 0) return v;
        return key;
    }

    public static string F(string key, params object?[] args)
    {
        try { return string.Format(CultureInfo.InvariantCulture, T(key), args); }
        catch { return T(key); }
    }
}

/// <summary>Рабочие настройки интерфейса в config.json рядом с EXE.</summary>
public static class ConfigStore
{
    private static JsonObject _config = new();
    private static readonly string[] KnownThemes = { "luma-1", "vectra-9", "kiber-7" };

    public static void Load()
    {
        try
        {
            var path = Path.Combine(AppContext.BaseDirectory, "config.json");
            _config = File.Exists(path) && JsonNode.Parse(File.ReadAllText(path, Encoding.UTF8)) is JsonObject o ? o : new JsonObject();
        }
        catch { _config = new JsonObject(); }
    }

    public static void Save()
    {
        try
        {
            var path = Path.Combine(AppContext.BaseDirectory, "config.json");
            File.WriteAllText(path, _config.ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }), new UTF8Encoding(false));
        }
        catch (Exception ex) { Log.Write("config.json: " + ex.Message); }
    }

    private static JsonObject Ensure(string key)
    {
        if (_config[key] is JsonObject o) return o;
        var n = new JsonObject();
        _config[key] = n;
        return n;
    }

    private static double Num(JsonNode? n, double def)
    {
        return n is not null && double.TryParse(n.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : def;
    }

    private static bool Flag(JsonNode? n, bool def)
    {
        if (n is null) return def;
        var s = n.ToString();
        return s.Equals("true", StringComparison.OrdinalIgnoreCase) || s == "1" ? true : s.Equals("false", StringComparison.OrdinalIgnoreCase) || s == "0" ? false : def;
    }

    public static string Theme
    {
        get
        {
            var t = (_config["theme"]?.ToString() ?? "").Trim().ToLowerInvariant();
            return KnownThemes.Contains(t) ? t : "luma-1";
        }
        set { _config["theme"] = value; Save(); }
    }

    public static string Language
    {
        get => L.Normalize(_config["lang"]?.ToString());
        set { _config["lang"] = L.Normalize(value); Save(); }
    }

    public static double FontSize
    {
        get
        {
            var raw = Num((_config["display"] as JsonObject)?["font_size"], 20.0);
            // Старый формат SiaUpdater хранил пункты (8–18 pt): 10.5 pt -> базовые 20 px как в SiaPLC-Flasher.
            if (raw < 14.0) raw *= 1.9;
            return Math.Clamp(Math.Round(raw), 14.0, 32.0);
        }
        set { Ensure("display")["font_size"] = Math.Clamp(Math.Round(value), 14.0, 32.0); Save(); }
    }

    public static double Scale
    {
        get => Math.Clamp(Math.Round(Num((_config["display"] as JsonObject)?["scale"], 1.0) / 0.05) * 0.05, 0.8, 1.4);
        set { Ensure("display")["scale"] = Math.Round(Math.Clamp(value, 0.8, 1.4) / 0.05) * 0.05; Save(); }
    }

    /// <summary>Итоговый масштаб как в SiaPLC-Flasher: зум × (размер шрифта / 20), предел 0.7–1.7.</summary>
    public static double UiScale => Math.Clamp(Scale * (FontSize / 20.0), 0.7, 1.7);

    /// <summary>Совместимый базовый кегль: проектные 20 px × UiScale; 20 px = 15 pt.
    /// Новые окна используют UiFonts.Ui(design_px_at20) / UiFonts.Mono(...).</summary>
    public static float FontPoints => (float)(20.0 * UiScale * 0.75);

    public static bool AutoStart
    {
        get => Flag((_config["tray"] as JsonObject)?["auto_start"], false);
        set { Ensure("tray")["auto_start"] = value; Save(); ApplyAutoStart(value); }
    }

    public static bool MinimizeToTray
    {
        get => Flag((_config["tray"] as JsonObject)?["minimize_to_tray"], false);
        set { Ensure("tray")["minimize_to_tray"] = value; Save(); }
    }

    public static bool OpenMaximized
    {
        get => Flag((_config["tray"] as JsonObject)?["open_maximized"], false);
        set { Ensure("tray")["open_maximized"] = value; Save(); }
    }

    public static void ApplyAutoStart(bool enable)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", writable: true);
            if (key is null) return;
            if (enable)
            {
                var exe = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "SiaUpdater.exe");
                key.SetValue("SiaUpdater", "\"" + exe + "\"");
            }
            else key.DeleteValue("SiaUpdater", throwOnMissingValue: false);
        }
        catch (Exception ex) { Log.Write("автозапуск: " + ex.Message); }
    }
}
