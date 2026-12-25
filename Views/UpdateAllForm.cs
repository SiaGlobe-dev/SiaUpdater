/* MIT License · Copyright (c) 2026 Elena Me, SiaGlobe, SiaPLC. Source: https://siaplc.ru · Part of SIA GLOBE Ecosystem. · MANIFEST-CODE-MIT */
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Linq;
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
        public string Url = "";
        public string Sha = "";
        public bool NeedsUpdate;
        public bool Done;
        public int GridRow;
    }

    private readonly string _root;
    private readonly bool _launchAfter;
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
    private readonly Font _fontHeader = UiKit.UiFont(14f, FontStyle.Bold);
    private const float HeaderH = 56f;
    private JsonObject? _catalog;
    private bool _busy;
    private bool _scanned;

    public UpdateAllForm(string? root = null, bool launchAfter = true)
    {
        _root = string.IsNullOrWhiteSpace(root) ? DefaultRoot() : root.Trim();
        _launchAfter = launchAfter;
        var t = ThemeManager.Current;
        BackColor = t.Col("bg", Color.WhiteSmoke);
        ForeColor = t.Col("text", Color.Black);
        Font = UiKit.UiFont(10.5f);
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
        ClientSize = new Size(1080, 680);
        MinimumSize = new Size(860, 520);
        KeyPreview = true;

        _heading.Text = L.F("updateall.root_fmt", _root);
        _heading.Font = UiKit.UiFont(11f, FontStyle.Bold);
        _heading.ForeColor = t.Col("text", Color.Black);
        _heading.AutoEllipsis = true;
        _heading.Location = new Point(20, 14);
        _heading.Size = new Size(ClientSize.Width - 40, 27);
        _heading.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;

        _note.Text = L.T("updateall.note");
        _note.Font = UiKit.UiFont(9.4f);
        _note.ForeColor = t.Col("muted", Color.DimGray);
        _note.AutoEllipsis = true;
        _note.Location = new Point(20, 43);
        _note.Size = new Size(ClientSize.Width - 40, 24);
        _note.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;

        BuildGrid(t);
        _summary.Text = L.T("updateall.loading");
        _summary.Font = UiKit.UiFont(10f, FontStyle.Bold);
        _summary.ForeColor = t.Col("text", Color.Black);
        _summary.Location = new Point(20, ClientSize.Height - 100);
        _summary.Size = new Size(ClientSize.Width - 40, 24);
        _summary.Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
        _summary.AutoEllipsis = true;

        _progress.Location = new Point(20, ClientSize.Height - 72);
        _progress.Size = new Size(ClientSize.Width - 40, 16);
        _progress.Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
        _progress.Minimum = 0;
        _progress.Maximum = 100;
        _progress.Style = ProgressBarStyle.Continuous;

        _progressText.Text = "";
        _progressText.Font = UiKit.UiFont(9.2f);
        _progressText.ForeColor = t.Col("muted", Color.DimGray);
        _progressText.Location = new Point(20, ClientSize.Height - 51);
        _progressText.Size = new Size(ClientSize.Width - 40, 22);
        _progressText.Anchor = AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right;
        _progressText.AutoEllipsis = true;

        foreach (var system in new[] { _btnMin, _btnMax, _btnClose })
        {
            system.Font = UiKit.UiFont(12f);
            system.Size = new Size(36, 32);
            system.Anchor = AnchorStyles.None;
            system.RefreshLook();
        }
        _btnMin.Click += (_, _) => WindowState = FormWindowState.Minimized;
        _btnMax.Click += (_, _) => ToggleMaximize();
        _btnClose.Click += (_, _) => Close();

        _btnAll.Kind = ButtonKind.Primary;
        _btnAll.Label = L.T("updateall.apply");
        _btnAll.Font = UiKit.UiFont(11f, FontStyle.Bold);
        _btnAll.Size = new Size(210, 42);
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
            if (e.Button != MouseButtons.Left || e.Y > HeaderH || _btnMin.Bounds.Contains(e.Location)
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
        using (var hb = new SolidBrush(t.Col("header", Color.White))) g.FillRectangle(hb, 0, 0, ClientSize.Width, HeaderH);
        using (var line = new Pen(t.Col("line", Color.Gray), 1f)) g.DrawLine(line, 0, HeaderH - 1f, ClientSize.Width, HeaderH - 1f);

        // Та же шапка, что у SiaUpdater SettingsForm и эталона SiaBlank:
        // логотип слева, название, системные кнопки справа.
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
        UiKit.Text(g, Text, _fontHeader, new Rectangle(54, 0, Math.Max(80, ClientSize.Width - 200), (int)HeaderH),
            t.Col("header_text", Color.Black), TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
    }

    private void LayoutContent()
    {
        var w = ClientSize.Width;
        var h = ClientSize.Height;
        if (w < 200 || h < 200) return;
        const int side = 20;
        const int systemGap = 8, systemW = 36, systemH = 32, systemRight = 8;
        var systemY = (int)((HeaderH - systemH) / 2f);
        var sx = w - systemRight - systemW;
        _btnClose.SetBounds(sx, systemY, systemW, systemH); sx -= systemW + systemGap;
        _btnMax.SetBounds(sx, systemY, systemW, systemH); sx -= systemW + systemGap;
        _btnMin.SetBounds(sx, systemY, systemW, systemH);

        var contentTop = (int)HeaderH + 14;
        _heading.SetBounds(side, contentTop, Math.Max(100, w - side * 2), Math.Max(27, _heading.Font.Height + 4));
        _note.SetBounds(side, _heading.Bottom + 2, Math.Max(100, w - side * 2), Math.Max(24, _note.Font.Height + 4));

        var footerH = Math.Max(68, _btnAll.Height + 24);
        _footer.SetBounds(0, h - footerH, w, footerH);
        var btnY = Math.Max(6, (footerH - _btnAll.Height) / 2);
        _btnAll.SetBounds(Math.Max(side, w - side - _btnAll.Width), btnY, _btnAll.Width, _btnAll.Height);

        var summaryH = Math.Max(24, _summary.Font.Height + 4);
        var progressTextH = Math.Max(22, _progressText.Font.Height + 4);
        var progressTextY = _footer.Top - 14 - progressTextH;
        var progressY = progressTextY - 6 - _progress.Height;
        var summaryY = progressY - 6 - summaryH;
        _summary.SetBounds(side, summaryY, Math.Max(100, w - side * 2), summaryH);
        _progress.SetBounds(side, progressY, Math.Max(100, w - side * 2), _progress.Height);
        _progressText.SetBounds(side, progressTextY, Math.Max(100, w - side * 2), progressTextH);

        var gridTop = _note.Bottom + 10;
        _grid.SetBounds(side, gridTop, Math.Max(100, w - side * 2), Math.Max(100, summaryY - 12 - gridTop));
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
        _grid.ColumnHeadersDefaultCellStyle.Font = UiKit.UiFont(10.2f, FontStyle.Bold);
        _grid.ColumnHeadersDefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleLeft;
        _grid.ColumnHeadersHeight = 42;
        _grid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
        _grid.RowHeadersVisible = false;
        _grid.RowTemplate.Height = 36;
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
        _grid.DefaultCellStyle.Font = UiKit.UiFont(10.5f);
        _grid.DefaultCellStyle.Padding = new Padding(6, 0, 6, 0);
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

    /// <summary>Перечитать папки, каталог и установленные версии. Во время работы не вызывать.</summary>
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
            var dirs = Directory.Exists(_root)
                ? Directory.GetDirectories(_root)
                    .Where(d => Path.GetFileName(d).StartsWith("Sia", StringComparison.OrdinalIgnoreCase))
                    .OrderBy(d => Path.GetFileName(d), StringComparer.OrdinalIgnoreCase).ToList()
                : new List<string>();

            var check = await Store.LoadAsync(Upd.A.Store, force: true);
            if (!check.Ok)
            {
                _summary.Text = L.F("updateall.catalog_failed", check.Problem);
                return;
            }
            _catalog = check.Root;
            foreach (var dir in dirs)
            {
                var id = Path.GetFileName(dir);
                var exePath = ExecutableFor(dir, id);
                var installed = exePath.Length > 0 ? ExeInspector.VersionOf(exePath) : "";
                var entry = Catalog.Entry(_catalog!, id);
                var artifact = entry is null ? null : Catalog.Release(entry);
                var row = new ProgramRow
                {
                    Folder = id, Name = entry?["name"]?.GetValue<string>() ?? id, Dir = dir,
                    ExeName = exePath.Length > 0 ? Path.GetFileName(exePath) : "",
                    Installed = installed, Latest = artifact?.Version ?? "—"
                };

                string stateKey;
                string tone;
                if (exePath.Length == 0) { stateKey = "updateall.status_unknown"; tone = "muted"; }
                else if (artifact is null) { stateKey = "updateall.status_no_release"; tone = "muted"; }
                else if (id.Equals("SiaUpdater", StringComparison.OrdinalIgnoreCase)) { stateKey = "updateall.status_self"; tone = "muted"; }
                else if (installed.Length == 0 || installed == "0.0.0") { stateKey = "updateall.status_no_version"; tone = "muted"; }
                else if (Catalog.VersionGreater(artifact.Version, installed))
                {
                    row.NeedsUpdate = true;
                    row.Url = Catalog.UrlForProgram(Upd.A.Store, id, artifact, _catalog);
                    row.Sha = artifact.Sha;
                    stateKey = "updateall.status_outdated"; tone = "accent";
                }
                else if (Catalog.VersionGreater(installed, artifact.Version)) { stateKey = "updateall.status_newer"; tone = "muted"; }
                else { stateKey = "updateall.status_current"; tone = "green"; }
                AddRow(row, stateKey, tone);
            }
            _scanned = true;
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

    private string ExecutableFor(string dir, string id)
    {
        var exact = Path.Combine(dir, id + ".exe");
        if (File.Exists(exact)) return exact;
        try
        {
            // Несколько старых программ названы иначе — берём единственный exe верхнего уровня.
            var candidates = Directory.GetFiles(dir, "*.exe", SearchOption.TopDirectoryOnly)
                .Where(p => !Path.GetFileName(p).Equals("SiaUpdater.exe", StringComparison.OrdinalIgnoreCase))
                .ToArray();
            return candidates.Length == 1 ? candidates[0] : "";
        }
        catch { return ""; }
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

    /// <summary>Обновить только отстающие; более новые и равные версии не выбираются.</summary>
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
        Log.Write($"обновить везде: старт, старых программ {total}, папка '{_root}'");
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
                try
                {
                    // Как и одиночное обновление: GitHub первым, Sia Store — резерв.
                    // Берём GitHub, только если он не старше версии, уже найденной в Store.
                    var chosenUrl = row.Url;
                    var chosenSha = row.Sha;
                    var backupUrl = "";
                    var sourceName = "Sia Store";
                    var chosenFileName = "";
                    var github = GitHubSource.Resolve("SiaGlobe-dev/" + row.Folder);
                    if (github.Offer is { } offer
                        && Catalog.VersionGreater(offer.Version, row.Installed)
                        && !Catalog.VersionGreater(row.Latest, offer.Version))
                    {
                        chosenUrl = offer.Url;
                        chosenSha = offer.Sha;
                        chosenFileName = offer.FileName;
                        backupUrl = row.Url;
                        sourceName = "GitHub";
                        row.Latest = offer.Version;
                        row.Url = offer.Url;
                        row.Sha = offer.Sha;
                        _grid.Rows[row.GridRow].Cells[2].Value = offer.Version;
                        Log.Write($"обновить везде: {row.Folder} — GitHub {offer.Version} выбран первым, Sia Store резерв");
                    }
                    else
                    {
                        var why = github.Offer is null ? github.Error : "версия GitHub " + github.Offer.Version;
                        Log.Write($"обновить везде: {row.Folder} — GitHub не выбран ({why}) — источник Sia Store");
                    }
                    var a = new Args
                    {
                        Id = row.Folder, Name = row.Name, Dir = row.Dir, Exe = row.ExeName,
                        Version = row.Installed, Mode = "release", Store = Upd.A.Store,
                        Log = true, NoRun = !_launchAfter, NoSelf = true
                    };
                    Log.Write($"обновить везде: {index + 1}/{total} — {row.Folder}: {row.Installed} → {row.Latest}");
                    Upd.DownloadSource = sourceName;
                    Upd.DownloadFile = chosenFileName.Length > 0
                        ? chosenFileName : Path.GetFileName(new Uri(chosenUrl).LocalPath);
                    Upd.DownloadUrl = chosenUrl;
                    Upd.DownloadOrigin = sourceName;
                    await Updater.RunAsync(a, chosenUrl, chosenSha,
                        (_, _) => { },
                        percent => _progress.Value = Math.Clamp(percent, 0, 100),
                        _ => { },
                        percent => UpdateRowProgress(row, percent, index + 1, total),
                        ct: System.Threading.CancellationToken.None,
                        expectedVersion: row.Latest,
                        backupUrl: backupUrl);

                    var after = ExeInspector.VersionOf(Path.Combine(row.Dir, row.ExeName));
                    if (!VersionGuard.Same(after, row.Latest))
                        throw new InvalidOperationException($"после обновления установлена {after}, ожидалась {row.Latest}");
                    row.Done = true;
                    row.NeedsUpdate = false;
                    row.Installed = after;
                    _grid.Rows[row.GridRow].Cells[1].Value = after;
                    SetState(row, "updateall.status_done", "green");
                    ok++;
                    Log.Write($"обновить везде: {row.Folder} обновлена до {after}");
                }
                catch (Exception e)
                {
                    failed++;
                    Log.Write($"обновить везде: {row.Folder} — ошибка: {e}");
                    row.Installed = ExeInspector.VersionOf(Path.Combine(row.Dir, row.ExeName));
                    _grid.Rows[row.GridRow].Cells[1].Value = row.Installed.Length > 0 ? row.Installed : "—";
                    ShowFailure(row, e);
                }
                _progress.Value = 100;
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
            Log.Write($"обновить везде: итог — обновлено {ok}, ошибок {failed}, осталось требовать обновления {need}");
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
