/* MIT License · Copyright (c) 2026 Elena Me, SiaGlobe, SiaPLC. Source: https://siaplc.ru · Part of SIA GLOBE Ecosystem. · MANIFEST-CODE-MIT */
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;

namespace SiaUpdater;

public enum VersionFactTone { Normal, Good, Attention }

public sealed record VersionFact(string Label, string Value, string Note, VersionFactTone Tone = VersionFactTone.Normal);

public sealed record VersionNotice(
    string Title,
    string Summary,
    IReadOnlyList<VersionFact> Facts,
    string Detail,
    string Advice,
    string PrimaryText,
    string SecondaryText = "",
    bool Danger = false);

/// <summary>Современное тематическое окно SiaUpdater для предупреждений о версиях.</summary>
public sealed class VersionWarningForm : Form
{
    // Проектные размеры при базе 20 px; умножаются на UiScale = Zoom × FontSize/20.
    private const float DesignW = 1040f;
    private readonly float _k;
    private readonly int _w;
    private readonly int _pad;
    private readonly int _cardH;
    private readonly int _btnH;
    private readonly VersionNotice _notice;
    private readonly bool _confirm;
    private bool _hasSecondary;
    private readonly ThemedButton _primary = new();
    private readonly ThemedButton _secondary = new();
    private readonly ThemedButton _close = new();
    private Font _eyebrowFont = null!, _titleFont = null!, _summaryFont = null!, _factLabelFont = null!, _factValueFont = null!, _factNoteFont = null!, _detailFont = null!, _adviceFont = null!, _buttonFont = null!, _iconFont = null!;
    private RectangleF _eyebrowRect, _titleRect, _summaryRect, _detailRect, _adviceRect;
    private readonly List<RectangleF> _factRects = new();
    private RectangleF _iconRect;
    private int _buttonTop;

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool ReleaseCapture();
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

    public VersionWarningForm(VersionNotice notice, bool confirm)
    {
        _notice = notice;
        _confirm = confirm;
        _k = (float)ConfigStore.UiScale;
        _w = (int)Math.Round(DesignW * _k);
        _pad = (int)Math.Round(40f * _k);
        _cardH = (int)Math.Round(124f * _k);
        _btnH = (int)Math.Round(50f * _k);
        Text = notice.Title;
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.None;
        MinimizeBox = false;
        MaximizeBox = false;
        ShowInTaskbar = false;
        KeyPreview = true;
        AutoScaleMode = AutoScaleMode.None;
        DoubleBuffered = true;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        BackColor = ThemeManager.Current.Col("bg", Color.White);
        BuildButtons();
        LayoutNotice();
        Resize += (_, _) => ApplyRoundRegion();
        MouseDown += (_, e) =>
        {
            if (e.Button == MouseButtons.Left && e.Y < Math.Max(110, _summaryRect.Bottom + 8))
            {
                ReleaseCapture();
                SendMessage(Handle, 0xA1, (IntPtr)0x2, IntPtr.Zero);
            }
        };
        KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Escape)
            {
                e.Handled = true;
                DialogResult = DialogResult.Cancel;
                Close();
            }
            else if (e.KeyCode == Keys.Enter)
            {
                e.Handled = true;
                e.SuppressKeyPress = true;
                var accept = !_confirm || ReferenceEquals(ActiveControl, _primary);
                DialogResult = accept ? DialogResult.OK : DialogResult.Cancel;
                Close();
            }
        };
        Shown += (_, _) => { if (confirm) _secondary.Focus(); else _primary.Focus(); };
    }

    public static bool Confirm(IWin32Window owner, VersionNotice notice)
    {
        using var form = new VersionWarningForm(notice, confirm: true);
        return form.ShowDialog(owner) == DialogResult.OK;
    }

    public static void Inform(IWin32Window owner, VersionNotice notice)
    {
        using var form = new VersionWarningForm(notice, confirm: false);
        form.ShowDialog(owner);
    }

    private void BuildButtons()
    {
        var t = ThemeManager.Current;
        _buttonFont = UiFonts.Ui(18, FontStyle.Bold);
        _primary.Kind = ButtonKind.Primary;
        _primary.Label = _notice.PrimaryText;
        _primary.Font = _buttonFont;
        _primary.Click += (_, _) => { DialogResult = DialogResult.OK; Close(); };
        _secondary.Kind = ButtonKind.Secondary;
        _secondary.Label = _notice.SecondaryText;
        _secondary.Font = _buttonFont;
        _hasSecondary = _notice.SecondaryText.Length > 0;
        _secondary.Visible = _hasSecondary;
        _secondary.Click += (_, _) => { DialogResult = DialogResult.Cancel; Close(); };
        _close.Kind = ButtonKind.Ghost;
        _close.IconKind = "close";
        _close.Font = UiFonts.Ui(18);
        _close.Click += (_, _) => { DialogResult = DialogResult.Cancel; Close(); };
        Controls.Add(_primary);
        Controls.Add(_secondary);
        Controls.Add(_close);
    }

    private static int Measure(string text, Font font, int width)
    {
        if (string.IsNullOrWhiteSpace(text)) return 0;
        var size = TextRenderer.MeasureText(text, font, new Size(Math.Max(10, width), 4000),
            TextFormatFlags.WordBreak | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
        return Math.Max(size.Height + 4, font.Height + 4);
    }

    private void LayoutNotice()
    {
        _eyebrowFont = UiFonts.Ui(16, FontStyle.Bold);
        _titleFont = UiFonts.Ui(28, FontStyle.Bold);
        _summaryFont = UiFonts.Ui(20);
        _factLabelFont = UiFonts.Ui(16, FontStyle.Bold);
        _factValueFont = UiFonts.Mono(28, FontStyle.Bold);
        _factNoteFont = UiFonts.Ui(16);
        _detailFont = UiFonts.Ui(18);
        _adviceFont = UiFonts.Ui(18, FontStyle.Bold);
        _iconFont = UiFonts.Ui(30, FontStyle.Bold);

        var k = _k;
        var innerX = _pad;
        var innerW = _w - _pad * 2;
        var iconSize = (int)Math.Round(60f * k);
        _iconRect = new RectangleF(innerX, (float)Math.Round(30f * k), iconSize, iconSize);
        var textX = innerX + iconSize + (int)Math.Round(20f * k);
        var textW = _w - textX - _pad - (int)Math.Round(36f * k);
        var eyebrowH = Measure(L.T("version.eyebrow"), _eyebrowFont, textW);
        _eyebrowRect = new RectangleF(textX, (float)Math.Round(26f * k), textW, eyebrowH);
        var titleH = Measure(_notice.Title, _titleFont, textW);
        _titleRect = new RectangleF(textX, _eyebrowRect.Bottom + (float)Math.Round(1f * k), textW, titleH);
        var y = Math.Max(_iconRect.Bottom, _titleRect.Bottom) + (float)Math.Round(24f * k);

        var summaryH = Measure(_notice.Summary, _summaryFont, innerW);
        _summaryRect = new RectangleF(innerX, y, innerW, summaryH);
        y = (int)Math.Ceiling(_summaryRect.Bottom) + (int)Math.Round(20f * k);

        _factRects.Clear();
        if (_notice.Facts.Count > 0)
        {
            var gap = (int)Math.Round(14f * k);
            var factW = (innerW - gap * (_notice.Facts.Count - 1)) / _notice.Facts.Count;
            for (var i = 0; i < _notice.Facts.Count; i++)
                _factRects.Add(new RectangleF(innerX + i * (factW + gap), y, factW, _cardH));
            y += _cardH + (int)Math.Round(20f * k);
        }

        var detailH = Measure(_notice.Detail, _detailFont, innerW);
        _detailRect = new RectangleF(innerX, y, innerW, detailH);
        if (detailH > 0) y += detailH + (int)Math.Round(18f * k);

        var advicePad = (int)Math.Round(26f * k);
        var adviceH = Measure(_notice.Advice, _adviceFont, innerW - advicePad * 2);
        var adviceBoxPad = (int)Math.Round(13f * k);
        _adviceRect = new RectangleF(innerX, y, innerW, adviceH > 0 ? adviceH + adviceBoxPad * 2 : 0);
        if (adviceH > 0) y = (int)Math.Ceiling(_adviceRect.Bottom) + (int)Math.Round(24f * k);

        _buttonTop = (int)Math.Ceiling(y) + (int)Math.Round(4f * k);
        var right = _w - _pad;
        var primaryW = Math.Max((int)Math.Round(150f * k), TextRenderer.MeasureText(_primary.Label, _buttonFont, Size.Empty, TextFormatFlags.NoPadding).Width + (int)Math.Round(52f * k));
        var secondaryW = _hasSecondary ? Math.Max((int)Math.Round(130f * k), TextRenderer.MeasureText(_secondary.Label, _buttonFont, Size.Empty, TextFormatFlags.NoPadding).Width + (int)Math.Round(48f * k)) : 0;
        var primaryX = right - primaryW;
        _primary.Bounds = new Rectangle(primaryX, _buttonTop, primaryW, _btnH);
        var buttonGap = (int)Math.Round(12f * k);
        if (_hasSecondary) _secondary.Bounds = new Rectangle(primaryX - buttonGap - secondaryW, _buttonTop, secondaryW, _btnH);
        var closeSize = (int)Math.Round(32f * k);
        _close.Bounds = new Rectangle(_w - (int)Math.Round(48f * k), (int)Math.Round(16f * k), closeSize, closeSize);
        ClientSize = new Size(_w, _buttonTop + _btnH + (int)Math.Round(28f * k));
        MinimumSize = MaximumSize = Size;
    }

    private void ApplyRoundRegion()
    {
        using var path = UiKit.RoundPath(new RectangleF(0, 0, Width, Height), Math.Max(16f, ThemeManager.Current.CardRadius));
        var old = Region;
        Region = new Region(path);
        old?.Dispose();
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ApplyRoundRegion();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        var t = ThemeManager.Current;
        var ink = t.Col("text", Color.Black);
        var muted = t.Col("muted", Color.DimGray);
        var accent = t.Col("accent", Color.SteelBlue);
        var danger = t.Col("alarm", Color.Firebrick);
        var tone = _notice.Danger ? danger : accent;
        var k = _k;
        var radius = Math.Max(16f, t.CardRadius);
        using (var bg = new SolidBrush(t.Col("bg", Color.WhiteSmoke))) g.FillRectangle(bg, ClientRectangle);
        using (var border = new Pen(t.Col("line_strong", Color.Gray), 1.4f)) g.DrawPath(border, UiKit.RoundPath(new RectangleF(0.7f, 0.7f, Width - 1.4f, Height - 1.4f), radius));
        UiKit.FillRound(g, new RectangleF(_pad, 0, Width - _pad * 2, 6f * k), 3f * k, accent);

        // Знак предупреждения в мягкой теме, затем заголовок и крупная версия-лейбл.
        using (var iconBrush = new SolidBrush(tone)) g.FillEllipse(iconBrush, _iconRect);
        UiKit.Text(g, "!", _iconFont, Rectangle.Round(_iconRect), t.Col("primary_fg", Color.White),
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        UiKit.Text(g, L.T("version.eyebrow"), _eyebrowFont, Rectangle.Round(_eyebrowRect), accent,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        UiKit.Text(g, _notice.Title, _titleFont, Rectangle.Round(_titleRect), ink,
            TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.WordBreak | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
        UiKit.Text(g, _notice.Summary, _summaryFont, Rectangle.Round(_summaryRect), ink,
            TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.WordBreak | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);

        for (var i = 0; i < _notice.Facts.Count && i < _factRects.Count; i++)
        {
            var fact = _notice.Facts[i];
            var r = _factRects[i];
            var factTone = fact.Tone == VersionFactTone.Good ? t.Col("green", Color.Green)
                : fact.Tone == VersionFactTone.Attention ? t.Col("warn", Color.DarkGoldenrod) : accent;
            UiKit.FillRound(g, r, Math.Max(10f, t.ButtonRadius + 3f), t.Col("panel_alt", Color.WhiteSmoke));
            UiKit.StrokeRound(g, r, Math.Max(10f, t.ButtonRadius + 3f), t.Col("line_strong", Color.Gray), 1.1f);
            UiKit.FillRound(g, new RectangleF(r.X + 1.5f * k, r.Y + 15f * k, 4f * k, r.Height - 30f * k), 2f * k, factTone);
            var fpad = (int)Math.Round(18f * k);
            var fw = Math.Max(10, (int)r.Width - fpad - (int)Math.Round(12f * k));
            UiKit.Text(g, fact.Label, _factLabelFont, new Rectangle((int)r.X + fpad, (int)r.Y + (int)Math.Round(12f * k), fw, (int)Math.Round(24f * k)), muted,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            UiKit.Text(g, fact.Value, _factValueFont, new Rectangle((int)r.X + fpad, (int)r.Y + (int)Math.Round(38f * k), fw, (int)Math.Round(44f * k)), ink,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            UiKit.Text(g, fact.Note, _factNoteFont, new Rectangle((int)r.X + fpad, (int)r.Y + (int)Math.Round(85f * k), fw, (int)Math.Round(24f * k)), muted,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }

        if (_notice.Detail.Length > 0)
            UiKit.Text(g, _notice.Detail, _detailFont, Rectangle.Round(_detailRect), ink,
                TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.WordBreak | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
        if (_notice.Advice.Length > 0)
        {
            var soft = _notice.Danger ? t.Col("alarm_soft", Color.MistyRose) : t.Col("accent_soft", Color.AliceBlue);
            UiKit.FillRound(g, _adviceRect, Math.Max(10f, t.ButtonRadius + 3f), soft);
            UiKit.FillRound(g, new RectangleF(_adviceRect.X + 1.5f * k, _adviceRect.Y + 10f * k, 4f * k, _adviceRect.Height - 20f * k), 2f * k, tone);
            var advicePad = (int)Math.Round(26f * k);
            UiKit.Text(g, _notice.Advice, _adviceFont, new Rectangle((int)_adviceRect.X + advicePad, (int)_adviceRect.Y + (int)Math.Round(13f * k), (int)_adviceRect.Width - advicePad * 2, (int)_adviceRect.Height - (int)Math.Round(26f * k)), ink,
                TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.WordBreak | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
        }
    }
}
