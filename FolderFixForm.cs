/* MIT License · Copyright (c) 2026 Elena Me · SiaPLC-AiStudio (SiaGlobe, SiaPLC) · Source: https://siaplc.ru · MANIFEST-CODE-MIT */
// MANIFEST-FOOTER-MIT — метка относится к подвалу главной формы, здесь её нет.
using System;
using System.Drawing;
using System.Windows.Forms;

namespace SiaUpdater;

/// Отдельная форма «Папка: всё сразу…»: здесь лежит текст-комментарий, а действие —
/// по кнопке «Выполнить». Так нижняя полоса главной формы свободна под подвал.
public sealed class FolderFixForm : Form
{
    public FolderFixForm()
    {
        Text = "Папка: всё сразу…";
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MinimizeBox = false;
        MaximizeBox = false;
        var k = UiFonts.K;
        ClientSize = new Size((int)Math.Round(760f * k), (int)Math.Round(340f * k));
        BackColor = Color.FromArgb(238, 243, 250);
        Font = UiFonts.Ui(18);

        var title = new Label
        {
            Text = "Папка: всё сразу…",
            Font = UiFonts.Ui(24, FontStyle.Bold),
            ForeColor = Color.FromArgb(21, 76, 166),
            AutoSize = true,
            Location = new Point((int)Math.Round(24f * k), (int)Math.Round(18f * k))
        };

        var text = new Label
        {
            Text = "Снимает у всех файлов программы метку «из интернета» (SmartScreen) " +
                   "и ставит метку целостности Medium через icacls. " +
                   "Понадобятся права администратора.\r\n\r\n" +
                   "Делать это стоит, если Windows после скачивания архива ругается на файлы " +
                   "или значок в трее не появляется. Операция меняет права файлов рядом с программой, " +
                   "поэтому выполняется только по этой кнопке.",
            Font = UiFonts.Ui(18),
            ForeColor = Color.FromArgb(36, 64, 107),
            AutoSize = false,
            Size = new Size((int)Math.Round(712f * k), (int)Math.Round(184f * k)),
            Location = new Point((int)Math.Round(24f * k), (int)Math.Round(64f * k))
        };

        var run = new Button
        {
            Text = "Выполнить",
            Size = new Size((int)Math.Round(200f * k), (int)Math.Round(46f * k)),
            Location = new Point((int)Math.Round(24f * k), (int)Math.Round(264f * k)),
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(0, 80, 250),
            ForeColor = Color.White,
            Font = UiFonts.Ui(18, FontStyle.Bold)
        };
        run.FlatAppearance.BorderSize = 0;
        run.Click += (_, _) =>
        {
            DialogResult = DialogResult.OK;
            Close();
        };

        var cancel = new Button
        {
            Text = "Отмена",
            Size = new Size((int)Math.Round(160f * k), (int)Math.Round(46f * k)),
            Location = new Point((int)Math.Round(236f * k), (int)Math.Round(264f * k)),
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(226, 232, 240),
            ForeColor = Color.FromArgb(15, 35, 64),
            Font = UiFonts.Ui(18)
        };
        cancel.FlatAppearance.BorderColor = Color.FromArgb(203, 213, 225);
        cancel.Click += (_, _) =>
        {
            DialogResult = DialogResult.Cancel;
            Close();
        };

        Controls.Add(title);
        Controls.Add(text);
        Controls.Add(run);
        Controls.Add(cancel);

        AcceptButton = run;
        CancelButton = cancel;
    }
}
