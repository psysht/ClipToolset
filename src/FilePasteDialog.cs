using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

internal static class FilePasteDialog
{
    internal static string[] Choose(ClipContent clip, Func<string[], List<string>, bool> confirm)
    {
        List<string> missing;
        string[] available = clip.AvailableFiles(out missing);
        while (missing.Count > 0)
        {
            if (!confirm(available, missing) || available.Length == 0) return null;

            var remaining = new List<string>();
            foreach (string path in available)
            {
                if (ClipContent.PathExists(path)) remaining.Add(path);
                else missing.Add(path);
            }
            if (remaining.Count == available.Length) return available;
            available = remaining.ToArray();
        }
        return available.Length == 0 ? null : available;
    }

    internal static bool Confirm(IWin32Window owner, string[] available, List<string> missing, bool paste)
    {
        using (var form = new Form {
            Text = paste ? "Вставка файлов" : "Копирование файлов",
            AutoScaleMode = AutoScaleMode.Dpi,
            ClientSize = new Size(620, 340),
            MinimumSize = new Size(420, 270),
            StartPosition = FormStartPosition.CenterParent,
            MinimizeBox = false, MaximizeBox = false, ShowInTaskbar = false,
            Padding = new Padding(12)
        })
        {
            UiTheme.Window(form);
            var prompt = new Label {
                Dock = DockStyle.Top, Height = 32,
                Text = available.Length == 0
                    ? "Все файлы и папки из записи недоступны."
                    : paste ? "Часть объектов отсутствует. Проверьте список перед вставкой." : "Часть объектов отсутствует. Проверьте список перед копированием."
            };
            var paths = new TabControl { Dock = DockStyle.Fill };
            AddPaths(paths, "Недоступно", missing);
            if (available.Length > 0) AddPaths(paths, "Доступно", available);
            var footer = new FlowLayoutPanel {
                Dock = DockStyle.Bottom, Height = 42, FlowDirection = FlowDirection.RightToLeft,
                WrapContents = false, Padding = new Padding(0, 6, 0, 0)
            };
            var cancel = new Button {
                Text = available.Length == 0 ? "Закрыть" : "Отмена", Width = 104,
                DialogResult = DialogResult.Cancel
            };
            UiTheme.SecondaryButton(cancel);
            footer.Controls.Add(cancel);
            if (available.Length > 0)
            {
                var proceed = new Button {
                    Text = paste ? "Вставить доступное" : "Скопировать доступное",
                    AutoSize = true, Padding = new Padding(10, 0, 10, 0),
                    Margin = new Padding(0, 0, 8, 0), DialogResult = DialogResult.OK
                };
                UiTheme.ActionButton(proceed);
                footer.Controls.Add(proceed);
            }
            form.AcceptButton = cancel;
            form.CancelButton = cancel;
            form.Controls.Add(paths);
            form.Controls.Add(footer);
            form.Controls.Add(prompt);
            return form.ShowDialog(owner) == DialogResult.OK;
        }
    }

    static void AddPaths(TabControl tabs, string caption, IList<string> paths)
    {
        var tab = new TabPage(caption + " (" + paths.Count + ")") { BackColor = UiTheme.Surface };
        tab.Controls.Add(new TextBox {
            Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, WordWrap = false, ScrollBars = ScrollBars.Both,
            Text = string.Join(Environment.NewLine, paths), AccessibleName = caption,
            BackColor = UiTheme.Canvas, ForeColor = UiTheme.Ink
        });
        tabs.TabPages.Add(tab);
    }
}
