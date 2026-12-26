/* MIT License · Copyright (c) 2026 Elena Me, SiaGlobe, SiaPLC. Source: https://siaplc.ru · Part of SIA GLOBE Ecosystem. · MANIFEST-CODE-MIT */
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Windows.Forms;

namespace SiaUpdater;

/// <summary>
/// Немодальное независимое окно настроек по эталону SiaPLC-Flasher: своя шапка с кнопками окна,
/// прокручиваемая область, карточки «Общие параметры», «Отображение» + «Ярлык и трей», «О программе».
/// Размер шрифта и масштаб меняются ползунками и применяются сразу к обоим окнам.
/// </summary>
public sealed class SettingsForm : Form
{
    private readonly MainForm _main;
    private const float DesignW = 940f;
    private const float DesignH = 880f;
    private const float HeaderH = 56f;

    private sealed class Canvas : Control
    {
        public Canvas()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }
    }

    private readonly Panel _host = new() { AutoScroll = true, TabStop = false };
    private readonly Canvas _canvas = new();

    private readonly ThemedButton _btnMin = new() { Kind = ButtonKind.Ghost, IconKind = "min" };
    private readonly ThemedButton _btnMax = new() { Kind = ButtonKind.Ghost, IconKind = "max" };
    private readonly ThemedButton _btnClose = new() { Kind = ButtonKind.Ghost, IconKind = "close" };

    private readonly ThemedButton _btnRu = new() { Kind = ButtonKind.Segment, Label = "RU" };
    private readonly ThemedButton _btnEn = new() { Kind = ButtonKind.Segment, Label = "EN" };
    private readonly ThemedButton _btnZh = new() { Kind = ButtonKind.Segment, Label = "ZH" };
    private readonly ThemedSlider _sliderFont = new() { Minimum = 14, Maximum = 32, Step = 1, Factor = 1.0 };
    private readonly ThemedSlider _sliderZoom = new() { Minimum = 80, Maximum = 140, Step = 5, Factor = 0.01 };
    private readonly ThemedButton _btnCheckUpdate = new() { Kind = ButtonKind.Secondary };
    private readonly ThemedCheckBox _chkAuto = new();
    private readonly ThemedCheckBox _chkTray = new();
    private readonly ThemedCheckBox _chkMax = new();
    private readonly ToolTip _tip = new();

    private float S = 1f;
    private float _fittedScale = -1f;
    private Font _fontHeader = UiFonts.Ui(24, FontStyle.Bold);
    private Font _fontTitle = UiFonts.Ui(22, FontStyle.Bold);
    private Font _fontCaption = UiFonts.Ui(16, FontStyle.Bold);
    private Font _fontMono = UiFonts.Mono(18);
    private Font _fontBadge = UiFonts.Mono(18, FontStyle.Bold);
    private Font _fontBody = UiFonts.Ui(18);
    private Font _fontStrong = UiFonts.Ui(18, FontStyle.Bold);
    private Font _fontSmall = UiFonts.Ui(18);
    private Font _fontHint = UiFonts.Ui(16);
    private Font _fontAbout = UiFonts.Ui(18);
    private Font _fontButton = UiFonts.Ui(18, FontStyle.Bold);
    private Font _fontCheck = UiFonts.Ui(18);

    private RectangleF _rGeneral, _rDisplay, _rTray, _rAbout, _rLangPill;
    private RectangleF _rUpdateLabel, _rUpdateStatus;
    private RectangleF _rFontCaption, _rFontSlider, _rFontHint, _rZoomCaption, _rZoomSlider, _rZoomHint, _rEffective;
    private RectangleF _rTrayHint;
    private RectangleF _rLogoAbout, _rVersionBadge, _rPurpose;
    private float _ySep1, _ySep2, _pathsY, _pathStep;
    private float _pathLabelW;
    private int _contentHeight;
    private readonly List<(string Text, Font Font, Color Color, float X, float Y)> _footerRuns = new();
    private bool _syncing;

    public SettingsForm(MainForm main)
    {
        _main = main;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.CenterScreen;
        ShowInTaskbar = true;
        KeyPreview = true;
        DoubleBuffered = true;
        AutoScaleMode = AutoScaleMode.None;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);

        _host.BackColor = Color.WhiteSmoke;
        _host.AutoScroll = true;
        _host.TabStop = false;
        _host.Controls.Add(_canvas);
        Controls.Add(_host);

        Controls.Add(_btnMin);
        Controls.Add(_btnMax);
        Controls.Add(_btnClose);

        foreach (Control c in new Control[] { _btnRu, _btnEn, _btnZh, _btnCheckUpdate, _sliderFont, _sliderZoom, _chkAuto, _chkTray, _chkMax })
            _canvas.Controls.Add(c);

        _canvas.Paint += CanvasOnPaint;

        _btnMin.Click += (_, _) => WindowState = FormWindowState.Minimized;
        _btnMax.Click += (_, _) => ToggleMaximize();
        _btnClose.Click += (_, _) => Close();
        _btnRu.Click += (_, _) => _main.SetLanguage("ru");
        _btnEn.Click += (_, _) => _main.SetLanguage("en");
        _btnZh.Click += (_, _) => _main.SetLanguage("zh");

        _sliderFont.ValueChanged += (_, _) => OnFontSlider();
        _sliderZoom.ValueChanged += (_, _) => OnZoomSlider();
        _sliderFont.ValueCommitted += (_, _) => Validate();
        _sliderZoom.ValueCommitted += (_, _) => Validate();
        _btnCheckUpdate.Click += async (_, _) => { await _main.CheckUpdatesAsync(); ApplyVisuals(); };

        _chkAuto.CheckedChanged += (_, _) => ConfigStore.AutoStart = _chkAuto.Checked;
        _chkTray.CheckedChanged += (_, _) => ConfigStore.MinimizeToTray = _chkTray.Checked;
        _chkMax.CheckedChanged += (_, _) => ConfigStore.OpenMaximized = _chkMax.Checked;

        _chkAuto.Checked = ConfigStore.AutoStart;
        _chkTray.Checked = ConfigStore.MinimizeToTray;
        _chkMax.Checked = ConfigStore.OpenMaximized;

        L.Changed += OnGlobalChanged;
        ThemeManager.Changed += OnGlobalChanged;
        MouseDown += (_, e) =>
        {
            if (e.Button == MouseButtons.Left && e.Y <= HeaderH)
            {
                if (e.Clicks >= 2) ToggleMaximize();
                else DragHeader();
            }
        };
        KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape) Close(); };
        Resize += (_, _) => { if (WindowState != FormWindowState.Minimized) { LayoutShell(); LayoutContent(); Invalidate(); } };
        FormClosed += (_, _) =>
        {
            L.Changed -= OnGlobalChanged;
            ThemeManager.Changed -= OnGlobalChanged;
            _tip.Dispose();
        };

        ApplyWorkAreaFit(UiFonts.K);
        LayoutShell();
        SyncFromConfig();
        Shown += (_, _) => SyncFromConfig();
    }

    public bool HideSensitive { get; set; } = true;

    private void ApplyWorkAreaFit(float k)
    {
        _fittedScale = k;
        var wa = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 940, 880);
        var w = Math.Min(DesignW * k, (float)Math.Floor(wa.Width * 0.94));
        var h = Math.Min(DesignH * k, (float)Math.Floor(wa.Height * 0.94));
        var minW = Math.Min(760f * k, (float)Math.Floor(wa.Width * 0.72));
        var minH = Math.Min(620f * k, (float)Math.Floor(wa.Height * 0.66));
        MinimumSize = new Size((int)minW, (int)minH);
        ClientSize = new Size((int)Math.Max(w, minW), (int)Math.Max(h, minH));
    }

    private void ToggleMaximize()
    {
        WindowState = WindowState == FormWindowState.Maximized ? FormWindowState.Normal : FormWindowState.Maximized;
    }

    private void DragHeader()
    {
        ReleaseCapture();
        SendMessage(Handle, 0xA1, (IntPtr)0x2, IntPtr.Zero);
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool ReleaseCapture();
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

    public void ApplySensitiveMask(bool hide)
    {
        HideSensitive = hide;
        _canvas.Invalidate();
    }

    /// <summary>Прокрутка содержимого (диагностика канала): top / bottom / число пикселей.</summary>
    public void ScrollSettings(string? position)
    {
        if (IsDisposed) return;
        if (InvokeRequired) { try { BeginInvoke(new Action<string?>(ScrollSettings), position); } catch { } return; }
        var max = Math.Max(0, _host.AutoScrollMinSize.Height - _host.ClientSize.Height);
        var y = max;
        var p = (position ?? "").Trim().ToLowerInvariant();
        if (p == "top") y = 0;
        else if (p == "bottom") y = max;
        else if (int.TryParse(p, out var pixels)) y = Math.Clamp(pixels, 0, max);
        _host.AutoScrollPosition = new Point(0, y);
        _canvas.Invalidate();
    }

    /// <summary>Подтянуть значения ползунков и перерисовать окно после изменения конфига извне.</summary>
    public void SyncFromConfig()
    {
        if (IsDisposed) return;
        if (InvokeRequired) { try { BeginInvoke(new Action(SyncFromConfig)); } catch { } return; }
        _syncing = true;
        try
        {
            _sliderFont.DoubleValue = ConfigStore.FontSize;
            _sliderZoom.DoubleValue = ConfigStore.Scale;
        }
        finally { _syncing = false; }
        ApplyVisuals();
    }

    private void OnFontSlider()
    {
        if (_syncing) return;
        var next = (int)Math.Clamp(Math.Round(_sliderFont.DoubleValue), 14, 32);
        if (Math.Abs(ConfigStore.FontSize - next) < 0.001) return;
        ConfigStore.FontSize = next;
        _main.ApplyDisplaySettings();
    }

    private void OnZoomSlider()
    {
        if (_syncing) return;
        var next = Math.Round(_sliderZoom.DoubleValue / 0.05) * 0.05;
        next = Math.Clamp(next, 0.8, 1.4);
        if (Math.Abs(ConfigStore.Scale - next) < 0.0001) return;
        ConfigStore.Scale = next;
        _main.ApplyDisplaySettings();
    }

    private void OnGlobalChanged()
    {
        if (IsDisposed) return;
        if (InvokeRequired) { try { BeginInvoke(new Action(OnGlobalChanged)); } catch { } return; }
        _syncing = true;
        try
        {
            _sliderFont.DoubleValue = ConfigStore.FontSize;
            _sliderZoom.DoubleValue = ConfigStore.Scale;
        }
        finally { _syncing = false; }
        ApplyVisuals();
    }

    private Font MakeFont(float px, FontStyle style = FontStyle.Regular) => UiFonts.Ui(px, style);
    private Font MakeMono(float px, FontStyle style = FontStyle.Regular) => UiFonts.Mono(px, style);

    private void ApplyVisuals()
    {
        if (IsDisposed) return;
        var t = ThemeManager.Current;
        S = (float)ConfigStore.UiScale;
        if (Math.Abs(_fittedScale - S) > 0.0001f)
        {
            if (WindowState != FormWindowState.Maximized)
            {
                ApplyWorkAreaFit(S);
                LayoutShell();
            }
            else _fittedScale = S;
        }
        BackColor = t.Col("bg", Color.WhiteSmoke);
        _host.BackColor = t.Col("bg", Color.WhiteSmoke);
        _canvas.BackColor = t.Col("bg", Color.WhiteSmoke);

        _fontHeader = MakeFont(24f, FontStyle.Bold);
        _fontTitle = MakeFont(22f, FontStyle.Bold);
        _fontCaption = MakeFont(16f, FontStyle.Bold);
        _fontMono = MakeMono(18f);
        _fontBadge = MakeMono(18f, FontStyle.Bold);
        _fontBody = MakeFont(18f);
        _fontStrong = MakeFont(18f, FontStyle.Bold);
        _fontSmall = MakeFont(18f);
        _fontHint = MakeFont(16f);
        _fontAbout = MakeFont(18f);
        _fontButton = MakeFont(18f, FontStyle.Bold);
        _fontCheck = MakeFont(18f);

        Text = L.T("settings.window_title");
        foreach (var b in new[] { _btnMin, _btnMax, _btnClose }) { b.Font = MakeFont(18f); b.RefreshLook(); }
        foreach (var b in new[] { _btnRu, _btnEn, _btnZh })
        {
            b.Font = MakeFont(16f, FontStyle.Bold);
            b.Selected = b.Label.Equals(L.Lang.ToUpperInvariant(), StringComparison.OrdinalIgnoreCase);
            b.RefreshLook();
        }
        _sliderFont.RefreshLook();
        _sliderZoom.RefreshLook();
        _btnCheckUpdate.Font = _fontButton;
        _btnCheckUpdate.Label = L.T("settings.check_update");
        _btnCheckUpdate.RefreshLook();

        _chkAuto.Label = L.T("settings.auto_start");
        _chkTray.Label = L.T("settings.minimize_tray");
        _chkMax.Label = L.T("settings.open_maximized");
        foreach (var c in new[] { _chkAuto, _chkTray, _chkMax }) { c.Font = _fontCheck; c.RefreshLook(); }

        _tip.SetToolTip(_btnMin, L.T("win.minimize"));
        _tip.SetToolTip(_btnMax, L.T("win.maximize"));
        _tip.SetToolTip(_btnClose, L.T("win.close"));
        _tip.SetToolTip(_btnCheckUpdate, L.T("settings.check_update_tip"));

        LayoutShell();
        LayoutContent();
        Invalidate();
    }

    private void LayoutShell()
    {
        var w = ClientSize.Width;
        var h = ClientSize.Height;
        _host.Bounds = new Rectangle(0, (int)HeaderH, Math.Max(1, w), Math.Max(1, h - (int)HeaderH));
        const int bw = 36, bh = 32, gap = 4, right = 8;
        var y = (int)((HeaderH - bh) / 2f);
        var x = w - right - bw;
        _btnClose.Bounds = new Rectangle(x, y, bw, bh); x -= bw + gap;
        _btnMax.Bounds = new Rectangle(x, y, bw, bh); x -= bw + gap;
        _btnMin.Bounds = new Rectangle(x, y, bw, bh);
    }

    private void LayoutContent()
    {
        if (_host.Width <= 0 || _host.Height <= 0) return;
        var vw = SystemInformation.VerticalScrollBarWidth;
        for (var pass = 0; pass < 4; pass++)
        {
            var viewportW = _host.ClientSize.Width;
            var viewportH = _host.ClientSize.Height;
            if (viewportW <= 8 || viewportH <= 8) return;
            var scrollbarShown = (_host.Width - viewportW) >= vw - 1;
            var scrollY = _host.AutoScrollPosition.Y;
            var h = ComputeLayout(viewportW);
            var canvasW = viewportW;
            if (h > viewportH && !scrollbarShown)
            {
                canvasW = Math.Max(240, viewportW - vw);
                h = ComputeLayout(canvasW);
            }
            _contentHeight = h;
            _canvas.Size = new Size(canvasW, h);
            _host.AutoScrollMinSize = new Size(0, h);
            if (h <= viewportH)
            {
                if (scrollY != 0) { try { _host.AutoScrollPosition = Point.Empty; } catch { } }
            }
            else if (scrollY != 0) { try { _host.AutoScrollPosition = new Point(0, Math.Abs(scrollY)); } catch { } }
            _host.PerformLayout();
            var nowW = _host.ClientSize.Width;
            var nowScrollbar = (_host.Width - nowW) >= vw - 1;
            if (nowW == viewportW && nowScrollbar == scrollbarShown) break;
        }
        _canvas.Invalidate();
    }

    /// <summary>Раскладка содержимого в координатах холста; возвращает полную высоту контента.</summary>
    private int ComputeLayout(int canvasW)
    {
        var t = ThemeManager.Current;
        var s = S;
        float margin = 18f * s, top = 14f * s, gap = 12f * s;
        float x = margin;
        float cardW = Math.Max(200f, canvasW - margin * 2);
        float y = top;
        float padX = 18f * s, padT = 12f * s, titleH = 28f * s;

        // ── Общие параметры ────────────────────────────────────────────────
        float gTitleY = y + padT;
        float yLang = gTitleY + titleH + 7f * s;
        float labelW = 0f;
        foreach (var lbl in new[]
                 {
                     L.T("settings.language"), L.T("settings.channel"), L.T("settings.config_file"), L.T("settings.store"),
                     L.T("settings.program_dir"), L.T("settings.target_dir"), L.T("settings.temp_dir")
                 })
        {
            labelW = Math.Max(labelW, TextRenderer.MeasureText(lbl, _fontCaption, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix).Width);
        }
        _pathLabelW = Math.Min(cardW * 0.42f, Math.Max(100f * s, labelW + 4f * s));
        float pillH = 38f * s, pillPad = 5f * s, bw = 42f * s, bh = 30f * s, bGap = 4f * s;
        float pillW = bw * 3 + bGap * 2 + pillPad * 2;
        _rLangPill = new RectangleF(x + padX + _pathLabelW + 14f * s, yLang, pillW, pillH);
        float bx = _rLangPill.X + pillPad;
        float by = yLang + (pillH - bh) / 2f;
        _btnRu.Bounds = Rectangle.Round(new RectangleF(bx, by, bw, bh));
        _btnEn.Bounds = Rectangle.Round(new RectangleF(bx + bw + bGap, by, bw, bh));
        _btnZh.Bounds = Rectangle.Round(new RectangleF(bx + (bw + bGap) * 2, by, bw, bh));

        _ySep1 = yLang + pillH + 9f * s;
        _pathsY = _ySep1 + 1f + 7f * s;
        _pathStep = 24f * s;
        const int pathCount = 6;
        _ySep2 = _pathsY + pathCount * _pathStep + 6f * s;
        float yUpdate = _ySep2 + 1f + 8f * s;
        float updH = 40f * s;
        // Ширина по фактической подписи: при крупном шрифте «Проверить обновление»
        // не должно обрезаться многоточием.
        float btnW = Math.Min(cardW * 0.42f, Math.Max(200f * s,
            TextRenderer.MeasureText(L.T("settings.check_update"), _fontButton, Size.Empty,
                TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix).Width + 40f * s));
        _btnCheckUpdate.Bounds = Rectangle.Round(new RectangleF(x + cardW - padX - btnW, yUpdate, btnW, updH));
        float statusW = Math.Max(60f, cardW - padX * 2 - btnW - 12f * s);
        _rUpdateLabel = new RectangleF(x + padX, yUpdate, statusW, 20f * s);
        _rUpdateStatus = new RectangleF(x + padX, yUpdate + 20f * s, statusW, 24f * s);
        float generalH = yUpdate + updH + padT - y;
        _rGeneral = new RectangleF(x, y, cardW, generalH);
        y += generalH + gap;

        // ── Отображение и Ярлык/трей (ряд как в SiaPLC-Flasher) ────────────
        float colGap = 12f * s;
        float colW = (cardW - colGap) / 2f;
        float dispX = x;
        float trayX = x + colW + colGap;
        float rowTop = y;
        float dTitleY = rowTop + padT;
        float capH = 22f * s, sliderH = 34f * s, hintH = 22f * s;
        float yFcap = dTitleY + titleH + 6f * s;
        float yFsl = yFcap + capH + 1f * s;
        float yFhint = yFsl + sliderH + 1f * s;
        float yZcap = yFhint + hintH + 7f * s;
        float yZsl = yZcap + capH + 1f * s;
        float yZhint = yZsl + sliderH + 1f * s;
        float yEff = yZhint + hintH + 5f * s;
        float effH = 24f * s;
        float dispH = yEff + effH + padT - rowTop;

        _rFontCaption = new RectangleF(dispX + padX, yFcap, colW - padX * 2, capH);
        _rFontSlider = new RectangleF(dispX + padX, yFsl, colW - padX * 2, sliderH);
        _rFontHint = new RectangleF(dispX + padX, yFhint, colW - padX * 2, hintH);
        _rZoomCaption = new RectangleF(dispX + padX, yZcap, colW - padX * 2, capH);
        _rZoomSlider = new RectangleF(dispX + padX, yZsl, colW - padX * 2, sliderH);
        _rZoomHint = new RectangleF(dispX + padX, yZhint, colW - padX * 2, hintH);
        _rEffective = new RectangleF(dispX + padX, yEff, colW - padX * 2, effH);
        _sliderFont.Bounds = Rectangle.Round(_rFontSlider);
        _sliderZoom.Bounds = Rectangle.Round(_rZoomSlider);

        float trTitleY = rowTop + padT;
        float ctrlX = trayX + padX, ctrlW = colW - padX * 2;
        float yChk = trTitleY + titleH + 8f * s;
        float chkH = 32f * s, chkGap = 4f * s;
        _chkAuto.Bounds = Rectangle.Round(new RectangleF(ctrlX, yChk, ctrlW, chkH));
        _chkTray.Bounds = Rectangle.Round(new RectangleF(ctrlX, yChk + chkH + chkGap, ctrlW, chkH));
        _chkMax.Bounds = Rectangle.Round(new RectangleF(ctrlX, yChk + (chkH + chkGap) * 2, ctrlW, chkH));
        float yTrayHint = yChk + chkH * 3 + chkGap * 2 + 7f * s;
        var hintSize = TextRenderer.MeasureText(L.T("settings.tray_hint"), _fontHint, new Size(Math.Max(40, (int)ctrlW), int.MaxValue),
            TextFormatFlags.WordBreak | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
        float trayHintH = Math.Max(_fontHint.Height, hintSize.Height);
        _rTrayHint = new RectangleF(ctrlX, yTrayHint, ctrlW, trayHintH + 2f);
        float trayH = yTrayHint + trayHintH + padT - rowTop;
        float rowH = Math.Max(dispH, trayH);
        _rDisplay = new RectangleF(dispX, rowTop, colW, rowH);
        _rTray = new RectangleF(trayX, rowTop, colW, rowH);
        y += rowH + gap;

        // ── О программе и разработчик ──────────────────────────────────────
        float aX = x, aTop = y;
        float aTitleY = aTop + padT;
        float headerY = aTitleY + titleH + 8f * s;
        float logoSize = 34f * s;
        float headerH = Math.Max(logoSize, 32f * s);
        _rLogoAbout = new RectangleF(aX + padX, headerY, logoSize, logoSize);
        var versionText = L.F("about.version_fmt", Upd.Version);
        var vSize = TextRenderer.MeasureText(versionText, _fontBadge, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
        float badgeW = vSize.Width + 20f * s;
        float badgeH = Math.Max(26f * s, vSize.Height + 8f * s);
        _rVersionBadge = new RectangleF(aX + cardW - padX - badgeW, headerY + (headerH - badgeH) / 2f, badgeW, badgeH);
        float yPurpose = headerY + headerH + 8f * s;
        int purW = Math.Max(80, (int)(cardW - padX * 2));
        var purSize = TextRenderer.MeasureText(L.T("settings.about_desc"), _fontSmall, new Size(purW, int.MaxValue),
            TextFormatFlags.WordBreak | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
        float purH = Math.Max(_fontSmall.Height, purSize.Height);
        _rPurpose = new RectangleF(aX + padX, yPurpose, purW, purH);
        float yFoot = yPurpose + purH + 8f * s;

        _footerRuns.Clear();
        var ink = t.Col("text", Color.Black);
        var accent = t.Col("accent", Color.SteelBlue);
        var parts = new (string Text, Color Color)[]
        {
            (L.T("about.brand"), ink),
            (L.T("about.site_label"), accent),
            (L.T("about.developer"), ink),
            (L.T("about.author_label"), accent),
            (L.T("about.license"), ink)
        };
        float startX = aX + padX, maxX = aX + cardW - padX;
        float rx = startX, ry = yFoot;
        float lineH = Math.Max(18f * s, _fontAbout.Height + 2f * s);
        float partGap = 4f * s;
        foreach (var part in parts)
        {
            var pw = TextRenderer.MeasureText(part.Text, _fontAbout, Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix).Width;
            if (rx > startX && rx + pw > maxX) { rx = startX; ry += lineH; }
            _footerRuns.Add((part.Text, _fontAbout, part.Color, rx, ry));
            rx += pw + partGap;
        }
        float footerH = Math.Max(lineH, ry + lineH - yFoot);
        float aboutH = yFoot + footerH + padT - aTop;
        _rAbout = new RectangleF(aX, aTop, cardW, Math.Max(120f * s, aboutH));
        y = aTop + _rAbout.Height + 14f * s;
        return (int)Math.Ceiling(y);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        var t = ThemeManager.Current;
        using (var bg = new SolidBrush(t.Col("bg", Color.WhiteSmoke))) g.FillRectangle(bg, ClientRectangle);
        using (var hb = new SolidBrush(t.Col("header", Color.White))) g.FillRectangle(hb, 0, 0, ClientSize.Width, HeaderH);
        using (var line = new Pen(t.Col("line", Color.Gray), 1f)) g.DrawLine(line, 0, HeaderH - 1f, ClientSize.Width, HeaderH - 1f);

        // Шапка как в SiaPLC-Flasher: логотип 28 px + заголовок «Настройки», справа кнопки окна.
        var icon = new RectangleF(16f, (HeaderH - 28f) / 2f, 28f, 28f);
        var radius = Math.Min(t.ButtonRadius, (int)(icon.Width / 3f));
        UiKit.FillRound(g, icon, radius, t.Col("accent_soft", Color.WhiteSmoke));
        UiKit.StrokeRound(g, icon, radius, t.Col("line", Color.Gray), 1f);
        var logo = MainForm.LogoImage;
        if (logo is not null)
        {
            using var clip = UiKit.RoundPath(RectangleF.Inflate(icon, -2f, -2f), Math.Max(0, radius - 2f));
            var oldClip = g.Clip;
            g.SetClip(clip, CombineMode.Intersect);
            var oldMode = g.InterpolationMode;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.DrawImage(logo, Rectangle.Round(RectangleF.Inflate(icon, -1f, -1f)));
            g.InterpolationMode = oldMode;
            g.Clip = oldClip;
        }
        UiKit.Text(g, L.T("settings.title"), _fontHeader, new Rectangle(54, 0, Math.Max(80, ClientSize.Width - 180), (int)HeaderH),
            t.Col("header_text", Color.Black), TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }

    private void CanvasOnPaint(object? sender, PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        var t = ThemeManager.Current;
        using (var bg = new SolidBrush(t.Col("bg", Color.WhiteSmoke))) g.FillRectangle(bg, _canvas.ClientRectangle);

        var s = S;
        var padX = 18f * s;
        var padT = 12f * s;
        var titleH = 22f * s;
        var ink = t.Col("text", Color.Black);
        var muted = t.Col("muted", Color.DimGray);
        var accent = t.Col("accent", Color.SteelBlue);
        var line = t.Col("line", Color.Gray);
        var panelAlt = t.Col("panel_alt", Color.WhiteSmoke);

        DrawCard(g, _rGeneral, t);
        DrawCard(g, _rDisplay, t);
        DrawCard(g, _rTray, t);
        DrawCard(g, _rAbout, t);

        // ── Общие параметры ────────────────────────────────────────────────
        UiKit.Text(g, L.T("settings.general"), _fontTitle, new RectangleF(_rGeneral.X + padX, _rGeneral.Y + padT, _rGeneral.Width - padX * 2, titleH).ToRect(), ink);
        UiKit.Text(g, L.T("settings.language"), _fontCaption, new RectangleF(_rGeneral.X + padX, _rLangPill.Y, _pathLabelW, _rLangPill.Height).ToRect(), muted,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        UiKit.FillRound(g, _rLangPill, t.ButtonRadius * s, panelAlt);
        UiKit.StrokeRound(g, _rLangPill, t.ButtonRadius * s, line, 1.5f * s);
        using (var pen = new Pen(line, 1f))
        {
            g.DrawLine(pen, _rGeneral.X + padX, _ySep1, _rGeneral.Right - padX, _ySep1);
            g.DrawLine(pen, _rGeneral.X + padX, _ySep2, _rGeneral.Right - padX, _ySep2);
        }

        var pipe = "\\\\.\\pipe\\" + UpdaterPipe.PipeName;
        var cfg = Path.Combine(AppContext.BaseDirectory, "config.json");
        var targetDir = string.IsNullOrWhiteSpace(Upd.A.Dir) ? AppContext.BaseDirectory : Upd.A.Dir;
        var rows = new (string Label, string Value, bool Mask)[]
        {
            (L.T("settings.channel"), pipe, false),
            (L.T("settings.config_file"), cfg, true),
            (L.T("settings.store"), Upd.A.Store, false),
            (L.T("settings.program_dir"), AppContext.BaseDirectory.TrimEnd('\\'), true),
            (L.T("settings.target_dir"), targetDir, true),
            (L.T("settings.temp_dir"), Upd.TempDir, true)
        };
        var labelW = _pathLabelW;
        for (var i = 0; i < rows.Length; i++)
        {
            var ry = _pathsY + i * _pathStep;
            var rx = _rGeneral.X + padX;
            var innerW = _rGeneral.Width - padX * 2;
            UiKit.Text(g, rows[i].Label, _fontCaption, new RectangleF(rx, ry, labelW, _pathStep).ToRect(), muted,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            var shown = rows[i].Mask && HideSensitive ? UiKit.MaskPath(rows[i].Value) : rows[i].Value;
            UiKit.Text(g, shown, _fontMono, new RectangleF(rx + labelW + 14f * s, ry, Math.Max(10f, innerW - labelW - 14f * s), _pathStep).ToRect(), ink,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.PathEllipsis | TextFormatFlags.NoPrefix);
        }

        // Строка обновления (как в Flasher): подпись + состояние, справа кнопка «Проверить обновление».
        UiKit.Text(g, L.T("settings.update"), _fontCaption, _rUpdateLabel.ToRect(), muted,
            TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        var selfText = _main.SelfUpdateStatusText;
        if (selfText.Length > 0)
            UiKit.Text(g, selfText, _fontSmall, _rUpdateStatus.ToRect(), ink,
                TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

        // ── Отображение: два горизонтальных ползунка ───────────────────────
        UiKit.Text(g, L.T("settings.display"), _fontTitle, new RectangleF(_rDisplay.X + padX, _rDisplay.Y + padT, _rDisplay.Width - padX * 2, titleH).ToRect(), ink);
        UiKit.Text(g, L.T("settings.font_size"), _fontCaption, _rFontCaption.ToRect(), muted,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        UiKit.Text(g, L.F("settings.px_fmt", ConfigStore.FontSize.ToString("0", System.Globalization.CultureInfo.InvariantCulture)), _fontMono, _rFontCaption.ToRect(), accent,
            TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        UiKit.Text(g, L.T("settings.font_size_hint"), _fontHint, _rFontHint.ToRect(), muted,
            TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

        UiKit.Text(g, L.T("settings.zoom"), _fontCaption, _rZoomCaption.ToRect(), muted,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        UiKit.Text(g, L.F("settings.percent_fmt", Math.Round(ConfigStore.Scale * 100).ToString("0", System.Globalization.CultureInfo.InvariantCulture)), _fontMono, _rZoomCaption.ToRect(), accent,
            TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        UiKit.Text(g, L.T("settings.zoom_hint"), _fontHint, _rZoomHint.ToRect(), muted,
            TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        UiKit.Text(g, L.F("settings.scale_effective_fmt", Math.Round(ConfigStore.UiScale * 100).ToString("0", System.Globalization.CultureInfo.InvariantCulture)), _fontStrong, _rEffective.ToRect(), ink,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

        // ── Ярлык и трей ───────────────────────────────────────────────────
        UiKit.Text(g, L.T("settings.tray"), _fontTitle, new RectangleF(_rTray.X + padX, _rTray.Y + padT, _rTray.Width - padX * 2, titleH).ToRect(), ink);
        UiKit.Text(g, L.T("settings.tray_hint"), _fontHint, _rTrayHint.ToRect(), muted,
            TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.WordBreak | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);

        // ── О программе и разработчик ──────────────────────────────────────
        UiKit.Text(g, L.T("settings.about"), _fontTitle, new RectangleF(_rAbout.X + padX, _rAbout.Y + padT, _rAbout.Width - padX * 2, titleH).ToRect(), ink);
        DrawLogo(g, _rLogoAbout, t);
        UiKit.Text(g, L.T("app.title"), MakeFont(17f, FontStyle.Bold), new RectangleF(_rLogoAbout.Right + 10f * s, _rLogoAbout.Y, Math.Max(60f, _rAbout.Right - _rLogoAbout.Right - 10f * s - (_rAbout.Right - _rVersionBadge.X) - 12f * s), _rLogoAbout.Height).ToRect(), ink,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        UiKit.FillRound(g, _rVersionBadge, t.ButtonRadius * s, panelAlt);
        UiKit.StrokeRound(g, _rVersionBadge, t.ButtonRadius * s, line, 1f * s);
        UiKit.Text(g, L.F("about.version_fmt", Upd.Version), _fontBadge, _rVersionBadge.ToRect(), accent,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);

        UiKit.Text(g, L.T("settings.about_desc"), _fontSmall, _rPurpose.ToRect(), ink,
            TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.WordBreak | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
        foreach (var run in _footerRuns)
        {
            UiKit.Text(g, run.Text, run.Font, new Rectangle((int)run.X, (int)run.Y, _canvas.Width, run.Font.Height + 4), run.Color,
                TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        }
    }

    private static void DrawLogo(Graphics g, RectangleF rect, UpdTheme t)
    {
        var radius = Math.Min(t.ButtonRadius, (int)(rect.Width / 3f));
        UiKit.FillRound(g, rect, radius, t.Col("accent_soft", Color.WhiteSmoke));
        UiKit.StrokeRound(g, rect, radius, t.Col("line", Color.Gray), 1f);
        var logo = MainForm.LogoImage;
        if (logo is null) return;
        using var clip = UiKit.RoundPath(RectangleF.Inflate(rect, -2f, -2f), Math.Max(0, radius - 2f));
        var old = g.Clip;
        g.SetClip(clip, CombineMode.Intersect);
        var oldMode = g.InterpolationMode;
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.DrawImage(logo, Rectangle.Round(RectangleF.Inflate(rect, -1f, -1f)));
        g.InterpolationMode = oldMode;
        g.Clip = old;
    }

    private void DrawCard(Graphics g, RectangleF r, UpdTheme t)
    {
        var radius = Math.Max(0f, (float)Math.Round(t.CardRadius * S, 1));
        UiKit.FillRound(g, r, radius, t.Col("panel", Color.White));
        UiKit.StrokeRound(g, r, radius, t.Col("line", Color.Gray), Math.Max(1f, t.CardBorder * S));
    }
}

internal static class RectangleFExtensions
{
    public static Rectangle ToRect(this RectangleF r) => new((int)Math.Round(r.X), (int)Math.Round(r.Y), Math.Max(1, (int)Math.Round(r.Width)), Math.Max(1, (int)Math.Round(r.Height)));
}
