/* MIT License · Copyright (c) 2026 Elena Me, SiaGlobe, SiaPLC. Source: https://siaplc.ru · Part of SIA GLOBE Ecosystem. · MANIFEST-CODE-MIT */
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;

namespace SiaUpdater;

public static class UiKit
{
    private static readonly Dictionary<string, Font> Fonts = new(StringComparer.OrdinalIgnoreCase);

    public static Color Col(string key, string fallback = "#808080")
    {
        return ThemeManager.Current.Col(key, ThemeManager.ParseColor(fallback, Color.Gray));
    }

    public static Font MakeFont(string familyList, float pt, FontStyle style = FontStyle.Regular)
    {
        var key = familyList + "|" + pt.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture) + "|" + style;
        if (Fonts.TryGetValue(key, out var cached)) return cached;
        Font? font = null;
        foreach (var raw in familyList.Split(','))
        {
            var name = raw.Trim();
            if (name.Length == 0) continue;
            try
            {
                var f = new Font(name, pt, style, GraphicsUnit.Point);
                if (f.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) { font = f; break; }
                f.Dispose();
            }
            catch { }
        }
        font ??= new Font(FontFamily.GenericSansSerif, pt, style, GraphicsUnit.Point);
        Fonts[key] = font;
        return font;
    }

    public static Font UiFont(float pt, FontStyle style = FontStyle.Regular)
    {
        var t = ThemeManager.Current;
        var fam = L.Lang == "zh" ? "Microsoft YaHei UI, Microsoft YaHei, SimSun" : t.FontUi;
        return MakeFont(fam, pt, style);
    }

    public static Font MonoFont(float pt, FontStyle style = FontStyle.Regular)
    {
        var t = ThemeManager.Current;
        var fam = L.Lang == "zh" ? "Microsoft YaHei UI, Consolas" : t.FontMono;
        return MakeFont(fam, pt, style);
    }

    public static GraphicsPath RoundPath(RectangleF r, float radius)
    {
        var p = new GraphicsPath();
        if (r.Width <= 0 || r.Height <= 0) return p;
        var rad = Math.Max(0f, Math.Min(radius, Math.Min(r.Width, r.Height) / 2f));
        if (rad <= 0.05f) { p.AddRectangle(r); return p; }
        var d = rad * 2f;
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    public static void FillRound(Graphics g, RectangleF r, float radius, Color color)
    {
        if (color.A == 0 || r.Width <= 0 || r.Height <= 0) return;
        using var p = RoundPath(r, radius);
        using var b = new SolidBrush(color);
        g.FillPath(b, p);
    }

    public static void StrokeRound(Graphics g, RectangleF r, float radius, Color color, float width)
    {
        if (color.A == 0 || r.Width <= 0 || r.Height <= 0) return;
        using var p = RoundPath(r, radius);
        using var pen = new Pen(color, Math.Max(1f, width)) { Alignment = PenAlignment.Inset };
        g.DrawPath(pen, p);
    }

    public static void Text(Graphics g, string? text, Font font, Rectangle rect, Color color,
        TextFormatFlags flags = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis)
    {
        if (string.IsNullOrEmpty(text)) return;
        TextRenderer.DrawText(g, text, font, rect, color, flags | TextFormatFlags.NoPrefix);
    }

    public static Color WithAlpha(Color c, int alpha) => Color.FromArgb(Math.Clamp(alpha, 0, 255), c.R, c.G, c.B);

    public static string MaskPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return "—";
        return "••••••••••••";
    }
}

public enum ButtonKind { Primary, Secondary, Alternative, Ghost, Segment }

/// <summary>Кнопка с радиусом из токена темы: в VECTRA-9 строго прямоугольная.</summary>
public sealed class ThemedButton : Control
{
    private bool _hover;
    private bool _down;
    public string Label { get; set; } = "";
    public ButtonKind Kind { get; set; } = ButtonKind.Secondary;
    public string IconKind { get; set; } = "";
    public bool Selected { get; set; }
    public float Radius { get; set; } = -1f;

    public ThemedButton()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
        BackColor = Color.Transparent;
        Cursor = Cursors.Hand;
        Font = UiKit.UiFont(10f);
    }

    public void RefreshLook() { Invalidate(); }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; _down = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { if (e.Button == MouseButtons.Left) { _down = true; Invalidate(); } base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { _down = false; Invalidate(); base.OnMouseUp(e); }
    protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }
    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        var t = ThemeManager.Current;
        var radius = Radius >= 0 ? Radius : t.ButtonRadius;
        var rect = new RectangleF(0.5f, 0.5f, Math.Max(0, Width - 1f), Math.Max(0, Height - 1f));
        Color fill, border, ink;
        var borderOn = true;
        Color accent = t.Col("accent", Color.SteelBlue), accentSoft = t.Col("accent_soft", Color.WhiteSmoke);
        Color text = t.Col("text", Color.Black), muted = t.Col("muted", Color.DimGray);
        switch (Kind)
        {
            case ButtonKind.Primary:
                if (!Enabled)
                {
                    // Недоступность видна: кнопка остаётся на месте, но теряет основной акцент.
                    fill = t.Col("panel_alt", Color.WhiteSmoke);
                    border = t.Col("line", Color.Gray);
                    ink = muted;
                }
                else
                {
                    fill = _hover || _down ? t.Col("primary_hover_bg", accentSoft) : t.Col("primary_bg", accent);
                    border = _hover || _down ? t.Col("primary_hover_border", accent) : t.Col("primary_border", accent);
                    ink = Color.White;
                }
                break;
            case ButtonKind.Secondary:
                fill = !Enabled ? t.Col("panel_alt", Color.WhiteSmoke) : (_hover || _down ? accentSoft : t.Col("panel_alt", Color.WhiteSmoke));
                border = !Enabled ? t.Col("line", Color.Gray) : (_hover || _down ? accent : t.Col("line_strong", Color.Gray));
                ink = Enabled ? text : muted;
                break;
            case ButtonKind.Alternative:
                // Запасной, но явный путь: акцентная рамка и мягкая тема, чтобы отличался от обычных утилит.
                fill = !Enabled ? t.Col("panel_alt", Color.WhiteSmoke) : ((_hover || _down) ? accentSoft : t.Col("panel", Color.White));
                border = !Enabled ? t.Col("line", Color.Gray) : accent;
                ink = Enabled ? text : muted;
                break;
            case ButtonKind.Segment:
                fill = Selected ? accentSoft : (_hover ? accentSoft : Color.Transparent);
                border = Selected ? accent : (_hover ? accent : Color.Transparent);
                ink = Selected ? t.Col("accent", accent) : (_hover ? accent : text);
                borderOn = Selected || _hover;
                break;
            default:
                fill = (_hover || _down) ? accentSoft : Color.Transparent;
                border = Color.Transparent;
                ink = _hover || _down ? accent : text;
                borderOn = false;
                break;
        }
        if (Kind == ButtonKind.Ghost && !string.IsNullOrEmpty(IconKind) && !Enabled) ink = muted;
        if (fill.A > 0) UiKit.FillRound(g, rect, radius, fill);
        if (borderOn) UiKit.StrokeRound(g, rect, radius, border, 1.25f);
        if (Focused && Enabled && Kind != ButtonKind.Ghost) UiKit.StrokeRound(g, RectangleF.Inflate(rect, -2f, -2f), Math.Max(0, radius - 1), accent, 1f);

        if (!string.IsNullOrEmpty(IconKind))
        {
            DrawIcon(g, rect, ink);
        }
        else
        {
            var flags = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding |
                        TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;
            var area = new Rectangle((int)rect.X + 4, (int)rect.Y, Math.Max(1, Width - 8), Math.Max(1, Height));
            TextRenderer.DrawText(g, Label, Font, area, ink, flags);
        }
    }

    private void DrawIcon(Graphics g, RectangleF rect, Color color)
    {
        var k = Math.Min(rect.Width, rect.Height) / 34f;
        var cx = rect.X + rect.Width / 2f;
        var cy = rect.Y + rect.Height / 2f;
        // Стандарт №1: канонические SVG path-строки, а не самодельные глифы.
        var kind = IconKind == "max" && FindForm()?.WindowState == FormWindowState.Maximized ? "restore" : IconKind;
        string? svg = kind switch
        {
            "eyeoff" => SvgIcon.Privacy,
            "eye" => SvgIcon.Eye,
            "gear" => SvgIcon.Settings,
            "min" => SvgIcon.Minimize,
            "max" => SvgIcon.Maximize,
            "restore" => SvgIcon.Restore,
            "close" => SvgIcon.Close,
            _ => null,
        };
        if (svg is not null)
        {
            bool sys = kind is "min" or "max" or "restore" or "close";
            float unit = sys ? rect.Width / 46f : Math.Min(rect.Width, rect.Height) / 34f;
            float size = (kind == "close" ? 20f : kind is "min" or "max" or "restore" ? 17f : 24f) * unit;
            SvgIcon.Draw(g, svg, new RectangleF(cx - size / 2f, cy - size / 2f, size, size), color, 1.75f);
            return;
        }
        using var pen = new Pen(color, Math.Max(1.4f, 1.8f * k)) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        using var brush = new SolidBrush(color);
        switch (IconKind)
        {
            case "eye":
            case "eyeoff":
                g.DrawEllipse(pen, cx - 9 * k, cy - 5.5f * k, 18 * k, 11 * k);
                g.FillEllipse(brush, cx - 3 * k, cy - 3 * k, 6 * k, 6 * k);
                if (IconKind == "eyeoff")
                {
                    using var slash = new Pen(color, Math.Max(1.4f, 1.8f * k));
                    g.DrawLine(slash, cx - 9 * k, cy + 8 * k, cx + 9 * k, cy - 8 * k);
                }
                break;
            case "gear":
                for (var i = 0; i < 8; i++)
                {
                    var a = i * Math.PI / 4;
                    g.DrawLine(pen, cx + (float)Math.Cos(a) * 6.5f * k, cy + (float)Math.Sin(a) * 6.5f * k,
                        cx + (float)Math.Cos(a) * 9.5f * k, cy + (float)Math.Sin(a) * 9.5f * k);
                }
                g.DrawEllipse(pen, cx - 6.5f * k, cy - 6.5f * k, 13 * k, 13 * k);
                g.DrawEllipse(pen, cx - 2.4f * k, cy - 2.4f * k, 4.8f * k, 4.8f * k);
                break;
            case "min":
                g.DrawLine(pen, cx - 6 * k, cy, cx + 6 * k, cy);
                break;
            case "max":
                g.DrawRectangle(pen, cx - 5.5f * k, cy - 5 * k, 11 * k, 10 * k);
                break;
            case "close":
                g.DrawLine(pen, cx - 6 * k, cy - 6 * k, cx + 6 * k, cy + 6 * k);
                g.DrawLine(pen, cx + 6 * k, cy - 6 * k, cx - 6 * k, cy + 6 * k);
                break;
            case "minus":
                g.DrawLine(pen, cx - 6 * k, cy, cx + 6 * k, cy);
                break;
            case "plus":
                g.DrawLine(pen, cx - 6 * k, cy, cx + 6 * k, cy);
                g.DrawLine(pen, cx, cy - 6 * k, cx, cy + 6 * k);
                break;
        }
    }
}

/// <summary>Поле ввода с рамкой и радиусом из токена темы.</summary>
public sealed class ThemedTextBox : UserControl
{
    private bool _focused;
    public TextBox Input { get; }
    public string Placeholder { get => Input.PlaceholderText; set => Input.PlaceholderText = value; }
    public bool Secret { get => Input.UseSystemPasswordChar; set => Input.UseSystemPasswordChar = value; }
    public string Value { get => Input.Text; set => Input.Text = value; }

    public ThemedTextBox()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        BackColor = Color.White;
        Input = new TextBox { BorderStyle = BorderStyle.None, ShortcutsEnabled = true };
        Input.Enter += (_, _) => { _focused = true; Invalidate(); };
        Input.Leave += (_, _) => { _focused = false; Invalidate(); };
        Controls.Add(Input);
    }

    public void ApplyTheme(Font font)
    {
        var t = ThemeManager.Current;
        BackColor = t.Col("panel", Color.White);
        Input.BackColor = t.Col("input_bg", Color.White);
        Input.ForeColor = t.Col("text", Color.Black);
        Input.Font = font;
        LayoutInput();
        Invalidate();
    }

    private void LayoutInput()
    {
        var k = Math.Max(0.75f, Height / 36f);
        var pad = (int)(12 * k);
        var top = Math.Max(0, (Height - Input.PreferredHeight) / 2);
        Input.SetBounds(pad, top, Math.Max(10, Width - pad * 2), Input.PreferredHeight);
    }

    protected override void OnResize(EventArgs e) { base.OnResize(e); LayoutInput(); Invalidate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var t = ThemeManager.Current;
        var rect = new RectangleF(0.5f, 0.5f, Math.Max(0, Width - 1f), Math.Max(0, Height - 1f));
        var bg = t.Col("input_bg", Color.White);
        var border = _focused ? t.Col("accent", Color.SteelBlue) : t.Col("line_strong", Color.Gray);
        UiKit.FillRound(g, rect, t.ButtonRadius, bg);
        UiKit.StrokeRound(g, rect, t.ButtonRadius, border, _focused ? 1.75f : 1.2f);
    }
}

/// <summary>Чекбокс с рамкой/радиусом из токена темы.</summary>
public sealed class ThemedCheckBox : Control
{
    private bool _checked;
    private bool _hover;
    public string Label { get; set; } = "";
    public bool Checked { get => _checked; set { if (_checked != value) { _checked = value; Invalidate(); } } }
    public event EventHandler? CheckedChanged;

    public ThemedCheckBox()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
        BackColor = Color.Transparent;
        Cursor = Cursors.Hand;
        Font = UiKit.UiFont(10f);
    }

    public void RefreshLook() { Invalidate(); }
    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnClick(EventArgs e)
    {
        if (Enabled)
        {
            _checked = !_checked;
            Invalidate();
            CheckedChanged?.Invoke(this, EventArgs.Empty);
        }
        base.OnClick(e);
    }
    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        var t = ThemeManager.Current;
        var k = Math.Max(0.8f, Height / 34f);
        var box = new RectangleF(1f, (Height - 20f * k) / 2f, 20f * k, 20f * k);
        var radius = Math.Min(t.ButtonRadius, (int)(box.Height / 2f));
        var accent = t.Col("accent", Color.SteelBlue);
        var border = _checked ? accent : (_hover || Focused ? accent : t.Col("line_strong", Color.Gray));
        UiKit.FillRound(g, box, radius, _checked ? accent : t.Col("input_bg", Color.White));
        UiKit.StrokeRound(g, box, radius, border, 1.4f);
        if (_checked)
        {
            using var pen = new Pen(Color.White, Math.Max(1.8f, 2.1f * k)) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            g.DrawLines(pen, new[]
            {
                new PointF(box.X + box.Width * 0.26f, box.Y + box.Height * 0.52f),
                new PointF(box.X + box.Width * 0.44f, box.Y + box.Height * 0.70f),
                new PointF(box.X + box.Width * 0.76f, box.Y + box.Height * 0.32f)
            });
        }
        var textRect = new Rectangle((int)(box.Right + 10 * k), 0, Math.Max(1, Width - (int)box.Right - (int)(10 * k)), Height);
        UiKit.Text(g, Label, Font, textRect, Enabled ? t.Col("text", Color.Black) : t.Col("muted", Color.Gray),
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
    }
}

/// <summary>Прогресс-бар с градиентом из палитры активной темы.</summary>
public sealed class ThemedProgress : Control
{
    private double _value;
    public double Value { get => _value; set { var v = Math.Clamp(value, 0, 100); if (Math.Abs(v - _value) > 0.01) { _value = v; Invalidate(); } } }

    public ThemedProgress()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
        BackColor = Color.Transparent;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var t = ThemeManager.Current;
        var rect = new RectangleF(0.5f, 0.5f, Math.Max(0, Width - 1f), Math.Max(0, Height - 1f));
        var radius = Math.Min(t.ButtonRadius, Height / 2f);
        var track = t.Col("panel_alt", Color.WhiteSmoke);
        UiKit.FillRound(g, rect, radius, track);
        if (_value > 0)
        {
            var fill = new RectangleF(rect.X, rect.Y, Math.Max(radius * 2, (float)(rect.Width * _value / 100.0)), rect.Height);
            fill.Width = Math.Min(fill.Width, rect.Width);
            var start = t.Col("accent", Color.SteelBlue);
            var end = t.Col("accent_hover", start);
            using var clip = UiKit.RoundPath(rect, radius);
            var old = g.Clip;
            g.SetClip(clip, CombineMode.Intersect);
            using var grad = new LinearGradientBrush(new RectangleF(rect.X, rect.Y, Math.Max(1, rect.Width), Math.Max(1, rect.Height)), start, end, LinearGradientMode.Horizontal);
            g.FillRectangle(grad, fill);
            g.Clip = old;
        }
        UiKit.StrokeRound(g, rect, radius, t.Col("line", Color.Gray), 1f);
    }
}

/// <summary>
/// Горизонтальный ползунок порога свободного места: диапазон 1–1000 ГБ, шаг 1 ГБ.
/// Дорожка и бегунок строятся из токенов активной темы (в VECTRA-9 — без скругления).
/// </summary>
public sealed class ThemedSlider : Control
{
    private int _value = 100;
    private bool _dragging;
    private bool _hover;
    private bool _focused;

    public int Minimum { get; set; } = 1;
    public int Maximum { get; set; } = 1000;
    public int Step { get; set; } = 1;
    /// <summary>Множитель тика: 1 — ГБ/px, 0.01 — проценты масштаба (80..140 -> 0.80..1.40).</summary>
    public double Factor { get; set; } = 1.0;
    public double DoubleValue
    {
        get => Math.Round(_value * Factor, 4);
        set { Value = (int)Math.Round(value / Factor, MidpointRounding.AwayFromZero); }
    }

    public int Value
    {
        get => _value;
        set
        {
            var v = Math.Clamp(value, Minimum, Maximum);
            if (_value == v) return;
            _value = v;
            Invalidate();
        }
    }

    public event EventHandler? ValueChanged;
    public event EventHandler? ValueCommitted;

    public ThemedSlider()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                 ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor | ControlStyles.Selectable, true);
        BackColor = Color.Transparent;
        Cursor = Cursors.Hand;
        TabStop = true;
    }

    public void RefreshLook() { Invalidate(); }

    private float ThumbWidth(float k) => 20f * k;
    private float Pad(float k) => ThumbWidth(k) / 2f;

    private int ValueAt(int x, float k)
    {
        var left = Pad(k);
        var span = Math.Max(1f, Width - Pad(k) * 2f);
        var t = Math.Clamp((x - left) / span, 0f, 1f);
        var raw = Minimum + t * (Maximum - Minimum);
        var step = Math.Max(1, Step);
        var snapped = (int)Math.Round(raw / step, MidpointRounding.AwayFromZero) * step;
        return Math.Clamp(snapped, Minimum, Maximum);
    }

    private void SetByValue(int v, bool commit)
    {
        var next = Math.Clamp(v, Minimum, Maximum);
        if (next != _value)
        {
            _value = next;
            ValueChanged?.Invoke(this, EventArgs.Empty);
            Invalidate();
        }
        if (commit) ValueCommitted?.Invoke(this, EventArgs.Empty);
    }

    private void UpdateFromX(int x)
    {
        var k = Height / 34f;
        SetByValue(ValueAt(x, k), commit: false);
    }

    protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { _hover = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left && Enabled)
        {
            Focus();
            _dragging = true;
            Capture = true;
            UpdateFromX(e.X);
        }
        base.OnMouseDown(e);
    }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (_dragging) UpdateFromX(e.X);
        base.OnMouseMove(e);
    }
    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (_dragging && e.Button == MouseButtons.Left)
        {
            _dragging = false;
            Capture = false;
            UpdateFromX(e.X);
            ValueCommitted?.Invoke(this, EventArgs.Empty);
        }
        base.OnMouseUp(e);
    }
    protected override void OnMouseWheel(MouseEventArgs e)
    {
        if (Enabled)
        {
            var delta = e.Delta > 0 ? Step : -Step;
            SetByValue(_value + delta, commit: true);
        }
        base.OnMouseWheel(e);
    }
    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (Enabled)
        {
            var step = Math.Max(1, Step);
            switch (e.KeyCode)
            {
                case Keys.Left: case Keys.Down: SetByValue(_value - step, true); e.Handled = true; break;
                case Keys.Right: case Keys.Up: SetByValue(_value + step, true); e.Handled = true; break;
                case Keys.PageDown: SetByValue(_value - step * 10, true); e.Handled = true; break;
                case Keys.PageUp: SetByValue(_value + step * 10, true); e.Handled = true; break;
                case Keys.Home: SetByValue(Minimum, true); e.Handled = true; break;
                case Keys.End: SetByValue(Maximum, true); e.Handled = true; break;
            }
        }
        base.OnKeyDown(e);
    }
    protected override void OnGotFocus(EventArgs e) { _focused = true; Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { _focused = false; Invalidate(); base.OnLostFocus(e); }
    protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var t = ThemeManager.Current;
        var k = Height / 34f;
        var accent = t.Col("accent", Color.SteelBlue);
        var accentHover = t.Col("accent_hover", accent);
        var radiusTrack = Math.Min(t.ButtonRadius, 4f * k);
        var thumbW = ThumbWidth(k);
        var thumbH = 24f * k;
        var trackH = 8f * k;
        var centerY = Height / 2f;
        var trackX = Pad(k);
        var trackW = Math.Max(1f, Width - Pad(k) * 2f);
        var trackRect = new RectangleF(trackX, centerY - trackH / 2f, trackW, trackH);

        // Основа дорожки и заполненная часть — из токенов темы.
        UiKit.FillRound(g, trackRect, radiusTrack, t.Col("line", Color.Gray));
        var span = Math.Max(1, Maximum - Minimum);
        var ratio = Math.Clamp((float)(_value - Minimum) / span, 0f, 1f);
        var fillW = Math.Max(0f, trackW * ratio);
        if (fillW > 0f)
        {
            var fillRect = new RectangleF(trackX, trackRect.Y, Math.Max(trackH, fillW), trackH);
            fillRect.Width = Math.Min(fillRect.Width, trackRect.Right - fillRect.X);
            using var clip = UiKit.RoundPath(trackRect, radiusTrack);
            var old = g.Clip;
            g.SetClip(clip, CombineMode.Intersect);
            using var grad = new LinearGradientBrush(new RectangleF(trackRect.X, trackRect.Y, Math.Max(1f, trackRect.Width), Math.Max(1f, trackRect.Height)), accent, accentHover, LinearGradientMode.Horizontal);
            g.FillRectangle(grad, fillRect);
            g.Clip = old;
        }

        // Бегунок: радиус строго из токена темы (VECTRA-9 -> 0, прямоугольный).
        var cx = trackX + trackW * ratio;
        var thumb = new RectangleF(cx - thumbW / 2f, centerY - thumbH / 2f, thumbW, thumbH);
        var thumbRadius = Math.Min(t.ButtonRadius, Math.Min(thumb.Width, thumb.Height) / 2f);
        var thumbFill = Enabled ? accent : t.Col("muted", Color.Gray);
        if (_hover || _dragging || _focused) thumbFill = accentHover;
        UiKit.FillRound(g, thumb, thumbRadius, thumbFill);
        UiKit.StrokeRound(g, thumb, thumbRadius, t.Col("panel", Color.White), Math.Max(1.5f, 2f * k));
        if (_focused)
        {
            UiKit.StrokeRound(g, RectangleF.Inflate(thumb, 2.5f * k, 2.5f * k), Math.Min(t.ButtonRadius, Math.Min(thumb.Width, thumb.Height) / 2f + 2.5f * k), accentHover, 1.25f);
        }
    }
}
