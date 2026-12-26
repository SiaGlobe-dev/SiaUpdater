/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
// MANIFEST-FOOTER-MIT — метка относится к подвалу главной формы, здесь её нет.
using System;
using System.Drawing;
using System.Windows.Forms;

namespace SiaUpdater;

/// <summary>Отдельное красное окно-предупреждение, когда свободного места меньше порога.</summary>
public sealed class SpaceWarningForm : Form
{
    public SpaceWarningForm(string problem)
    {
        Text = "Мало свободного места";
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MinimizeBox = false;
        MaximizeBox = false;
        ShowInTaskbar = false;
        var k = UiFonts.K;
        ClientSize = new Size((int)Math.Round(660f * k), (int)Math.Round(404f * k));
        BackColor = Color.FromArgb(254, 226, 226);
        Font = UiFonts.Ui(18);

        var banner = new Panel
        {
            Location = new Point(0, 0),
            Size = new Size(ClientSize.Width, (int)Math.Round(76f * k)),
            BackColor = Color.FromArgb(185, 28, 28)
        };
        var title = new Label
        {
            Text = "Мало свободного места на диске",
            ForeColor = Color.White,
            Font = UiFonts.Ui(24, FontStyle.Bold),
            AutoSize = false,
            Location = new Point((int)Math.Round(22f * k), 0),
            Size = new Size((int)Math.Round(616f * k), (int)Math.Round(76f * k)),
            TextAlign = ContentAlignment.MiddleLeft
        };
        banner.Controls.Add(title);

        var text = new Label
        {
            Text = problem,
            ForeColor = Color.FromArgb(127, 29, 29),
            Font = UiFonts.Ui(20, FontStyle.Bold),
            AutoSize = false,
            Location = new Point((int)Math.Round(24f * k), (int)Math.Round(96f * k)),
            Size = new Size((int)Math.Round(612f * k), (int)Math.Round(120f * k))
        };

        var note = new Label
        {
            Text = "Обновление заблокировано. Освободите место на диске " +
                   "и нажмите «⟳» для повторной проверки.",
            ForeColor = Color.FromArgb(153, 27, 27),
            Font = UiFonts.Ui(18),
            AutoSize = false,
            Location = new Point((int)Math.Round(24f * k), (int)Math.Round(230f * k)),
            Size = new Size((int)Math.Round(612f * k), (int)Math.Round(84f * k))
        };

        var ok = new Button
        {
            Text = "Понятно",
            Size = new Size((int)Math.Round(180f * k), (int)Math.Round(50f * k)),
            Location = new Point((int)Math.Round(456f * k), (int)Math.Round(326f * k)),
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(185, 28, 28),
            ForeColor = Color.White,
            Font = UiFonts.Ui(18, FontStyle.Bold)
        };
        ok.FlatAppearance.BorderSize = 0;
        ok.Click += (_, _) =>
        {
            DialogResult = DialogResult.OK;
            Close();
        };

        Controls.Add(banner);
        Controls.Add(text);
        Controls.Add(note);
        Controls.Add(ok);
        AcceptButton = ok;
        CancelButton = ok;
    }
}
