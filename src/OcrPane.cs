using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

internal sealed class OcrPane : UserControl
{
    const string EngineSetting = "ocr_manual_engine";
    const string LanguageSetting = "ocr_manual_language";
    const string FixCodesSetting = "ocr_manual_fix_codes";
    static readonly string[] EngineKeys = { "windows", "tesseract-rus-eng", "tesseract-eng" };
    readonly HistoryStore store;
    readonly Action closeHostAfterCopy;
    readonly TextBox result = new TextBox {
        Multiline = true, ScrollBars = ScrollBars.Vertical, Dock = DockStyle.Fill, HideSelection = false
    };
    readonly ToolStrip tools = UiTheme.Toolbar();
    readonly ToolStripSplitButton copy = new ToolStripSplitButton("Копировать текст") { Enabled = false };
    readonly ToolStripButton repeat = new ToolStripButton("Повторить OCR") { Enabled = false };
    readonly ToolStripButton fixCodes = new ToolStripButton("Уточнять 0 и коды") { CheckOnClick = true, Checked = true };
    readonly ToolStripButton zeroReplace = new ToolStripButton("О → 0") { Enabled = false };
    readonly ToolStripComboBox language = new ToolStripComboBox {
        DropDownStyle = ComboBoxStyle.DropDownList, AutoSize = false, Width = 142
    };
    readonly ToolStripComboBox engine = new ToolStripComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 160 };
    readonly Label status = new Label { Dock = DockStyle.Fill, AutoEllipsis = true };
    readonly Button compare = new Button { Dock = DockStyle.Right, AutoSize = true, Visible = false, Text = "Предыдущий результат" };
    readonly OcrResultVersions versions = new OcrResultVersions();
    Func<Bitmap> selectedRegion;
    int selectionVersion;

    internal bool Busy { get; private set; }

    internal OcrPane(HistoryStore history, Action closeAndRestoreFocus = null)
    {
        store = history;
        closeHostAfterCopy = closeAndRestoreFocus;
        Dock = DockStyle.Fill;
        BackColor = UiTheme.Surface;
        ForeColor = UiTheme.Ink;
        UiTheme.Footer(status);
        UiTheme.SecondaryButton(compare);
        compare.Height = 26;

        result.BackColor = UiTheme.Canvas;
        result.ForeColor = UiTheme.Ink;
        result.AccessibleName = "Распознанный текст";
        result.KeyDown += delegate(object sender, KeyEventArgs e) {
            if (e.Control && e.KeyCode == Keys.Enter && result.TextLength > 0)
            {
                e.SuppressKeyPress = true;
                CopyResult(result.SelectionLength > 0, closeHostAfterCopy != null);
            }
            else if (e.Control && (e.KeyCode == Keys.D0 || e.KeyCode == Keys.NumPad0) && result.TextLength > 0)
            {
                e.SuppressKeyPress = true;
                ApplyZeroFixToSelectionOrAll();
            }
        };

        engine.ComboBox.BackColor = UiTheme.Surface;
        engine.ComboBox.ForeColor = UiTheme.Ink;
        engine.Items.AddRange(new[] { "Windows OCR", "Tesseract · Рус + Eng", "Tesseract · English" });
        engine.SelectedIndex = Math.Max(0, Array.IndexOf(EngineKeys, store.Setting(EngineSetting, "windows")));
        engine.AccessibleName = "Движок распознавания";

        language.ComboBox.BackColor = UiTheme.Surface;
        language.ComboBox.ForeColor = UiTheme.Ink;
        try
        {
            foreach (var item in Windows.Media.Ocr.OcrEngine.AvailableRecognizerLanguages)
                language.Items.Add(new LanguageChoice(item.LanguageTag, item.NativeName));
        }
        catch { }
        language.DropDown += delegate {
            int width = language.Width;
            foreach (LanguageChoice item in language.Items)
                width = Math.Max(width, TextRenderer.MeasureText(item.ToString(), language.Font).Width + SystemInformation.VerticalScrollBarWidth);
            language.DropDownWidth = width;
        };
        language.AccessibleName = "Язык распознавания";
        language.ToolTipText = "Языки встроенного Windows OCR. Для Tesseract язык задаётся выбранным режимом.";
        var tags = language.Items.Cast<LanguageChoice>().Select(item => item.Tag).ToArray();
        language.SelectedIndex = PreferredLanguageIndex(tags, store.Setting(LanguageSetting, ""));
        language.Enabled = engine.SelectedIndex == 0 && tags.Length > 0;
        fixCodes.Checked = store.Setting(FixCodesSetting, "1") != "0";

        engine.SelectedIndexChanged += delegate {
            language.Enabled = engine.SelectedIndex == 0 && language.Items.Count > 0;
            if (engine.SelectedIndex >= 0) Remember(EngineSetting, EngineKeys[engine.SelectedIndex]);
        };
        language.SelectedIndexChanged += delegate {
            var choice = language.SelectedItem as LanguageChoice;
            if (choice != null) Remember(LanguageSetting, choice.Tag);
        };
        fixCodes.CheckedChanged += delegate {
            Remember(FixCodesSetting, fixCodes.Checked ? "1" : "0");
            if (fixCodes.Checked && result.TextLength > 0)
            {
                int corrected;
                string updated = WindowsErrorCodes.Normalize(result.Text, out corrected);
                if (corrected > 0)
                {
                    int caret = Math.Min(result.SelectionStart, updated.Length);
                    result.Text = updated;
                    result.Select(caret, 0);
                    status.Text = "Уточнено нулей и кодов: " + corrected;
                }
            }
        };

        copy.Image = UiIcons.Get("copy");
        copy.ButtonClick += delegate { CopyResult(false, false); };
        copy.ToolTipText = "Копировать весь текст. В меню кнопки доступно «Копировать и закрыть» (Ctrl+Enter).";
        var copySelection = copy.DropDownItems.Add("Копировать только выделенное", null, delegate { CopyResult(true, false); });
        ToolStripItem copyClose = null;
        if (closeHostAfterCopy != null)
            copyClose = copy.DropDownItems.Add("Копировать и вернуться в окно (Ctrl+Enter)", null, delegate {
                CopyResult(result.SelectionLength > 0, true);
            });
        copy.DropDownOpening += delegate {
            copySelection.Enabled = result.SelectionLength > 0;
            if (copyClose != null) copyClose.Enabled = result.TextLength > 0;
        };
        result.TextChanged += delegate {
            bool hasText = result.TextLength > 0;
            copy.Enabled = hasText;
            zeroReplace.Enabled = hasText;
        };
        repeat.ToolTipText = "Распознать ту же область с текущим движком и языком. Предыдущий текст можно будет показать снова.";
        repeat.Click += async delegate { await Recognize(); };
        fixCodes.ToolTipText = "Автоматически исправлять буквы О/O вместо цифры 0 в числах, датах, IP, версиях и кодах 0x.";
        zeroReplace.ToolTipText = "Заменить все буквы О/O на цифру 0 в выделенном фрагменте (Ctrl+0). Без выделения — уточнить числа во всём тексте.";
        zeroReplace.Click += delegate { ApplyZeroFixToSelectionOrAll(); };

        tools.Items.AddRange(new ToolStripItem[] {
            engine, new ToolStripLabel("Язык"), language, repeat, copy, fixCodes, zeroReplace
        });
        compare.Click += delegate {
            var next = versions.Switch(result.Text, result.SelectionStart, result.SelectionLength);
            ShowResult(next);
            result.Focus();
            result.ScrollToCaret();
        };
        var footer = new Panel { Dock = DockStyle.Bottom, Height = 28, BackColor = UiTheme.Surface };
        footer.Controls.Add(status);
        footer.Controls.Add(compare);
        Controls.Add(result);
        Controls.Add(footer);
        Controls.Add(tools);
    }

    internal void ApplyZeroFixToSelectionOrAll()
    {
        if (result.TextLength == 0) return;
        if (result.SelectionLength > 0)
        {
            int start = result.SelectionStart;
            int replaced;
            string converted = WindowsErrorCodes.ReplaceAllZeroLookalikes(result.SelectedText, out replaced);
            if (replaced > 0)
            {
                result.SelectedText = converted;
                result.Select(start, converted.Length);
                status.Text = "В выделенном фрагменте заменено О → 0: " + replaced;
            }
            else status.Text = "В выделенном фрагменте нет букв О или O.";
            result.Focus();
            return;
        }

        int corrected;
        string normalized = WindowsErrorCodes.Normalize(result.Text, out corrected);
        if (corrected > 0)
        {
            int caret = Math.Min(result.SelectionStart, normalized.Length);
            result.Text = normalized;
            result.Select(caret, 0);
            status.Text = "Уточнено нулей и кодов: " + corrected;
        }
        else status.Text = "Чисел с ошибочной буквой О/O не обнаружено. Выделите фрагмент вручную и нажмите «О → 0» (Ctrl+0).";
        result.Focus();
    }

    internal static int PreferredLanguageIndex(string[] tags, string preferred)
    {
        if (tags.Length == 0) return -1;
        int exact = Array.FindIndex(tags, tag => string.Equals(tag, preferred, StringComparison.OrdinalIgnoreCase));
        if (exact >= 0) return exact;
        foreach (string fallback in new[] { "ru", "en" })
        {
            int index = Array.FindIndex(tags, tag => string.Equals(tag, fallback, StringComparison.OrdinalIgnoreCase) ||
                tag.StartsWith(fallback + "-", StringComparison.OrdinalIgnoreCase));
            if (index >= 0) return index;
        }
        return 0;
    }

    void CopyResult(bool onlySelection, bool closeHost)
    {
        string text = onlySelection ? result.SelectedText : result.Text;
        if (text.Length == 0) return;
        try
        {
            Clipboard.SetText(text);
            status.Text = onlySelection ? "Выделенный фрагмент скопирован." : "Весь текст скопирован.";
            if (closeHost && closeHostAfterCopy != null) closeHostAfterCopy();
        }
        catch (System.Runtime.InteropServices.ExternalException) { status.Text = "Буфер обмена занят. Повторите копирование."; }
    }

    void Remember(string key, string value)
    {
        try { store.SetSetting(key, value); }
        catch (IOException ex) { status.Text = "Не удалось сохранить настройку OCR. " + ex.Message; }
    }

    internal void ResetSelection(string message, bool clearText = false)
    {
        selectionVersion++;
        selectedRegion = null;
        repeat.Enabled = false;
        versions.Reset();
        compare.Visible = false;
        if (clearText) result.Clear();
        status.Text = message;
    }

    internal Task RecognizeRegion(Func<Bitmap> crop)
    {
        selectedRegion = crop;
        selectionVersion++;
        repeat.Enabled = true;
        return Recognize();
    }

    async Task Recognize()
    {
        if (Busy || selectedRegion == null) return;
        int version = selectionVersion;
        var selectedLanguage = language.SelectedItem as LanguageChoice;
        string languageTag = selectedLanguage == null ? "ru" : selectedLanguage.Tag;
        int engineIndex = engine.SelectedIndex;
        Busy = true;
        tools.Enabled = result.Enabled = compare.Enabled = false;
        status.Text = "Идёт распознавание…";
        try
        {
            string tesseractPath = engineIndex == 0 ? "" : store.Setting("tesseract_path", "");
            string recognized;
            using (var region = selectedRegion())
                recognized = await Task.Run(() => engineIndex == 0
                    ? Recognition.Read(region, languageTag)
                    : TesseractOcr.Read(region, TesseractOcr.FindExecutable(tesseractPath), engineIndex == 1));
            if (IsDisposed || Disposing || selectionVersion != version) return;
            int corrected = 0;
            string text = fixCodes.Checked ? WindowsErrorCodes.Normalize(recognized, out corrected) : recognized;
            if (string.IsNullOrWhiteSpace(text))
            {
                if (!versions.HasResult) result.Clear();
                status.Text = "Текст не найден. Попробуйте другое выделение.";
                return;
            }

            string source = engineIndex == 0 ? "Windows OCR · " + languageTag : engine.Text;
            var versionResult = new OcrResultVersions.Result(text, source, corrected);
            versions.Add(versionResult, result.Text, result.SelectionStart, result.SelectionLength);
            ShowResult(versionResult);
        }
        catch (Exception ex) { if (!IsDisposed && !Disposing && selectionVersion == version) status.Text = ex.Message; }
        finally
        {
            Busy = false;
            if (!IsDisposed && !Disposing) tools.Enabled = result.Enabled = compare.Enabled = true;
        }
    }

    void ShowResult(OcrResultVersions.Result version)
    {
        result.Text = version.Text;
        result.Select(version.SelectionStart, version.SelectionLength);
        compare.Visible = versions.HasAlternative;
        compare.Text = versions.ShowingPrevious ? "Последний результат" : "Предыдущий результат";
        status.Text = version.Source + (version.Corrected > 0
            ? " · Уточнено нулей и кодов: " + version.Corrected
            : " · Проверьте текст (Ctrl+0 — О→0, Ctrl+Enter — копировать и закрыть).");
    }

    sealed class LanguageChoice
    {
        internal readonly string Tag;
        readonly string label;

        internal LanguageChoice(string tag, string nativeName)
        {
            Tag = tag;
            label = string.IsNullOrWhiteSpace(nativeName) ? tag : nativeName + " (" + tag + ")";
        }

        public override string ToString() { return label; }
    }
}
