/* MIT License · Copyright (c) 2026 Elena Me, SiaGlobe, SiaPLC. Source: https://siaplc.ru · Part of SIA GLOBE Ecosystem. · MANIFEST-CODE-MIT */
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace SiaUpdater;

/// <summary>
/// «Обновить везде»: показывает соседние папки Sia* и установленные в них версии.
/// Автоматически отмечает только отстающие программы: установленная версия
/// должна быть строго меньше версии release в каталоге Sia Store. Более новые
/// и экспериментальные сборки не трогаем.
/// </summary>
public sealed class UpdateAllForm : Form
{
    private sealed class ProgramRow
    {
        public string Folder = "";
        public string Name = "";
        public string Dir = "";
        public string ExeName = "";
        public string Installed = "";
        public string Latest = "";
        public bool NeedsUpdate;
        public bool Done;
        public int GridRow;
    }

    private readonly string _root;
    private readonly List<ProgramRow> _rows = new();
    private readonly DataGridView _grid = new();
    private readonly Label _heading = new();
    private readonly Label _note = new();
    private readonly Label _summary = new();
    private readonly Label _progressText = new();
    private readonly ProgressBar _progress = new();
    private readonly ThemedButton _btnAll = new();
    private readonly ThemedButton _btnMin = new() { Kind = ButtonKind.Ghost, IconKind = "min" };
    private readonly ThemedButton _btnMax = new() { Kind = ButtonKind.Ghost, IconKind = "max" };
    private readonly ThemedButton _btnClose = new() { Kind = ButtonKind.Ghost, IconKind = "close" };
    private readonly Panel _footer = new();
    private readonly float _k;
    private readonly float _headerH;
    private readonly Font _fontHeader;
    private bool _busy;
    private bool _scanned;

    public UpdateAllForm(string? root = null)
    {
        _root = string.IsNullOrWhiteSpace(root) ? DefaultRoot() : root.Trim();
        _k = (float)ConfigStore.UiScale;
        _headerH = 56f * _k;
        _fontHeader = UiFonts.Ui(24, FontStyle.Bold);
        var t = ThemeManager.Current;
        BackColor = t.Col("bg", Color.WhiteSmoke);
        ForeColor = t.Col("text", Color.Black);
        Font = UiFonts.Ui(18);
        Text = L.T("updateall.title");
        StartPosition = FormStartPosition.CenterParent;
        // Стандарт SiaGlobe: собственная шапка и панель, без системной рамки старого образца.
        FormBorderStyle = FormBorderStyle.None;
        AutoScaleMode = AutoScaleMode.None;
        DoubleBuffered = true;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        MinimizeBox = false;
        MaximizeBox = false;
        ShowInTaskbar = false;
        var work = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1920, 1080);
        var designW = Math.Min((int)Math.Round(1080f * _k), Math.Max(860, work.Width - 40));
        var designH = Math.Min((int)Math.Round(680f * _k), Math.Max(520, work.Height - 40));
        ClientSize = new Size(designW, designH);
        MinimumSize = new Size(Math.Min((int)Math.Round(860f * _k), designW),
            Math.Min((int)Math.Round(520f * _k), designH));
        KeyPreview = true;

        _heading.Text = L.F("updateall.root_fmt", _root);
        _heading.Font = UiFonts.Ui(20, FontStyle.Bold);
        _heading.ForeColor = t.Col("text", Color.Black);
        _heading.AutoEllipsis = true;
        _heading.Location = new Point((int)Math.Round(20 * _k), (int)Math.Round(14 * _k));
        _heading.Size = new Size(ClientSize.Width - (int)Math.Round(40 * _k), (int)Math.Round(28 * _k));
        _heading.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;

        _note.Text = L.T("updateall.note");
        _note.Font = UiFonts.Ui(16);
        _note.ForeColor = t.Col("muted", Color.DimGray);
        // Пояснение переносится по словам целиком: при крупном шрифте оно не прячется
        // за многоточием. Высоту под фактическое число строк считает LayoutContent.
        _note.AutoEllipsis = false;
        _note.Location = new Point((int)Math.Round(20 * _k), (int)Math.Round(48 * _k));
        _note.Size = new Size(ClientSize.Width - (int)Math.Round(40 * _k), (int)Math.Round(26 * _k));
        _note.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;

        BuildGrid(t);
        _summary.Text = L.T("updateall.loading");
        _summary.Font = UiFonts.Ui(18, FontStyle.Bold);
        _summary.ForeColor = t.Col("text", Color.Black);
        _summary.Location = new Point((int)Math.Round(20 * _k), ClientSize.Height - (int)Math.Round(110 * _k));
        _summary.Size = new Size(ClientSize.Width - (int)Math.Round(40 * _k), (int)Math.Round(26 * _k));
        _summary.Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
        _summary.AutoEllipsis = true;

        _progress.Location = new Point(20, ClientSize.Height - 72);
        _progress.Size = new Size(ClientSize.Width - (int)Math.Round(40 * _k), Math.Max(1, (int)Math.Round(16 * _k)));
        _progress.Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
        _progress.Minimum = 0;
        _progress.Maximum = 100;
        _progress.Style = ProgressBarStyle.Continuous;

        _progressText.Text = "";
        _progressText.Font = UiFonts.Ui(16);
        _progressText.ForeColor = t.Col("muted", Color.DimGray);
        _progressText.Location = new Point((int)Math.Round(20 * _k), ClientSize.Height - (int)Math.Round(56 * _k));
        _progressText.Size = new Size(ClientSize.Width - (int)Math.Round(40 * _k), (int)Math.Round(26 * _k));
        _progressText.Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
        _progressText.AutoEllipsis = true;

        foreach (var system in new[] { _btnMin, _btnMax, _btnClose })
        {
            system.Font = UiFonts.Ui(18);
            system.Size = new Size((int)Math.Round(36 * _k), (int)Math.Round(32 * _k));
            system.Anchor = AnchorStyles.None;
            system.RefreshLook();
        }
        _btnMin.Click += (_, _) => WindowState = FormWindowState.Minimized;
        _btnMax.Click += (_, _) => ToggleMaximize();
        _btnClose.Click += (_, _) => Close();

        _btnAll.Kind = ButtonKind.Primary;
        _btnAll.Label = L.T("updateall.apply");
        _btnAll.Font = UiFonts.Ui(18, FontStyle.Bold);
        _btnAll.Size = new Size((int)Math.Round(210 * _k), (int)Math.Round(42 * _k));
        _btnAll.Enabled = false;
        _btnAll.Click += async (_, _) => await RunOutdatedAsync();

        // Панель действий стандартной формы: одна основная кнопка «Обновить»;
        // закрытие — крестиком в собственной шапке, как в форме настроек.
        _footer.Name = "ActionsPanel";
        _footer.BackColor = t.Col("header", Color.WhiteSmoke);
        _footer.Paint += (_, e) =>
        {
            using var line = new Pen(t.Col("line", Color.Gainsboro), 1f);
            e.Graphics.DrawLine(line, 0, 0, _footer.Width, 0);
        };
        _footer.Controls.Add(_btnAll);
        _btnAll.RefreshLook();

        // Содержимое и панель раскладываются от фактического размера клиентской
        // области после масштабирования DPI — поэтому кнопки не подрезаются.
        foreach (Control c in new Control[] { _heading, _note, _grid, _summary, _progress, _progressText, _footer })
            c.Anchor = AnchorStyles.None;
        Controls.AddRange(new Control[] { _heading, _note, _grid, _summary, _progress, _progressText, _footer, _btnMin, _btnMax, _btnClose });
        LayoutContent();
        Resize += (_, _) => { if (WindowState != FormWindowState.Minimized) { LayoutContent(); Invalidate(); } };
        Load += (_, _) => LayoutContent();
        Shown += async (_, _) => await ScanAsync();
        MouseDown += (_, e) =>
        {
            if (e.Button != MouseButtons.Left || e.Y > _headerH || _btnMin.Bounds.Contains(e.Location)
                || _btnMax.Bounds.Contains(e.Location) || _btnClose.Bounds.Contains(e.Location)) return;
            if (e.Clicks >= 2) ToggleMaximize();
            else DragHeader();
        };
        KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Escape && !_busy) Close();
        };
        FormClosing += (_, e) =>
        {
            if (_busy) e.Cancel = true;
        };
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool ReleaseCapture();
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

    private void DragHeader()
    {
        ReleaseCapture();
        SendMessage(Handle, 0xA1, (IntPtr)0x2, IntPtr.Zero);
    }

    private void ToggleMaximize()
    {
        WindowState = WindowState == FormWindowState.Maximized ? FormWindowState.Normal : FormWindowState.Maximized;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        var t = ThemeManager.Current;
        using (var bg = new SolidBrush(t.Col("bg", Color.WhiteSmoke))) g.FillRectangle(bg, ClientRectangle);
        using (var hb = new SolidBrush(t.Col("header", Color.White))) g.FillRectangle(hb, 0, 0, ClientSize.Width, _headerH);
        using (var line = new Pen(t.Col("line", Color.Gray), 1f)) g.DrawLine(line, 0, _headerH - 1f, ClientSize.Width, _headerH - 1f);

        // Та же шапка, что у SiaUpdater SettingsForm и эталона SiaBlank:
        // логотип слева, название, системные кнопки справа.
        var iconSize = 28f * _k;
        var icon = new RectangleF(16f * _k, (_headerH - iconSize) / 2f, iconSize, iconSize);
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
        UiKit.Text(g, Text, _fontHeader, new Rectangle((int)Math.Round(54 * _k), 0, Math.Max(80, ClientSize.Width - (int)Math.Round(200 * _k)), (int)_headerH),
            t.Col("header_text", Color.Black), TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }

    private void LayoutContent()
    {
        var w = ClientSize.Width;
        var h = ClientSize.Height;
        if (w < 200 || h < 200) return;
        var k = _k;
        var side = (int)Math.Round(20 * k);
        var systemGap = (int)Math.Round(8 * k);
        var systemW = (int)Math.Round(36 * k);
        var systemH = (int)Math.Round(32 * k);
        var systemRight = (int)Math.Round(8 * k);
        var systemY = (int)((_headerH - systemH) / 2f);
        var sx = w - systemRight - systemW;
        _btnClose.SetBounds(sx, systemY, systemW, systemH); sx -= systemW + systemGap;
        _btnMax.SetBounds(sx, systemY, systemW, systemH); sx -= systemW + systemGap;
        _btnMin.SetBounds(sx, systemY, systemW, systemH);

        var contentTop = (int)_headerH + (int)Math.Round(14 * k);
        _heading.SetBounds(side, contentTop, Math.Max(100, w - side * 2),
            Math.Max((int)Math.Round(28 * k), _heading.Font.Height + (int)Math.Round(4 * k)));
        var noteW = Math.Max(100, w - side * 2);
        var noteMeasured = TextRenderer.MeasureText(_note.Text, _note.Font, new Size(noteW, int.MaxValue),
            TextFormatFlags.WordBreak | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix);
        _note.SetBounds(side, _heading.Bottom + (int)Math.Round(2 * k), noteW,
            Math.Max((int)Math.Round(26 * k), noteMeasured.Height + (int)Math.Round(8 * k)));

        var footerH = Math.Max((int)Math.Round(68 * k), _btnAll.Height + (int)Math.Round(24 * k));
        _footer.SetBounds(0, h - footerH, w, footerH);
        var btnY = Math.Max((int)Math.Round(6 * k), (footerH - _btnAll.Height) / 2);
        _btnAll.SetBounds(Math.Max(side, w - side - _btnAll.Width), btnY, _btnAll.Width, _btnAll.Height);

        var summaryH = Math.Max((int)Math.Round(26 * k), _summary.Font.Height + (int)Math.Round(4 * k));
        var progressTextH = Math.Max((int)Math.Round(26 * k), _progressText.Font.Height + (int)Math.Round(4 * k));
        var progressTextY = _footer.Top - (int)Math.Round(14 * k) - progressTextH;
        var progressY = progressTextY - (int)Math.Round(6 * k) - _progress.Height;
        var summaryY = progressY - (int)Math.Round(6 * k) - summaryH;
        _summary.SetBounds(side, summaryY, Math.Max(100, w - side * 2), summaryH);
        _progress.SetBounds(side, progressY, Math.Max(100, w - side * 2), _progress.Height);
        _progressText.SetBounds(side, progressTextY, Math.Max(100, w - side * 2), progressTextH);

        var gridTop = _note.Bottom + (int)Math.Round(10 * k);
        _grid.SetBounds(side, gridTop, Math.Max(100, w - side * 2),
            Math.Max((int)Math.Round(100 * k), summaryY - (int)Math.Round(12 * k) - gridTop));
    }

    private static string DefaultRoot()
    {
        var own = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return Path.GetDirectoryName(own) ?? own;
    }

    private void BuildGrid(UpdTheme t)
    {
        _grid.BackgroundColor = t.Col("panel", Color.White);
        _grid.ForeColor = t.Col("text", Color.Black);
        _grid.BorderStyle = BorderStyle.None;
        _grid.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
        _grid.GridColor = t.Col("line", Color.Gainsboro);
        _grid.EnableHeadersVisualStyles = false;
        _grid.ColumnHeadersBorderStyle = DataGridViewHeaderBorderStyle.None;
        _grid.ColumnHeadersDefaultCellStyle.BackColor = t.Col("panel_alt", Color.WhiteSmoke);
        _grid.ColumnHeadersDefaultCellStyle.ForeColor = t.Col("text", Color.Black);
        _grid.ColumnHeadersDefaultCellStyle.SelectionBackColor = t.Col("panel_alt", Color.WhiteSmoke);
        _grid.ColumnHeadersDefaultCellStyle.SelectionForeColor = t.Col("text", Color.Black);
        _grid.ColumnHeadersDefaultCellStyle.Font = UiFonts.Ui(16, FontStyle.Bold);
        _grid.ColumnHeadersDefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleLeft;
        _grid.ColumnHeadersDefaultCellStyle.WrapMode = DataGridViewTriState.True;
        // Двухстрочные локализованные заголовки колонок не обрезаются: высота
        // резервирует две строки фактического шрифта плюс внутренние отступы.
        _grid.ColumnHeadersHeight = Math.Max((int)Math.Round(56 * _k),
            _grid.ColumnHeadersDefaultCellStyle.Font.Height * 2 + (int)Math.Round(12 * _k));
        _grid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
        _grid.RowHeadersVisible = false;
        _grid.RowTemplate.Height = (int)Math.Round(36 * _k);
        _grid.AllowUserToAddRows = false;
        _grid.AllowUserToDeleteRows = false;
        _grid.AllowUserToResizeRows = false;
        _grid.MultiSelect = false;
        _grid.ReadOnly = true;
        _grid.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        _grid.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
        _grid.ShowCellToolTips = true;
        _grid.DefaultCellStyle.BackColor = t.Col("panel", Color.White);
        _grid.DefaultCellStyle.ForeColor = t.Col("text", Color.Black);
        _grid.DefaultCellStyle.SelectionBackColor = t.Col("accent_soft", Color.FromArgb(255, 240, 224));
        _grid.DefaultCellStyle.SelectionForeColor = t.Col("text", Color.Black);
        _grid.DefaultCellStyle.Font = UiFonts.Ui(18);
        _grid.DefaultCellStyle.Padding = new Padding((int)Math.Round(6 * _k), 0, (int)Math.Round(6 * _k), 0);
        _grid.AlternatingRowsDefaultCellStyle.BackColor = t.Col("panel_alt", Color.FromArgb(250, 250, 250));
        _grid.Columns.Add(Column("updateall.col_folder", 32));
        _grid.Columns.Add(Column("updateall.col_installed", 17));
        _grid.Columns.Add(Column("updateall.col_latest", 17));
        _grid.Columns.Add(Column("updateall.col_status", 34));
    }

    private static DataGridViewTextBoxColumn Column(string key, int weight) => new()
    {
        HeaderText = L.T(key),
        FillWeight = weight,
        SortMode = DataGridViewColumnSortMode.NotSortable,
        ReadOnly = true
    };

    /// <summary>Прочитать версии SiaUpdater.exe внутри каждой соседней папки Sia*.</summary>
    public async Task ScanAsync()
    {
        if (_busy) return;
        _btnAll.Enabled = false;
        _btnClose.Enabled = false;
        _summary.Text = L.T("updateall.loading");
        _progressText.Text = "";
        _progress.Value = 0;
        _grid.Rows.Clear();
        _rows.Clear();
        _scanned = false;
        try
        {
            // Никаких сетевых каталогов и версий чужих программ: только то,
            // что реально лежит в папке — ProductVersion файла SiaUpdater.exe.
            var dirs = Directory.Exists(_root)
                ? Directory.GetDirectories(_root)
                    .Where(d => Path.GetFileName(d).StartsWith("Sia", StringComparison.OrdinalIgnoreCase))
                    .OrderBy(d => Path.GetFileName(d), StringComparer.OrdinalIgnoreCase).ToList()
                : new List<string>();
            var current = Upd.Version;
            foreach (var dir in dirs)
            {
                var id = Path.GetFileName(dir);
                var exePath = Path.Combine(dir, "SiaUpdater.exe");
                var exists = File.Exists(exePath);
                var installed = exists ? ExeInspector.VersionOf(exePath) : "";
                var row = new ProgramRow
                {
                    Folder = id, Name = id, Dir = dir,
                    ExeName = exists ? "SiaUpdater.exe" : "",
                    Installed = installed, Latest = exists ? current : "—"
                };

                string stateKey;
                string tone;
                if (!exists) { stateKey = "updateall.status_no_updater"; tone = "muted"; }
                else if (installed.Length == 0 || installed == "0.0.0") { stateKey = "updateall.status_no_version"; tone = "muted"; }
                else if (Catalog.VersionGreater(current, installed))
                {
                    row.NeedsUpdate = true;
                    stateKey = "updateall.status_outdated"; tone = "accent";
                }
                else if (Catalog.VersionGreater(installed, current)) { stateKey = "updateall.status_newer"; tone = "muted"; }
                else { stateKey = "updateall.status_current"; tone = "green"; }
                AddRow(row, stateKey, tone);
            }
            _scanned = true;
            await Task.CompletedTask;
        }
        catch (Exception e)
        {
            Log.Write("обновить везде: сканирование не удалось — " + e);
            _summary.Text = L.F("updateall.scan_failed", Short(e.Message));
        }
        finally
        {
            _btnClose.Enabled = true;
            RefreshSummary(final: false);
        }
    }

    private void SetState(ProgramRow row, string key, string tone)
    {
        if (row.GridRow < _grid.Rows.Count && _grid.Rows[row.GridRow].Tag is ProgramRow)
        {
            var cell = _grid.Rows[row.GridRow].Cells[3];
            cell.Value = L.T(key);
            var t = ThemeManager.Current;
            cell.Style.ForeColor = tone switch
            {
                "accent" => t.Col("accent_hover", Color.DarkOrange),
                "green" => t.Col("green", Color.Green),
                "alarm" => t.Col("alarm", Color.Firebrick),
                _ => t.Col("muted", Color.DimGray)
            };
            _grid.InvalidateRow(row.GridRow);
        }
    }

    private void AddRow(ProgramRow row, string key, string tone)
    {
        row.GridRow = _grid.Rows.Add(row.Folder, row.Installed.Length > 0 ? row.Installed : "—", row.Latest, "");
        _grid.Rows[row.GridRow].Tag = row;
        _grid.Rows[row.GridRow].Cells[0].ToolTipText = row.Name + Environment.NewLine + row.Dir;
        if (row.ExeName.Length > 0)
            _grid.Rows[row.GridRow].Cells[1].ToolTipText = row.ExeName + Environment.NewLine
                + Path.Combine(row.Dir, row.ExeName) + Environment.NewLine + "ProductVersion именно этого exe";
        _rows.Add(row);
        SetState(row, key, tone);
    }

    private void RefreshSummary(bool final)
    {
        var need = _rows.Count(r => r.NeedsUpdate);
        _summary.Text = final && need == 0
            ? L.F("updateall.ready_fmt", _rows.Count(r => r.Done), _rows.Count(r => r.Done || r.NeedsUpdate))
            : L.F("updateall.count_fmt", _rows.Count, need);
        _btnAll.Enabled = !_busy && _scanned && need > 0;
        _btnAll.Label = L.T("updateall.apply");
        _btnAll.RefreshLook();
    }

    /// <summary>Заменить только старые копии SiaUpdater.exe на работающую текущую версию.</summary>
    private async Task RunOutdatedAsync()
    {
        if (_busy) return;
        var targets = _rows.Where(r => r.NeedsUpdate && !r.Done).ToList();
        if (targets.Count == 0) return;
        _busy = true;
        _btnAll.Enabled = false;
        _btnClose.Enabled = false;
        _grid.ClearSelection();
        var ok = 0;
        var failed = 0;
        var total = targets.Count;
        var sourceExe = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "SiaUpdater.exe");
        var sourceDir = AppContext.BaseDirectory;
        Log.Write($"обновить везде: старт, старых копий SiaUpdater {total}, текущая версия {Upd.Version}, источник '{sourceExe}', папка '{_root}'");
        try
        {
            for (var index = 0; index < targets.Count; index++)
            {
                var row = targets[index];
                _progress.Value = 0;
                _progressText.Text = L.F("updateall.running_fmt", row.Folder, index + 1, total);
                row.GridRow = _rows.IndexOf(row);
                _grid.ClearSelection();
                _grid.Rows[row.GridRow].Selected = true;
                _grid.FirstDisplayedScrollingRowIndex = row.GridRow;
                UpdateRowProgress(row, 0, index + 1, total);
                var temp = Path.Combine(row.Dir, "SiaUpdater.exe.sia-new");
                try
                {
                    // Обновляем только вложенный SiaUpdater.exe (и его встроенные словари).
                    // Саму программу SiaEdit/SiaPogoda и её файлы не трогаем.
                    var targetExe = Path.Combine(row.Dir, "SiaUpdater.exe");
                    Log.Write($"обновить везде: {index + 1}/{total} — {row.Folder}: SiaUpdater {row.Installed} → {Upd.Version}");
                    var targetLang = Path.Combine(row.Dir, "lang_SiaUpdater");
                    var sourceLang = Path.Combine(sourceDir, "lang_SiaUpdater");
                    Directory.CreateDirectory(targetLang);
                    foreach (var language in new[] { "ru.json", "en.json", "zh.json" })
                    {
                        var from = Path.Combine(sourceLang, language);
                        if (File.Exists(from)) File.Copy(from, Path.Combine(targetLang, language), true);
                    }
                    File.WriteAllText(Path.Combine(targetLang, ".embedded-version"), Upd.Version, new UTF8Encoding(false));

                    if (File.Exists(temp)) File.Delete(temp);
                    File.Copy(sourceExe, temp, true);
                    File.Move(temp, targetExe, true);

                    var after = ExeInspector.VersionOf(targetExe);
                    if (!VersionGuard.Same(after, Upd.Version))
                        throw new InvalidOperationException($"после замены SiaUpdater.exe имеет версию {after}, ожидалась {Upd.Version}");
                    UpdateRowProgress(row, 100, index + 1, total);
                    row.Done = true;
                    row.NeedsUpdate = false;
                    row.Installed = after;
                    _grid.Rows[row.GridRow].Cells[1].Value = after;
                    SetState(row, "updateall.status_done", "green");
                    ok++;
                    Log.Write($"обновить везде: {row.Folder}\\SiaUpdater.exe обновлён до {after}");
                }
                catch (Exception e)
                {
                    failed++;
                    Log.Write($"обновить везде: {row.Folder} — ошибка: {e}");
                    try { if (File.Exists(temp)) File.Delete(temp); } catch { }
                    row.Installed = ExeInspector.VersionOf(Path.Combine(row.Dir, "SiaUpdater.exe"));
                    _grid.Rows[row.GridRow].Cells[1].Value = row.Installed.Length > 0 ? row.Installed : "—";
                    ShowFailure(row, e);
                }
                _progress.Value = 100;
                await Task.Yield();
            }
        }
        finally
        {
            _busy = false;
            _btnClose.Enabled = true;
            var need = _rows.Count(r => r.NeedsUpdate);
            _summary.Text = failed == 0
                ? L.F("updateall.ready_fmt", ok, total)
                : L.F("updateall.failed_fmt", ok, total, failed);
            _progressText.Text = _summary.Text;
            _btnAll.Enabled = need > 0;
            Log.Write($"обновить везде: итог — обновлено копий SiaUpdater {ok}, ошибок {failed}, осталось старых {need}");
        }
    }

    private void UpdateRowProgress(ProgramRow row, int percent, int ordinal, int total)
    {
        _progress.Value = Math.Clamp(percent, 0, 100);
        _progressText.Text = L.F("updateall.running_fmt", row.Folder, ordinal, total);
        var cell = _grid.Rows[row.GridRow].Cells[3];
        cell.Value = L.F("updateall.status_updating", percent);
        cell.Style.ForeColor = ThemeManager.Current.Col("accent_hover", Color.DarkOrange);
    }

    private void ShowFailure(ProgramRow row, Exception e)
    {
        var message = Short(Net.FaultOf(e));
        if (message.Length > 100) message = message[..100] + "…";
        var cell = _grid.Rows[row.GridRow].Cells[3];
        cell.Value = L.F("updateall.status_failed", message);
        cell.Style.ForeColor = ThemeManager.Current.Col("alarm", Color.Firebrick);
    }

    private static string Short(string text)
    {
        var line = (text ?? "").Replace("\r", " ").Replace("\n", " ").Trim();
        return line.Length > 240 ? line[..240] + "…" : line;
    }
}
