/* MIT License · Copyright (c) 2026 Elena Me, SiaGlobe, SiaPLC. Source: https://siaplc.ru · Part of SIA GLOBE Ecosystem. · MANIFEST-CODE-MIT */
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace SiaUpdater;

/// <summary>
/// SiaUpdater в оформлении SiaPLC-Flasher: кастомная шапка, карточки, темы и языки из JSON,
/// собственное окно настроек без вкладок и локальный именованный канал \\.\pipe\sia.updater.
/// </summary>
public sealed class MainForm : Form
{
    private static Image? _logo;
    public static Image? LogoImage => _logo;

    private readonly ThemedButton _btnRu = new();
    private readonly ThemedButton _btnEn = new();
    private readonly ThemedButton _btnZh = new();
    private readonly Dictionary<string, ThemedButton> _themeButtons = new(StringComparer.OrdinalIgnoreCase);
    private readonly ThemedButton _btnEye = new();
    private readonly ThemedButton _btnGear = new();
    private readonly ThemedButton _btnMin = new();
    private readonly ThemedButton _btnMax = new();
    private readonly ThemedButton _btnClose = new();
    private readonly ThemedButton _btnUpdate = new();
    private readonly ThemedButton _btnGitHub = new();
    private readonly ThemedButton _btnCancel = new();
    private readonly ThemedButton _btnSaveStore = new();
    private readonly ThemedButton _btnSaveGitHub = new();
    private readonly ThemedButton _btnDotnet = new();
    private readonly ThemedButton _btnCloseWindow = new();
    private readonly ThemedButton _btnUpdateAll = new();
    private readonly ThemedSlider _slider = new() { Minimum = 1, Maximum = 1000, Step = 1 };
    private readonly ThemedButton _btnCheckSpace = new();
    private readonly ThemedButton _btnFixAll = new();
    private readonly ThemedButton _btnKey = new();
    private readonly ThemedTextBox _keyBox = new();
    private readonly ToolTip _tip = new() { ShowAlways = true };
    private readonly UpdaterPipe _pipe;
    private SettingsForm? _settings;
    private NotifyIcon? _trayIcon;
    private bool _exiting;

    private bool _running;
    private bool _fixing;
    private bool _savingArchive;
    private bool _selfOnly;
    private bool _massUpdateOpen;
    private bool _resolving;
    private bool _hideSensitive = true;
    private bool _faultStatus;
    private bool _spaceFault;
    private bool _planFault;
    private bool _sourceChosenByUser;
    private bool _mismatchAlertShown;
    private bool _mismatchAlertPending;
    private bool _githubLookupDone;
    private bool _storeLookupDone;
    private bool _storeNewer;
    private float _progressAnchorY;
    private CancellationTokenSource? _runCts;
    private int _selfProgress;
    private int _progress;
    private int _fileProgress;
    private int _spaceGb = 100;
    private long _spaceOkUntil;
    private long _diskMsgUntil;
    private bool _diskMsgError;
    private readonly int[] _steps = new int[Updater.StepCount];
    private string _selfStateKey = "self.checking";
    private object?[] _selfStateArgs = Array.Empty<object?>();
    private bool _showSelfCaption = true;
    private string _statusKey = "";
    private string _statusRaw = "";
    private object?[] _statusArgs = Array.Empty<object?>();
    private string _actionKey = "";
    private string _actionRaw = "";
    private object?[] _actionArgs = Array.Empty<object?>();
    private string _planKey = "";
    private string _planRaw = "";
    private object?[] _planArgs = Array.Empty<object?>();
    private string _noteKey = "";
    private object?[] _noteArgs = Array.Empty<object?>();
    private string _diskMsgKey = "";
    private object?[] _diskMsgArgs = Array.Empty<object?>();
    private string _sourceFolder = "";
    private string _availableVersion = "";
    private string _availableBuilt = "";

    private float K = 1f;
    private float _fittedK = -1f;
    private float _headerH = 64f;
    private float _footerH = 34f;
    private RectangleF _headerRect, _leftTop, _leftDisk, _rightCard, _footerRect;
    private RectangleF _rSelfBar, _rSelfState, _rSelfCaption;
    private RectangleF _rDiskValue, _rDiskFreeBar, _rDiskFreeText, _rDiskHint, _rDiskCheck, _rDiskOk;
    private RectangleF _rFontValue = RectangleF.Empty, _rScaleValue = RectangleF.Empty;

    public MainForm()
    {
        LoadLogo();
        _pipe = new UpdaterPipe(HandlePipe);
        _pipe.StateChanged += () => Ui(Invalidate);
        _keyBox.Visible = true;

        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.None;
        DoubleBuffered = true;
        KeyPreview = true;
        MinimumSize = new Size(1180, 820);
        Text = L.T("app.title");
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);

        BuildControls();
        _spaceGb = Math.Clamp((int)Math.Round(DiskSpace.MinFreeSpaceMb / 1024.0), 1, 1000);
        _slider.Value = _spaceGb;

        Log.Write("цель: " + (string.IsNullOrWhiteSpace(Upd.A.Name) ? Upd.A.Id : Upd.A.Name)
                  + " — " + CurrentLine().Replace("Текущая версия ", "версия ") + " · магазин: " + Upd.A.Store);

        if (Upd.Manual && string.Equals(Upd.A.Id, "SiaUpdater", StringComparison.OrdinalIgnoreCase))
        {
            _selfOnly = true;
            _progress = 100;
            _selfProgress = 0;
            _selfStateKey = "self.checking";
            _selfStateArgs = Array.Empty<object?>();
            _statusKey = "upd.done";
            _planKey = "";
            _planRaw = "";
            RefreshActionButtons();
        }

        ApplyDisplaySettings(initial: true);

        Shown += async (_, _) =>
        {
            _pipe.Start();
            if (ConfigStore.OpenMaximized) WindowState = FormWindowState.Maximized;
            WarnIfLowSpace();
            _ = RunSelfUpdateAsync();
            // GitHub — основной канал. Сначала узнаём его релиз (короткий таймаут),
            // и только если там ничего новее нет или он недоступен, читаем Sia Store.
            if (!_selfOnly) await ResolveGitHubAsync();
            if (!_selfOnly) await ResolveAsync();
        };
        Resize += (_, _) =>
        {
            if (WindowState == FormWindowState.Normal && Math.Abs(_fittedK - K) > 0.001f) FitMainWindow(K);
            LayoutAll(); Invalidate();
        };
        MouseDown += (_, e) => { if (e.Button == MouseButtons.Left && e.Y <= _headerH) DragWindow(); };
        KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape && _running == false) CloseAction(); };
        FormClosing += OnFormClosing;
        FormClosed += (_, _) => { L.Changed -= OnGlobalChanged; ThemeManager.Changed -= OnGlobalChanged; _pipe.Dispose(); try { _trayIcon?.Dispose(); } catch { } };
        L.Changed += OnGlobalChanged;
        ThemeManager.Changed += OnGlobalChanged;
    }

    public bool HideSensitive => _hideSensitive;

    private static void LoadLogo()
    {
        if (_logo is not null) return;
        try
        {
            var path = Path.Combine(AppContext.BaseDirectory, "Assets", "logo.png");
            if (File.Exists(path)) { _logo = Image.FromFile(path); return; }
            var asm = typeof(MainForm).Assembly;
            var name = Array.Find(asm.GetManifestResourceNames(), n => n.EndsWith("logo.png", StringComparison.OrdinalIgnoreCase));
            if (name is not null)
            {
                using var s = asm.GetManifestResourceStream(name);
                if (s is not null) _logo = Image.FromStream(s);
            }
        }
        catch (Exception ex) { Log.Write("логотип: " + ex.Message); }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool ReleaseCapture();
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

    private void DragWindow()
    {
        ReleaseCapture();
        SendMessage(Handle, 0xA1, (IntPtr)0x2, IntPtr.Zero);
    }

    private void BuildControls()
    {
        _btnRu.Kind = ButtonKind.Segment; _btnRu.Label = "RU";
        _btnEn.Kind = ButtonKind.Segment; _btnEn.Label = "EN";
        _btnZh.Kind = ButtonKind.Segment; _btnZh.Label = "ZH";
        _btnRu.Click += (_, _) => SetLanguage("ru");
        _btnEn.Click += (_, _) => SetLanguage("en");
        _btnZh.Click += (_, _) => SetLanguage("zh");

        foreach (var th in ThemeManager.Themes)
        {
            var b = new ThemedButton { Kind = ButtonKind.Segment, Label = th.DisplayName };
            var id = th.Id;
            b.Click += (_, _) => SetTheme(id);
            _themeButtons[id] = b;
        }

        _btnEye.Kind = ButtonKind.Ghost; _btnEye.IconKind = "eyeoff";
        _btnGear.Kind = ButtonKind.Ghost; _btnGear.IconKind = "gear";
        _btnMin.Kind = ButtonKind.Ghost; _btnMin.IconKind = "min";
        _btnMax.Kind = ButtonKind.Ghost; _btnMax.IconKind = "max";
        _btnClose.Kind = ButtonKind.Ghost; _btnClose.IconKind = "close";
        _btnEye.Click += (_, _) => ApplySensitive(!_hideSensitive);
        _btnGear.Click += (_, _) => OpenSettings();
        _btnMin.Click += (_, _) => WindowState = FormWindowState.Minimized;
        _btnMax.Click += (_, _) => WindowState = WindowState == FormWindowState.Maximized ? FormWindowState.Normal : FormWindowState.Maximized;
        _btnClose.Click += (_, _) => CloseAction();

        _btnGitHub.Kind = ButtonKind.Primary;
        _btnUpdate.Kind = ButtonKind.Alternative;
        _btnGitHub.Visible = true;
        _btnGitHub.Enabled = false;
        _btnUpdate.Enabled = false;
        _btnCancel.Kind = ButtonKind.Secondary;
        _btnCancel.Enabled = false;
        _btnSaveStore.Kind = ButtonKind.Secondary;
        _btnSaveGitHub.Kind = ButtonKind.Secondary;
        _btnSaveStore.Enabled = false;
        _btnSaveGitHub.Enabled = false;
        _btnDotnet.Kind = ButtonKind.Secondary;
        _btnCloseWindow.Kind = ButtonKind.Secondary;
        _btnUpdateAll.Kind = ButtonKind.Primary;
        // Кнопка всегда на месте. Меняется только доступность, не видимость.
        _btnUpdateAll.Visible = true;
        _btnUpdateAll.Enabled = false;
        _btnUpdateAll.Click += (_, _) => OpenUpdateAll();
        _btnUpdate.Click += async (_, _) => await StartAsync(fromGitHub: false);
        _btnGitHub.Click += async (_, _) => await StartAsync(fromGitHub: true);
        _btnCancel.Click += (_, _) => CancelCurrentRun();
        _btnSaveStore.Click += async (_, _) => await SaveArchiveAsync(fromGitHub: false);
        _btnSaveGitHub.Click += async (_, _) => await SaveArchiveAsync(fromGitHub: true);
        _btnDotnet.Click += async (_, _) => await InstallDotnetAsync();
        _btnCloseWindow.Click += (_, _) => CloseAction();

        _slider.ValueChanged += (_, _) =>
        {
            _spaceGb = _slider.Value;
            _diskMsgUntil = 0;
            _spaceOkUntil = 0;
            Invalidate();
        };
        _slider.ValueCommitted += (_, _) => SaveSpaceThreshold();
        _btnCheckSpace.Kind = ButtonKind.Secondary;
        _btnCheckSpace.Click += (_, _) => CheckFreeSpace();
        _btnFixAll.Kind = ButtonKind.Secondary;
        _btnFixAll.Click += async (_, _) => await PickFolderAndFixAllAsync();

        _btnKey.Kind = ButtonKind.Secondary;
        _btnKey.Click += async (_, _) => await SaveAccessKeyAsync();
        _keyBox.Input.KeyDown += async (_, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; await SaveAccessKeyAsync(); } };

        foreach (Control c in new Control[] { _btnRu, _btnEn, _btnZh })
            Controls.Add(c);
        foreach (var b in _themeButtons.Values) Controls.Add(b);
        foreach (Control c in new Control[] { _btnEye, _btnGear, _btnMin, _btnMax, _btnClose, _btnFixAll, _btnGitHub, _btnUpdate, _btnCancel, _btnSaveStore, _btnSaveGitHub, _btnDotnet, _btnCloseWindow, _btnUpdateAll, _btnCheckSpace, _btnKey, _slider })
            Controls.Add(c);
        Controls.Add(_keyBox);
    }

    private void OnGlobalChanged()
    {
        if (IsDisposed) return;
        if (InvokeRequired) { try { BeginInvoke(new Action(OnGlobalChanged)); } catch { } return; }
        ApplyDisplaySettings(initial: false);
    }

    public void ApplyDisplaySettings(bool initial = false)
    {
        ApplyTextsAndFonts();
        if (initial)
        {
            var k = (float)ConfigStore.UiScale;
            FitMainWindow(k);
            if (ConfigStore.OpenMaximized) WindowState = FormWindowState.Maximized;
        }
        else if (WindowState == FormWindowState.Normal && Math.Abs(_fittedK - K) > 0.001f)
            FitMainWindow(K);
        LayoutAll();
        Invalidate();
        _settings?.SyncFromConfig();
    }

    /// <summary>
    /// Подогнать окно под новый UiScale (ползунок шрифта/масштаба). Если проектная
    /// высота больше экрана, окно занимает экран целиком, а не центрируется за его
    /// пределами. При возврате из максимизированного вида Resize докладывает размер.
    /// </summary>
    private void FitMainWindow(float k)
    {
        _fittedK = k;
        var screen = Screen.PrimaryScreen?.Bounds ?? new Rectangle(0, 0, 1920, 1080);
        var wa = Screen.PrimaryScreen?.WorkingArea ?? screen;
        var targetW = Math.Min((int)Math.Round(1240f * k), screen.Width);
        var targetH = Math.Min((int)Math.Round(820f * k), screen.Height);
        MinimumSize = new Size(Math.Min((int)Math.Round(1180f * k), targetW),
            Math.Min((int)Math.Round(820f * k), targetH));
        ClientSize = new Size(targetW, targetH);
        if (WindowState != FormWindowState.Normal) return;
        if (targetW <= wa.Width && targetH <= wa.Height)
            Location = new Point(wa.X + (wa.Width - targetW) / 2, wa.Y + (wa.Height - targetH) / 2);
        else
            Location = new Point(Math.Max(screen.X, screen.X + (screen.Width - targetW) / 2),
                Math.Max(screen.Y, screen.Y + (screen.Height - targetH) / 2));
    }

    private ThemedButton[] Segments => new[] { _btnRu, _btnEn, _btnZh };

    private void ApplyTextsAndFonts()
    {
        var t = ThemeManager.Current;
        // Единый масштаб окна от FontSize/20 × Zoom: шрифты и геометрия растут вместе.
        K = (float)ConfigStore.UiScale;
        BackColor = t.Col("bg", Color.WhiteSmoke);
        Text = L.T("app.title");
        var ui = UiFonts.Ui(18);
        var seg = UiFonts.Ui(16);
        var buttonFont = UiFonts.Ui(18);
        var primaryFont = UiFonts.Ui(18, FontStyle.Bold);

        foreach (var b in Segments)
        {
            b.Font = seg;
            b.Selected = b.Label.Equals(L.Lang.ToUpperInvariant(), StringComparison.OrdinalIgnoreCase);
            b.RefreshLook();
        }
        foreach (var kv in _themeButtons)
        {
            kv.Value.Font = seg;
            kv.Value.Selected = kv.Key.Equals(t.Id, StringComparison.OrdinalIgnoreCase);
            kv.Value.RefreshLook();
        }
        foreach (var b in new[] { _btnEye, _btnGear, _btnMin, _btnMax, _btnClose }) { b.Font = ui; b.RefreshLook(); }
        _btnUpdate.Font = primaryFont; _btnUpdate.Label = L.T("buttons.update"); _btnUpdate.RefreshLook();
        _btnGitHub.Font = primaryFont; _btnGitHub.Label = L.T("buttons.github"); _btnGitHub.RefreshLook();
        _btnCancel.Font = buttonFont; _btnCancel.Label = L.T("buttons.cancel"); _btnCancel.RefreshLook();
        _btnSaveStore.Font = buttonFont; _btnSaveStore.Label = L.T("buttons.save_store"); _btnSaveStore.RefreshLook();
        _btnSaveGitHub.Font = buttonFont; _btnSaveGitHub.Label = L.T("buttons.save_github"); _btnSaveGitHub.RefreshLook();
        _btnDotnet.Font = buttonFont; _btnDotnet.Label = L.T("buttons.dotnet"); _btnDotnet.RefreshLook();
        _btnCloseWindow.Font = buttonFont; _btnCloseWindow.Label = L.T("buttons.close"); _btnCloseWindow.RefreshLook();
        _btnUpdateAll.Font = UiFonts.Ui(18, FontStyle.Bold); _btnUpdateAll.Label = L.T("buttons.update_all"); _btnUpdateAll.RefreshLook();
        _slider.RefreshLook();
        _btnCheckSpace.Font = buttonFont; _btnCheckSpace.Label = L.T("disk.check"); _btnCheckSpace.RefreshLook();
        _btnFixAll.Font = buttonFont; _btnFixAll.Label = L.T("buttons.fix_all"); _btnFixAll.RefreshLook();
        _btnKey.Font = buttonFont; _btnKey.Label = L.T("key.save"); _btnKey.RefreshLook();
        _keyBox.ApplyTheme(ui);
        _keyBox.Secret = _hideSensitive;
        _keyBox.Placeholder = _hideSensitive ? L.T("key.masked") : L.T("key.placeholder");
        _btnEye.IconKind = _hideSensitive ? "eyeoff" : "eye";
        _tip.SetToolTip(_btnEye, _hideSensitive ? L.T("header.mask_show") : L.T("header.mask_hide"));
        _tip.SetToolTip(_btnGear, L.T("header.settings"));
        _tip.SetToolTip(_btnFixAll, L.T("buttons.fix_all_tip"));
        _tip.SetToolTip(_btnUpdateAll, L.T("updateall.tip"));
        _tip.SetToolTip(_btnMin, L.T("win.minimize"));
        _tip.SetToolTip(_btnMax, L.T("win.maximize"));
        _tip.SetToolTip(_btnClose, L.T("win.close"));
        _tip.SetToolTip(_keyBox, L.T("key.label"));
        UpdateGitHubTip();
        _tip.SetToolTip(_btnCancel, L.T("buttons.cancel_tip"));
        _tip.SetToolTip(_btnUpdate, L.T("buttons.update_tip"));
        _tip.SetToolTip(_btnSaveStore, L.T("buttons.save_store_tip"));
        _tip.SetToolTip(_btnSaveGitHub, L.T("buttons.save_github_tip"));
    }

    private void UpdateGitHubTip()
    {
        _tip.SetToolTip(_btnGitHub, Upd.GitHubOffer is not null
            ? L.F("github.tooltip", Upd.GitHubOffer.Version, Upd.GitHubOffer.FileName)
            : L.T(_githubLookupDone ? "github.unavailable_tip" : "github.checking_tip"));
    }

    private void LayoutAll()
    {
        if (ClientSize.Width <= 0) return;
        K = (float)ConfigStore.UiScale;
        var k = K;
        var w = ClientSize.Width;
        var h = ClientSize.Height;
        _headerH = 64f * k;
        _footerH = 34f * k;
        _headerRect = new RectangleF(0, 0, w, _headerH);
        _footerRect = new RectangleF(0, h - _footerH, w, _footerH);

        // Caption-кнопки лежат ВНУТРИ внешней рамки, с отступом от контура.
        // Hover меняет только фон внутри кнопки и не перекрывает тематическую рамку.
        // Служебные иконки (обновление/настройки/приватность) — отдельно левее группы.
        var ib = 34f * k;
        var ig = 6f * k;
        var captionW = 46f * k;
        var frameInset = 7f;
        var captionH = Math.Max(24f, _headerH - frameInset * 2f);
        var captionY = (_headerH - captionH) / 2f;
        var rx = w - frameInset - captionW;
        _btnClose.Bounds = Rectangle.Round(new RectangleF(rx, captionY, captionW, captionH)); rx -= captionW;
        _btnMax.Bounds = Rectangle.Round(new RectangleF(rx, captionY, captionW, captionH)); rx -= captionW;
        _btnMin.Bounds = Rectangle.Round(new RectangleF(rx, captionY, captionW, captionH));
        // Служебные кнопки целиком левее caption-group, не заходят на кнопку «Свернуть».
        var actionRight = rx - 12f * k;
        var iy = (_headerH - ib) / 2f;
        _btnGear.Bounds = Rectangle.Round(new RectangleF(actionRight - ib, iy, ib, ib));
        _btnEye.Bounds = Rectangle.Round(new RectangleF(actionRight - ib * 2f - ig, iy, ib, ib));

        // Центр шапки: языки → разделитель → темы.
        var segW = 42f * k;
        var segH = 30f * k;
        var segY = (_headerH - segH) / 2f;
        var gapS = 4f * k;
        var totalThemes = 0f;
        foreach (var b in _themeButtons.Values)
        {
            b.Font = UiFonts.Ui(16);
            var tw = Math.Max(70f * k, TextRenderer.MeasureText(b.Label, b.Font, Size.Empty, TextFormatFlags.NoPadding).Width + 26f * k);
            b.Tag = tw;
            totalThemes += tw + 6f * k;
        }
        totalThemes = Math.Max(0, totalThemes - 6f * k);
        var sepW = 20f * k;
        var total = segW * 3 + gapS * 2 + sepW + totalThemes;
        var cx = Math.Max(18f * k + 42f * k + 10f * k + 190f * k, (w - total) / 2f);
        _btnRu.Bounds = Rectangle.Round(new RectangleF(cx, segY, segW, segH)); cx += segW + gapS;
        _btnEn.Bounds = Rectangle.Round(new RectangleF(cx, segY, segW, segH)); cx += segW + gapS;
        _btnZh.Bounds = Rectangle.Round(new RectangleF(cx, segY, segW, segH)); cx += segW + segW - (segW + gapS) + gapS;
        cx += sepW;
        foreach (var id in new[] { "luma-1", "vectra-9", "kiber-7" })
        {
            if (!_themeButtons.TryGetValue(id, out var b) || b.Tag is not float tw) continue;
            b.Bounds = Rectangle.Round(new RectangleF(cx, segY, tw, segH));
            cx += tw + 6f * k;
        }
        // Кнопка «Всё и сразу» — в шапке слева от глаза/шестерёнки. Ширина по подписи,
        // чтобы она оставалась читаемой на всех трёх языках и не наезжала на темы.
        var themesRight = cx;
        var fixH = 32f * k;
        var fixW = Math.Max(148f * k, TextRenderer.MeasureText(_btnFixAll.Label, _btnFixAll.Font, Size.Empty, TextFormatFlags.NoPadding).Width + 30f * k);
        var fixX = _btnEye.Left - 10f * k - fixW;
        if (fixX < themesRight + 14f * k)
        {
            fixX = themesRight + 14f * k;
            fixW = Math.Max(1f, _btnEye.Left - 10f * k - fixX);
        }
        _btnFixAll.Bounds = Rectangle.Round(new RectangleF(fixX, (_headerH - fixH) / 2f, fixW, fixH));

        // Рабочая область: две колонки на всю высоту.
        var m = 18f * k;
        var top = _headerH + 14f * k;
        var bottom = h - _footerH - 12f * k;
        var gap = 14f * k;
        var leftW = Math.Min(370f * k, Math.Max(310f * k, (w - 2 * m - gap) * 0.30f));
        var leftTopH = 268f * k;
        _leftTop = new RectangleF(m, top, leftW, leftTopH);
        _leftDisk = new RectangleF(m, _leftTop.Bottom + gap, leftW, Math.Max(120f * k, bottom - (_leftTop.Bottom + gap)));
        var rightX = m + leftW + gap;
        _rightCard = new RectangleF(rightX, top, Math.Max(300f * k, w - m - rightX), bottom - top);

        var pad = 18f * k;
        _rSelfBar = new RectangleF(_leftTop.X + pad, _leftTop.Y + 86f * k, _leftTop.Width - pad * 2, 14f * k);
        _rSelfState = new RectangleF(_leftTop.X + pad, _leftTop.Y + 114f * k, _leftTop.Width - pad * 2, Math.Max(36f * k, _leftTop.Height - 114f * k - 62f * k));
        _rSelfCaption = new RectangleF(_leftTop.X + pad, _leftTop.Bottom - 54f * k, _leftTop.Width - pad * 2, 44f * k);
        PlaceSelfAction();

        var dPad = 18f * k;
        var dInnerX = _leftDisk.X + dPad;
        var dInnerW = _leftDisk.Width - dPad * 2;
        _rDiskValue = new RectangleF(dInnerX, _leftDisk.Y + 78f * k, dInnerW, 50f * k);
        _slider.Bounds = Rectangle.Round(new RectangleF(dInnerX, _leftDisk.Y + 132f * k, dInnerW, 34f * k));
        _rDiskFreeBar = new RectangleF(dInnerX, _leftDisk.Y + 180f * k, dInnerW, 12f * k);
        _rDiskFreeText = new RectangleF(dInnerX, _leftDisk.Y + 198f * k, dInnerW, 20f * k);
        _rDiskCheck = new RectangleF(dInnerX, _leftDisk.Bottom - 20f * k - 38f * k, Math.Min(176f * k, dInnerW * 0.6f), 38f * k);
        _btnCheckSpace.Bounds = Rectangle.Round(_rDiskCheck);
        _rDiskOk = new RectangleF(_rDiskCheck.Right + 8f * k, _rDiskCheck.Y, Math.Max(20f, dInnerW - _rDiskCheck.Width - 8f * k), _rDiskCheck.Height);
        _rDiskHint = new RectangleF(dInnerX, _rDiskCheck.Y - 58f * k, dInnerW, 46f * k);

        // Правая карточка: поле ключа и кнопки действий.
        var rPad = 22f * k;
        var contentX = _rightCard.X + rPad;
        var contentW = _rightCard.Width - rPad * 2;
        var btnKeyW = 136f * k;
        var keyH = 38f * k;
        var keyY = _rightCard.Y + 212f * k;
        _keyBox.Bounds = Rectangle.Round(new RectangleF(contentX, keyY, Math.Max(80f, contentW - btnKeyW - 10f * k), keyH));
        _btnKey.Bounds = Rectangle.Round(new RectangleF(_rightCard.Right - rPad - btnKeyW, keyY, btnKeyW, keyH));

        // GitHub — первым слева и основным акцентом; SiaPLC — второй путь; рядом «Остановить».
        // Утилиты (сохранить архив, .NET, закрыть) — строкой выше, чтобы подписи не сжимались.
        var bgap = 8f * k;
        var rowGap = 10f * k;
        var primaryH = 44f * k;
        var secondaryH = 38f * k;
        var primaryY = _rightCard.Bottom - 22f * k - primaryH;
        var secondaryY = primaryY - rowGap - secondaryH;
        var rowAvail = Math.Max(240f, contentW - bgap * 2f);
        // GitHub-кнопка всегда на месте: недоступность показываем Enabled=false, а не скрытием.
        // Ширины считаем от реальных подписей: «Обновить с SiaPLC» длиннее прежнего «Обновить».
        var minG = TextRenderer.MeasureText(_btnGitHub.Label, _btnGitHub.Font, Size.Empty, TextFormatFlags.NoPadding).Width + 8f;
        var minU = TextRenderer.MeasureText(_btnUpdate.Label, _btnUpdate.Font, Size.Empty, TextFormatFlags.NoPadding).Width + 8f;
        var minStop = TextRenderer.MeasureText(_btnCancel.Label, _btnCancel.Font, Size.Empty, TextFormatFlags.NoPadding).Width + 8f;
        var sumMin = minG + minU + minStop;
        var extra = Math.Max(0f, rowAvail - sumMin);
        var wG = minG + extra * 0.4f;
        var wU = minU + extra * 0.4f;
        var wStop = Math.Max(minStop, rowAvail - wG - wU);
        _btnGitHub.Bounds = Rectangle.Round(new RectangleF(contentX, primaryY, wG, primaryH));
        _btnUpdate.Bounds = Rectangle.Round(new RectangleF(contentX + wG + bgap, primaryY, wU, primaryH));
        _btnCancel.Bounds = Rectangle.Round(new RectangleF(contentX + wG + wU + bgap * 2f, primaryY, wStop, primaryH));
        // Два отдельных сохранения (магазин и GitHub) живут в одной строке с .NET и «Закрыть».
        // Ширина считается от реальных подписей: ни одна команда не прячется и не обрезается.
        var secGap = 8f * k;
        var secAvail = Math.Max(240f, contentW - secGap * 3f);
        var secButtons = new[] { _btnSaveStore, _btnSaveGitHub, _btnDotnet, _btnCloseWindow };
        var secWanted = secButtons.Select(b =>
            Math.Max(70f * k, TextRenderer.MeasureText(b.Label, b.Font, Size.Empty, TextFormatFlags.NoPadding).Width + 24f * k)).ToArray();
        var secSum = secWanted.Sum();
        var secExtra = Math.Max(0f, secAvail - secSum);
        var secX = contentX;
        for (var i = 0; i < secButtons.Length; i++)
        {
            var wanted = secSum > secAvail ? secAvail * secWanted[i] / secSum : secWanted[i] + secExtra / secButtons.Length;
            secButtons[i].Bounds = Rectangle.Round(new RectangleF(secX, secondaryY, Math.Max(1f, wanted), secondaryH));
            secX += wanted + secGap;
        }
        _progressAnchorY = secondaryY;
    }

    /// <summary>
    /// Кнопка «Обновить везде» идёт под фактическим текстом состояния. При крупном
    /// шрифте статус может занять две-три строки: кнопка не наезжает на него, а
    /// поясняющая подпись внизу карточки уступает место, если строк стало больше.
    /// </summary>
    private void PlaceSelfAction()
    {
        if (_rSelfState.Width <= 1 || _rSelfState.Height <= 1) return;
        var k = K;
        var state = _selfStateKey.Length > 0 ? L.F(_selfStateKey, _selfStateArgs) : "";
        var stateFont = UiFonts.Ui(18);
        var stateH = TextRenderer.MeasureText(state, stateFont,
            new Size(Math.Max(1, (int)Math.Floor(_rSelfState.Width)), int.MaxValue),
            TextFormatFlags.WordBreak | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix).Height;
        var buttonH = 40f * k;
        var top = _rSelfState.Y + Math.Max(40f * k, stateH + 6f * k);
        _btnUpdateAll.Bounds = Rectangle.Round(new RectangleF(_rSelfState.X, top,
            Math.Min(_rSelfState.Width, 260f * k), buttonH));
        _showSelfCaption = top + buttonH + 2f * k <= _rSelfCaption.Y;
    }

    // ── рисование окна ──────────────────────────────────────────────────────

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        var t = ThemeManager.Current;
        using (var br = new SolidBrush(t.Col("bg", Color.WhiteSmoke))) g.FillRectangle(br, ClientRectangle);
        DrawHeader(g, t);
        DrawLeftSelf(g, t);
        DrawDiskCard(g, t);
        DrawRightCard(g, t);
        DrawFooter(g, t);
        DrawWindowFrame(g, t);
    }

    /// <summary>Тонкая заметная тематическая рамка по периметру: окно не сливается с фоном рабочего стола.</summary>
    private void DrawWindowFrame(Graphics g, UpdTheme t)
    {
        var accent = t.Col("accent", Color.SteelBlue);
        var outer = new RectangleF(1.4f, 1.4f, Math.Max(0, ClientSize.Width - 2.8f), Math.Max(0, ClientSize.Height - 2.8f));
        // directive_main_form_no_rounding: главная форма всегда прямоугольная.
        // Скругления остаются у внутренних карточек и кнопок, но не у внешнего контура.
        UiKit.StrokeRound(g, outer, 0f, accent, 1.5f);
    }

    // Рамка окна рисуется вручную, а не системная: для штатного изменения размера
    // WinForms-окну с FormBorderStyle=None нужно само сообщить Windows зону ресайза.
    private const int WmNcHitTest = 0x0084;
    private const int HtLeft = 10, HtRight = 11, HtTop = 12, HtTopLeft = 13;
    private const int HtTopRight = 14, HtBottom = 15, HtBottomLeft = 16, HtBottomRight = 17;

    protected override void WndProc(ref Message m)
    {
        base.WndProc(ref m);
        if (m.Msg != WmNcHitTest || WindowState != FormWindowState.Normal)
        {
            return;
        }

        long lp = m.LParam.ToInt64();
        int x = unchecked((short)(lp & 0xFFFF));
        int y = unchecked((short)((lp >> 16) & 0xFFFF));
        Point p = PointToClient(new Point(x, y));
        int grip = 8;
        bool left = p.X >= 0 && p.X < grip;
        bool right = p.X <= ClientSize.Width && p.X >= ClientSize.Width - grip;
        bool top = p.Y >= 0 && p.Y < grip;
        bool bottom = p.Y <= ClientSize.Height && p.Y >= ClientSize.Height - grip;
        if (left && top) m.Result = (IntPtr)HtTopLeft;
        else if (right && top) m.Result = (IntPtr)HtTopRight;
        else if (left && bottom) m.Result = (IntPtr)HtBottomLeft;
        else if (right && bottom) m.Result = (IntPtr)HtBottomRight;
        else if (left) m.Result = (IntPtr)HtLeft;
        else if (right) m.Result = (IntPtr)HtRight;
        else if (top) m.Result = (IntPtr)HtTop;
        else if (bottom) m.Result = (IntPtr)HtBottom;
    }

    private void DrawHeader(Graphics g, UpdTheme t)
    {
        var k = K;
        using (var br = new SolidBrush(t.Col("header", Color.White))) g.FillRectangle(br, _headerRect);
        using (var line = new Pen(t.Col("line", Color.Gray), 1f)) g.DrawLine(line, 0, _headerH - 1f, ClientSize.Width, _headerH - 1f);

        var logoSize = 42f * k;
        var plate = new RectangleF(18f * k, (_headerH - logoSize) / 2f, logoSize, logoSize);
        var radius = Math.Min(t.ButtonRadius, (int)(logoSize / 3f));
        UiKit.FillRound(g, plate, radius, t.Col("accent_soft", Color.WhiteSmoke));
        UiKit.StrokeRound(g, plate, radius, t.Col("line_strong", Color.Gray), 1f);
        if (_logo is not null)
        {
            using var clip = UiKit.RoundPath(RectangleF.Inflate(plate, -2f * k, -2f * k), Math.Max(0, radius - 2f * k));
            var oldClip = g.Clip;
            g.SetClip(clip, CombineMode.Intersect);
            var oldMode = g.InterpolationMode;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.DrawImage(_logo, Rectangle.Round(RectangleF.Inflate(plate, -1f * k, -1f * k)));
            g.InterpolationMode = oldMode;
            g.Clip = oldClip;
        }
        var titleX = (int)(18f * k + logoSize + 10f * k);
        UiKit.Text(g, L.T("app.title"), UiFonts.Ui(24, FontStyle.Bold),
            new Rectangle(titleX, (int)(9f * k), (int)(220f * k), (int)(28f * k)), t.Col("header_text", Color.Black),
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        var subtitle = t.Label("header_subtitle", L.Lang);
        if (subtitle.Length == 0) subtitle = t.DisplayName;
        UiKit.Text(g, subtitle, UiFonts.Ui(16),
            new Rectangle(titleX, (int)(34f * k), (int)(360f * k), (int)(22f * k)), t.Col("accent", Color.SteelBlue),
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

        // Разделитель языки │ темы.
        var sepX = _btnZh.Right + 10f * k;
        using var sep = new Pen(t.Col("line_strong", Color.Gray), 1.25f);
        g.DrawLine(sep, sepX, _headerH / 2f - 10f * k, sepX, _headerH / 2f + 10f * k);
    }

    private void DrawCard(Graphics g, RectangleF r, UpdTheme t)
    {
        UiKit.FillRound(g, r, t.CardRadius, t.Col("panel", Color.White));
        UiKit.StrokeRound(g, r, t.CardRadius, t.Col("line", Color.Gray), t.CardBorder);
    }

    private static void DrawBar(Graphics g, RectangleF rect, double value, UpdTheme t)
    {
        var radius = Math.Min(t.CardRadius, rect.Height / 2f);
        var track = t.Col("panel_alt", Color.WhiteSmoke);
        UiKit.FillRound(g, rect, radius, track);
        if (value > 0)
        {
            var w = Math.Max(rect.Height * 0.6f, (float)(rect.Width * Math.Clamp(value, 0, 100) / 100.0));
            w = Math.Min(w, rect.Width);
            var fill = new RectangleF(rect.X, rect.Y, w, rect.Height);
            using var clip = UiKit.RoundPath(rect, radius);
            var old = g.Clip;
            g.SetClip(clip, CombineMode.Intersect);
            var start = t.Col("accent", Color.SteelBlue);
            var end = t.Col("accent_hover", start);
            using var grad = new LinearGradientBrush(new RectangleF(rect.X, rect.Y, Math.Max(1f, rect.Width), Math.Max(1f, rect.Height)), start, end, LinearGradientMode.Horizontal);
            g.FillRectangle(grad, fill);
            g.Clip = old;
        }
        UiKit.StrokeRound(g, rect, radius, t.Col("line", Color.Gray), 1f);
    }

    private void DrawLeftSelf(Graphics g, UpdTheme t)
    {
        DrawCard(g, _leftTop, t);
        var k = K;
        var pad = 18f * k;
        var ink = t.Col("text", Color.Black);
        var muted = t.Col("muted", Color.DimGray);
        UiKit.Text(g, L.T("self.title"), UiFonts.Ui(20, FontStyle.Bold),
            new Rectangle((int)(_leftTop.X + pad), (int)(_leftTop.Y + 16f * k), (int)(_leftTop.Width - pad * 2), (int)(26f * k)), ink);
        UiKit.Text(g, L.F("self.version", Upd.Version, Upd.Build), UiFonts.Ui(16),
            new Rectangle((int)(_leftTop.X + pad), (int)(_leftTop.Y + 46f * k), (int)(_leftTop.Width - pad * 2), (int)(24f * k)), muted);
        DrawBar(g, _rSelfBar, _selfProgress, t);
        var state = _selfStateKey.Length > 0 ? L.F(_selfStateKey, _selfStateArgs) : "";
        UiKit.Text(g, state, UiFonts.Ui(18),
            Rectangle.Round(_rSelfState), ink,
            TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.WordBreak | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
        if (_showSelfCaption)
            UiKit.Text(g, L.T("self.caption"), UiFonts.Ui(16),
                Rectangle.Round(_rSelfCaption), muted,
                TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.WordBreak | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
    }

    private void DrawDiskCard(Graphics g, UpdTheme t)
    {
        DrawCard(g, _leftDisk, t);
        var k = K;
        var pad = 18f * k;
        var ink = t.Col("text", Color.Black);
        var muted = t.Col("muted", Color.DimGray);
        var accent = t.Col("accent", Color.SteelBlue);
        UiKit.Text(g, L.T("disk.title"), UiFonts.Ui(20, FontStyle.Bold),
            new Rectangle((int)(_leftDisk.X + pad), (int)(_leftDisk.Y + 16f * k), (int)(_leftDisk.Width - pad * 2), (int)(26f * k)), ink);
        UiKit.Text(g, L.T("disk.caption"), UiFonts.Ui(16),
            new Rectangle((int)(_leftDisk.X + pad), (int)(_leftDisk.Y + 46f * k), (int)(_leftDisk.Width - pad * 2), (int)(24f * k)), muted);

        UiKit.Text(g, _spaceGb + " " + L.T("unit.gb"), UiFonts.Mono(32, FontStyle.Bold), Rectangle.Round(_rDiskValue), accent,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);

        var (freeGb, totalGb) = DiskStats();
        DrawBar(g, _rDiskFreeBar, totalGb > 0 ? freeGb / totalGb * 100.0 : 0, t);
        UiKit.Text(g, L.F("disk.free", freeGb.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture), totalGb.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture)),
            UiFonts.Ui(16), Rectangle.Round(_rDiskFreeText), muted);

        var showingMsg = _diskMsgUntil > Environment.TickCount64 && _diskMsgKey.Length > 0;
        var hint = showingMsg ? L.F(_diskMsgKey, _diskMsgArgs) : L.F("disk.hint", _spaceGb);
        var hintColor = showingMsg && _diskMsgError ? t.Col("alarm", Color.Firebrick) : muted;
        UiKit.Text(g, hint, UiFonts.Ui(16), Rectangle.Round(_rDiskHint), hintColor,
            TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.WordBreak | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
        if (Environment.TickCount64 < _spaceOkUntil)
        {
            UiKit.Text(g, L.T("disk.ok"), UiFonts.Ui(18, FontStyle.Bold), Rectangle.Round(_rDiskOk), t.Col("green", Color.Green),
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
        }
    }

    private void DrawRightCard(Graphics g, UpdTheme t)
    {
        DrawCard(g, _rightCard, t);
        var k = K;
        var pad = 22f * k;
        var x = _rightCard.X + pad;
        var w = _rightCard.Width - pad * 2;
        var ink = t.Col("text", Color.Black);
        var muted = t.Col("muted", Color.DimGray);
        var accent = t.Col("accent", Color.SteelBlue);
        var alarm = t.Col("alarm", Color.Firebrick);

        var title = _selfOnly ? L.T("upd.already") : (string.IsNullOrWhiteSpace(Upd.A.Name) ? L.T("upd.title") : L.F("upd.title_named", Upd.A.Name));
        UiKit.Text(g, title, UiFonts.Ui(24, FontStyle.Bold), new Rectangle((int)x, (int)(_rightCard.Y + 14f * k), (int)w, (int)(34f * k)), ink);

        var cur = _selfOnly ? L.T("upd.already_desc") : CurrentLine();
        UiKit.Text(g, cur, UiFonts.Ui(18), new Rectangle((int)x, (int)(_rightCard.Y + 48f * k), (int)w, (int)(24f * k)), muted);

        var plan = _planKey.Length > 0 ? L.F(_planKey, _planArgs) : _planRaw;
        UiKit.Text(g, plan, UiFonts.Ui(18, FontStyle.Bold), new Rectangle((int)x, (int)(_rightCard.Y + 70f * k), (int)w, (int)(26f * k)), _planFault ? alarm : ink);
        var note = _noteKey.Length > 0 ? L.F(_noteKey, _noteArgs) : (_sourceFolder.Length > 0 ? L.F("upd.source", _sourceFolder) : "");
        var githubVersion = Upd.GitHubOffer?.Version ?? "";
        var storeVersion = Upd.AvailableVersion ?? "";
        var sourcesMismatch = Upd.UpdateUrl is not null && githubVersion.Length > 0 && storeVersion.Length > 0 && !VersionGuard.Same(githubVersion, storeVersion);
        if (sourcesMismatch)
        {
            // Постоянное предупреждение с момента получения обоих ответов — до любых нажатий.
            var banner = new RectangleF(x, _rightCard.Y + 91f * k, w, Math.Max(26f * k, 27f));
            UiKit.FillRound(g, banner, Math.Max(8f, t.ButtonRadius - 2f), t.Col("alarm_soft", Color.MistyRose));
            UiKit.StrokeRound(g, banner, Math.Max(8f, t.ButtonRadius - 2f), alarm, 1.15f);
            UiKit.FillRound(g, new RectangleF(banner.X + 1.5f, banner.Y + 5f, 4f, banner.Height - 10f), 2f, alarm);
            UiKit.Text(g, L.F("upd.source_mismatch_banner", storeVersion, githubVersion),
                UiFonts.Ui(16, FontStyle.Bold),
                new Rectangle((int)banner.X + 14, (int)banner.Y, (int)banner.Width - 24, (int)banner.Height), ink,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }
        else if (note.Length > 0)
            UiKit.Text(g, note, UiFonts.Ui(16), new Rectangle((int)x, (int)(_rightCard.Y + 94f * k), (int)w, (int)(24f * k)), _planFault ? alarm : muted);

        // Карточки версий.
        var chipY = _rightCard.Y + 122f * k;
        var chipH = 54f * k;
        var chipGap = 10f * k;
        var chipW = (w - chipGap * 2f) / 3f;
        var leftChip = new RectangleF(x, chipY, chipW, chipH);
        var githubChip = new RectangleF(x + chipW + chipGap, chipY, chipW, chipH);
        var rightChip = new RectangleF(x + (chipW + chipGap) * 2f, chipY, chipW, chipH);
        foreach (var chip in new[] { leftChip, githubChip, rightChip })
        {
            UiKit.FillRound(g, chip, t.ButtonRadius, t.Col("panel_alt", Color.WhiteSmoke));
            UiKit.StrokeRound(g, chip, t.ButtonRadius, t.Col("line", Color.Gray), 1f);
        }
        var small = UiFonts.Ui(16);
        UiKit.Text(g, L.T("upd.current"), small, new Rectangle((int)(leftChip.X + 12f * k), (int)(leftChip.Y + 6f * k), (int)(chipW - 24f * k), (int)(20f * k)), muted);
        UiKit.Text(g, TargetVersion(), UiFonts.Mono(20, FontStyle.Bold), new Rectangle((int)(leftChip.X + 12f * k), (int)(leftChip.Y + 24f * k), (int)(chipW - 24f * k), (int)(28f * k)), ink);
        UiKit.Text(g, L.T("upd.github"), small, new Rectangle((int)(githubChip.X + 12f * k), (int)(githubChip.Y + 6f * k), (int)(chipW - 24f * k), (int)(20f * k)), muted);
        // «—» больше не используется: пока источник проверяется, так и пишем;
        // если он действительно не ответил/в нём нет релиза — «недоступно».
        // Найденная версия показывается всегда, даже если она равна установленной.
        var githubChipValue = string.IsNullOrWhiteSpace(githubVersion)
            ? L.T(_githubLookupDone ? "upd.unavailable" : "upd.checking") : githubVersion;
        var githubChipColor = string.IsNullOrWhiteSpace(githubVersion) ? muted : t.Col("blue", Color.SteelBlue);
        UiKit.Text(g, githubChipValue, UiFonts.Mono(20, FontStyle.Bold), new Rectangle((int)(githubChip.X + 12f * k), (int)(githubChip.Y + 24f * k), (int)(chipW - 24f * k), (int)(28f * k)), githubChipColor);
        UiKit.Text(g, L.T("upd.available"), small, new Rectangle((int)(rightChip.X + 12f * k), (int)(rightChip.Y + 6f * k), (int)(chipW - 24f * k), (int)(20f * k)), muted);
        var avail = string.IsNullOrWhiteSpace(storeVersion)
            ? L.T(_storeLookupDone ? "upd.unavailable" : "upd.checking") : storeVersion;
        UiKit.Text(g, avail, UiFonts.Mono(20, FontStyle.Bold), new Rectangle((int)(rightChip.X + 12f * k), (int)(rightChip.Y + 24f * k), (int)(chipW - 24f * k), (int)(28f * k)), accent);

        UiKit.Text(g, L.T("key.label"), UiFonts.Ui(16), new Rectangle((int)x, (int)(_rightCard.Y + 186f * k), (int)w, (int)(24f * k)), muted);

        // Этапы обновления.
        UiKit.Text(g, L.T("steps.title"), UiFonts.Ui(20, FontStyle.Bold), new Rectangle((int)x, (int)(_rightCard.Y + 264f * k), (int)w, (int)(26f * k)), ink);
        var colW = w / Updater.StepCount;
        var cy = _rightCard.Y + 292f * k + 16f * k;
        var radius = 14f * k;
        using (var connector = new Pen(t.Col("line_strong", Color.Gray), 2f))
        {
            for (var i = 0; i < Updater.StepCount - 1; i++)
            {
                var x1 = x + colW * (i + 0.5f) + radius + 4f * k;
                var x2 = x + colW * (i + 1.5f) - radius - 4f * k;
                using var pen = new Pen(_steps[i] == 2 ? t.Col("green", Color.Green) : t.Col("line_strong", Color.Gray), 2f * k);
                g.DrawLine(pen, x1, cy, x2, cy);
            }
        }
        var stepFont = UiFonts.Ui(16);
        for (var i = 0; i < Updater.StepCount; i++)
        {
            var cxf = x + colW * (i + 0.5f);
            var state = _steps[i];
            var fill = state switch
            {
                1 => accent,
                2 => t.Col("green", Color.Green),
                3 => alarm,
                _ => t.Col("panel_alt", Color.WhiteSmoke)
            };
            var border = state == 0 ? t.Col("line_strong", Color.Gray) : fill;
            var cc = new RectangleF(cxf - radius, cy - radius, radius * 2, radius * 2);
            UiKit.FillRound(g, cc, Math.Min(t.CardRadius, radius), fill);
            UiKit.StrokeRound(g, cc, Math.Min(t.CardRadius, radius), border, 1.3f);
            if (state == 2)
            {
                using var pen = new Pen(Color.White, Math.Max(1.8f, 2.1f * k)) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                g.DrawLines(pen, new[]
                {
                    new PointF(cxf - 5.5f * k, cy + 0.5f * k), new PointF(cxf - 1.5f * k, cy + 4.5f * k), new PointF(cxf + 5.5f * k, cy - 4f * k)
                });
            }
            else
            {
                var label = state == 3 ? "!" : (i + 1).ToString();
                UiKit.Text(g, label, UiFonts.Ui(18, FontStyle.Bold), Rectangle.Round(cc),
                    state == 1 || state == 3 ? Color.White : muted,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
            }
            var lblRect = new Rectangle((int)(cxf - colW / 2f + 2f * k), (int)(cy + radius + 8f * k), (int)(colW - 4f * k), (int)(40f * k));
            UiKit.Text(g, L.T("steps." + i), stepFont, lblRect, state == 0 ? muted : ink,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.Top | TextFormatFlags.WordBreak | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
        }

        // Оба источника показываем одновременно, каждый со своим релизом и именем ZIP.
        // Карточка не должна молча выглядеть как «только Sia Store».
        var overallCapTop = _progressAnchorY - 64f * k;
        var fileCapTop = overallCapTop - 52f * k;
        var fileBar = new RectangleF(x, overallCapTop - 26f * k, w, 12f * k);
        var statusBottom = fileCapTop - 2f * k;
        var infoTop = _rightCard.Y + 374f * k;
        var sourceRows = new List<(string Label, string Zip, Color Tone)>();
        if (Upd.GitHubOffer is { } gh && _btnGitHub.Visible)
            sourceRows.Add((L.F("download.source_github", gh.Tag), gh.FileName, accent));
        if (Upd.UpdateUrl is not null && Upd.StoreFileName.Length > 0)
            sourceRows.Add((L.F("download.source_siaplc", Upd.AvailableVersion), Upd.StoreFileName, t.Col("green", Color.Green)));
        var hasDownloadInfo = sourceRows.Count > 0;
        var statusRect = new RectangleF(x, _rightCard.Y + 380f * k, w, Math.Max(22f * k, statusBottom - (_rightCard.Y + 384f * k)));
        if (hasDownloadInfo)
        {
            // Резервируем строку статуса (22 px), затем отдельный прогресс загрузки и общий прогресс.
            var infoBudget = statusBottom - 28f * k - infoTop;
            var infoH = Math.Min(78f * k, Math.Max(40f * k, infoBudget));
            var infoRect = new RectangleF(x, infoTop, w, infoH);
            var panelFill = t.Col("panel_alt", Color.WhiteSmoke);
            UiKit.FillRound(g, infoRect, t.ButtonRadius, panelFill);
            UiKit.StrokeRound(g, infoRect, t.ButtonRadius, t.Col("line_strong", Color.Gray), 1.2f);
            UiKit.FillRound(g, new RectangleF(infoRect.X + 1.2f * k, infoRect.Y + 6f * k, 4f * k, infoRect.Height - 12f * k), 2f * k, accent);

            var infoFont = UiFonts.Ui(16, FontStyle.Regular);
            var sourceFont = UiFonts.Ui(16, FontStyle.Bold);
            var lineH = Math.Max((int)Math.Ceiling(UiFonts.Px(22)), TextRenderer.MeasureText("Ай", infoFont, Size.Empty, TextFormatFlags.NoPadding).Height);
            var freeV = Math.Max(0f, infoH - lineH * sourceRows.Count);
            var firstY = infoRect.Y + Math.Max(2f * k, freeV * 0.42f);
            var textX = infoRect.X + 14f * k;
            var textW = infoRect.Width - 24f * k;
            for (var i = 0; i < sourceRows.Count; i++)
            {
                var row = sourceRows[i];
                var rowY = (int)(firstY + lineH * i);
                var labelW = Math.Min((int)(textW * 0.55f), TextRenderer.MeasureText(row.Label, sourceFont, Size.Empty, TextFormatFlags.NoPadding).Width);
                UiKit.Text(g, row.Label, sourceFont, new Rectangle((int)textX, rowY, labelW + 2, lineH), row.Tone,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
                UiKit.Text(g, L.F("download.zip_inline", row.Zip), infoFont, new Rectangle((int)textX + labelW, rowY, Math.Max(1, (int)textW - labelW), lineH), ink,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            }
            statusRect = new RectangleF(x, infoRect.Bottom + 4f * k, w, Math.Max(0f, statusBottom - (infoRect.Bottom + 4f * k)));
        }

        // Текущий шаг или итог: во время работы важнее живая операция, после — статус/ошибка.
        var action = ActionText();
        var status = _running && action.Length > 0 ? action : StatusText();
        if (status.Length > 0 && statusRect.Height >= 18f * k)
        {
            UiKit.Text(g, status, UiFonts.Ui(18, _faultStatus || _spaceFault ? FontStyle.Bold : FontStyle.Regular),
                Rectangle.Round(statusRect), _faultStatus || _spaceFault ? alarm : ink,
                TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.WordBreak | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
        }

        // Отдельный прогресс получения самого ZIP: 100% здесь — файл уже на диске,
        // даже когда общий прогресс ещё идёт по распаковке и замене файлов.
        var fileCapH = 24f * k;
        UiKit.Text(g, L.T("download.progress_title"), UiFonts.Ui(16, FontStyle.Bold),
            new Rectangle((int)x, (int)fileCapTop, (int)(w * 0.65f), (int)fileCapH), ink);
        UiKit.Text(g, Math.Clamp(_fileProgress, 0, 100) + "%", UiFonts.Mono(18, FontStyle.Bold),
            new Rectangle((int)(x + w * 0.65f), (int)fileCapTop, (int)(w * 0.35f), (int)fileCapH), accent,
            TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        DrawBar(g, fileBar, _fileProgress, t);

        var capY = overallCapTop;
        UiKit.Text(g, L.T("progress.title"), UiFonts.Ui(18), new Rectangle((int)x, (int)capY, (int)(w * 0.6f), (int)(26f * k)), muted);
        UiKit.Text(g, Math.Clamp(_progress, 0, 100) + "%", UiFonts.Mono(20, FontStyle.Bold),
            new Rectangle((int)(x + w * 0.6f), (int)capY, (int)(w * 0.4f), (int)(24f * k)), _spaceFault || _faultStatus ? alarm : accent,
            TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
        var bar = new RectangleF(x, _progressAnchorY - 38f * k, w, 16f * k);
        DrawBar(g, bar, _progress, t);
    }

    private void DrawFooter(Graphics g, UpdTheme t)
    {
        var k = K;
        using (var br = new SolidBrush(t.Col("header", Color.White))) g.FillRectangle(br, _footerRect);
        using (var line = new Pen(t.Col("line", Color.Gray), 1f)) g.DrawLine(line, 0, _footerRect.Y, ClientSize.Width, _footerRect.Y);
        var small = UiFonts.Ui(16);
        var muted = t.Col("muted", Color.DimGray);
        var pipeOn = _pipe.Listening;
        var right = "● " + (pipeOn ? L.T("footer.pipe_on") : L.T("footer.pipe_off")) + "  ·  " + L.T("app.title") + " " + L.F("footer.version", Upd.Version) + " · " + Upd.Mode;
        var rightW = Math.Min(ClientSize.Width * 0.48f, Math.Max(240f * k, TextRenderer.MeasureText(right, small, Size.Empty, TextFormatFlags.NoPadding).Width + 24f * k));
        var rightRect = new Rectangle((int)(ClientSize.Width - 18f * k - rightW), (int)_footerRect.Y, (int)rightW, (int)_footerRect.Height);
        UiKit.Text(g, right, small, rightRect, pipeOn ? t.Col("green", Color.Green) : muted,
            TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        var leftW = Math.Max(50f, ClientSize.Width - 36f * k - rightW - 16f * k);
        UiKit.Text(g, L.T("footer.license"), small, new Rectangle((int)(18f * k), (int)_footerRect.Y, (int)leftW, (int)_footerRect.Height), muted,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }

    // ── состояние и локализованные строки ──────────────────────────────────

    private string StatusText() => _statusKey.Length > 0 ? L.F(_statusKey, _statusArgs) : _statusRaw;
    private string ActionText() => _actionKey.Length > 0 ? L.F(_actionKey, _actionArgs) : _actionRaw;

    private void SetStatusKey(string key, params object?[] args)
    {
        _statusKey = key; _statusArgs = args; _statusRaw = ""; _faultStatus = false; _spaceFault = false;
        Upd.Action = StatusText(); Invalidate();
    }

    private void SetStatusRaw(string raw, bool spaceFault = false)
    {
        _statusKey = ""; _statusArgs = Array.Empty<object?>(); _statusRaw = raw ?? ""; _spaceFault = spaceFault; _faultStatus = !spaceFault && raw.Length > 0;
        Upd.Action = StatusText(); Invalidate();
    }

    private void SetAction(string key, params object?[] args)
    {
        _actionKey = key; _actionArgs = args; _actionRaw = ""; Invalidate();
    }

    private void ClearAction() { _actionKey = ""; _actionArgs = Array.Empty<object?>(); _actionRaw = ""; Invalidate(); }

    private void SetPlan(string key, params object?[] args)
    {
        _planKey = key; _planArgs = args; _planRaw = ""; _planFault = false; Invalidate();
    }

    private void SetSelfState(string key, params object?[] args)
    {
        _selfStateKey = key; _selfStateArgs = args; PlaceSelfAction(); Invalidate();
        // Кнопка нужна не только при ручном запуске SiaUpdater.exe без аргументов.
        // Когда окно открыто из SiaAI-Status или другой программы, слева всё равно
        // идёт самообновление SiaUpdater — состояние «последняя версия» общее.
        var canUpdateAll = key == "self.latest" && !_massUpdateOpen;
        // Видимость не трогаем: даже пока GitHub/Store проверяются или идёт
        // обновление, кнопка остаётся на месте и лишь становится недоступной.
        _btnUpdateAll.Visible = true;
        _btnUpdateAll.Enabled = canUpdateAll && !_running;
        if (canUpdateAll) _btnUpdateAll.BringToFront();
    }

    /// <summary>Кнопка под «Установлена последняя версия»: открыть форму соседних папок Sia*.</summary>
    private void OpenUpdateAll()
    {
        if (_selfStateKey != "self.latest" || _massUpdateOpen || _running) return;
        var own = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var root = Path.GetDirectoryName(own) ?? own;
        _massUpdateOpen = true;
        _btnUpdateAll.Enabled = false;
        Log.Write("обновить везде: открываю форму, папка поиска '" + root + "'");
        try
        {
            using var form = new UpdateAllForm(root);
            form.ShowDialog(this);
        }
        catch (Exception e)
        {
            Log.Write("обновить везде: форма не открылась — " + e);
            MessageBox.Show(this, L.F("updateall.scan_failed", e.Message), Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        finally
        {
            _massUpdateOpen = false;
            SetSelfState(_selfStateKey, _selfStateArgs);
            Invalidate();
        }
    }

    private void SetStep(int index, int state)
    {
        if (index < 0 || index >= _steps.Length) return;
        _steps[index] = state;
        if (state == 3) SetStatusKey("steps.error");
        Invalidate();
    }

    private string CurrentLine()
    {
        try
        {
            var exe = Path.Combine(Upd.A.Dir, Upd.A.Exe);
            if (File.Exists(exe))
            {
                var mode = ExeInspector.ModeOf(exe);
                if (mode.Length == 0 && Upd.A.ModeGiven) mode = Upd.A.Mode;
                return mode.Length > 0
                    ? L.F("upd.current_line", ExeInspector.VersionOf(exe), ExeInspector.BuildOf(exe), mode)
                    : L.F("upd.current_line_nomode", ExeInspector.VersionOf(exe), ExeInspector.BuildOf(exe));
            }
        }
        catch { }
        return Upd.A.ModeGiven
            ? L.F("upd.current_line", Upd.Version, Upd.Build, Upd.A.Mode)
            : L.F("upd.current_line_nomode", Upd.Version, Upd.Build);
    }

    private static string TargetVersion()
    {
        try
        {
            var exe = Path.Combine(Upd.A.Dir, Upd.A.Exe);
            if (File.Exists(exe))
            {
                var version = ExeInspector.VersionOf(exe);
                if (!string.IsNullOrWhiteSpace(version)) return version.Trim();
            }
        }
        catch { }
        if (!string.IsNullOrWhiteSpace(Upd.A.Version)) return Upd.A.Version.Trim();
        return Upd.Version;
    }

    private static string InstalledBuilt()
    {
        try
        {
            var exe = Path.Combine(Upd.A.Dir, Upd.A.Exe);
            if (File.Exists(exe)) return ExeInspector.BuildOf(exe);
        }
        catch { }
        return "";
    }

    private static string ChannelOf(string? url)
    {
        var fromFile = Catalog.ChannelOfFile(url ?? "");
        return string.IsNullOrWhiteSpace(fromFile) ? "release" : fromFile;
    }

    private static string ChannelOf(Artifact release)
    {
        var fromFile = Catalog.ChannelOfFile(release.File);
        return !string.IsNullOrWhiteSpace(fromFile) ? fromFile : (string.IsNullOrWhiteSpace(release.Channel) ? "release" : release.Channel);
    }

    private static string UrlFolder(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return "";
        var u = url!;
        var cut = u.LastIndexOf('?');
        if (cut >= 0) u = u.Substring(0, cut);
        var slash = u.LastIndexOf('/');
        return slash > 8 ? u.Substring(0, slash + 1) : u;
    }

    private static string SpaceTarget() => string.IsNullOrWhiteSpace(Upd.A.Dir) ? AppContext.BaseDirectory : Upd.A.Dir;

    private static (double freeGb, double totalGb) DiskStats()
    {
        try
        {
            var root = Path.GetPathRoot(Path.GetFullPath(SpaceTarget()));
            if (string.IsNullOrEmpty(root)) return (0, 0);
            var d = new DriveInfo(root);
            return (d.AvailableFreeSpace / 1024.0 / 1024.0 / 1024.0, d.TotalSize / 1024.0 / 1024.0 / 1024.0);
        }
        catch { return (0, 0); }
    }

    private string? SpaceProblem(out long freeMb, out int requiredMb)
    {
        var problem = DiskSpace.Problem(SpaceTarget(), out freeMb, out requiredMb);
        return problem is null ? null : L.F("space.problem", freeMb, requiredMb);
    }

    // ── изменения темы, языка, отображения и настроек ──────────────────────

    public void SetLanguage(string lang)
    {
        var code = L.Normalize(lang);
        ConfigStore.Language = code;
        L.Load(code);
        Log.Write("язык: " + code);
    }

    public bool SetTheme(string id)
    {
        var key = (id ?? "").Trim().ToLowerInvariant();
        if (!ThemeManager.Ids.Any(x => x.Equals(key, StringComparison.OrdinalIgnoreCase)))
        {
            var byName = ThemeManager.Themes.FirstOrDefault(t => t.DisplayName.Replace("-", "").Equals(key.Replace("-", ""), StringComparison.OrdinalIgnoreCase));
            if (byName is null) return false;
            key = byName.Id.ToLowerInvariant();
        }
        ConfigStore.Theme = key;
        var ok = ThemeManager.SetTheme(key);
        if (ok) Log.Write("тема: " + key);
        return ok;
    }

    public void ApplySensitive(bool hide)
    {
        _hideSensitive = hide;
        _keyBox.Secret = hide;
        _keyBox.Placeholder = hide ? L.T("key.masked") : L.T("key.placeholder");
        _btnEye.IconKind = hide ? "eyeoff" : "eye";
        _tip.SetToolTip(_btnEye, hide ? L.T("header.mask_show") : L.T("header.mask_hide"));
        _settings?.ApplySensitiveMask(hide);
        Invalidate();
    }

    public void OpenSettings()
    {
        if (_settings is null || _settings.IsDisposed)
        {
            _settings = new SettingsForm(this) { HideSensitive = _hideSensitive };
            _settings.FormClosed += (_, _) => { _settings = null; Invalidate(); };
            // Как в SiaPLC-Flasher: независимое немодальное окно (Show без владельца и без ShowDialog).
            _settings.Show();
            _settings.Activate();
        }
        else
        {
            if (_settings.WindowState == FormWindowState.Minimized) _settings.WindowState = FormWindowState.Normal;
            _settings.Show();
            _settings.Activate();
            _settings.BringToFront();
        }
        Invalidate();
    }

    public void CloseSettings()
    {
        if (_settings is not null && !_settings.IsDisposed)
        {
            try { _settings.Close(); } catch { }
        }
        _settings = null;
        Invalidate();
    }

    /// <summary>Текст состояния самообновления — показывается в блоке «Обновление» окна настроек.</summary>
    public string SelfUpdateStatusText => _selfStateKey.Length > 0 ? L.F(_selfStateKey, _selfStateArgs) : "";

    /// <summary>Кнопка «Проверить обновление» в окне настроек — тот же сценарий, что и самообновление.</summary>
    public async Task CheckUpdatesAsync()
    {
        await RunSelfUpdateAsync();
        _settings?.SyncFromConfig();
    }

    /// <summary>Установка размера шрифта 14–32 px (диапазон SiaPLC-Flasher).</summary>
    public bool SetFontSizePx(int px)
    {
        if (px < 14 || px > 32) return false;
        ConfigStore.FontSize = px;
        ApplyDisplaySettings();
        return true;
    }

    /// <summary>Установка масштаба интерфейса 0.80–1.40 с шагом 0.05 (диапазон SiaPLC-Flasher).</summary>
    public bool SetZoom(double zoom)
    {
        if (double.IsNaN(zoom) || zoom < 0.8 - 0.0001 || zoom > 1.4 + 0.0001) return false;
        ConfigStore.Scale = zoom;
        ApplyDisplaySettings();
        return true;
    }

    // ── логика обновления (сохранена из прежнего SiaUpdater) ───────────────

    private async Task ResolveAsync(bool force = false)
    {
        if (_resolving) return;
        _resolving = true;
        try
        {
            // Всегда проверяем оба источника. Даже если GitHub уже предложил более новый
            // релиз, магазин нужен для честных кубиков версий, выбора пользователя и
            // независимой кнопки сохранения из Sia Store.
            ClearStoreOffer(lookupDone: false);
            RefreshActionButtons();
            SetStatusKey("status.checking_store");
            Upd.State = "проверка магазина";
            var check = await Store.LoadAsync(Upd.A.Store, force);
            Upd.StoreOk = check.Ok; Upd.StoreProblem = check.Problem; Upd.CheckMs = check.Ms;
            if (!check.Ok)
            {
                ShowNoAccess(check.Problem);
                if (Upd.A.Auto && HasIncomingUpdate()) await AutoStartAsync();
                return;
            }
            ShowCatalog(check.Root!);
            if (Upd.A.Auto && HasIncomingUpdate()) await AutoStartAsync();
        }
        catch (Exception e)
        {
            Log.Write("проверка магазина: СБОЙ — " + e);
            Upd.StoreOk = false;
            Upd.StoreProblem = e.Message;
            ShowNoAccess(e.Message);
            if (Upd.A.Auto && HasIncomingUpdate()) await AutoStartAsync();
        }
        finally { _resolving = false; }
    }

    private static string CompactUrl(string? url)
    {
        var s = (url ?? "").Trim();
        if (s.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) return s.Substring(8);
        if (s.StartsWith("http://", StringComparison.OrdinalIgnoreCase)) return s.Substring(7);
        return s;
    }

    private static string StoreLabel()
    {
        var store = (Upd.A.Store ?? "").Trim();
        return Uri.TryCreate(store, UriKind.Absolute, out var uri) && uri.Host.Length > 0
            ? "Sia Store · " + uri.Host
            : "Sia Store";
    }

    private void SelectStoreForDisplay(bool resetPlan)
    {
        Upd.DownloadFile = Upd.StoreFileName.Length > 0 ? Upd.StoreFileName : Path.GetFileName(Upd.UpdateUrl ?? "");
        Upd.DownloadUrl = Upd.UpdateUrl ?? "";
        Upd.DownloadSource = Upd.StoreFileName.Length > 0 ? "Sia Store" : "Ссылка";
        Upd.DownloadOrigin = (Upd.StoreFileName.Length > 0 ? "Sia Store · " : "") + CompactUrl(Upd.UpdateUrl);
        _sourceFolder = StoreLabel();
        if (resetPlan)
        {
            var ver = string.IsNullOrWhiteSpace(_availableVersion) ? Upd.AvailableVersion : _availableVersion;
            var built = string.IsNullOrWhiteSpace(_availableBuilt) ? Upd.AvailableBuilt : _availableBuilt;
            _availableVersion = ver; _availableBuilt = built;
            SetPlan("upd.available_line", Upd.A.Name, ver, ChannelOf(Upd.UpdateUrl), built);
        }
        _noteKey = "";
        _planFault = false;
        Invalidate();
    }

    private void SelectGitHubForDisplay(GitHubOffer offer)
    {
        Upd.DownloadFile = offer.FileName;
        Upd.DownloadUrl = offer.Url;
        Upd.DownloadSource = "GitHub";
        Upd.DownloadOrigin = "GitHub · " + offer.Repo + " · релиз " + offer.Tag;
        _sourceFolder = "GitHub · " + offer.Repo + " · " + offer.Tag;
        _planKey = "upd.github_line";
        _planArgs = new object?[] { Upd.A.Name, offer.Version, offer.Tag, offer.Published };
        _planRaw = "";
        _planFault = false;
        _noteKey = "";
        Invalidate();
    }

    private bool SourcesDiffer(out string storeVersion, out string githubVersion)
    {
        storeVersion = Upd.AvailableVersion ?? "";
        githubVersion = Upd.GitHubOffer?.Version ?? "";
        return Upd.UpdateUrl is not null && storeVersion.Length > 0 && githubVersion.Length > 0 && !VersionGuard.Same(storeVersion, githubVersion);
    }

    /// <summary>Как только ответили оба источника и версии разные — предупредить сразу, не дожидаясь клика.</summary>
    private void QueueSourceMismatchAlert()
    {
        if (_selfOnly || Upd.A.Auto || _mismatchAlertShown || _mismatchAlertPending) return;
        if (!SourcesDiffer(out var storeVersion, out var githubVersion)) return;
        _mismatchAlertPending = true;
        Log.Write($"главное окно: ВЕРСИИ ИСТОЧНИКОВ НЕ СОВПАДАЮТ — Sia Store {storeVersion}, GitHub {githubVersion}; предупреждение показывается автоматически");
        try
        {
            if (!IsHandleCreated || IsDisposed) { _mismatchAlertPending = false; return; }
            BeginInvoke(new Action(ShowSourceMismatchAlert));
        }
        catch (Exception e)
        {
            _mismatchAlertPending = false;
            Log.Write("версии: не удалось запланировать автоматическое предупреждение — " + e.Message);
        }
    }

    private void ShowSourceMismatchAlert()
    {
        _mismatchAlertPending = false;
        if (_mismatchAlertShown || IsDisposed || _running) return;
        if (!SourcesDiffer(out var storeVersion, out var githubVersion)) return;
        _mismatchAlertShown = true;
        var installed = TargetVersion();
        var githubNewer = Catalog.VersionGreater(githubVersion, storeVersion);
        var facts = new List<VersionFact>
        {
            new(L.T("version.label.installed"), installed, L.T("version.note.installed"), VersionFactTone.Normal),
            new(L.T("version.label.github"), githubVersion, L.T("version.note.github"), githubNewer ? VersionFactTone.Good : VersionFactTone.Attention),
            new(L.T("version.label.store"), storeVersion, L.T("version.note.store"), githubNewer ? VersionFactTone.Attention : VersionFactTone.Good)
        };
        var notice = new VersionNotice(
            L.T("version.title.mismatch"), L.T("version.auto.summary"), facts,
            L.F("warn.sources_differ", storeVersion, githubVersion), L.T("version.auto.advice"), L.T("version.ok"), "", Danger: true);
        Log.Write($"ПОКАЗАНО АВТОМАТИЧЕСКОЕ ОКНО ПРЕДУПРЕЖДЕНИЯ О ВЕРСИЯХ: установлено {installed}; Sia Store {storeVersion}; GitHub {githubVersion}; надо разобраться");
        VersionWarningForm.Inform(this, notice);
        Log.Write("автоматическое предупреждение о расхождении версий закрыто пользователем");
    }

    /// <summary>Независимо от Sia Store узнать последний релиз GitHub и показать запасную кнопку.</summary>
    private async Task ResolveGitHubAsync()
    {
        var repo = GitHubSource.RepoSlug(Upd.A);
        if (repo.Length == 0)
        {
            Ui(() =>
            {
                _githubLookupDone = true;
                Upd.GitHubOffer = null;
                Upd.GitHubProblem = "GitHub-репозиторий не задан";
                _btnGitHub.Visible = true;
                UpdateGitHubTip();
                RefreshActionButtons();
                Invalidate();
            });
            return;
        }
        var lookup = await Task.Run(() => GitHubSource.Resolve(repo));
        Ui(() =>
        {
            Upd.GitHubProblem = lookup.Error;
            if (lookup.Offer is null)
            {
                Log.Write("github: " + repo + " — " + lookup.Error);
                _githubLookupDone = true;
                Upd.GitHubOffer = null;
                _btnGitHub.Visible = true;
                UpdateGitHubTip();
                RefreshActionButtons();
                Invalidate();
                return;
            }
            var offer = lookup.Offer;
            Upd.GitHubOffer = offer;
            _githubLookupDone = true;
            _btnGitHub.Visible = true;
            _btnGitHub.Label = L.T("buttons.github");
            UpdateGitHubTip();
            RefreshActionButtons();
            Log.Write($"github: {offer.Repo} {offer.Tag} — ZIP {offer.FileName}; sha256 {offer.Sha}; {offer.Url}");
            // Пока пользователь не выбрал источник сам, карточка соответствует главной
            // оранжевой кнопке GitHub. После нажатия SiaPLC она переключится на Store.
            if (!_running && !_sourceChosenByUser)
            {
                SelectGitHubForDisplay(offer);
            }
            LayoutAll();
            Invalidate();
            QueueSourceMismatchAlert();
        });
    }

    private void ShowCatalog(JsonObject root)
    {
        if (string.IsNullOrWhiteSpace(Upd.A.Id)) { ShowMissing("id"); return; }
        var entry = Catalog.Entry(root, Upd.A.Id);
        if (entry is null) { ShowMissing(Upd.A.Id); return; }
        var release = Catalog.ForMode(entry, Upd.A.Mode);
        if (release is null) { ShowMissing(Upd.A.Mode); return; }
        _storeLookupDone = true;
        Upd.AvailableVersion = release.Version; Upd.AvailableBuilt = release.Built;
        _availableVersion = release.Version; _availableBuilt = release.Built;
        Upd.UpdateUrl = Catalog.UrlForProgram(Upd.A.Store, Upd.A.Id, release, root);
        Upd.UpdateSha = release.Sha;
        Upd.StoreFileName = Path.GetFileName(release.File ?? "");
        _storeNewer = IsNewer(release);
        // Флаг оставлен только для диагностики. Он больше НЕ блокирует кнопки:
        // установленная версия — не запрет переустановить её или сохранить архив.
        Upd.NoUpdate = !_storeNewer;
        if (Upd.GitHubOffer is not null && !_sourceChosenByUser && GitHubIsPreferred()) SelectGitHubForDisplay(Upd.GitHubOffer);
        else SelectStoreForDisplay(resetPlan: true);
        var installed = TargetVersion();
        var sameInstalled = VersionGuard.Same(installed, release.Version)
                            || (Upd.GitHubOffer is { } ghSame && VersionGuard.Same(installed, ghSame.Version));
        if (!_storeNewer && !GitHubIsPreferred())
            SetStatusKey(sameInstalled ? "upd.same_installed_ready" : "upd.archives_ready", installed);
        else
            SetStatusKey("");
        Upd.State = "ожидание";
        RefreshActionButtons();
        QueueSourceMismatchAlert();
    }

    /// <summary>Забыть данные Sia Store, не трогая найденный GitHub. Кнопки пересчитываются отдельно.</summary>
    private void ClearStoreOffer(bool lookupDone)
    {
        _storeLookupDone = lookupDone;
        _storeNewer = false;
        _availableVersion = ""; _availableBuilt = "";
        Upd.AvailableVersion = ""; Upd.AvailableBuilt = "";
        Upd.UpdateUrl = null; Upd.UpdateSha = ""; Upd.StoreFileName = "";
        Upd.NoUpdate = false;
    }

    /// <summary>Один источник может быть недоступен — второй обязан остаться рабочим.</summary>
    private bool ShowGitHubOnly(string statusKey)
    {
        if (_selfOnly || Upd.GitHubOffer is null) return false;
        SelectGitHubForDisplay(Upd.GitHubOffer);
        SetStatusKey(statusKey);
        RefreshActionButtons();
        Invalidate();
        return true;
    }

    private void ShowNoAccess(string problem)
    {
        Upd.State = "нет доступа";
        ClearStoreOffer(lookupDone: true);
        Log.Write("магазин: нет доступа — " + problem);
        if (ShowGitHubOnly("status.store_unavailable_github")) return;
        _planKey = "upd.no_access_no_store"; _planArgs = new object?[] { problem }; _planFault = true; _sourceFolder = "";
        var clock = Upd.CheckMs > 0 ? L.F("upd.checked_for", Upd.CheckMs / 1000.0) : "";
        _noteKey = "upd.no_access_note"; _noteArgs = new object?[] { clock };
        SetStatusKey("status.no_access");
        RefreshActionButtons();
        Invalidate();
    }

    private void ShowMissing(string why)
    {
        Upd.State = "нет в каталоге";
        ClearStoreOffer(lookupDone: true);
        Log.Write("магазин: подходящего выпуска нет — " + why);
        if (ShowGitHubOnly("status.store_missing_github")) return;
        _planKey = "upd.store_missing_top"; _planArgs = new object?[] { why }; _planFault = true; _sourceFolder = ""; _noteKey = "";
        SetStatusKey("upd.store_missing_status", why);
        RefreshActionButtons();
        Invalidate();
    }

    /// <summary>
    /// Единое правило доступности действий: версия есть в источнике — кнопка источника
    /// активна и для установки, и для сохранения архива. Никаких блокировок «уже последняя».
    /// </summary>
    private void RefreshActionButtons()
    {
        var ready = !_running && !_savingArchive;
        var canStore = !_selfOnly && Upd.UpdateUrl is not null;
        var canGitHub = !_selfOnly && Upd.GitHubOffer is not null;
        _btnUpdate.Enabled = ready && canStore;
        _btnGitHub.Enabled = ready && canGitHub;
        _btnSaveStore.Enabled = ready && canStore;
        _btnSaveGitHub.Enabled = ready && canGitHub;
        _btnUpdateAll.Enabled = _selfStateKey == "self.latest" && !_massUpdateOpen && !_running;
        _btnDotnet.Enabled = ready;
        _btnFixAll.Enabled = ready && !_fixing;
        _btnCancel.Enabled = _running && _runCts is { IsCancellationRequested: false };
    }

    private static bool IsNewer(Artifact release)
    {
        var ours = string.IsNullOrWhiteSpace(Upd.A.Version) ? TargetVersion() : Upd.A.Version.Trim();
        if (!string.IsNullOrWhiteSpace(ours) && !string.IsNullOrWhiteSpace(release.Version)) return Catalog.VersionGreater(release.Version, ours);
        var built = string.IsNullOrWhiteSpace(Upd.A.Built) ? InstalledBuilt() : Upd.A.Built;
        return Catalog.StampKey(release.Built) > Catalog.StampKey(built);
    }

    /// <summary>GitHub предлагает версию новее установленной? Тогда он и основной канал.</summary>
    private static bool GitHubIsPreferred()
    {
        var offer = Upd.GitHubOffer;
        if (offer is null) return false;
        var installed = Upd.A.Version.Trim();
        return installed.Length == 0 || Catalog.VersionGreater(offer.Version, installed);
    }

    /// <summary>Основная кнопка: сначала GitHub, а если там нечего ставить — Sia Store.</summary>
    private async Task StartPrimaryAsync()
    {
        if (_running) return;
        if (GitHubIsPreferred()) await StartAsync(fromGitHub: true);
        else await StartAsync();
    }

    /// <summary>Наш резервный адрес для той же программы. По нему Net пробует HTTPS,
    /// затем HTTP по имени и HTTP по IP; скачанное сверяется с SHA из GitHub.</summary>
    private static string ReserveStoreUrl() =>
        Upd.A.Store.TrimEnd('/') + "/download/" + Uri.EscapeDataString(Upd.A.Id) + "?src=updater";

    /// <summary>Автозапуск только при реально доступной более новой версии. Равную версию никогда не ставим сами.</summary>
    private bool HasIncomingUpdate() =>
        !_selfOnly && (GitHubIsPreferred() || (_storeNewer && Upd.UpdateUrl is not null));

    private async Task AutoStartAsync()
    {
        if (!HasIncomingUpdate() || _running) return;
        var autoUrl = GitHubIsPreferred() ? Upd.GitHubOffer?.Url ?? "" : Upd.UpdateUrl ?? "";
        if (autoUrl.Length == 0) return;
        if (Attempts.TryGet(autoUrl, out var attemptedAt) && !Upd.AttemptRecorded)
        {
            var minutes = Math.Max(0, (int)(DateTimeOffset.UtcNow - attemptedAt).TotalMinutes);
            SetStatusKey("status.retry_wait", attemptedAt.ToLocalTime().ToString("HH:mm"), minutes);
            Log.Write("повтор: архив уже пробовали ставить — выходим");
            if (Upd.A.Auto) Ui(() => Close());
            return;
        }
        if (!Upd.AttemptRecorded) { Attempts.Record(autoUrl); Upd.AttemptRecorded = true; }
        await Task.Delay(700);
        await StartPrimaryAsync();
    }

    private async Task SaveAccessKeyAsync()
    {
        var error = UpdateKey.Save(_keyBox.Value);
        if (error.Length > 0)
        {
            SetStatusKey("key.failed");
            Log.Write("ключ доступа: " + error);
            return;
        }
        _keyBox.Value = "";
        if (UpdateKey.IsSet) SetStatusKey("key.saved", UpdateKey.Mask);
        else SetStatusKey("key.cleared");
        await ResolveAsync(force: true);
    }

    /// <summary>
    /// «Всё и сразу»: выбор папки, рекурсивное снятие метки «из интернета» и установка
    /// файлам метки целостности Medium. Тот же сценарий, что был в архиве до перерисовки шапки.
    /// </summary>
    private async Task PickFolderAndFixAllAsync()
    {
        if (_running || _fixing) return;
        using var dialog = new FolderBrowserDialog
        {
            Description = L.T("fixall.pick"),
            ShowNewFolderButton = false,
            UseDescriptionForTitle = true,
        };
        if (Directory.Exists(Upd.A.Dir)) dialog.SelectedPath = Upd.A.Dir;
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        await FixEverythingCoreAsync(dialog.SelectedPath);
    }

    private async Task<bool> FixEverythingCoreAsync(string dir)
    {
        if (_running || _fixing) return false;
        if (string.IsNullOrWhiteSpace(dir) || !Directory.Exists(dir))
        {
            SetStatusRaw(L.F("fixall.failed", 0, 1, L.T("fixall.missing")));
            return false;
        }

        _fixing = true;
        _btnFixAll.Enabled = false;
        Invalidate();
        try
        {
            Log.Write("всё сразу: старт — " + dir);
            SetStatusKey("fixall.unblocking");
            var unblocked = await Task.Run(() => Proc.UnblockTree(dir));
            Log.Write($"всё сразу: разблокировано файлов: {unblocked} — {dir}");

            if (!IsElevated())
            {
                if (Proc.RunElevated($"--fix-all \"{dir}\""))
                {
                    SetStatusKey("fixall.admin_started", unblocked);
                    Log.Write("всё сразу: запрошены права администратора");
                    return true;
                }
                SetStatusRaw(L.F("fixall.need_admin", unblocked));
                Log.Write("всё сразу: нет прав администратора");
                return false;
            }

            SetStatusKey("fixall.applying");
            var result = await Task.Run(() => Proc.FixIntegrityTree(dir));
            Log.Write($"всё сразу: {result.message}; разблокировано {unblocked}");
            if (result.ok)
            {
                SetStatusKey("fixall.done", result.files, unblocked);
                return true;
            }

            SetStatusRaw(L.F("fixall.failed", Math.Max(0, result.files - result.failed), result.failed, result.message));
            return false;
        }
        catch (Exception e)
        {
            Log.Write("всё сразу: ОШИБКА — " + e);
            SetStatusRaw(L.F("fixall.failed", 0, 1, e.Message));
            return false;
        }
        finally
        {
            _fixing = false;
            _btnFixAll.Enabled = true;
            Invalidate();
        }
    }

    private static bool IsElevated()
    {
        try
        {
            using var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
            return new System.Security.Principal.WindowsPrincipal(identity)
                .IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }

    private async Task InstallDotnetAsync()
    {
        if (_running || _savingArchive) return;
        _running = true; RefreshActionButtons();
        _fileProgress = 0; Upd.DownloadProgress = 0;
        try
        {
            var progress = new Progress<(int percent, string note)>(p => Ui(() =>
            {
                if (p.percent > 0 && p.percent <= 100) { _progress = Math.Min(100, p.percent); Upd.Progress = _progress; }
                SetStatusKey("status.dotnet_progress", _progress);
                Invalidate();
            }));
            var (ok, message) = await DotnetRuntime.InstallAsync(Upd.A.Store, progress);
            _progress = ok ? 100 : 0; Upd.Progress = _progress;
            SetStatusKey(ok ? "status.dotnet_done" : "status.dotnet_failed");
            Log.Write("рантайм: " + message);
        }
        finally
        {
            _btnDotnet.Enabled = true; _running = false; RestoreAfterRun();
            Invalidate();
        }
    }

    private void RestoreAfterRun()
    {
        RefreshActionButtons();
        _btnCancel.Enabled = false;
    }

    private void CancelCurrentRun()
    {
        var cts = _runCts;
        if (!_running || cts is null || cts.IsCancellationRequested) return;
        try { cts.Cancel(); }
        catch (ObjectDisposedException) { return; }
        _btnCancel.Enabled = false;
        Log.Write($"пользователь нажал «Остановить»: отмена текущей загрузки/обновления; версия до {Upd.InstalledBefore}; ожидалась {Upd.ExpectedVersion}; ZIP {Upd.DownloadFile}; получено {Upd.DownloadProgress}%");
        SetAction("status.cancelling");
    }

    private async Task StartAsync(bool fromGitHub = false)
    {
        if (_running) return;
        var github = fromGitHub ? Upd.GitHubOffer : null;
        var archiveUrl = fromGitHub ? github?.Url : Upd.UpdateUrl;
        var archiveSha = fromGitHub ? github?.Sha ?? "" : Upd.UpdateSha;
        if (archiveUrl is null || (fromGitHub && github is null)) { SetStatusKey("status.nothing_to_update"); return; }
        var candidateVersion = fromGitHub ? github?.Version ?? "" : Upd.AvailableVersion ?? "";
        var storeVersion = Upd.AvailableVersion ?? "";
        var installedBefore = TargetVersion();
        var installedBuildBefore = InstalledBuilt();
        var sourceName = fromGitHub ? "GitHub" : "Sia Store";
        var archiveName = fromGitHub ? github?.FileName ?? "" : (Upd.StoreFileName.Length > 0 ? Upd.StoreFileName : Upd.DownloadFile);

        Log.Write("=== ПРОВЕРКА ВЕРСИЙ ПЕРЕД ЗАГРУЗКОЙ ===");
        Log.Write($"версия ДО: установлено {installedBefore} (сборка {installedBuildBefore}); выбран источник {sourceName}; версия к установке {candidateVersion}; Sia Store предлагает {storeVersion}; ZIP {archiveName}; SHA-256 {archiveSha}");

        // Не даём тихо переустановить ту же/более старую версию или спутать отстающий GitHub с актуальным Store.
        var warnings = new List<string>();
        var sourcesDiffer = fromGitHub && github is not null && storeVersion.Length > 0 && !VersionGuard.Same(github.Version, storeVersion);
        var sameInstalled = installedBefore.Length > 0 && candidateVersion.Length > 0 && VersionGuard.Same(installedBefore, candidateVersion);
        var onlyAlreadyInstalled = sameInstalled && !sourcesDiffer;
        if (sourcesDiffer)
        {
            warnings.Add(L.F("warn.sources_differ", storeVersion, github!.Version));
            _mismatchAlertShown = true; // ручное предупреждение уже показано — автоматическое поверх него не нужно
        }
        if (candidateVersion.Length > 0)
        {
            if (sameInstalled) warnings.Add(L.F("warn.same_installed", installedBefore, candidateVersion));
            else if (Catalog.VersionGreater(installedBefore, candidateVersion)) warnings.Add(L.F("warn.downgrade", installedBefore, candidateVersion));
        }
        if (warnings.Count > 0)
        {
            var detail = onlyAlreadyInstalled ? L.F("version.same_installed.detail", installedBefore) : string.Join("\n", warnings);
            Log.Write((onlyAlreadyInstalled ? "АКТУАЛЬНАЯ ВЕРСИЯ УЖЕ УСТАНОВЛЕНА: " : "ПРЕДУПРЕЖДЕНИЕ О ВЕРСИЯХ: ") + detail.Replace("\n", " | "));
            var facts = new List<VersionFact>
            {
                new(L.T("version.label.installed"), installedBefore, L.T("version.note.installed"), VersionFactTone.Normal)
            };
            if (fromGitHub && github is not null)
            {
                var ghTone = onlyAlreadyInstalled ? VersionFactTone.Good : (!Catalog.VersionGreater(github.Version, installedBefore) ? VersionFactTone.Attention : VersionFactTone.Good);
                facts.Add(new(L.T("version.label.github"), github.Version, L.T("version.note.selected"), ghTone));
                if (storeVersion.Length > 0)
                    facts.Add(new(L.T("version.label.store"), storeVersion, L.T("version.note.store"), onlyAlreadyInstalled || Catalog.VersionGreater(storeVersion, installedBefore) ? VersionFactTone.Good : VersionFactTone.Normal));
            }
            else facts.Add(new(L.T("version.label.store"), candidateVersion, L.T("version.note.selected"), onlyAlreadyInstalled ? VersionFactTone.Good : VersionFactTone.Attention));
            var notice = onlyAlreadyInstalled
                ? new VersionNotice(L.T("version.title.same_installed"), L.F("version.same_installed.summary", installedBefore), facts, detail,
                    L.T("version.same_installed.advice"), L.T("version.same_installed.action"), L.T("version.close"), Danger: false)
                : new VersionNotice(sourcesDiffer ? L.T("version.title.mismatch") : L.T("version.title.check"),
                    L.T("version.confirm.summary"), facts, detail, L.T("warn.footer"), L.T("version.continue"), L.T("version.cancel"), Danger: false);
            var proceed = VersionWarningForm.Confirm(this, notice);
            Log.Write("решение пользователя: " + (onlyAlreadyInstalled
                ? (proceed ? "переустановить ту же версию" : "закрыть — установка не нужна")
                : (proceed ? "продолжить установку" : "отказаться — загрузка не начата")));
            if (!proceed) return;
        }
        var spaceProblem = SpaceProblem(out _, out _);
        if (spaceProblem is not null) { SetStatusRaw(spaceProblem, spaceFault: true); return; }

        Upd.InstalledBefore = installedBefore;
        Upd.ExpectedVersion = candidateVersion;
        Upd.InstalledAfter = "";
        Upd.ZipExeVersion = "";
        _sourceChosenByUser = true;
        _running = true; RefreshActionButtons(); _btnCancel.Enabled = true;
        if (fromGitHub && github is not null) SelectGitHubForDisplay(github);
        else SelectStoreForDisplay(resetPlan: true);
        Upd.State = "обновление";
        for (var i = 0; i < Updater.StepCount; i++) _steps[i] = 0;
        _progress = 0; Upd.Progress = 0; _fileProgress = 0; Upd.DownloadProgress = 0; ClearAction(); SetStatusKey("");
        Invalidate();
        using var cts = new CancellationTokenSource();
        _runCts = cts;
        var intentionalReinstall = false;
        try
        {
            await Updater.RunAsync(Upd.A, archiveUrl, archiveSha,
                (step, state) => Ui(() =>
                {
                    SetStep(step, state);
                    _btnCancel.Enabled = step == 0 && state == 1;
                    if (state == 2) SetStatusKey("steps.done" + step);
                }),
                percent => Ui(() => { _progress = Math.Clamp((int)Math.Round((double)percent), 0, 100); Upd.Progress = _progress; Invalidate(); }),
                action => Ui(() => { _actionRaw = action; _actionKey = ""; _actionArgs = Array.Empty<object?>(); Upd.Action = action; Invalidate(); }),
                filePercent => Ui(() =>
                {
                    _fileProgress = Math.Clamp((int)Math.Round((double)filePercent), 0, 100);
                    Upd.DownloadProgress = _fileProgress;
                    Invalidate();
                }),
                ct: cts.Token, expectedVersion: candidateVersion,
                backupUrl: fromGitHub ? ReserveStoreUrl() : "");

            if (!Upd.FilesReplaced)
            {
                Upd.InstalledAfter = "";
                Log.Write("=== БЕЗ ЗАМЕНЫ ФАЙЛОВ ===");
                Log.Write($"архив {Upd.DownloadFile} из {Upd.DownloadSource} скачан в {Upd.DownloadZipPath}, распакован в {Upd.ExtractDir}, но файлы установленной программы {Upd.A.Dir} не заменялись (комплект или --no-run); версия осталась {Upd.InstalledBefore}");
            }
            else
            {
                var actualAfter = ExeInspector.VersionOf(Path.Combine(Upd.A.Dir, Upd.A.Exe));
                Upd.InstalledAfter = actualAfter;
                Log.Write("=== ПОСЛЕ УСТАНОВКИ ===");
                Log.Write($"версия ДО {Upd.InstalledBefore} → ожидалось {Upd.ExpectedVersion} → фактически установлено {actualAfter}; источник {Upd.DownloadSource}; ZIP {Upd.DownloadFile}; скачано {Upd.DownloadZipPath}; распаковано {Upd.ExtractDir}; установлено в {Upd.A.Dir}");
                if (Upd.ExpectedVersion.Length > 0 && actualAfter.Length > 0 && actualAfter != "0.0.0" && !VersionGuard.Same(actualAfter, Upd.ExpectedVersion))
                    throw new VersionMismatchException($"после установки версия {actualAfter}, ожидалась {Upd.ExpectedVersion}", afterInstall: true);
                intentionalReinstall = sameInstalled && VersionGuard.Same(installedBefore, actualAfter);
                if (intentionalReinstall)
                {
                    // Пользователь сам выбрал переустановить уже установленную версию.
                    // Файлы заменены, запуск проверен — это успех, а не «версия не изменилась».
                    Log.Write($"повторная установка той же версии завершена успешно: {installedBefore} → {actualAfter}; источник {Upd.DownloadSource}; ZIP {Upd.DownloadFile}");
                }
                else if (Upd.InstalledBefore.Length > 0 && VersionGuard.Same(Upd.InstalledBefore, actualAfter))
                {
                    var facts = new List<VersionFact>
                    {
                        new(L.T("version.label.before"), Upd.InstalledBefore, L.T("version.note.installed"), VersionFactTone.Normal),
                        new(L.T("version.label.after"), actualAfter, L.T("version.note.actual"), VersionFactTone.Attention)
                    };
                    if (storeVersion.Length > 0)
                        facts.Add(new(L.T("version.label.store"), storeVersion, L.T("version.note.store"), Catalog.VersionGreater(storeVersion, actualAfter) ? VersionFactTone.Good : VersionFactTone.Normal));
                    var detail = L.F("version.detail.source", Upd.DownloadSource) + "\n" + L.F("version.detail.zip", Upd.DownloadFile);
                    var advice = storeVersion.Length > 0 && Catalog.VersionGreater(storeVersion, actualAfter)
                        ? L.F("version.unchanged.advice_newer", storeVersion, actualAfter)
                        : L.T("version.unchanged.advice_generic");
                    Log.Write($"ПРЕДУПРЕЖДЕНИЕ: установка завершилась, но версия НЕ ИЗМЕНИЛАСЬ — было {Upd.InstalledBefore}, стало {actualAfter}; источник {Upd.DownloadSource}; ZIP {Upd.DownloadFile}; Sia Store предлагает {storeVersion}");
                    var notice = new VersionNotice(L.T("version.title.unchanged"), L.T("version.unchanged.summary"), facts, detail, advice, L.T("version.ok"));
                    VersionWarningForm.Inform(this, notice);
                    Log.Write("предупреждение о неизменившейся версии показано пользователю");
                }
                else Log.Write($"результат по версии: {Upd.InstalledBefore} → {actualAfter} (версия изменилась)");
            }
            Upd.State = "готово";
            ClearAction();
            SetStatusKey(intentionalReinstall ? "status.reinstalled_same" : "", candidateVersion);
            for (var left = 5; left > 0; left--)
            {
                await Task.Delay(1000);
            }
            Close();
        }
        catch (VersionMismatchException ex)
        {
            Upd.State = "версии не совпали";
            _running = false; RestoreAfterRun(); ClearAction();
            Log.Write("ВЕРСИИ НЕ СОВПАЛИ — установка остановлена: " + ex.Message);
            var actual = ex.AfterInstall ? Upd.InstalledAfter : Upd.ZipExeVersion;
            var facts = new List<VersionFact>
            {
                new(L.T("version.label.expected"), Upd.ExpectedVersion, L.T("version.note.expected"), VersionFactTone.Normal),
                new(ex.AfterInstall ? L.T("version.label.installed_file") : L.T("version.label.in_zip"), actual, L.T("version.note.actual"), VersionFactTone.Attention),
                new(L.T("version.label.before"), Upd.InstalledBefore, L.T("version.note.installed"), VersionFactTone.Normal)
            };
            var lines = new List<string>
            {
                L.F("version.detail.source", Upd.DownloadSource),
                L.F("version.detail.zip", Upd.DownloadFile),
                L.F("version.detail.downloaded", Upd.DownloadZipPath),
                L.F("version.detail.extracted", Upd.ExtractDir)
            };
            if (ex.AfterInstall) lines.Add(L.F("version.detail.installed", Upd.A.Dir));
            var notice = new VersionNotice(
                ex.AfterInstall ? L.T("version.title.after_mismatch") : L.T("version.title.archive_mismatch"),
                ex.AfterInstall ? L.T("version.post.summary") : L.T("version.archive.summary"), facts,
                string.Join("\n", lines), L.T("version.mismatch.advice"), L.T("version.ok"), "", Danger: true);
            Log.Write("ПОКАЗАНО ОКНО ПРЕДУПРЕЖДЕНИЯ: версии не совпали; ожидалась " + Upd.ExpectedVersion + ", факт " + (ex.AfterInstall ? Upd.InstalledAfter : Upd.ZipExeVersion));
            VersionWarningForm.Inform(this, notice);
            SetStatusKey("status.version_mismatch");
        }
        catch (OperationCanceledException)
        {
            Upd.State = "остановлено";
            _running = false; RestoreAfterRun(); ClearAction();
            SetStatusKey("status.cancelled");
            Log.Write($"остановка завершена: загрузка прервана на {Upd.DownloadProgress}%; версия до {Upd.InstalledBefore}; ожидалась {Upd.ExpectedVersion}; ZIP {Upd.DownloadFile}; источник {Upd.DownloadSource}");
        }
        catch (NotEnoughSpaceException ex)
        {
            Upd.State = "ошибка"; _progress = 0; Upd.Progress = 0;
            SetAction("status.error_update"); SetStatusRaw(ex.Message, spaceFault: true);
            Log.Write("обновление не начато: " + ex.Message);
            _running = false; RestoreAfterRun();
        }
        catch (Exception ex)
        {
            Upd.State = "ошибка";
            SetAction("status.error_update");
            if (ex is ArchiveIntegrityException)
            {
                Log.Write("загрузка остановлена проверкой целостности HTTP-резерва: " + ex.Message + "; файлы программ не изменены");
                SetStatusKey("status.update_failed", ex.Message);
            }
            else if (Net.ClassifyTlsFailure(ex) is var tlsKind && tlsKind != TlsFailureKind.None)
            {
                var key = tlsKind == TlsFailureKind.CertificateChain ? "status.tls_certificate_failed" : "status.tls_handshake_failed";
                Log.Write($"обновление не началось: {Net.TlsDiagnosis(ex)}; источник {sourceName}; файлы программ не изменены; {ex.Message}");
                SetStatusKey("status.update_failed", L.F(key, sourceName));
            }
            else
            {
                SetStatusKey("status.update_failed", ex.Message);
            }
            _running = false; RestoreAfterRun();
        }
        finally
        {
            if (ReferenceEquals(_runCts, cts)) _runCts = null;
            _btnCancel.Enabled = false;
        }
        Invalidate();
    }

    /// <summary>
    /// Сохранить ZIP в выбранную пользователем папку, ничего не устанавливая.
    /// fromGitHub=false — строго Sia Store, true — строго GitHub. Один источник никогда
    /// не подменяет другой: пользователь сам выбрал, какой архив и откуда ему нужен.
    /// </summary>
    private async Task SaveArchiveAsync(bool fromGitHub)
    {
        if (_running || _savingArchive) return;
        var github = fromGitHub ? Upd.GitHubOffer : null;
        var archiveUrl = fromGitHub ? github?.Url : Upd.UpdateUrl;
        var archiveSha = fromGitHub ? github?.Sha ?? "" : Upd.UpdateSha;
        if (archiveUrl is null)
        {
            SetStatusKey(fromGitHub ? "status.nothing_to_save_github" : "status.nothing_to_save_store");
            return;
        }
        string fileName;
        try { fileName = Path.GetFileName(new Uri(archiveUrl).LocalPath); } catch { fileName = "update.zip"; }
        using var dialog = new SaveFileDialog
        {
            Title = L.T("dialog.save_title"),
            FileName = fileName,
            Filter = L.T("dialog.zip_filter")
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        await SaveArchiveToAsync(fromGitHub, dialog.FileName);
    }

    /// <summary>Общее ядро кнопок сохранения и диагностического канала: скачать выбранный источник, проверить SHA, не устанавливать.</summary>
    internal async Task<bool> SaveArchiveToAsync(bool fromGitHub, string targetPath)
    {
        if (_running || _savingArchive || string.IsNullOrWhiteSpace(targetPath)) return false;
        var github = fromGitHub ? Upd.GitHubOffer : null;
        var archiveUrl = fromGitHub ? github?.Url : Upd.UpdateUrl;
        var archiveSha = fromGitHub ? github?.Sha ?? "" : Upd.UpdateSha;
        if (archiveUrl is null)
        {
            SetStatusKey(fromGitHub ? "status.nothing_to_save_github" : "status.nothing_to_save_store");
            return false;
        }
        string fullPath;
        try { fullPath = Path.GetFullPath(targetPath); }
        catch (Exception ex) { SetStatusKey("status.archive_failed", ex.Message); return false; }
        _savingArchive = true;
        _progress = 0; _fileProgress = 0; Upd.Progress = 0; Upd.DownloadProgress = 0;
        RefreshActionButtons();
        SetStatusKey("status.downloading_archive");
        try
        {
            Log.Write($"сохранение архива: источник {(fromGitHub ? "GitHub" : "Sia Store")}; {archiveUrl} → {fullPath}; ожидаемый SHA-256 {archiveSha}");
            await Net.DownloadAsync(archiveUrl, fullPath, p => Ui(() =>
            {
                _progress = Math.Clamp((int)Math.Round((double)p), 0, 100);
                _fileProgress = _progress; Upd.Progress = _progress; Upd.DownloadProgress = _fileProgress;
                Invalidate();
            }), expectedSha: archiveSha);
            if (archiveSha.Length > 0)
            {
                try { Updater.VerifySha(fullPath, archiveSha, archiveUrl); }
                catch
                {
                    try { if (File.Exists(fullPath)) File.Delete(fullPath); } catch { }
                    throw;
                }
            }
            SetStatusKey(fromGitHub ? "status.archive_saved_github" : "status.archive_saved_store", fullPath);
            Log.Write($"архив сохранён без установки: {fullPath}; источник {(fromGitHub ? "GitHub" : "Sia Store")}; SHA-256 {(archiveSha.Length > 0 ? "проверен" : "не задан")}");
            return true;
        }
        catch (Exception ex)
        {
            if (ex is ArchiveIntegrityException)
            {
                SetStatusKey("status.archive_failed", ex.Message);
                Log.Write("сохранение архива остановлено проверкой целостности HTTP-резерва: " + ex.Message);
            }
            else if (Net.ClassifyTlsFailure(ex) is var tlsKind && tlsKind != TlsFailureKind.None)
            {
                var sourceName = fromGitHub ? "GitHub" : "Sia Store";
                var key = tlsKind == TlsFailureKind.CertificateChain ? "status.archive_failed_tls_certificate" : "status.archive_failed_tls_handshake";
                SetStatusKey("status.archive_failed", L.F(key, sourceName));
                Log.Write($"сохранение архива: {Net.TlsDiagnosis(ex)}; источник {sourceName}; файл не сохранён; {ex.Message}");
            }
            else
            {
                SetStatusKey("status.archive_failed", ex.Message);
                Log.Write("сохранение архива: ОШИБКА — " + ex.Message);
            }
            return false;
        }
        finally
        {
            _savingArchive = false;
            _progress = 0; _fileProgress = 0; Upd.Progress = 0; Upd.DownloadProgress = 0;
            RefreshActionButtons();
            Invalidate();
        }
    }

    private async Task RunSelfUpdateAsync()
    {
        if (Upd.A.NoSelf)
        {
            // Самообновление уже произошло и перезапустило новую версию с --no-self.
            // Повторно в сеть не ходим, но показываем нормальное итоговое состояние:
            // заполненный прогресс, «Установлена последняя версия» и доступную кнопку.
            _selfProgress = 100;
            SetSelfState("self.latest", Upd.Version);
            Log.Write($"самообновление: проверка пропущена (--no-self), установлена актуальная версия {Upd.Version}");
            return;
        }

        // 1. Самообновление тоже идёт с GitHub. Если там статуса нет,
        // GitHub недоступен или архив не установился — переходим к нашему Store.
        try
        {
            var github = await Task.Run(() => GitHubSource.Resolve("SiaGlobe-dev/SiaUpdater"));
            if (github.Offer is null)
            {
                Log.Write("самообновление GitHub: " + github.Error + " — переключаюсь на Sia Store");
            }
            else if (!Catalog.VersionGreater(github.Offer.Version, Upd.Version))
            {
                Log.Write($"самообновление GitHub: у нас {Upd.Version}, там {github.Offer.Version} — обновлений нет; проверяю Sia Store");
            }
            else
            {
                var version = github.Offer.Version;
                SelfUpdate.AvailableVersion = version;
                _selfProgress = 0;
                SetSelfState("self.downloading", version, 0);
                Upd.State = "самообновление";
                var installed = await SelfUpdate.InstallAsync(Upd.A, github.Offer.Url,
                    percent => Ui(() =>
                    {
                        _selfProgress = Math.Clamp((int)Math.Round((double)percent), 0, 100);
                        SetSelfState("self.downloading", version, _selfProgress);
                    }),
                    _ => { }, expectedSha: github.Offer.Sha,
                    backupUrl: Upd.A.Store.TrimEnd('/') + "/download/SiaUpdater?src=updater");
                if (installed)
                {
                    _selfProgress = 100;
                    SetSelfState("self.restarting");
                    await Task.Delay(800);
                    SelfUpdate.Relaunch(Environment.GetCommandLineArgs().Skip(1).ToArray());
                    _exiting = true;
                    Close();
                    return;
                }

                Log.Write("самообновление GitHub: не установилось — пробую Sia Store");
                SetSelfState("self.checking");
            }
        }
        catch (Exception e)
        {
            Log.Write("самообновление GitHub: " + e.Message + " — переключаюсь на Sia Store");
            SetSelfState("self.checking");
        }

        // 2. Резерв — наш Sia Store.
        try
        {
            SetSelfState("self.checking");
            var check = await Store.LoadAsync(Upd.A.Store);
            if (!check.Ok)
            {
                SetSelfState("self.store_unavailable");
                Log.Write("самообновление: " + check.Problem);
                return;
            }
            var offer = SelfUpdate.Find(check.Root!, Upd.A);
            if (offer.Url is null)
            {
                _selfProgress = 100;
                SetSelfState("self.latest", string.IsNullOrWhiteSpace(offer.Version) ? Upd.Version : offer.Version);
                return;
            }
            var url = offer.Url;
            var version = SelfUpdate.AvailableVersion ?? offer.Version;
            SetSelfState("self.downloading", version, 0);
            Upd.State = "самообновление";
            var installed = await SelfUpdate.InstallAsync(Upd.A, url,
                percent => Ui(() =>
                {
                    _selfProgress = Math.Clamp((int)Math.Round((double)percent), 0, 100);
                    SetSelfState("self.downloading", version, _selfProgress);
                }),
                _ => { }, expectedSha: offer.Sha);
            if (!installed)
            {
                _selfProgress = 100;
                SetSelfState("self.latest", Upd.Version);
                return;
            }
            _selfProgress = 100;
            SetSelfState("self.restarting");
            await Task.Delay(800);
            SelfUpdate.Relaunch(Environment.GetCommandLineArgs().Skip(1).ToArray());
            _exiting = true;
            Close();
        }
        catch (Exception e)
        {
            SetSelfState("self.failed");
            Log.Write("самообновление: " + e.Message);
        }
    }

    // ── порог свободного места ─────────────────────────────────────────────

    private void SaveSpaceThreshold()
    {
        _spaceGb = Math.Clamp(_slider.Value, 1, 1000);
        var saved = DiskSpace.SetMinFreeSpaceMb(_spaceGb * 1024);
        _diskMsgKey = saved ? "disk.saved" : "disk.save_failed";
        _diskMsgArgs = new object?[] { _spaceGb };
        _diskMsgError = !saved;
        _diskMsgUntil = Environment.TickCount64 + 3000;
        if (saved) Log.Write("порог места сохранён: " + _spaceGb + " ГБ");
        Invalidate();
    }

    /// <summary>Программная установка порога (канал диагностики): значение сразу сохраняется в config.json.</summary>
    public void SetSpaceThreshold(int gb)
    {
        _spaceGb = Math.Clamp(gb, 1, 1000);
        _slider.Value = _spaceGb;
        _diskMsgUntil = 0;
        SaveSpaceThreshold();
    }

    private void CheckFreeSpace()
    {
        var problem = SpaceProblem(out var freeMb, out var requiredMb);
        if (problem is not null)
        {
            SetStatusRaw(problem, spaceFault: true);
            Log.Write($"место на диске: мало — свободно {freeMb} МБ, требуется {requiredMb} МБ");
            return;
        }
        Log.Write($"место на диске: ОК — свободно {freeMb} МБ, порог {requiredMb} МБ ({SpaceTarget()})");
        SetStatusKey("");
        _spaceOkUntil = Environment.TickCount64 + 2000;
        Invalidate();
        _ = Task.Delay(2100).ContinueWith(_ => Ui(() => { _spaceOkUntil = 0; Invalidate(); }));
    }

    private void WarnIfLowSpace()
    {
        var problem = SpaceProblem(out _, out _);
        if (problem is not null) SetStatusRaw(problem, spaceFault: true);
    }

    // ── окно, трей, закрытие ───────────────────────────────────────────────

    private void CloseAction()
    {
        if (ConfigStore.MinimizeToTray && !_exiting)
        {
            HideToTray();
            return;
        }
        Close();
    }

    private void HideToTray()
    {
        try
        {
            if (_trayIcon is null)
            {
                var icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath) ?? SystemIcons.Application;
                _trayIcon = new NotifyIcon { Icon = icon, Text = L.T("app.title"), Visible = true };
                _trayIcon.DoubleClick += (_, _) => Ui(ShowFromTray);
            }
        }
        catch (Exception ex) { Log.Write("трей: " + ex.Message); }
        Hide();
    }

    private void ShowFromTray()
    {
        Show();
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Activate();
        BringToFront();
    }

    private void OnFormClosing(object? sender, FormClosingEventArgs e)
    {
        if (!_exiting && e.CloseReason == CloseReason.UserClosing && ConfigStore.MinimizeToTray)
        {
            e.Cancel = true;
            HideToTray();
            return;
        }
        _exiting = true;
        CloseSettings();
        try { _trayIcon?.Dispose(); } catch { }
        _trayIcon = null;
    }

    private void Ui(Action action)
    {
        if (IsDisposed) return;
        try
        {
            if (InvokeRequired) BeginInvoke(action);
            else action();
        }
        catch { }
    }

    // ── именованный канал \\.\pipe\sia.updater ──────────────────────────────

    private Task<JsonObject> OnUi(Func<JsonObject> work)
    {
        if (IsDisposed) return Task.FromResult(Fail("window disposed"));
        if (!InvokeRequired) return Task.FromResult(work());
        var tcs = new TaskCompletionSource<JsonObject>();
        try
        {
            BeginInvoke(new Action(() =>
            {
                try { tcs.TrySetResult(work()); }
                catch (Exception ex) { tcs.TrySetResult(Fail(ex.Message)); }
            }));
        }
        catch (Exception ex) { tcs.TrySetResult(Fail(ex.Message)); }
        return tcs.Task;
    }

    private Task<T> OnUiAsync<T>(Func<Task<T>> work)
    {
        if (IsDisposed) return Task.FromException<T>(new ObjectDisposedException(nameof(MainForm)));
        if (!InvokeRequired) return work();
        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            BeginInvoke(new Action(async () =>
            {
                try { tcs.TrySetResult(await work()); }
                catch (Exception ex) { tcs.TrySetException(ex); }
            }));
        }
        catch (Exception ex) { tcs.TrySetException(ex); }
        return tcs.Task;
    }

    private static JsonObject Fail(string message) => new() { ["ok"] = false, ["error"] = message };

    private JsonObject StatusJson()
    {
        var steps = new JsonArray();
        foreach (var s in _steps) steps.Add(s);
        var current = -1;
        for (var i = 0; i < _steps.Length; i++) { if (_steps[i] == 1) { current = i; break; } }
        if (current < 0) for (var i = 0; i < _steps.Length; i++) if (_steps[i] == 2) current = i;
        var o = new JsonObject
        {
            ["ok"] = true,
            ["version"] = Upd.Version,
            ["build"] = Upd.Build,
            ["mode"] = Upd.Mode,
            ["theme"] = ThemeManager.Current.Id,
            ["theme_name"] = ThemeManager.Current.DisplayName,
            ["lang"] = L.Lang,
            ["language"] = L.Lang,
            ["target"] = string.IsNullOrWhiteSpace(Upd.A.Name) ? Upd.A.Id : Upd.A.Name,
            ["target_id"] = Upd.A.Id,
            ["state"] = Upd.State,
            ["state_text"] = StatusText(),
            ["step"] = current,
            ["steps"] = steps,
            ["progress"] = _progress,
            ["download_progress"] = _fileProgress,
            ["installed_before"] = Upd.InstalledBefore,
            ["expected_version"] = Upd.ExpectedVersion,
            ["installed_after"] = Upd.InstalledAfter,
            ["zip_exe_version"] = Upd.ZipExeVersion,
            ["download_zip_path"] = Upd.DownloadZipPath,
            ["extract_dir"] = Upd.ExtractDir,
            ["files_replaced"] = Upd.FilesReplaced,
            ["threshold_gb"] = _spaceGb,
            ["slider"] = new JsonObject
            {
                ["min"] = 1,
                ["max"] = 1000,
                ["step"] = 1,
                ["value"] = _spaceGb
            },
            ["font_size"] = ConfigStore.FontSize,
            ["zoom"] = Math.Round(ConfigStore.Scale, 2),
            ["scale"] = Math.Round(ConfigStore.Scale, 2),
            ["ui_scale"] = Math.Round(ConfigStore.UiScale, 3),
            ["font_slider"] = new JsonObject
            {
                ["min"] = 14,
                ["max"] = 32,
                ["step"] = 1,
                ["value"] = ConfigStore.FontSize
            },
            ["zoom_slider"] = new JsonObject
            {
                ["min"] = 0.8,
                ["max"] = 1.4,
                ["step"] = 0.05,
                ["value"] = Math.Round(ConfigStore.Scale, 2)
            },
            ["self_progress"] = _selfProgress,
            ["self_state"] = _selfStateKey.Length > 0 ? L.F(_selfStateKey, _selfStateArgs) : "",
            ["updating"] = _running,
            ["fixing"] = _fixing,
            ["hide_sensitive"] = _hideSensitive,
            ["settings_open"] = _settings is not null && !_settings.IsDisposed && _settings.Visible,
            ["settings_nominal"] = _settings is not null && !_settings.IsDisposed,
            ["settings_handle"] = _settings is not null && !_settings.IsDisposed && _settings.IsHandleCreated ? _settings.Handle.ToInt64() : 0,
            ["pipe"] = "\\\\.\\pipe\\" + UpdaterPipe.PipeName,
            ["pipe_active"] = _pipe.Listening,
            ["pipe_connections"] = _pipe.Connections,
            ["store"] = Upd.A.Store,
            ["available_version"] = _availableVersion,
            ["store_available"] = Upd.UpdateUrl is not null,
            ["store_version"] = Upd.AvailableVersion,
            ["store_lookup_done"] = _storeLookupDone,
            ["store_file"] = Upd.StoreFileName,
            ["store_url"] = Upd.UpdateUrl ?? "",
            ["store_sha256"] = Upd.UpdateSha,
            ["download_file"] = Upd.DownloadFile,
            ["download_source"] = Upd.DownloadSource,
            ["download_url"] = Upd.DownloadUrl,
            ["download_origin"] = Upd.DownloadOrigin,
            ["github_visible"] = _btnGitHub.Visible,
            ["github_enabled"] = _btnGitHub.Enabled,
            ["github_version"] = Upd.GitHubOffer?.Version ?? "",
            ["github_tag"] = Upd.GitHubOffer?.Tag ?? "",
            ["github_file"] = Upd.GitHubOffer?.FileName ?? "",
            ["github_url"] = Upd.GitHubOffer?.Url ?? "",
            ["github_sha256"] = Upd.GitHubOffer?.Sha ?? "",
            ["github_repo"] = Upd.GitHubOffer?.Repo ?? "",
            ["github_problem"] = Upd.GitHubProblem,
            ["buttons"] = new JsonObject
            {
                ["update"] = new JsonObject { ["x"] = _btnUpdate.Left, ["y"] = _btnUpdate.Top, ["w"] = _btnUpdate.Width, ["h"] = _btnUpdate.Height, ["enabled"] = _btnUpdate.Enabled, ["text"] = _btnUpdate.Label },
                ["github"] = new JsonObject { ["x"] = _btnGitHub.Left, ["y"] = _btnGitHub.Top, ["w"] = _btnGitHub.Width, ["h"] = _btnGitHub.Height, ["visible"] = _btnGitHub.Visible, ["enabled"] = _btnGitHub.Enabled, ["text"] = _btnGitHub.Label },
                ["cancel"] = new JsonObject { ["x"] = _btnCancel.Left, ["y"] = _btnCancel.Top, ["w"] = _btnCancel.Width, ["h"] = _btnCancel.Height, ["enabled"] = _btnCancel.Enabled, ["text"] = _btnCancel.Label },
                ["save_store"] = new JsonObject { ["x"] = _btnSaveStore.Left, ["y"] = _btnSaveStore.Top, ["w"] = _btnSaveStore.Width, ["h"] = _btnSaveStore.Height, ["enabled"] = _btnSaveStore.Enabled, ["text"] = _btnSaveStore.Label },
                ["save_github"] = new JsonObject { ["x"] = _btnSaveGitHub.Left, ["y"] = _btnSaveGitHub.Top, ["w"] = _btnSaveGitHub.Width, ["h"] = _btnSaveGitHub.Height, ["enabled"] = _btnSaveGitHub.Enabled, ["text"] = _btnSaveGitHub.Label },
                ["dotnet"] = new JsonObject { ["x"] = _btnDotnet.Left, ["y"] = _btnDotnet.Top, ["w"] = _btnDotnet.Width, ["h"] = _btnDotnet.Height, ["enabled"] = _btnDotnet.Enabled, ["text"] = _btnDotnet.Label },
                ["close"] = new JsonObject { ["x"] = _btnCloseWindow.Left, ["y"] = _btnCloseWindow.Top, ["w"] = _btnCloseWindow.Width, ["h"] = _btnCloseWindow.Height, ["enabled"] = _btnCloseWindow.Enabled, ["text"] = _btnCloseWindow.Label },
                ["fix_all"] = new JsonObject { ["x"] = _btnFixAll.Left, ["y"] = _btnFixAll.Top, ["w"] = _btnFixAll.Width, ["h"] = _btnFixAll.Height, ["enabled"] = _btnFixAll.Enabled && !_running && !_fixing, ["text"] = _btnFixAll.Label }
            },
            ["info_rect"] = new JsonObject
            {
                ["x"] = (int)Math.Round(_rightCard.X + 22f * K),
                ["y"] = (int)Math.Round(_rightCard.Y + 374f * K),
                ["w"] = (int)Math.Round(_rightCard.Width - 44f * K),
                ["h"] = (int)Math.Round(_progressAnchorY - 64f * K - (_rightCard.Y + 374f * K))
            }
        };
        return o;
    }

    private async Task<JsonObject> HandlePipe(JsonObject req, CancellationToken ct)
    {
        var cmd = (req["cmd"] ?? req["command"] ?? "").ToString().Trim().ToLowerInvariant();
        string Arg(params string[] names)
        {
            foreach (var n in names)
                if (req[n] is not null) return req[n]!.ToString().Trim();
            return "";
        }
        switch (cmd)
        {
            case "status":
            case "info":
                return await OnUi(StatusJson);
            case "set_theme":
                {
                    var id = Arg("theme", "id", "value", "name");
                    return await OnUi(() =>
                    {
                        if (!SetTheme(id)) { var f = Fail("unknown theme: " + id); f["themes"] = new JsonArray("luma-1", "vectra-9", "kiber-7"); return f; }
                        return StatusJson();
                    });
                }
            case "set_lang":
            case "set_language":
                {
                    var lang = Arg("lang", "language", "value", "id");
                    var code = L.Normalize(lang);
                    if (lang.Length == 0 || !L.Languages.Contains(code)) return Fail("unknown language: " + lang);
                    return await OnUi(() => { SetLanguage(code); return StatusJson(); });
                }
            case "open_settings":
                return await OnUi(() => { OpenSettings(); return StatusJson(); });
            case "close_settings":
                return await OnUi(() => { CloseSettings(); return StatusJson(); });
            case "scroll_settings":
                {
                    var pos = Arg("position", "value", "y", "to");
                    return await OnUi(() =>
                    {
                        if (_settings is null || _settings.IsDisposed) return Fail("settings not open");
                        _settings.ScrollSettings(pos);
                        return StatusJson();
                    });
                }
            case "set_font_size":
            case "set_font":
                {
                    var raw = Arg("value", "font_size", "font", "px");
                    if (!int.TryParse(raw, out var px) || px < 14 || px > 32) return Fail("font_size must be integer 14..32");
                    return await OnUi(() => SetFontSizePx(px) ? StatusJson() : Fail("font_size must be integer 14..32"));
                }
            case "set_zoom":
            case "set_scale":
            case "set_ui_scale":
                {
                    var raw = Arg("value", "zoom", "scale").Replace(',', '.');
                    if (!double.TryParse(raw, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var zoom) || zoom < 0.8 - 0.0001 || zoom > 1.4 + 0.0001)
                        return Fail("zoom must be 0.8..1.4 with step 0.05");
                    return await OnUi(() => SetZoom(zoom) ? StatusJson() : Fail("zoom must be 0.8..1.4 with step 0.05"));
                }
            case "set_threshold":
            case "set_space_gb":
                {
                    var raw = Arg("value", "gb", "threshold");
                    if (!int.TryParse(raw, out var gb) || gb < 1 || gb > 1000) return Fail("threshold must be 1..1000");
                    return await OnUi(() => { SetSpaceThreshold(gb); return StatusJson(); });
                }
            case "fix_all":
            case "fix_all_tree":
                {
                    var path = Arg("path", "dir", "folder").Trim('"');
                    if (path.Length == 0) return Fail("path is required");
                    try { path = Path.GetFullPath(path); }
                    catch (Exception ex) { return Fail("invalid path: " + ex.Message); }
                    if (!Directory.Exists(path)) return Fail("folder not found: " + path);
                    if (_running || _fixing) return Fail("busy");
                    try
                    {
                        var fixedOk = await OnUiAsync(() => FixEverythingCoreAsync(path));
                        return await OnUi(() =>
                        {
                            var state = StatusJson();
                            state["fix_all_ok"] = fixedOk;
                            if (!fixedOk)
                            {
                                state["ok"] = false;
                                state["error"] = StatusText();
                            }
                            return state;
                        });
                    }
                    catch (Exception ex) { return Fail(ex.Message); }
                }
            case "save_archive":
            case "save_zip":
                {
                    var source = Arg("source", "from").ToLowerInvariant();
                    var isGitHub = source is "github" or "gh";
                    if (!isGitHub && source is not ("store" or "siaplc" or "shop"))
                        return Fail("source must be store or github");
                    var target = Arg("out", "path", "file");
                    if (target.Length == 0) return Fail("path is required");
                    if (_running || _savingArchive) return Fail("busy");
                    try
                    {
                        var savedOk = await OnUiAsync(() => SaveArchiveToAsync(isGitHub, target));
                        return await OnUi(() =>
                        {
                            var state = StatusJson();
                            state["save_ok"] = savedOk;
                            if (!savedOk)
                            {
                                state["ok"] = false;
                                state["error"] = StatusText();
                            }
                            return state;
                        });
                    }
                    catch (Exception ex) { return Fail(ex.Message); }
                }
            case "screenshot":
                {
                    var target = Arg("window", "target", "what").ToLowerInvariant();
                    var outPng = Arg("out", "path", "file");
                    var theme = Arg("theme");
                    var lang = Arg("lang", "language");
                    return await OnUi(() =>
                    {
                        if (theme.Length > 0 && !SetTheme(theme)) return Fail("unknown theme: " + theme);
                        if (lang.Length > 0) SetLanguage(lang);
                        if (target.StartsWith("settings")) OpenSettings();
                        return CaptureScreenshot(target, outPng);
                    });
                }
            default:
                return Fail("unknown command: " + cmd);
        }
    }

    private JsonObject CaptureScreenshot(string target, string outPng)
    {
        var want = string.IsNullOrWhiteSpace(target) ? "auto" : target;
        Form? form = want.StartsWith("settings") || (want == "auto" && _settings is not null && !_settings.IsDisposed && _settings.Visible)
            ? _settings
            : this;
        if (form is null || form.IsDisposed) return Fail("window not available");
        if (form is SettingsForm && (form.WindowState == FormWindowState.Minimized)) form.WindowState = FormWindowState.Normal;
        if (!form.Visible) { if (form == this) ShowFromTray(); else form.Show(this); }

        var oldMainMask = _hideSensitive;
        if (!_hideSensitive) ApplySensitive(true);
        var oldSetMask = true;
        if (_settings is not null && !_settings.IsDisposed) { oldSetMask = _settings.HideSensitive; _settings.ApplySensitiveMask(true); }

        var wasTopMost = form.TopMost;
        try
        {
            form.TopMost = true;
            form.Activate();
            form.BringToFront();
            form.Refresh();
            Application.DoEvents();
            Thread.Sleep(180);
            Application.DoEvents();
            form.Refresh();

            var bounds = form.Bounds;
            var width = Math.Max(1, form.Width);
            var height = Math.Max(1, form.Height);
            var suffix = form == this ? "main" : "settings";
            var path = string.IsNullOrWhiteSpace(outPng)
                ? Path.Combine(Path.GetTempPath(), "sia-updater-shots", $"sia-updater-{suffix}-{ThemeManager.Current.Id}-{L.Lang}-{DateTime.Now:yyyyMMdd-HHmmss-fff}.png")
                : Path.GetFullPath(outPng);
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            using (var bmp = new Bitmap(width, height, PixelFormat.Format32bppArgb))
            {
                form.DrawToBitmap(bmp, new Rectangle(0, 0, width, height));
                bmp.Save(path, ImageFormat.Png);
            }
            var res = new JsonObject
            {
                ["ok"] = true,
                ["path"] = path,
                ["width"] = width,
                ["height"] = height,
                ["window"] = suffix,
                ["theme"] = ThemeManager.Current.Id,
                ["theme_name"] = ThemeManager.Current.DisplayName,
                ["lang"] = L.Lang,
                ["language"] = L.Lang,
                ["version"] = Upd.Version,
                ["hide_sensitive"] = true,
                ["footer_right"] = "● " + L.T("footer.pipe_on") + " · " + L.T("app.title") + " v" + Upd.Version + " · " + Upd.Mode
            };
            return res;
        }
        catch (Exception ex) { return Fail("screenshot failed: " + ex.Message); }
        finally
        {
            try { form.TopMost = wasTopMost; } catch { }
            if (_hideSensitive != oldMainMask) ApplySensitive(oldMainMask);
            if (_settings is not null && !_settings.IsDisposed && _settings.HideSensitive != oldSetMask) _settings.ApplySensitiveMask(oldSetMask);
        }
    }
}
