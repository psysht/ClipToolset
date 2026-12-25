using System;
using System.Drawing;
using System.IO;
using System.Text;
using System.Windows.Forms;

internal sealed class AboutWindow : Form
{
    internal AboutWindow()
    {
        string license;
        using (var stream = typeof(AboutWindow).Assembly.GetManifestResourceStream("portable.LICENSE.txt"))
        {
            if (stream == null) throw new InvalidDataException("В программе отсутствует текст лицензии.");
            using (var reader = new StreamReader(stream, Encoding.UTF8, true)) license = reader.ReadToEnd();
        }
        UiTheme.Window(this);
        Text = "О программе ClipToolset";
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(640, 480);
        MinimumSize = new Size(460, 340);
        StartPosition = FormStartPosition.CenterParent;
        MinimizeBox = false;
        Padding = new Padding(14);

        var header = new Label {
            Dock = DockStyle.Top, Height = 30, ForeColor = UiTheme.Ink,
            Text = "ClipToolset v" + AppUpdater.FormatShortVersion(AppUpdater.CurrentVersion())
        };
        var body = new TextBox {
            Dock = DockStyle.Fill, Multiline = true, ReadOnly = true,
            ScrollBars = ScrollBars.Vertical, BackColor = UiTheme.Canvas, ForeColor = UiTheme.Ink,
            BorderStyle = BorderStyle.FixedSingle, AccessibleName = "Текст лицензии",
            Text = license.Replace("\r\n", "\n").Replace("\n", "\r\n")
        };
        var footer = new Panel { Dock = DockStyle.Bottom, Height = 42, Padding = new Padding(0, 10, 0, 0) };
        var close = new Button { Dock = DockStyle.Right, Width = 120, Text = "Закрыть", DialogResult = DialogResult.OK };
        UiTheme.ActionButton(close);
        footer.Controls.Add(close);
        Controls.Add(body);
        Controls.Add(footer);
        Controls.Add(header);
        AcceptButton = close;
        CancelButton = close;
        body.Select(0, 0);
    }
}
