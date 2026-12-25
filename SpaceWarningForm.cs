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
        ClientSize = new Size(660, 340);
        BackColor = Color.FromArgb(254, 226, 226);
        Font = new Font("Segoe UI", 11f);

        var banner = new Panel
        {
            Location = new Point(0, 0),
            Size = new Size(660, 72),
            BackColor = Color.FromArgb(185, 28, 28)
        };
        var title = new Label
        {
            Text = "Мало свободного места на диске",
            ForeColor = Color.White,
            Font = new Font("Segoe UI", 16f, FontStyle.Bold),
            AutoSize = false,
            Location = new Point(22, 0),
            Size = new Size(616, 72),
            TextAlign = ContentAlignment.MiddleLeft
        };
        banner.Controls.Add(title);

        var text = new Label
        {
            Text = problem,
            ForeColor = Color.FromArgb(127, 29, 29),
            Font = new Font("Segoe UI", 12.5f, FontStyle.Bold),
            AutoSize = false,
            Location = new Point(24, 92),
            Size = new Size(612, 120)
        };

        var note = new Label
        {
            Text = "Обновление заблокировано. Освободите место на диске " +
                   "и нажмите «⟳» для повторной проверки.",
            ForeColor = Color.FromArgb(153, 27, 27),
            Font = new Font("Segoe UI", 11.5f),
            AutoSize = false,
            Location = new Point(24, 218),
            Size = new Size(612, 54)
        };

        var ok = new Button
        {
            Text = "Понятно",
            Size = new Size(180, 46),
            Location = new Point(456, 276),
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(185, 28, 28),
            ForeColor = Color.White,
            Font = new Font("Segoe UI", 12f, FontStyle.Bold)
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
