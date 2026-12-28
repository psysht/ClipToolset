using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

internal sealed class SettingsValues
{
    internal bool StartHidden, StartWithWindows, AtCaret, SingleClickPaste, QuickCopy, BackgroundOcr;
    internal bool MaskPasswords, IgnorePasswords, AutoUpdateCheck;
    internal int RetentionDays, PasswordTtlMinutes;
    internal string ThemeMode;
    internal string[] Shortcuts;
    internal string TesseractPath;
    internal string AvailableUpdateVersion;
}

internal sealed class SettingsWindow : Form
{
    static readonly string[] ThemeKeys = { "system", "light", "dark" };
    static readonly string[] ThemeLabels = { "Как в системе Windows", "Светлая", "Тёмная" };
    static readonly int[] PasswordTtlValues = { 0, 5, 15, 60, 480 };
    static readonly string[] PasswordTtlLabels = {
        "По общему сроку хранения",
        "Через 5 минут",
        "Через 15 минут",
        "Через 1 час",
        "Через 8 часов"
    };

    readonly CheckBox startHidden, startWithWindows, atCaret, singleClickPaste, quickCopy, backgroundOcr;
    readonly CheckBox maskPasswords, ignorePasswords, autoUpdateCheck;
    readonly ComboBox themeChoice, passwordTtlChoice;
    readonly NumericUpDown days;
    readonly ShortcutInputs history, capture;
    readonly Label status;
    readonly TextBox tesseractPath;

    internal SettingsWindow(SettingsValues values, string startupError, string notice, Func<SettingsValues, string> save, Action checkUpdates = null)
    {
        UiTheme.Window(this);
        Text = "Настройки ClipToolset · " + Application.ProductVersion;
        AutoScaleMode = AutoScaleMode.Dpi;
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        ClientSize = new Size(580, 700);

        var scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true, Padding = new Padding(14, 10, 14, 6), BackColor = UiTheme.Canvas };
        var stack = new TableLayoutPanel {
            Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 1
        };
        stack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));

        // 1. Оформление и запуск
        var startupGroup = CreateSection("Оформление и запуск");
        var themeRow = CreateRowPanel();
        themeRow.Controls.Add(new Label { AutoSize = true, Text = "Тема интерфейса", Anchor = AnchorStyles.Left, Margin = new Padding(0, 4, 12, 0) }, 0, 0);
        themeChoice = new SettingsComboBox(scroll) {
            DropDownStyle = ComboBoxStyle.DropDownList, Width = 220, Anchor = AnchorStyles.Left,
            BackColor = UiTheme.Surface, ForeColor = UiTheme.Ink, AccessibleName = "Тема интерфейса"
        };
        themeChoice.Items.AddRange(ThemeLabels);
        int themeIdx = Array.IndexOf(ThemeKeys, values.ThemeMode ?? "system");
        themeChoice.SelectedIndex = themeIdx >= 0 ? themeIdx : 0;
        themeRow.Controls.Add(themeChoice, 1, 0);
        AddToSection(startupGroup, themeRow);

        startWithWindows = CreateCheck("Запускать при входе в Windows", values.StartWithWindows);
        startWithWindows.Enabled = startupError == null;
        startHidden = CreateCheck("Запускать свёрнутым в трей", values.StartHidden);
        AddToSection(startupGroup, startWithWindows);
        AddToSection(startupGroup, startHidden);
        AddSection(stack, startupGroup);

        // 2. Панель истории
        var historyGroup = CreateSection("История и вставка");
        singleClickPaste = CreateCheck("Вставлять запись одиночным щелчком (как в Win+V)", values.SingleClickPaste);
        atCaret = CreateCheck("Открывать панель рядом с текстовым курсором", values.AtCaret);
        AddToSection(historyGroup, singleClickPaste);
        AddToSection(historyGroup, atCaret);

        var retentionRow = CreateRowPanel();
        retentionRow.Controls.Add(new Label { AutoSize = true, Text = "Срок хранения, дней", Anchor = AnchorStyles.Left, Margin = new Padding(0, 4, 12, 0) }, 0, 0);
        days = new NumericUpDown {
            Width = 100, Minimum = 1, Maximum = 36500, Value = Math.Max(1, Math.Min(36500, values.RetentionDays)),
            Anchor = AnchorStyles.Left, BackColor = UiTheme.Surface, ForeColor = UiTheme.Ink,
            AccessibleName = "Срок хранения, дней"
        };
        retentionRow.Controls.Add(days, 1, 0);
        AddToSection(historyGroup, retentionRow);
        AddToSection(historyGroup, new Label {
            AutoSize = true, ForeColor = UiTheme.Muted, Font = UiTheme.Small,
            Text = "Срок отсчитывается от последнего копирования или вставки.\nПри сокращении срока просроченные записи удаляются; избранное сохраняется.",
            MaximumSize = new Size(490, 0),
            Margin = new Padding(3, 2, 3, 2)
        });
        AddSection(stack, historyGroup);

        // 3. Пароли и приватность
        var privacyGroup = CreateSection("Пароли и скрытые данные");
        maskPasswords = CreateCheck("Маскировать скрытые записи в списке (••••••••)", values.MaskPasswords);
        ignorePasswords = CreateCheck("Не сохранять пароли и данные с пометкой «не для истории»", values.IgnorePasswords);
        AddToSection(privacyGroup, maskPasswords);
        AddToSection(privacyGroup, ignorePasswords);

        var ttlRow = CreateRowPanel();
        ttlRow.Controls.Add(new Label { AutoSize = true, Text = "Автоудаление паролей", Anchor = AnchorStyles.Left, Margin = new Padding(0, 4, 12, 0) }, 0, 0);
        passwordTtlChoice = new SettingsComboBox(scroll) {
            DropDownStyle = ComboBoxStyle.DropDownList, Width = 220, Anchor = AnchorStyles.Left,
            BackColor = UiTheme.Surface, ForeColor = UiTheme.Ink, AccessibleName = "Автоудаление паролей"
        };
        passwordTtlChoice.Items.AddRange(PasswordTtlLabels);
        int ttlIdx = Array.IndexOf(PasswordTtlValues, values.PasswordTtlMinutes);
        passwordTtlChoice.SelectedIndex = ttlIdx >= 0 ? ttlIdx : 0;
        passwordTtlChoice.Enabled = !ignorePasswords.Checked;
        ignorePasswords.CheckedChanged += delegate {
            passwordTtlChoice.Enabled = maskPasswords.Enabled = !ignorePasswords.Checked;
        };
        maskPasswords.Enabled = !ignorePasswords.Checked;
        ttlRow.Controls.Add(passwordTtlChoice, 1, 0);
        AddToSection(privacyGroup, ttlRow);
        AddSection(stack, privacyGroup);

        // 4. Снимки и OCR
        var captureGroup = CreateSection("Снимки экрана и поиск по тексту");
        quickCopy = CreateCheck("Копировать снимок сразу в буфер без открытия редактора", values.QuickCopy);
        backgroundOcr = CreateCheck("Фоновое распознавание текста на снимках для поиска", values.BackgroundOcr);
        AddToSection(captureGroup, quickCopy);
        AddToSection(captureGroup, backgroundOcr);
        AddSection(stack, captureGroup);

        // 5. Горячие клавиши
        var keysGroup = CreateSection("Горячие клавиши");
        var keysGrid = new TableLayoutPanel {
            Dock = DockStyle.Top, AutoSize = true, ColumnCount = 3, Margin = new Padding(0, 2, 0, 2)
        };
        keysGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 165f));
        keysGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 175f));
        keysGrid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        history = new ShortcutInputs(keysGrid, scroll, 0, "Открыть историю", values.Shortcuts[0], "Alt", "V");
        capture = new ShortcutInputs(keysGrid, scroll, 1, "Снять экран", values.Shortcuts[1], "Alt", "S");
        AddToSection(keysGroup, keysGrid);
        AddToSection(keysGroup, new Label {
            AutoSize = true, ForeColor = UiTheme.Muted, Font = UiTheme.Small,
            Text = "Для PrintScreen, Pause, Insert и F1–F12 можно выбрать «Без модификатора».",
            Margin = new Padding(3, 2, 3, 2)
        });
        AddSection(stack, keysGroup);

        // 6. Tesseract OCR
        var ocrGroup = CreateSection("Tesseract OCR (дополнительный движок)");
        var tessRow = new TableLayoutPanel {
            Dock = DockStyle.Top, AutoSize = true, ColumnCount = 3, Margin = new Padding(0, 2, 0, 4)
        };
        tessRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        tessRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        tessRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        tesseractPath = new TextBox {
            Dock = DockStyle.Fill, Text = values.TesseractPath ?? "",
            BackColor = UiTheme.Surface, ForeColor = UiTheme.Ink,
            AccessibleName = "Путь к tesseract.exe", Margin = new Padding(0, 3, 8, 3)
        };
        var browse = new Button { AutoSize = true, Text = "Обзор…", Margin = new Padding(0, 0, 6, 0) };
        var check = new Button { AutoSize = true, Text = "Проверить", Margin = Padding.Empty };
        UiTheme.SecondaryButton(browse);
        UiTheme.SecondaryButton(check);
        browse.Height = check.Height = 28;
        tessRow.Controls.Add(tesseractPath, 0, 0);
        tessRow.Controls.Add(browse, 1, 0);
        tessRow.Controls.Add(check, 2, 0);

        var models = new Label {
            AutoSize = true, MaximumSize = new Size(490, 0),
            Text = TesseractOcr.DescribeInstallation(tesseractPath.Text),
            ForeColor = UiTheme.Muted, Font = UiTheme.Small, Margin = new Padding(3, 2, 3, 2)
        };
        tesseractPath.TextChanged += delegate {
            models.Text = "Пустое поле включает автопоиск. Нажмите «Проверить», чтобы увидеть доступные языки.";
        };
        check.Click += delegate { models.Text = TesseractOcr.DescribeInstallation(tesseractPath.Text.Trim()); };
        browse.Click += delegate {
            using (var dialog = new OpenFileDialog {
                Filter = "Tesseract OCR (tesseract.exe)|tesseract.exe",
                CheckFileExists = true, RestoreDirectory = true
            })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                tesseractPath.Text = dialog.FileName;
                models.Text = TesseractOcr.DescribeInstallation(dialog.FileName);
            }
        };
        AddToSection(ocrGroup, tessRow);
        AddToSection(ocrGroup, models);
        AddSection(stack, ocrGroup);

        var updateGroup = CreateSection("Обновления");
        var versionRow = new FlowLayoutPanel {
            AutoSize = true, Dock = DockStyle.Top, WrapContents = false, Margin = new Padding(0, 0, 0, 4)
        };
        versionRow.Controls.Add(new Label {
            AutoSize = true, Text = "Текущая версия: v" + AppUpdater.FormatShortVersion(AppUpdater.CurrentVersion()),
            AccessibleName = "Текущая версия", ForeColor = UiTheme.Muted, Font = UiTheme.Small,
            Margin = new Padding(3, 8, 12, 0)
        });
        var aboutButton = new Button { AutoSize = true, Text = "О программе…", Margin = Padding.Empty };
        UiTheme.SecondaryButton(aboutButton);
        aboutButton.Click += delegate { using (var dialog = new AboutWindow()) dialog.ShowDialog(this); };
        versionRow.Controls.Add(aboutButton);
        var guideButton = new Button { AutoSize = true, Text = "Руководство…", Margin = new Padding(8, 0, 0, 0) };
        UiTheme.SecondaryButton(guideButton);
        guideButton.Click += delegate { UsageGuide.OpenIllustrated(this); };
        versionRow.Controls.Add(guideButton);
        AddToSection(updateGroup, versionRow);
        autoUpdateCheck = CreateCheck("Проверять обновления раз в сутки", values.AutoUpdateCheck);
        AddToSection(updateGroup, autoUpdateCheck);
        var updateButton = new Button { AutoSize = true, Text = string.IsNullOrEmpty(values.AvailableUpdateVersion)
            ? "Проверить обновления…" : "Доступна v" + values.AvailableUpdateVersion + " — обновить…" };
        UiTheme.SecondaryButton(updateButton);
        updateButton.Click += delegate { if (checkUpdates != null) checkUpdates(); };
        AddToSection(updateGroup, updateButton);
        AddSection(stack, updateGroup);

        scroll.Controls.Add(stack);

        var footer = new Panel { Dock = DockStyle.Bottom, Height = 94, Padding = new Padding(16, 8, 16, 12), BackColor = UiTheme.Surface };
        footer.Paint += delegate(object sender, PaintEventArgs e) {
            using (var pen = new Pen(UiTheme.Border))
                e.Graphics.DrawLine(pen, 0, 0, footer.Width, 0);
        };
        status = new Label {
            Dock = DockStyle.Top, Height = 38, AutoEllipsis = true,
            Text = string.Join(Environment.NewLine, new[] {
                notice,
                startupError
            }).Trim(),
            ForeColor = string.IsNullOrEmpty(notice) ? UiTheme.Muted : UiTheme.Accent
        };
        var buttonBar = new FlowLayoutPanel {
            Dock = DockStyle.Bottom, Height = 34, FlowDirection = FlowDirection.RightToLeft, WrapContents = false
        };
        var cancel = new Button { Width = 112, Text = "Отмена", DialogResult = DialogResult.Cancel, Margin = Padding.Empty };
        var apply = new Button { Width = 124, Text = "Сохранить", Margin = new Padding(0, 0, 8, 0) };
        var defaults = new Button { Width = 170, Text = "По умолчанию", Margin = new Padding(0, 0, 8, 0) };
        UiTheme.ActionButton(apply);
        UiTheme.SecondaryButton(cancel);
        UiTheme.SecondaryButton(defaults);
        buttonBar.Controls.Add(cancel);
        buttonBar.Controls.Add(apply);
        buttonBar.Controls.Add(defaults);
        defaults.Click += delegate { ResetToDefaults(); };
        footer.Controls.Add(buttonBar);
        footer.Controls.Add(status);

        Controls.Add(scroll);
        Controls.Add(footer);
        AcceptButton = apply;
        CancelButton = cancel;

        apply.Click += delegate {
            string path = tesseractPath.Text.Trim();
            if (path.Length > 0 && path != values.TesseractPath)
            {
                try { path = TesseractOcr.FindExecutable(path); }
                catch (Exception ex) { status.ForeColor = Color.IndianRed; status.Text = ex.Message; tesseractPath.Focus(); return; }
            }
            string selectedTheme = ThemeKeys[Math.Max(0, themeChoice.SelectedIndex)];
            int selectedTtl = PasswordTtlValues[Math.Max(0, passwordTtlChoice.SelectedIndex)];
            string error = save(new SettingsValues {
                StartHidden = startHidden.Checked,
                StartWithWindows = startWithWindows.Checked,
                AtCaret = atCaret.Checked,
                SingleClickPaste = singleClickPaste.Checked,
                MaskPasswords = maskPasswords.Checked,
                IgnorePasswords = ignorePasswords.Checked,
                PasswordTtlMinutes = selectedTtl,
                QuickCopy = quickCopy.Checked,
                BackgroundOcr = backgroundOcr.Checked,
                AutoUpdateCheck = autoUpdateCheck.Checked,
                RetentionDays = (int)days.Value,
                ThemeMode = selectedTheme,
                Shortcuts = new[] { history.Value, capture.Value },
                TesseractPath = path
            });
            if (error == null) DialogResult = DialogResult.OK;
            else
            {
                status.ForeColor = Color.IndianRed;
                status.Text = error;
                System.Media.SystemSounds.Exclamation.Play();
            }
        };
    }

    internal void ResetToDefaults()
    {
        themeChoice.SelectedIndex = 0;
        if (startWithWindows.Enabled) startWithWindows.Checked = false;
        startHidden.Checked = false;
        singleClickPaste.Checked = true;
        atCaret.Checked = false;
        days.Value = 30;
        ignorePasswords.Checked = false;
        maskPasswords.Checked = true;
        passwordTtlChoice.SelectedIndex = 0;
        quickCopy.Checked = false;
        backgroundOcr.Checked = false;
        autoUpdateCheck.Checked = false;
        tesseractPath.Text = "";
        history.Set("Alt", "V");
        capture.Set("Alt", "S");
        status.ForeColor = UiTheme.Accent;
        status.Text = "Значения восстановлены. При сохранении записи старше 30 дней будут удалены (кроме избранного).";
    }

    static Panel CreateSection(string title)
    {
        var card = new Panel {
            Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            BackColor = UiTheme.Surface, Padding = new Padding(14, 10, 14, 10), Margin = new Padding(0, 0, 0, 10)
        };
        card.Paint += delegate(object sender, PaintEventArgs e) {
            using (var pen = new Pen(UiTheme.Border))
                e.Graphics.DrawRectangle(pen, 0, 0, card.Width - 1, card.Height - 1);
        };
        var inner = new TableLayoutPanel {
            Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 1
        };
        inner.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        var header = new Label {
            AutoSize = true, Text = title, ForeColor = UiTheme.Ink,
            Font = new Font("Segoe UI Semibold", 9.75f), Margin = new Padding(0, 0, 0, 6)
        };
        inner.Controls.Add(header);
        card.Controls.Add(inner);
        card.Tag = inner;
        return card;
    }

    static void AddToSection(Panel section, Control child)
    {
        var inner = (TableLayoutPanel)section.Tag;
        inner.Controls.Add(child);
    }

    static void AddSection(TableLayoutPanel stack, Panel section)
    {
        stack.Controls.Add(section);
    }

    static TableLayoutPanel CreateRowPanel()
    {
        var row = new TableLayoutPanel {
            Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2, MinimumSize = new Size(0, 36), Margin = new Padding(2, 2, 2, 4)
        };
        row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 175f));
        row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        return row;
    }

    static CheckBox CreateCheck(string title, bool value)
    {
        return new CheckBox {
            Text = title, AutoSize = true, Checked = value,
            ForeColor = UiTheme.Ink, Margin = new Padding(3, 3, 3, 3)
        };
    }

    sealed class ShortcutInputs
    {
        readonly ComboBox modifier, key;
        internal string Value { get { return HistoryShortcut.Format(modifier.Text, key.Text); } }

        internal void Set(string modifierValue, string keyValue)
        {
            modifier.SelectedItem = modifierValue;
            key.SelectedItem = keyValue;
        }

        internal ShortcutInputs(TableLayoutPanel grid, ScrollableControl scroll, int row, string action, string value, string defaultMod, string defaultKey)
        {
            var label = new Label {
                AutoSize = true, Text = action, Anchor = AnchorStyles.Left, Margin = new Padding(2, 4, 8, 4)
            };
            modifier = new SettingsComboBox(scroll) {
                Width = 162, DropDownStyle = ComboBoxStyle.DropDownList, Anchor = AnchorStyles.Left,
                BackColor = UiTheme.Surface, ForeColor = UiTheme.Ink,
                AccessibleName = action + ", модификаторы", Margin = new Padding(0, 2, 8, 4)
            };
            key = new SettingsComboBox(scroll) {
                Width = 118, DropDownStyle = ComboBoxStyle.DropDownList, Anchor = AnchorStyles.Left,
                BackColor = UiTheme.Surface, ForeColor = UiTheme.Ink,
                AccessibleName = action + ", клавиша", Margin = new Padding(0, 2, 0, 4)
            };
            modifier.Items.AddRange(HistoryShortcut.Modifiers);
            key.Items.AddRange(HistoryShortcut.AvailableKeys());

            string parsedMod, parsedKey;
            HistoryShortcut.Split(value, out parsedMod, out parsedKey);
            if (parsedMod != null) modifier.SelectedItem = parsedMod;
            if (!string.IsNullOrEmpty(parsedKey)) key.SelectedItem = parsedKey;
            if (modifier.SelectedIndex < 0) modifier.SelectedItem = defaultMod;
            if (key.SelectedIndex < 0) key.SelectedItem = defaultKey;

            grid.Controls.Add(label, 0, row);
            grid.Controls.Add(modifier, 1, row);
            grid.Controls.Add(key, 2, row);
        }
    }
}

internal sealed class SettingsComboBox : ComboBox
{
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);
    readonly ScrollableControl scroll;

    internal SettingsComboBox(ScrollableControl scroll) { this.scroll = scroll; }

    protected override void WndProc(ref Message message)
    {
        const int WmMouseWheel = 0x020A;
        if (message.Msg == WmMouseWheel && !DroppedDown)
        {
            if (scroll != null && !scroll.IsDisposed && scroll.IsHandleCreated)
                SendMessage(scroll.Handle, message.Msg, message.WParam, message.LParam);
            return;
        }
        base.WndProc(ref message);
    }
}
