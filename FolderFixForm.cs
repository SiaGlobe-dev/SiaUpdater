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
        ClientSize = new Size(760, 330);
        BackColor = Color.FromArgb(238, 243, 250);
        Font = new Font("Segoe UI", 11f);

        var title = new Label
        {
            Text = "Папка: всё сразу…",
            Font = new Font("Segoe UI", 16f, FontStyle.Bold),
            ForeColor = Color.FromArgb(21, 76, 166),
            AutoSize = true,
            Location = new Point(24, 20)
        };

        var text = new Label
        {
            Text = "Снимает у всех файлов программы метку «из интернета» (SmartScreen) " +
                   "и ставит метку целостности Medium через icacls. " +
                   "Понадобятся права администратора.\r\n\r\n" +
                   "Делать это стоит, если Windows после скачивания архива ругается на файлы " +
                   "или значок в трее не появляется. Операция меняет права файлов рядом с программой, " +
                   "поэтому выполняется только по этой кнопке.",
            Font = new Font("Segoe UI", 11f),
            ForeColor = Color.FromArgb(36, 64, 107),
            AutoSize = false,
            Size = new Size(712, 170),
            Location = new Point(24, 62)
        };

        var run = new Button
        {
            Text = "Выполнить",
            Size = new Size(200, 44),
            Location = new Point(24, 258),
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(0, 80, 250),
            ForeColor = Color.White,
            Font = new Font("Segoe UI", 11.5f, FontStyle.Bold)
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
            Size = new Size(160, 44),
            Location = new Point(236, 258),
            FlatStyle = FlatStyle.Flat,
            BackColor = Color.FromArgb(226, 232, 240),
            ForeColor = Color.FromArgb(15, 35, 64),
            Font = new Font("Segoe UI", 11.5f)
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
