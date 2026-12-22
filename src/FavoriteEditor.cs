using System;
using System.Drawing;
using System.Windows.Forms;

internal sealed class HistoryEntry
{
    public readonly string Id, Content, Title;
    readonly string recognizedText;
    public readonly bool HasImage, IsFiles, LocalOnly;
    public readonly long UsedUnix;
    public readonly int ImageWidth, ImageHeight, FormatFlags;

    public bool Pinned { get { return Title != null; } }
    public bool HasHtml { get { return (FormatFlags & 1) != 0; } }
    public bool HasRtf { get { return (FormatFlags & 2) != 0; } }
    public string OcrText { get { return recognizedText; } }

    public HistoryEntry(string id, string content, string title, bool hasImage, bool files, string ocrText = null,
        bool localOnly = false, long usedUnix = 0, int imageWidth = 0, int imageHeight = 0, int formatFlags = 0)
    {
        Id = id;
        Content = content ?? "";
        Title = title;
        HasImage = hasImage;
        IsFiles = files;
        int ignoredCorrected;
        recognizedText = string.IsNullOrEmpty(ocrText) ? ocrText : WindowsErrorCodes.Normalize(ocrText, out ignoredCorrected);
        LocalOnly = localOnly;
        UsedUnix = usedUnix;
        ImageWidth = imageWidth;
        ImageHeight = imageHeight;
        FormatFlags = formatFlags;
    }

    public bool Matches(string query)
    {
        if (string.IsNullOrEmpty(query)) return true;
        return Content.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0 ||
            (Title != null && Title.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0) ||
            (recognizedText != null && recognizedText.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0);
    }

    public bool MatchedOnlyByOcr(string query)
    {
        if (string.IsNullOrWhiteSpace(query) || string.IsNullOrEmpty(recognizedText)) return false;
        bool inPrimary = Content.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0 ||
            (Title != null && Title.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0);
        return !inPrimary && recognizedText.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;
    }

    public int FileCount
    {
        get
        {
            if (!IsFiles || string.IsNullOrEmpty(Content)) return 0;
            int count = 1;
            for (int i = 0; i < Content.Length - 1; i++)
                if (Content[i] == '\r' && Content[i + 1] == '\n') count++;
            return count;
        }
    }

    public string MetaSummary(string activeQuery)
    {
        var parts = new System.Collections.Generic.List<string>(3);
        string age = FormatRelativeTime(UsedUnix);
        if (!string.IsNullOrEmpty(age)) parts.Add(age);

        if (LocalOnly) parts.Add("Скрытый текст");
        else if (IsFiles)
        {
            int n = FileCount;
            parts.Add(n == 1 ? "1 объект" : n + (n >= 2 && n <= 4 ? " объекта" : " объектов"));
        }
        else if (HasImage)
        {
            if (ImageWidth > 0 && ImageHeight > 0)
                parts.Add((Content.Length > 0 ? "Текст + снимок " : "Снимок ") + ImageWidth + "×" + ImageHeight);
            else
                parts.Add(Content.Length > 0 ? "Текст + изображение" : "Изображение");
        }
        else if (HasHtml) parts.Add("HTML");
        else if (HasRtf) parts.Add("RTF");
        else if (Content.Length > 0) parts.Add(Content.Length + " симв.");

        if (MatchedOnlyByOcr(activeQuery)) parts.Add("Найдено по OCR");
        return string.Join(" · ", parts.ToArray());
    }

    static string FormatRelativeTime(long unixSeconds)
    {
        if (unixSeconds <= 0) return "";
        var epoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var local = epoch.AddSeconds(unixSeconds).ToLocalTime();
        var now = DateTime.Now;
        var span = now - local;
        if (span.TotalSeconds < 60) return "только что";
        if (span.TotalMinutes < 60) return ((int)span.TotalMinutes) + " мин назад";
        if (local.Date == now.Date) return "сегодня, " + local.ToString("HH:mm");
        if (local.Date == now.Date.AddDays(-1)) return "вчера, " + local.ToString("HH:mm");
        return local.Year == now.Year ? local.ToString("dd.MM HH:mm") : local.ToString("dd.MM.yyyy");
    }

    public override string ToString()
    {
        string label = Content.Length > 0 ? Content.Replace("\r", "").Replace('\n', ' ') :
            (HasImage ? "Изображение" : "Форматированный фрагмент");
        return (Pinned ? "★ " : "") + (string.IsNullOrEmpty(Title) ? label : Title);
    }
}

internal static class FavoriteEditor
{
    public static void Show(Form owner, HistoryStore store, HistoryEntry entry)
    {
        using (var form = new Form {
            Text = entry == null ? "Новый шаблон" : "Запись в избранном",
            StartPosition = FormStartPosition.CenterParent,
            AutoScaleMode = AutoScaleMode.Dpi,
            ClientSize = new Size(460, 320),
            MinimumSize = new Size(380, 270),
            FormBorderStyle = FormBorderStyle.SizableToolWindow,
            MaximizeBox = false,
            MinimizeBox = false,
            ShowInTaskbar = false,
            Padding = new Padding(14)
        })
        {
            UiTheme.Window(form);
            var layout = new TableLayoutPanel {
                Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5
            };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            var titleLabel = new Label { AutoSize = true, Text = "Название (необязательно)", Margin = new Padding(0, 0, 0, 4) };
            var title = new TextBox {
                Dock = DockStyle.Top, Text = entry == null ? "" : (entry.Title ?? ""),
                BackColor = UiTheme.Canvas, ForeColor = UiTheme.Ink, Margin = new Padding(0, 0, 0, 10)
            };
            var bodyLabel = new Label { AutoSize = true, Text = "Текст для вставки (Ctrl+Enter — сохранить)", Margin = new Padding(0, 0, 0, 4) };
            var body = new TextBox {
                Dock = DockStyle.Fill, Multiline = true,
                ReadOnly = entry != null && (entry.HasImage || entry.IsFiles),
                AcceptsReturn = true, ScrollBars = ScrollBars.Vertical,
                BackColor = UiTheme.Canvas, ForeColor = UiTheme.Ink,
                Text = entry == null ? "" : entry.Content, Margin = new Padding(0, 0, 0, 12)
            };

            var buttons = new FlowLayoutPanel {
                Dock = DockStyle.Fill, FlowDirection = FlowDirection.RightToLeft,
                AutoSize = true, WrapContents = false, Margin = Padding.Empty
            };
            var cancel = new Button { Text = "Отмена", Width = 104, DialogResult = DialogResult.Cancel };
            var save = new Button { Text = "Сохранить", Width = 114, Margin = new Padding(0, 0, 8, 0) };
            UiTheme.ActionButton(save);
            UiTheme.SecondaryButton(cancel);
            buttons.Controls.Add(cancel);
            buttons.Controls.Add(save);

            Action commit = delegate {
                try { store.SaveFavorite(entry, body.Text, title.Text); }
                catch (Exception ex) { MessageBox.Show(form, ex.Message, form.Text); return; }
                form.DialogResult = DialogResult.OK;
            };
            save.Click += delegate { commit(); };
            body.KeyDown += delegate(object sender, KeyEventArgs e) {
                if (e.Control && e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; commit(); }
            };
            title.KeyDown += delegate(object sender, KeyEventArgs e) {
                if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; commit(); }
            };

            layout.Controls.Add(titleLabel, 0, 0);
            layout.Controls.Add(title, 0, 1);
            layout.Controls.Add(bodyLabel, 0, 2);
            layout.Controls.Add(body, 0, 3);
            layout.Controls.Add(buttons, 0, 4);
            form.Controls.Add(layout);
            form.CancelButton = cancel;
            form.ShowDialog(owner);
        }
    }
}
