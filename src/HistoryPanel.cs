using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

internal sealed class HistoryPanel : Form
{
    [DllImport("user32")] static extern bool AddClipboardFormatListener(IntPtr window);
    [DllImport("user32")] static extern bool RemoveClipboardFormatListener(IntPtr window);
    [DllImport("user32")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr hwnd, System.Text.StringBuilder name, int capacity);
    [DllImport("user32")] static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32")] static extern uint GetClipboardSequenceNumber();
    [DllImport("user32")] static extern bool ReleaseCapture();
    [DllImport("user32", EntryPoint = "SendMessageW", ExactSpelling = true)]
    static extern IntPtr SendWindowMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);
    [DllImport("user32", EntryPoint = "SendMessageW", CharSet = CharSet.Unicode, ExactSpelling = true)]
    static extern IntPtr SetSearchCue(IntPtr window, int message, IntPtr showWhenFocused, string text);
    [DllImport("user32", CharSet = CharSet.Unicode)]
    static extern uint RegisterWindowMessage(string lpString);
    [DllImport("user32")]
    static extern bool PostMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);
    static readonly uint QuitMessage = RegisterWindowMessage("ClipToolset.Quit");

    protected override CreateParams CreateParams
    {
        get
        {
            var style = base.CreateParams;
            style.Style &= ~0x00C00000; // Remove WS_CAPTION while retaining the native sizing frame.
            return style;
        }
    }

    void DragPanel(object sender, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left || (sender == navigation && navigation.GetItemAt(e.Location) != null)) return;
        ReleaseCapture();
        SendWindowMessage(Handle, 0x00A1, new IntPtr(2), IntPtr.Zero);
    }

    enum CardZone { None, Body, SecondaryAction, MoreMenu }

    readonly HistoryStore store;
    readonly NotifyIcon tray;
    readonly ColorEmoji colorEmoji = new ColorEmoji();
    readonly Dictionary<string, Bitmap> thumbnails = new Dictionary<string, Bitmap>();
    readonly HashSet<string> revealedIds = new HashSet<string>(StringComparer.Ordinal);
    readonly Panel titleRow;
    readonly Label title;
    readonly Button clearButton;
    readonly Panel header;
    readonly Panel searchArea;
    readonly PictureBox searchIconBox;
    readonly PictureBox clearSearchBox;
    readonly TextBox search = new TextBox { Dock = DockStyle.Fill };
    readonly FilterChipBar filterChips;
    readonly Panel contentHost = new Panel { Dock = DockStyle.Fill };
    readonly SmoothListBox list = new SmoothListBox { Dock = DockStyle.Fill, IntegralHeight = false };
    readonly EmojiGridControl emojiGrid;
    readonly System.Windows.Forms.Timer retry = new System.Windows.Forms.Timer { Interval = 60 };
    readonly System.Windows.Forms.Timer toastTimer = new System.Windows.Forms.Timer { Interval = 2600 };
    readonly System.Windows.Forms.Timer migrationTimer = new System.Windows.Forms.Timer { Interval = 1500 };
    List<HistoryEntry> entries = new List<HistoryEntry>();
    readonly NavigationStrip navigation = new NavigationStrip();
    readonly ToolStripButton[] categoryTabs = new ToolStripButton[3];
    readonly ToolStripButton pinButton;
    readonly ToolStripButton settingsToolbarButton;
    readonly ToolStripDropDownButton captureToolbarButton;
    readonly ToolStripButton closeToolbarButton;
    readonly Font heading = new Font("Segoe UI Semibold", 11.5f);
    readonly Font cardTitleFont = new Font("Segoe UI Semibold", 9.25f);
    int category;
    HistoryStore.ContentFilter contentFilter = HistoryStore.ContentFilter.All;
    readonly Button newTemplate = new Button { Dock = DockStyle.Bottom, Text = "+ Создать текстовый шаблон…", Height = 32 };
    readonly Label hint = new Label { Dock = DockStyle.Bottom, AutoSize = false, Height = 34, Padding = new Padding(4, 0, 4, 0), UseMnemonic = false };
    readonly ContextMenuStrip actions;
    readonly ContextMenuStrip trayMenu;
    readonly UserPreferenceChangedEventHandler themePreferenceHandler;
    PreviewPopup previewPopup;

    bool EmojiTab { get { return category == 2; } }
    bool FavoritesOnly { get { return category == 1; } }
    HistoryEntry Selected { get { return list.SelectedItem as HistoryEntry; } }

    int hoverRow = -1;
    CardZone hoverZone = CardZone.None;
    object lastClickedItem;
    int lastClickTick;
    Point lastClickScreen;

    IntPtr target;
    uint ownSequence;
    int panelSession;
    int attempts;
    bool listening;
    const int History = 0, CaptureScreen = 1;
    readonly int[] shortcutIds = new int[2];
    readonly string[] shortcuts = new string[2];
    readonly string[] shortcutSettings = { "history_shortcut", "capture_shortcut" };
    bool capturing, quickCopy, backgroundOcr;
    bool singleClickPaste, maskPasswords, ignorePasswords, pinnedWindow;
    bool modalDialogActive;
    bool indexingOcr;
    bool cleanupStarted;
    string activeToast;

    readonly System.Windows.Forms.Timer retentionTimer = new System.Windows.Forms.Timer { Interval = 60 * 60 * 1000 };
    readonly System.Windows.Forms.Timer ocrTimer = new System.Windows.Forms.Timer { Interval = 2000 };
    readonly System.Windows.Forms.Timer updateTimer = new System.Windows.Forms.Timer { Interval = 60 * 60 * 1000 };
    ReleaseInfo availableUpdate;
    bool showingUpdateBalloon;
    readonly ToolStripMenuItem availableUpdateItem = new ToolStripMenuItem { Visible = false };
    bool checkingUpdates;
    CancellationTokenSource countdown;
    readonly ToolStripMenuItem cancelTimer = new ToolStripMenuItem("Отменить таймер снимка") { Visible = false };
    bool choosingShortcut;

    int S(int logical)
    {
        return UiTheme.Scale(this, logical);
    }

    HistoryPanel(HistoryStore history)
    {
        store = history;
        UiTheme.SetMode(store.Setting("theme_mode", "system"));
        singleClickPaste = store.Setting("single_click_paste", "1") == "1";
        maskPasswords = store.Setting("mask_passwords", "1") == "1";
        ignorePasswords = store.Setting("ignore_passwords", "0") == "1";
        quickCopy = store.Setting("capture_quick_copy", "0") == "1";
        backgroundOcr = store.Setting("background_ocr", "0") == "1";

        UiTheme.Window(this, true);
        UiTheme.Toolbar(navigation);
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        FormBorderStyle = FormBorderStyle.SizableToolWindow;
        Text = "ClipToolset";
        MinimumSize = new Size(340, 360);
        Padding = new Padding(10, 4, 10, 8);
        ClientSize = new Size(396, 488);

        var savedSize = store.Setting("panel_client_size", "").Split('x');
        int w, h;
        if (savedSize.Length == 2 && int.TryParse(savedSize[0], out w) && int.TryParse(savedSize[1], out h) && w >= 320 && h >= 320)
            ClientSize = new Size(Math.Min(w, SystemInformation.VirtualScreen.Width), Math.Min(h, SystemInformation.VirtualScreen.Height));
        ResizeEnd += delegate {
            if (WindowState != FormWindowState.Normal) return;
            try { store.SetSetting("panel_client_size", ClientSize.Width + "x" + ClientSize.Height); }
            catch (IOException ex) { Notify(ex.Message); }
            if (previewPopup != null && previewPopup.Visible) UpdatePreviewPopup();
        };
        LocationChanged += delegate {
            if (previewPopup != null && previewPopup.Visible) previewPopup.RepositionNextTo(Bounds);
        };
        KeyPreview = true;

        // Top navigation bar with tabs & quick icon buttons
        if (!SystemInformation.HighContrast) navigation.Renderer = new NavigationRenderer();
        string[] tabNames = { "Буфер обмена", "Избранное", "Эмодзи" };
        string[] tabIcons = { "history", "favorite", "emoji" };
        for (int i = 0; i < tabNames.Length; i++)
        {
            int index = i;
            var tab = new ToolStripButton(tabNames[i], null) {
                DisplayStyle = ToolStripItemDisplayStyle.Image,
                ImageScaling = ToolStripItemImageScaling.None,
                AutoSize = false,
                AccessibleName = tabNames[i],
                ToolTipText = tabNames[i] + " (Ctrl+Tab)",
                Checked = i == 0,
                Tag = tabIcons[i]
            };
            tab.Click += delegate { SelectCategory(index); };
            categoryTabs[i] = tab;
            navigation.Items.Add(tab);
        }

        closeToolbarButton = new ToolStripButton("Закрыть панель", null) {
            DisplayStyle = ToolStripItemDisplayStyle.Image, ImageScaling = ToolStripItemImageScaling.None, AutoSize = false,
            AccessibleName = "Закрыть панель", ToolTipText = "Закрыть панель (Esc)",
            Overflow = ToolStripItemOverflow.Never, Alignment = ToolStripItemAlignment.Right
        };
        closeToolbarButton.Click += delegate { HidePanel(); };
        navigation.CloseButton = closeToolbarButton;
        navigation.Items.Add(closeToolbarButton);

        settingsToolbarButton = new ToolStripButton("Настройки", null) {
            DisplayStyle = ToolStripItemDisplayStyle.Image, ImageScaling = ToolStripItemImageScaling.None, AutoSize = false,
            AccessibleName = "Настройки", ToolTipText = "Настройки ClipToolset",
            Overflow = ToolStripItemOverflow.Never, Alignment = ToolStripItemAlignment.Right
        };
        settingsToolbarButton.Click += delegate { ShowSettings(); };
        navigation.Items.Add(settingsToolbarButton);

        pinButton = new ToolStripButton("Закрепить панель", null) {
            DisplayStyle = ToolStripItemDisplayStyle.Image, ImageScaling = ToolStripItemImageScaling.None, AutoSize = false,
            CheckOnClick = true, Checked = false,
            AccessibleName = "Закрепить панель поверх окон",
            ToolTipText = "Удерживать панель открытой поверх других окон",
            Overflow = ToolStripItemOverflow.Never, Alignment = ToolStripItemAlignment.Right
        };
        pinButton.CheckedChanged += delegate {
            pinnedWindow = pinButton.Checked;
            TopMost = pinnedWindow;
            ShowInlineToast(pinnedWindow ? "Панель закреплена поверх окон." : "Автоскрытие панели включено.");
        };
        navigation.Items.Add(pinButton);

        captureToolbarButton = CaptureTimer.Button(delegate(int delay) { StartCapture(delay, this); });
        captureToolbarButton.AccessibleName = captureToolbarButton.Text;
        captureToolbarButton.ToolTipText = captureToolbarButton.Text + ". " + captureToolbarButton.ToolTipText;
        captureToolbarButton.DisplayStyle = ToolStripItemDisplayStyle.Image;
        captureToolbarButton.ImageScaling = ToolStripItemImageScaling.None;
        captureToolbarButton.AutoSize = false;
        captureToolbarButton.DropDown.Font = UiTheme.Body;
        captureToolbarButton.Alignment = ToolStripItemAlignment.Right;
        navigation.Items.Add(captureToolbarButton);

        // Title & Clear Row
        titleRow = new Panel { Dock = DockStyle.Top, Height = 36, Padding = new Padding(4, 2, 4, 2) };
        title = new Label { Dock = DockStyle.Fill, Text = tabNames[0], TextAlign = ContentAlignment.MiddleLeft, Font = heading };
        clearButton = new Button { Dock = DockStyle.Right, AutoSize = true, Text = "Очистить всё", FlatStyle = FlatStyle.Flat };
        clearButton.FlatAppearance.BorderSize = 0;
        clearButton.Click += delegate { ConfirmClear(); };
        title.MouseDown += DragPanel;
        titleRow.MouseDown += DragPanel;
        navigation.MouseDown += DragPanel;
        titleRow.Controls.Add(title);
        titleRow.Controls.Add(clearButton);

        // Search box with search icon & clear button
        header = new Panel {
            Dock = DockStyle.Top, Height = UiTheme.Body.Height + 20,
            Padding = new Padding(3, 0, 3, 5)
        };
        searchArea = new Panel { Dock = DockStyle.Fill, Padding = new Padding(7, 5, 6, 3) };
        searchIconBox = new PictureBox {
            Dock = DockStyle.Left, Width = 22, SizeMode = PictureBoxSizeMode.CenterImage
        };
        searchIconBox.Click += delegate { search.Focus(); };
        clearSearchBox = new PictureBox {
            Dock = DockStyle.Right, Width = 22, SizeMode = PictureBoxSizeMode.CenterImage,
            Cursor = Cursors.Hand, Visible = false
        };
        var searchTips = new ToolTip();
        searchTips.SetToolTip(clearSearchBox, "Очистить поиск (Esc)");
        clearSearchBox.Click += delegate { search.Clear(); search.Focus(); };

        searchArea.Paint += delegate(object sender, PaintEventArgs e) {
            var r = new Rectangle(0, 0, searchArea.ClientSize.Width - 1, searchArea.ClientSize.Height - 1);
            using (var border = new Pen(UiTheme.Border)) e.Graphics.DrawRectangle(border, r);
            int y = searchArea.ClientSize.Height - 1;
            using (var line = new Pen(search.Focused ? UiTheme.Accent : UiTheme.Border, search.Focused ? 2f : 1f))
                e.Graphics.DrawLine(line, 0, y, searchArea.ClientSize.Width, y);
        };
        search.BorderStyle = BorderStyle.None;
        search.GotFocus += delegate { UpdateSearchIcons(); searchArea.Invalidate(); };
        search.LostFocus += delegate { UpdateSearchIcons(); searchArea.Invalidate(); };
        search.AccessibleName = "Поиск";
        search.HandleCreated += delegate { SetSearchCue(search.Handle, 0x1501, new IntPtr(1), "Поиск по тексту, шаблонам и снимкам…"); };
        searchArea.Controls.Add(search);
        searchArea.Controls.Add(searchIconBox);
        searchArea.Controls.Add(clearSearchBox);
        header.Controls.Add(searchArea);
        search.TextChanged += delegate {
            clearSearchBox.Visible = search.TextLength > 0;
            Filter();
        };

        // Content Type Filter Chips (shown on History tab)
        filterChips = new FilterChipBar { Dock = DockStyle.Top, Height = 30 };
        filterChips.FilterChanged += delegate(HistoryStore.ContentFilter selectedFilter) {
            contentFilter = selectedFilter;
            Filter();
            search.Focus();
        };

        // List & Emoji Grid
        list.BorderStyle = BorderStyle.None;
        list.Font = UiTheme.Body;
        list.DrawMode = DrawMode.OwnerDrawFixed;
        list.DrawItem += DrawEntry;
        list.SelectedIndexChanged += delegate {
            if (previewPopup != null && previewPopup.Visible) UpdatePreviewPopup();
        };

        emojiGrid = new EmojiGridControl(colorEmoji) { Dock = DockStyle.Fill, Visible = false };
        emojiGrid.HoveredChanged += delegate(Emoji hovered) {
            if (!EmojiTab || activeToast != null) return;
            if (hovered != null) hint.Text = hovered.Symbol + "  " + hovered.Description + " — щелчок или Enter для вставки";
            else UpdateDefaultHint();
        };
        emojiGrid.EmojiActivated += delegate(Emoji chosen, bool pasteNow) {
            TransferEntry(chosen, false, pasteNow);
        };

        contentHost.Controls.Add(list);
        contentHost.Controls.Add(emojiGrid);

        newTemplate.Visible = false;
        newTemplate.FlatStyle = FlatStyle.Flat;
        newTemplate.FlatAppearance.BorderSize = 1;
        newTemplate.Click += delegate { EditFavorite(null); };

        toastTimer.Tick += delegate {
            toastTimer.Stop();
            activeToast = null;
            hint.ForeColor = UiTheme.Muted;
            UpdateDefaultHint();
        };

        // Gradual background migration of legacy inline PNG BLOBs when idle
        migrationTimer.Tick += delegate {
            if (Visible || capturing || choosingShortcut || indexingOcr) return;
            try
            {
                if (store.MigrateInlineImagesBatch(12) == 0)
                    migrationTimer.Stop();
            }
            catch { migrationTimer.Stop(); }
        };
        migrationTimer.Start();

        Controls.Add(contentHost);
        Controls.Add(newTemplate);
        Controls.Add(hint);
        Controls.Add(filterChips);
        Controls.Add(header);
        Controls.Add(titleRow);
        Controls.Add(navigation);

        // Context Menu
        actions = new ContextMenuStrip();
        var previewItem = actions.Items.Add("Предпросмотр (Пробел)", null, delegate { TogglePreviewPopup(); });
        var openEditorItem = actions.Items.Add("Открыть в редакторе… (Ctrl+E)", null, delegate { OpenSelectedImageInEditor(); });
        var revealItem = actions.Items.Add("Показать скрытый текст", null, delegate { ToggleRevealSelected(); });
        actions.Items.Add(new ToolStripSeparator());
        var editItem = actions.Items.Add("В избранное…", null, delegate { if (Selected != null) EditFavorite(Selected); });
        var plainItem = actions.Items.Add("Вставить без форматирования (Shift+Enter)", null, delegate { Paste(true); });
        var copyOnlyItem = actions.Items.Add("Только скопировать в буфер", null, delegate {
            if (Selected != null) TransferEntry(Selected, false, false);
        });
        var unpinItem = actions.Items.Add("Снять закрепление", null, delegate {
            if (Selected != null) { store.Unpin(Selected.Id); Reload(); }
        });
        actions.Items.Add(new ToolStripSeparator());
        var deleteItem = actions.Items.Add("Удалить (Ctrl+Del)", null, delegate { DeleteSelected(); });

        actions.Opening += delegate(object sender, System.ComponentModel.CancelEventArgs e) {
            if (EmojiTab || Selected == null) { e.Cancel = true; return; }
            openEditorItem.Visible = Selected.HasImage;
            revealItem.Visible = Selected.LocalOnly && maskPasswords;
            revealItem.Text = revealedIds.Contains(Selected.Id) ? "Скрыть текст обратно" : "Показать скрытый текст";
            previewItem.Enabled = true;
            editItem.Text = Selected.Pinned ? "Изменить шаблон… (Ctrl+D)" : "В избранное… (Ctrl+D)";
            plainItem.Enabled = Selected.Content.Length > 0;
            copyOnlyItem.Visible = singleClickPaste;
            unpinItem.Visible = Selected.Pinned;
            deleteItem.Enabled = true;
        };
        list.ContextMenuStrip = actions;

        list.MouseMove += OnListMouseMove;
        list.MouseLeave += delegate { SetHover(-1, CardZone.None); };
        list.MouseDown += delegate(object sender, MouseEventArgs e) {
            if (e.Button == MouseButtons.Right)
            {
                int idx = list.IndexFromPoint(e.Location);
                if (idx >= 0) list.SelectedIndex = idx;
            }
        };
        list.MouseUp += OnListMouseUp;

        Deactivate += OnPanelDeactivated;
        VisibleChanged += delegate {
            if (!Visible && !Disposing && !IsDisposed)
            {
                HidePreviewPopup();
                revealedIds.Clear();
                SetHover(-1, CardZone.None);
            }
        };

        themePreferenceHandler = delegate {
            if (IsDisposed || Disposing || UiTheme.Mode != "system") return;
            if (InvokeRequired) BeginInvoke((MethodInvoker)ApplyThemeToPanel);
            else ApplyThemeToPanel();
        };
        SystemEvents.UserPreferenceChanged += themePreferenceHandler;

        retry.Tick += delegate { CaptureText(); };

        // Tray Menu
        trayMenu = new ContextMenuStrip();
        trayMenu.Items.Add("История", null, delegate { OpenPanel(IntPtr.Zero); });
        trayMenu.Items.Add("Снять экран", null, delegate { StartCapture(0); });
        var delayed = new ToolStripMenuItem("Снимок с задержкой");
        CaptureTimer.AddDelays(delayed.DropDownItems, delegate(int delay) { StartCapture(delay); });
        trayMenu.Items.Add(delayed);
        cancelTimer.Click += delegate { if (countdown != null) countdown.Cancel(); };
        trayMenu.Items.Add(cancelTimer);
        ocrTimer.Tick += IndexNextImage;
        ocrTimer.Enabled = backgroundOcr;
        trayMenu.Items.Add("Распознать текст на снимке…", null, delegate {
            Editor.OpenOcrEditor(store, CopyEditedImage, StartCapture);
        });
        trayMenu.Items.Add("Настройки…", null, delegate { ShowSettings(); });
        trayMenu.Items.Add("Проверить обновления…", null, delegate { ShowUpdates(null); });
        availableUpdateItem.Click += delegate { if (availableUpdate != null) ShowUpdates(availableUpdate); };
        trayMenu.Items.Add(availableUpdateItem);
        trayMenu.Items.Add("Как пользоваться ClipToolset…", null, delegate { ShowGuide(); });
        trayMenu.Items.Add("Очистить историю…", null, delegate { ConfirmClear(); });
        trayMenu.Items.Add("Выход", null, delegate { Application.ExitThread(); });

        tray = new NotifyIcon { Text = "ClipToolset", Icon = Icon, ContextMenuStrip = trayMenu, Visible = true };
        tray.DoubleClick += delegate { OpenPanel(IntPtr.Zero); };
        tray.BalloonTipClicked += delegate { bool update = showingUpdateBalloon; showingUpdateBalloon = false; if (update && availableUpdate != null) ShowUpdates(availableUpdate); };
        tray.BalloonTipClosed += delegate { showingUpdateBalloon = false; };
        updateTimer.Tick += delegate { CheckUpdatesInBackground(); };
        updateTimer.Start();

        UpdateDpiMetrics();
        ApplyThemeToPanel();

        retentionTimer.Tick += delegate {
            ExpireInTray();
            if (!Visible && !capturing && !choosingShortcut && !modalDialogActive && !indexingOcr)
                store.CheckScheduledCompaction();
        };
        retentionTimer.Start();
        listening = AddClipboardFormatListener(Handle);
        string historyError = RegisterShortcut(History, "Alt+V");
        string captureError = RegisterShortcut(CaptureScreen, "Alt+S");
        BeginInvoke((MethodInvoker)delegate {
            if (store.Setting("start_hidden", "0") != "1") OpenPanel(IntPtr.Zero);
            CheckUpdatesInBackground();
            if (historyError != null || captureError != null) ShowSettings((historyError + " " + captureError).Trim());
        });
        if (!listening) MessageBox.Show("Windows не разрешила отслеживать буфер обмена.", Text);
    }

    void UpdateDpiMetrics()
    {
        int iconPx = S(19);
        navigation.ImageScalingSize = new Size(iconPx, iconPx);
        for (int i = 0; i < categoryTabs.Length; i++)
            categoryTabs[i].Size = new Size(S(42), S(32));
        closeToolbarButton.Size = settingsToolbarButton.Size = pinButton.Size = new Size(S(38), S(32));
        captureToolbarButton.Size = new Size(S(40), S(32));
        titleRow.Height = S(36);
        header.Height = list.Font.Height + S(20);
        searchIconBox.Width = clearSearchBox.Width = S(22);
        filterChips.Height = S(30);
        newTemplate.Height = S(32);
        hint.Height = S(34);
        list.ItemHeight = list.Font.Height * 3 + S(32);
        emojiGrid.UpdateCellSize(S(46));
    }

    void UpdateSearchIcons()
    {
        int px = Math.Max(14, S(15));
        searchIconBox.Image = UiIcons.GetColored("search", search.Focused ? UiTheme.Accent : UiTheme.Muted, px);
        clearSearchBox.Image = UiIcons.GetColored("close", UiTheme.Muted, Math.Max(12, S(13)));
    }

    void ApplyThemeToPanel()
    {
        BackColor = UiTheme.Canvas;
        ForeColor = UiTheme.Ink;
        UiTheme.ApplyDwm(this, true);

        navigation.BackColor = BackColor;
        navigation.ForeColor = UiTheme.Ink;
        int dpi = UiTheme.Dpi(this);
        string[] tabIcons = { "history", "favorite", "emoji" };
        for (int i = 0; i < categoryTabs.Length; i++)
            categoryTabs[i].Image = UiIcons.GetForDpi(tabIcons[i], 20, dpi);
        closeToolbarButton.Image = UiIcons.GetForDpi("close", 18, dpi);
        settingsToolbarButton.Image = UiIcons.GetForDpi("settings", 18, dpi);
        pinButton.Image = UiIcons.GetForDpi("pin", 18, dpi);
        captureToolbarButton.Image = UiIcons.GetForDpi("region", 19, dpi);
        captureToolbarButton.DropDown.Renderer = UiTheme.StripRenderer;

        titleRow.BackColor = BackColor;
        title.ForeColor = UiTheme.Ink;
        clearButton.BackColor = BackColor;
        clearButton.ForeColor = UiTheme.Muted;
        clearButton.FlatAppearance.MouseOverBackColor = UiTheme.SurfaceHover;
        clearButton.FlatAppearance.MouseDownBackColor = UiTheme.Selection;

        header.BackColor = BackColor;
        searchArea.BackColor = UiTheme.Surface;
        searchIconBox.BackColor = UiTheme.Surface;
        clearSearchBox.BackColor = UiTheme.Surface;
        search.BackColor = UiTheme.Surface;
        search.ForeColor = UiTheme.Ink;
        UpdateSearchIcons();

        filterChips.BackColor = BackColor;
        filterChips.Invalidate();

        contentHost.BackColor = BackColor;
        list.BackColor = BackColor;
        list.ForeColor = UiTheme.Ink;
        emojiGrid.BackColor = BackColor;

        newTemplate.BackColor = UiTheme.Surface;
        newTemplate.ForeColor = UiTheme.Accent;
        newTemplate.FlatAppearance.BorderColor = UiTheme.Border;
        newTemplate.FlatAppearance.MouseOverBackColor = UiTheme.SurfaceHover;
        newTemplate.FlatAppearance.MouseDownBackColor = UiTheme.Selection;

        UiTheme.Footer(hint);
        hint.BackColor = BackColor;

        actions.Renderer = UiTheme.StripRenderer;
        trayMenu.Renderer = UiTheme.StripRenderer;

        Invalidate(true);
    }

    void SelectCategory(int index)
    {
        string[] names = { "Буфер обмена", "Избранное", "Эмодзи" };
        category = index;
        for (int i = 0; i < categoryTabs.Length; i++)
            categoryTabs[i].Checked = i == index;
        title.Text = names[index];
        clearButton.Visible = index == 0;
        filterChips.Visible = index == 0;
        newTemplate.Visible = FavoritesOnly;
        list.Visible = !EmojiTab;
        emojiGrid.Visible = EmojiTab;
        if (EmojiTab) HidePreviewPopup();
        Filter();
        search.Focus();
    }

    void OnPanelDeactivated(object sender, EventArgs e)
    {
        if (pinnedWindow || modalDialogActive || capturing || choosingShortcut || !Visible) return;
        BeginInvoke((MethodInvoker)delegate {
            if (IsDisposed || !Visible || pinnedWindow || modalDialogActive || capturing || choosingShortcut) return;
            if (ContainsFocus || actions.Visible || captureToolbarButton.DropDown.Visible) return;
            if (previewPopup != null && previewPopup.Visible && GetForegroundWindow() == previewPopup.Handle) return;
            HidePanel();
        });
    }

    void HidePanel()
    {
        HidePreviewPopup();
        Hide();
    }

    void ShowInlineToast(string message)
    {
        activeToast = message;
        hint.ForeColor = UiTheme.Accent;
        hint.Text = message;
        toastTimer.Stop();
        toastTimer.Start();
    }

    void UpdateDefaultHint()
    {
        if (activeToast != null) return;
        hint.ForeColor = UiTheme.Muted;
        if (EmojiTab)
        {
            hint.Text = emojiGrid.Count > 0
                ? "Щелчок или Enter — вставить эмодзи. Стрелки — выбор."
                : "Эмодзи не найдены";
            return;
        }
        if (list.Items.Count == 0)
        {
            hint.Text = (search.TextLength > 0 || (category == 0 && contentFilter != HistoryStore.ContentFilter.All))
                ? "Ничего не найдено"
                : FavoritesOnly ? "Пока нет избранных шаблонов" : "История буфера пуста";
            return;
        }
        hint.Text = singleClickPaste
            ? "Щелчок/Enter — вставить · Пробел — просмотр\nCtrl+1…9 — вставить по номеру"
            : "Щелчок — копировать · Двойной щелчок/Enter — вставить\nCtrl+1…9 — вставить по номеру · Пробел — просмотр";
    }

    void ExpireInTray()
    {
        if (Visible || capturing || choosingShortcut) return;
        try
        {
            if (store.Expire() == 0) return;
            ClearThumbnails();
            entries.Clear();
            list.Items.Clear();
        }
        catch (IOException ex) { Notify("Не удалось очистить просроченную историю. " + ex.Message); }
    }

    void ConfirmClear()
    {
        modalDialogActive = true;
        try
        {
            if (MessageBox.Show(Visible ? this : null, "Удалить все записи истории, кроме избранных?", "Очистка истории",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes)
            {
                store.ClearHistory();
                ClearThumbnails();
                Reload(false);
                if (Visible) ShowInlineToast("История очищена. Избранное сохранено.");
            }
        }
        finally
        {
            modalDialogActive = false;
            if (Visible) search.Focus();
        }
    }

    void ShowGuide()
    {
        modalDialogActive = true;
        try
        {
            UsageGuide.Show(Visible ? this : null,
                shortcutIds[History] == 0 ? "Команда «История» в трее" : shortcuts[History],
                shortcutIds[CaptureScreen] == 0 ? "Команда «Снять экран» в трее" : shortcuts[CaptureScreen]);
        }
        finally
        {
            modalDialogActive = false;
            if (Visible) search.Focus();
        }
    }

    string RegisterShortcut(int action, string fallback)
    {
        shortcuts[action] = store.Setting(shortcutSettings[action], fallback);
        int id = 1 + action * 2;
        string error;
        if (HistoryShortcut.TryRegister(Handle, id, shortcuts[action], out error)) shortcutIds[action] = id;
        UpdateTrayText();
        return error;
    }

    void UpdateTrayText()
    {
        string text = "ClipToolset — история " + (shortcutIds[History] == 0 ? "в трее" : shortcuts[History]) +
            ", снимок " + (shortcutIds[CaptureScreen] == 0 ? "в трее" : shortcuts[CaptureScreen]);
        tray.Text = text.Length > 63 ? text.Substring(0, 63) : text;
    }

    void ShowSettings(string notice = null)
    {
        if (choosingShortcut || capturing) return;
        choosingShortcut = true;
        modalDialogActive = true;
        try
        {
            var values = new SettingsValues {
                StartHidden = store.Setting("start_hidden", "0") == "1",
                AtCaret = store.Setting("panel_anchor", "mouse") == "caret",
                SingleClickPaste = singleClickPaste,
                MaskPasswords = maskPasswords,
                IgnorePasswords = ignorePasswords,
                PasswordTtlMinutes = store.PasswordTtlMinutes,
                ThemeMode = store.Setting("theme_mode", "system"),
                QuickCopy = quickCopy,
                BackgroundOcr = backgroundOcr,
                AutoUpdateCheck = store.Setting("auto_update_check", "0") == "1",
                AvailableUpdateVersion = availableUpdate == null ? null : availableUpdate.DisplayVersion,
                RetentionDays = store.RetentionDays,
                Shortcuts = (string[])shortcuts.Clone(),
                TesseractPath = store.Setting("tesseract_path", "")
            };
            string startupError = null;
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(StartupRegistration.RunKey))
                    values.StartWithWindows = StartupRegistration.Matches(key, Application.ExecutablePath);
            }
            catch (Exception ex) { startupError = "Настройка автозапуска недоступна. " + ex.Message; }
            using (var window = new SettingsWindow(values, startupError, notice,
                delegate(SettingsValues next) { return ApplySettings(next, values.StartWithWindows); },
                delegate { ShowUpdates(availableUpdate); }))
            {
                if (Visible) window.ShowDialog(this);
                else { window.StartPosition = FormStartPosition.CenterScreen; window.ShowDialog(); }
            }
        }
        finally
        {
            choosingShortcut = false;
            modalDialogActive = false;
            if (!IsDisposed && !Disposing && Visible) { Activate(); search.Focus(); }
        }
    }

    string ApplySettings(SettingsValues values, bool previousStartup)
    {
        if (string.Equals(values.Shortcuts[0], values.Shortcuts[1], StringComparison.OrdinalIgnoreCase))
            return "Для истории и захвата нужны разные сочетания клавиш.";

        var nextIds = new int[shortcutIds.Length];
        var added = new List<int>();
        bool saved = false;
        try
        {
            for (int action = 0; action < nextIds.Length; action++)
            {
                int current = Array.FindIndex(shortcuts, s => string.Equals(s, values.Shortcuts[action], StringComparison.OrdinalIgnoreCase));
                if (current >= 0 && shortcutIds[current] != 0)
                {
                    nextIds[action] = shortcutIds[current];
                    continue;
                }

                int id = 1;
                while (Array.IndexOf(shortcutIds, id) >= 0 || added.Contains(id)) id++;
                string error;
                if (!HistoryShortcut.TryRegister(Handle, id, values.Shortcuts[action], out error)) return error;
                added.Add(id);
                nextIds[action] = id;
            }

            StartupRegistration.SaveSettings(store, values, previousStartup);
            saved = true;
            foreach (int id in shortcutIds)
                if (id != 0 && Array.IndexOf(nextIds, id) < 0) HistoryShortcut.UnregisterHotKey(Handle, id);
            Array.Copy(nextIds, shortcutIds, nextIds.Length);
            Array.Copy(values.Shortcuts, shortcuts, shortcuts.Length);

            singleClickPaste = values.SingleClickPaste;
            maskPasswords = values.MaskPasswords;
            ignorePasswords = values.IgnorePasswords;
            quickCopy = values.QuickCopy;
            backgroundOcr = values.BackgroundOcr;
            ocrTimer.Enabled = backgroundOcr;
            if (values.AutoUpdateCheck) CheckUpdatesInBackground();

            UiTheme.SetMode(values.ThemeMode);
            ApplyThemeToPanel();
            UpdateTrayText();
        }
        catch (Exception ex) { return "Не удалось сохранить настройки. " + ex.Message; }
        finally
        {
            if (!saved)
                foreach (int id in added) HistoryShortcut.UnregisterHotKey(Handle, id);
        }

        try { Reload(); }
        catch (IOException ex) { Notify(ex.Message); }
        return null;
    }

    void ShowUpdates(ReleaseInfo release)
    {
        using (var dialog = new UpdateDialog(release))
        {
            if (Form.ActiveForm != null) dialog.ShowDialog(Form.ActiveForm);
            else { dialog.StartPosition = FormStartPosition.CenterScreen; dialog.ShowDialog(); }
        }
    }

    async void CheckUpdatesInBackground()
    {
        if (checkingUpdates || store.Setting("auto_update_check", "0") != "1") return;
        long last;
        long now = DateTime.UtcNow.Ticks;
        if (long.TryParse(store.Setting("update_last_check", "0"), out last) && last <= now && now - last < TimeSpan.TicksPerDay) return;
        checkingUpdates = true;
        try
        {
            store.SetSetting("update_last_check", now.ToString());
            var release = await AppUpdater.CheckLatestAsync(CancellationToken.None);
            if (IsDisposed || !AppUpdater.IsNewer(release)) return;
            availableUpdate = release;
            availableUpdateItem.Text = "Доступна версия v" + release.DisplayVersion + "…";
            availableUpdateItem.Visible = true;
            showingUpdateBalloon = true;
            tray.ShowBalloonTip(10000, "Доступна ClipToolset v" + release.DisplayVersion,
                "Нажмите, чтобы посмотреть изменения и обновить программу.", ToolTipIcon.Info);
        }
        catch { }
        finally { checkingUpdates = false; }
    }

    async void StartCapture(int delaySeconds, Form source = null)
    {
        if (capturing || choosingShortcut) return;
        capturing = true;
        bool historyWasVisible = Visible;
        var editor = source as MarkupEditor;
        bool restoreHistory = historyWasVisible;
        CapturedScreenshot screenshot = null;
        IntPtr previous = source == this || ContainsFocus ? target : GetForegroundWindow();
        using (var pending = new CancellationTokenSource())
        {
            try
            {
                HidePanel();
                if (editor != null) editor.Hide();
                if (source == this && previous != IntPtr.Zero) SetForegroundWindow(previous);
                if (delaySeconds > 0)
                {
                    countdown = pending;
                    cancelTimer.Visible = true;
                }
                string cancelHint = shortcutIds[CaptureScreen] == 0 ? null : shortcuts[CaptureScreen];
                await CaptureTimer.WaitAsync(delaySeconds, delegate(int count) {
                    tray.Text = "ClipToolset — до снимка " + count + " с";
                }, pending.Token, cancelHint);
                pending.Token.ThrowIfCancellationRequested();
                if (IsDisposed || Disposing) return;
                countdown = null;
                cancelTimer.Visible = false;
                UpdateTrayText();
                if (editor != null || delaySeconds > 0) previous = GetForegroundWindow();
                screenshot = await CaptureOverlay.SelectCapture(delegate {
                    if (!IsDisposed && !Disposing) Notify("Не удалось получить окно целиком. Сохранена видимая область экрана.");
                });
                if (IsDisposed || Disposing) return;
                if (screenshot == null) return;
                var clip = new ClipContent();
                clip.SetImage(screenshot.Image);
                store.Remember(clip);
                if (editor != null) editor.Show();
                if (quickCopy)
                {
                    clip.Copy(false, null);
                    ownSequence = GetClipboardSequenceNumber();
                    if (previous != IntPtr.Zero) SetForegroundWindow(previous);
                }
                else new MarkupEditor(clip.Png, store, CopyEditedImage, delegate {
                    if (previous != IntPtr.Zero) SetForegroundWindow(previous);
                }, StartCapture).ShowOn(PanelPlacement.ScreenshotScreen(screenshot));
                restoreHistory = false;
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { if (!IsDisposed) Notify("Не удалось завершить захват. " + ex.Message); }
            finally
            {
                if (screenshot != null) screenshot.Dispose();
                countdown = null;
                capturing = false;
                if (!IsDisposed && !Disposing)
                {
                    cancelTimer.Visible = false;
                    UpdateTrayText();
                    if (editor != null && !editor.IsDisposed && !editor.Visible) editor.Show();
                    if (restoreHistory) { Show(); Activate(); search.Focus(); }
                }
            }
        }
    }

    protected override void WndProc(ref Message message)
    {
        if (QuitMessage != 0 && message.Msg == (int)QuitMessage)
        {
            Application.ExitThread();
            return;
        }
        if (message.Msg == 0x02E0) // WM_DPICHANGED
        {
            base.WndProc(ref message);
            UpdateDpiMetrics();
            ApplyThemeToPanel();
            return;
        }
        if (message.Msg == 0x031D && listening)
        {
            attempts = 0;
            CaptureText();
        }
        if (message.Msg == 0x0312 && Enabled && !capturing && !choosingShortcut && shortcutIds[History] != 0 && message.WParam.ToInt32() == shortcutIds[History])
        {
            if (Visible && ContainsFocus) HidePanel();
            else OpenPanel(GetForegroundWindow());
        }
        if (message.Msg == 0x0312 && Enabled && shortcutIds[CaptureScreen] != 0 && message.WParam.ToInt32() == shortcutIds[CaptureScreen])
        {
            if (countdown != null) countdown.Cancel();
            else StartCapture(0);
        }
        base.WndProc(ref message);
    }

    void CaptureText()
    {
        retry.Stop();
        uint sequence = GetClipboardSequenceNumber();
        if (ownSequence != 0 && sequence == ownSequence) return;
        try
        {
            var clip = ClipContent.Capture(Clipboard.GetDataObject(), ignorePasswords);
            if (clip == null) return;
            store.Remember(clip);
            if (Visible) Reload();
        }
        catch (ArgumentException ex) { Notify(ex.Message); }
        catch (ExternalException) { if (++attempts < 6) retry.Start(); }
        catch (IOException ex) { Notify(ex.Message); }
    }

    void Notify(string message)
    {
        if (Visible && !IsDisposed) ShowInlineToast(message);
        else { showingUpdateBalloon = false; tray.ShowBalloonTip(3500, "ClipToolset", message, ToolTipIcon.Info); }
    }

    void OpenPanel(IntPtr previous)
    {
        panelSession++;
        target = previous;
        revealedIds.Clear();
        store.Expire();
        UpdateDpiMetrics();
        ApplyThemeToPanel();
        if (!pinnedWindow && contentFilter != HistoryStore.ContentFilter.All)
        {
            contentFilter = HistoryStore.ContentFilter.All;
            filterChips.SetSelected(HistoryStore.ContentFilter.All);
        }
        if (search.TextLength > 0) search.Clear();
        else Reload(false);
        var anchor = PanelPlacement.Anchor(store.Setting("panel_anchor", "mouse") == "caret", previous, Cursor.Position);
        Bounds = PanelPlacement.Fit(anchor, Screen.FromPoint(anchor).WorkingArea, Size);
        Show();
        SetForegroundWindow(Handle);
        Activate();
        search.Focus();
    }

    void CopyEditedImage(ClipContent clip)
    {
        clip.Copy(false, null);
        ownSequence = GetClipboardSequenceNumber();
        store.Remember(clip);
    }

    void OpenSelectedImageInEditor()
    {
        if (Selected == null || !Selected.HasImage) return;
        IntPtr previous = target;
        try
        {
            byte[] png = store.Load(Selected.Id).Png;
            if (png == null) { Notify("Файл изображения не найден."); return; }
            var editor = new MarkupEditor(png, store, CopyEditedImage, delegate {
                if (previous != IntPtr.Zero) SetForegroundWindow(previous);
            }, StartCapture);
            var screen = Screen.FromControl(this);
            HidePanel();
            editor.ShowOn(screen);
        }
        catch (Exception ex) { Notify(ex.Message); }
    }

    void ToggleRevealSelected()
    {
        if (Selected == null || !Selected.LocalOnly) return;
        if (!revealedIds.Remove(Selected.Id)) revealedIds.Add(Selected.Id);
        if (list.SelectedIndex >= 0) list.Invalidate(list.GetItemRectangle(list.SelectedIndex));
        if (previewPopup != null && previewPopup.Visible) UpdatePreviewPopup();
    }

    void DeleteSelected()
    {
        if (EmojiTab || Selected == null) return;
        string id = Selected.Id;
        Bitmap cached;
        if (thumbnails.TryGetValue(id, out cached))
        {
            cached.Dispose();
            thumbnails.Remove(id);
        }
        store.Remove(id);
        Reload(true);
        ShowInlineToast("Запись удалена.");
    }

    void EditFavorite(HistoryEntry entry)
    {
        modalDialogActive = true;
        try
        {
            FavoriteEditor.Show(this, store, entry);
            Reload();
        }
        finally
        {
            modalDialogActive = false;
            if (Visible) { Activate(); search.Focus(); }
        }
    }

    void ClearThumbnails()
    {
        foreach (var image in thumbnails.Values) image.Dispose();
        thumbnails.Clear();
    }

    static bool HasSecondaryAction(HistoryEntry item, bool maskLocalOnly)
    {
        return item != null && (item.HasImage || (item.LocalOnly && maskLocalOnly));
    }

    Rectangle MoreActionBounds(Rectangle card)
    {
        int btn = S(26);
        return new Rectangle(card.Right - btn - S(6), card.Top + S(6), btn, btn);
    }

    Rectangle SecondaryActionBounds(Rectangle card)
    {
        int btn = S(26);
        return new Rectangle(card.Right - btn * 2 - S(8), card.Top + S(6), btn, btn);
    }

    CardZone HitCardZone(int row, Point location)
    {
        if (row < 0 || row >= list.Items.Count) return CardZone.None;
        Rectangle rowBounds = list.GetItemRectangle(row);
        if (!rowBounds.Contains(location)) return CardZone.None;
        var card = Rectangle.Inflate(rowBounds, -S(4), -S(3));
        var item = list.Items[row] as HistoryEntry;
        if (item == null) return CardZone.Body;
        if (MoreActionBounds(card).Contains(location)) return CardZone.MoreMenu;
        if (HasSecondaryAction(item, maskPasswords) && SecondaryActionBounds(card).Contains(location))
            return CardZone.SecondaryAction;
        return CardZone.Body;
    }

    void SetHover(int row, CardZone zone)
    {
        if (hoverRow == row && hoverZone == zone) return;
        int prevRow = hoverRow;
        hoverRow = row;
        hoverZone = zone;
        if (prevRow >= 0 && prevRow < list.Items.Count)
            list.Invalidate(list.GetItemRectangle(prevRow));
        if (hoverRow >= 0 && hoverRow < list.Items.Count && hoverRow != prevRow)
            list.Invalidate(list.GetItemRectangle(hoverRow));
        list.Cursor = (zone == CardZone.MoreMenu || zone == CardZone.SecondaryAction) ? Cursors.Hand : Cursors.Default;
    }

    void OnListMouseMove(object sender, MouseEventArgs e)
    {
        int row = list.IndexFromPoint(e.Location);
        if (row < 0 || !list.GetItemRectangle(row).Contains(e.Location))
        {
            SetHover(-1, CardZone.None);
            return;
        }
        SetHover(row, HitCardZone(row, e.Location));
    }

    void OnListMouseUp(object sender, MouseEventArgs e)
    {
        int row = list.IndexFromPoint(e.Location);
        if (e.Button != MouseButtons.Left || !Visible || row < 0 || !list.GetItemRectangle(row).Contains(e.Location)) return;
        list.SelectedIndex = row;
        var entry = list.Items[row] as HistoryEntry;
        CardZone zone = HitCardZone(row, e.Location);
        if (zone == CardZone.MoreMenu)
        {
            actions.Show(list, e.Location);
            return;
        }
        if (zone == CardZone.SecondaryAction && entry != null)
        {
            if (entry.HasImage) OpenSelectedImageInEditor();
            else if (entry.LocalOnly) ToggleRevealSelected();
            search.Focus();
            return;
        }

        Point screenPt = list.PointToScreen(e.Location);
        if (singleClickPaste)
        {
            TransferEntry(entry, false, target != IntPtr.Zero);
            return;
        }

        int now = Environment.TickCount;
        bool isDouble = unchecked(now - lastClickTick) <= SystemInformation.DoubleClickTime &&
            IsSameRowClick(lastClickedItem, lastClickScreen, entry, screenPt, SystemInformation.DoubleClickSize);
        lastClickedItem = entry;
        lastClickTick = isDouble ? 0 : now;
        lastClickScreen = screenPt;

        if (isDouble)
        {
            TransferEntry(entry, false, true);
        }
        else
        {
            TransferEntry(entry, false, false);
            search.Focus();
        }
    }

    void DrawEntry(object sender, DrawItemEventArgs e)
    {
        if (e.Index < 0 || e.Index >= list.Items.Count) return;
        var item = list.Items[e.Index] as HistoryEntry;
        if (item == null) return;
        var bounds = e.Bounds;
        bool selected = (e.State & DrawItemState.Selected) != 0;
        bool hovered = e.Index == hoverRow;

        using (var background = new SolidBrush(list.BackColor))
            e.Graphics.FillRectangle(background, bounds);

        var card = Rectangle.Inflate(bounds, -S(4), -S(3));
        if (card.Width < 30 || card.Height < 20) return;

        using (var path = RoundedRect(card, S(10)))
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            bool hc = SystemInformation.HighContrast;
            Color fillColor = selected && !hc ? UiTheme.Selection : hovered && !hc ? UiTheme.SurfaceHover : UiTheme.Surface;
            Color edgeColor = selected ? UiTheme.Accent : hovered ? Color.FromArgb(160, UiTheme.Accent) : UiTheme.Border;
            float edgeWidth = selected ? (hc ? 2f : 1.5f) : 1f;
            using (var fill = new SolidBrush(fillColor))
            using (var edge = new Pen(edgeColor, edgeWidth))
            {
                e.Graphics.FillPath(fill, path);
                e.Graphics.DrawPath(edge, path);
            }
        }

        int dpi = UiTheme.Dpi(this);
        int iconDrawPx = S(16);
        var moreBox = MoreActionBounds(card);
        bool hasSecondary = HasSecondaryAction(item, maskPasswords);
        var secBox = SecondaryActionBounds(card);

        DrawCardActionIcon(e.Graphics, moreBox, "more", hovered && hoverZone == CardZone.MoreMenu, iconDrawPx, dpi);
        if (hasSecondary)
        {
            string secIcon = item.HasImage ? "pen" : "eye";
            DrawCardActionIcon(e.Graphics, secBox, secIcon, hovered && hoverZone == CardZone.SecondaryAction, iconDrawPx, dpi);
        }

        int padX = S(10);
        int rightLimit = (hasSecondary ? secBox.Left : moreBox.Left) - S(6);
        var inner = new Rectangle(card.Left + padX, card.Top + S(7), Math.Max(0, rightLimit - (card.Left + padX)), card.Height - S(13));
        if (inner.Width <= 10) return;

        int metaHeight = UiTheme.Small.Height + S(3);
        var metaRect = new Rectangle(inner.Left, card.Bottom - metaHeight - S(4), card.Right - inner.Left - padX, metaHeight);
        var contentRect = new Rectangle(inner.Left, inner.Top, inner.Width, Math.Max(14, metaRect.Top - inner.Top - S(2)));

        if (item.HasImage)
        {
            Bitmap thumb;
            if (!thumbnails.TryGetValue(item.Id, out thumb))
            {
                if (thumbnails.Count >= 220) ClearThumbnails();
                byte[] png = store.Thumbnail(item.Id);
                if (png != null) thumbnails[item.Id] = thumb = ClipContent.Decode(png);
            }
            int boxSide = Math.Min(S(52), contentRect.Height);
            var thumbFrame = new Rectangle(contentRect.X, contentRect.Y + (contentRect.Height - boxSide) / 2, boxSide, boxSide);
            using (var frameBg = new SolidBrush(UiTheme.Canvas))
            using (var framePen = new Pen(UiTheme.Border))
            {
                e.Graphics.FillRectangle(frameBg, thumbFrame);
                if (thumb != null)
                {
                    float scale = Math.Min((boxSide - 2f) / thumb.Width, (boxSide - 2f) / thumb.Height);
                    float dw = thumb.Width * scale, dh = thumb.Height * scale;
                    e.Graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    e.Graphics.DrawImage(thumb, thumbFrame.X + (boxSide - dw) / 2f, thumbFrame.Y + (boxSide - dh) / 2f, dw, dh);
                }
                e.Graphics.DrawRectangle(framePen, thumbFrame);
            }
            contentRect.X += boxSide + padX;
            contentRect.Width -= boxSide + padX;
        }

        if (contentRect.Width > 8)
        {
            bool masked = item.LocalOnly && maskPasswords && !revealedIds.Contains(item.Id);
            int textX = contentRect.X;
            int textY = contentRect.Y;
            int textW = contentRect.Width;
            int textH = contentRect.Height;

            if (item.Pinned || masked)
            {
                int badgePx = S(14);
                string badgeIcon = masked ? "lock" : "pin";
                Color badgeTint = masked ? UiTheme.Muted : UiTheme.Accent;
                e.Graphics.DrawImage(UiIcons.GetColored(badgeIcon, badgeTint, badgePx),
                    textX, textY + S(2), badgePx, badgePx);
                int offset = badgePx + S(4);
                if (!string.IsNullOrEmpty(item.Title))
                {
                    var titleRect = new Rectangle(textX + offset, textY, Math.Max(0, textW - offset), cardTitleFont.Height + 2);
                    TextRenderer.DrawText(e.Graphics, item.Title, cardTitleFont, titleRect, UiTheme.Ink,
                        TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                    textY += cardTitleFont.Height + 2;
                    textH = Math.Max(0, contentRect.Bottom - textY);
                }
                else
                {
                    textX += offset;
                    textW -= offset;
                }
            }

            if (textW > 4 && textH > 8)
            {
                var bodyRect = new Rectangle(textX, textY, textW, textH);
                string bodyText = masked
                    ? "••••••••••••"
                    : item.Content.Length > 0 ? item.Content
                    : item.HasImage ? "Изображение" : "Форматированный фрагмент";

                if (!masked && ColorEmoji.MayContainEmoji(bodyText) &&
                    colorEmoji.TryDrawText(e.Graphics, bodyText, bodyRect, list.Font.SizeInPoints * e.Graphics.DpiY / 72f, list.Font.Name, UiTheme.Ink))
                {
                    // Drawn via Direct2D color emoji renderer
                }
                else
                {
                    Color bodyColor = (item.Content.Length == 0 && item.HasImage) || masked ? UiTheme.Muted : UiTheme.Ink;
                    TextRenderer.DrawText(e.Graphics, bodyText, list.Font, bodyRect, bodyColor,
                        TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.TextBoxControl);
                }
            }
        }

        if (metaRect.Width > 30)
        {
            int shortcutW = 0;
            if (e.Index < 9)
            {
                string hk = "Ctrl+" + (e.Index + 1);
                shortcutW = TextRenderer.MeasureText(e.Graphics, hk, UiTheme.Small).Width + 4;
                var hkRect = new Rectangle(metaRect.Right - shortcutW, metaRect.Top, shortcutW, metaRect.Height);
                TextRenderer.DrawText(e.Graphics, hk, UiTheme.Small, hkRect, UiTheme.Muted,
                    TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
            }
            var summaryRect = new Rectangle(metaRect.Left, metaRect.Top, Math.Max(0, metaRect.Width - shortcutW - 4), metaRect.Height);
            if (summaryRect.Width > 20)
            {
                string summary = item.MetaSummary(search.Text);
                Color metaColor = item.MatchedOnlyByOcr(search.Text) ? UiTheme.Accent : UiTheme.Muted;
                TextRenderer.DrawText(e.Graphics, summary, UiTheme.Small, summaryRect, metaColor,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
            }
        }
    }

    static void DrawCardActionIcon(Graphics g, Rectangle box, string iconName, bool hovered, int iconSize, int dpi)
    {
        if (hovered)
        {
            using (var path = RoundedRect(box, 6))
            using (var fill = new SolidBrush(UiTheme.SubtleFill))
                g.FillPath(fill, path);
        }
        Color tint = hovered ? UiTheme.Ink : UiTheme.Muted;
        Bitmap bmp = UiIcons.GetColored(iconName, tint, Math.Max(16, iconSize));
        g.DrawImage(bmp, box.Left + (box.Width - iconSize) / 2, box.Top + (box.Height - iconSize) / 2, iconSize, iconSize);
    }

    static GraphicsPath RoundedRect(Rectangle rect, int diameter)
    {
        var path = new GraphicsPath();
        int d = Math.Min(diameter, Math.Min(rect.Width, rect.Height));
        if (d <= 1) { path.AddRectangle(rect); return path; }
        path.AddArc(rect.Left, rect.Top, d, d, 180, 90);
        path.AddArc(rect.Right - d, rect.Top, d, d, 270, 90);
        path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
        path.AddArc(rect.Left, rect.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    void TogglePreviewPopup()
    {
        if (EmojiTab || Selected == null) return;
        if (previewPopup != null && previewPopup.Visible)
        {
            HidePreviewPopup();
            return;
        }
        if (previewPopup == null || previewPopup.IsDisposed)
            previewPopup = new PreviewPopup();
        UpdatePreviewPopup();
        previewPopup.Show();
        search.Focus();
    }

    void UpdatePreviewPopup()
    {
        if (previewPopup == null || previewPopup.IsDisposed || Selected == null || EmojiTab)
        {
            HidePreviewPopup();
            return;
        }
        bool masked = Selected.LocalOnly && maskPasswords && !revealedIds.Contains(Selected.Id);
        ClipContent loaded = null;
        if (!masked && Selected.HasImage)
        {
            try { loaded = store.Load(Selected.Id); }
            catch { }
        }
        previewPopup.Display(Selected, loaded, masked, Bounds);
    }

    void HidePreviewPopup()
    {
        if (previewPopup != null && !previewPopup.IsDisposed && previewPopup.Visible)
            previewPopup.Hide();
    }

    async void IndexNextImage(object sender, EventArgs e)
    {
        if (indexingOcr || capturing || choosingShortcut) return;
        indexingOcr = true;
        try
        {
            var pending = store.NextOcrImage();
            if (pending == null) return;
            var png = (byte[])pending[2];
            string text;
            try { text = await System.Threading.Tasks.Task.Run(() => Recognition.ReadForSearch(png)); }
            catch (ArgumentException) { text = ""; }
            if (IsDisposed || Disposing || !backgroundOcr) return;
            store.SaveOcrText((string)pending[0], (string)pending[1], text);
            if (Visible && !EmojiTab && search.TextLength != 0 && !choosingShortcut)
                Filter(true);
        }
        catch (Exception ex)
        {
            if (IsDisposed || Disposing || !backgroundOcr) return;
            ocrTimer.Stop();
            Notify("Фоновое распознавание приостановлено. " + ex.Message);
        }
        finally { indexingOcr = false; }
    }

    void Reload(bool keepSelection = true)
    {
        Filter(keepSelection);
    }

    internal static int SelectionAfterRefresh(System.Collections.IList items, object previous, int oldIndex)
    {
        if (items.Count == 0) return -1;
        var selectedEntry = previous as HistoryEntry;
        for (int i = 0; previous != null && i < items.Count; i++)
        {
            var entry = items[i] as HistoryEntry;
            if (items[i] == previous || (selectedEntry != null && entry != null && entry.Id == selectedEntry.Id)) return i;
        }
        return Math.Max(0, Math.Min(oldIndex, items.Count - 1));
    }

    void Filter(bool keepSelection = false)
    {
        if (EmojiTab)
        {
            string recentCsv = store.Setting("recent_emojis", "");
            emojiGrid.SetItems(Emoji.Search(search.Text, recentCsv));
            UpdateDefaultHint();
            return;
        }

        object previous = keepSelection ? list.SelectedItem : null;
        int previousIndex = keepSelection ? list.SelectedIndex : 0;
        HistoryStore.ContentFilter activeFilter = category == 0 ? contentFilter : HistoryStore.ContentFilter.All;
        entries = store.Recent(backgroundOcr, search.Text, FavoritesOnly, 250, activeFilter);
        SetHover(-1, CardZone.None);
        list.BeginUpdate();
        try
        {
            list.Items.Clear();
            foreach (var item in entries)
                list.Items.Add(item);
            list.SelectedIndex = SelectionAfterRefresh(list.Items, previous, previousIndex);
        }
        finally { list.EndUpdate(); }
        UpdateDefaultHint();
        if (previewPopup != null && previewPopup.Visible)
        {
            if (Selected == null) HidePreviewPopup();
            else UpdatePreviewPopup();
        }
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys key)
    {
        if (key == Keys.F1) { ShowGuide(); return true; }
        if (key == Keys.Escape)
        {
            if (previewPopup != null && previewPopup.Visible) { HidePreviewPopup(); return true; }
            if (search.TextLength > 0) { search.Clear(); return true; }
            if (category == 0 && contentFilter != HistoryStore.ContentFilter.All)
            {
                contentFilter = HistoryStore.ContentFilter.All;
                filterChips.SetSelected(contentFilter);
                Filter();
                return true;
            }
            HidePanel();
            return true;
        }
        if (key == (Keys.Control | Keys.Tab))
        {
            SelectCategory((category + 1) % categoryTabs.Length);
            return true;
        }
        if (key == (Keys.Control | Keys.Shift | Keys.Tab))
        {
            SelectCategory((category + categoryTabs.Length - 1) % categoryTabs.Length);
            return true;
        }

        // Alt+1..4 quick content type filter on History tab
        if (category == 0 && (key & Keys.Modifiers) == Keys.Alt)
        {
            Keys bareAlt = key & Keys.KeyCode;
            if (bareAlt >= Keys.D1 && bareAlt <= Keys.D4)
            {
                contentFilter = (HistoryStore.ContentFilter)(bareAlt - Keys.D1);
                filterChips.SetSelected(contentFilter);
                Filter();
                return true;
            }
        }

        if (EmojiTab)
        {
            if (key == Keys.Enter)
            {
                if (emojiGrid.SelectedEmoji != null) TransferEntry(emojiGrid.SelectedEmoji, false, true);
                return true;
            }
            if (key == Keys.Down || key == Keys.Up ||
                ((key == Keys.Left || key == Keys.Right) && search.TextLength == 0))
            {
                emojiGrid.MoveSelection(key);
                return true;
            }
            return base.ProcessCmdKey(ref msg, key);
        }

        // Ctrl+1..Ctrl+9 quick paste & Ctrl shortcuts
        if ((key & Keys.Modifiers) == Keys.Control)
        {
            Keys bare = key & Keys.KeyCode;
            if (bare >= Keys.D1 && bare <= Keys.D9)
            {
                int idx = (int)(bare - Keys.D1);
                if (idx < list.Items.Count)
                {
                    list.SelectedIndex = idx;
                    TransferEntry(list.Items[idx], false, true);
                }
                return true;
            }
            if (bare == Keys.Delete) { DeleteSelected(); return true; }
            if (bare == Keys.D) { if (Selected != null) EditFavorite(Selected); return true; }
            if (bare == Keys.E) { OpenSelectedImageInEditor(); return true; }
            if (bare == Keys.Space) { TogglePreviewPopup(); return true; }
        }

        if (key == Keys.Space && search.TextLength == 0 && Selected != null)
        {
            TogglePreviewPopup();
            return true;
        }
        if (key == Keys.Delete && search.TextLength == 0 && Selected != null)
        {
            DeleteSelected();
            return true;
        }
        if (!search.Focused && !list.Focused) return base.ProcessCmdKey(ref msg, key);
        if (key == (Keys.Shift | Keys.Enter)) { Paste(true); return true; }
        if (key == Keys.Enter) { Paste(); return true; }
        if ((key == Keys.Down || key == Keys.Up) && list.Items.Count > 0)
        {
            list.SelectedIndex = Math.Max(0, Math.Min(list.Items.Count - 1, list.SelectedIndex + (key == Keys.Down ? 1 : -1)));
            return true;
        }
        return base.ProcessCmdKey(ref msg, key);
    }

    static bool IsWordWindow(IntPtr handle)
    {
        if (handle == IntPtr.Zero) return false;
        var name = new System.Text.StringBuilder(128);
        return GetClassName(handle, name, name.Capacity) != 0 &&
            string.Equals(name.ToString(), "OpusApp", StringComparison.OrdinalIgnoreCase);
    }

    internal static bool IsSameRowClick(object first, Point origin, object second, Point position, Size tolerance)
    {
        if (first == null || second == null) return false;
        var oldEntry = first as HistoryEntry;
        var newEntry = second as HistoryEntry;
        bool sameRow = first == second || (oldEntry != null && newEntry != null && oldEntry.Id == newEntry.Id);
        return sameRow && new Rectangle(origin.X - tolerance.Width / 2, origin.Y - tolerance.Height / 2,
            tolerance.Width, tolerance.Height).Contains(position);
    }

    void Paste(bool plain = false)
    {
        if (EmojiTab)
        {
            if (emojiGrid.SelectedEmoji != null) TransferEntry(emojiGrid.SelectedEmoji, false, true);
            return;
        }
        TransferEntry(list.SelectedItem, plain, true);
    }

    async void TransferEntry(object item, bool plain, bool paste)
    {
        var entry = item as HistoryEntry;
        var emoji = item as Emoji;
        if (emoji == null && (entry == null || (plain && entry.Content.Length == 0))) return;
        try
        {
            var clip = emoji == null ? store.Load(entry.Id) : new ClipContent { Text = emoji.Symbol };
            string[] files = null;
            if (clip.IsFiles && !plain)
            {
                modalDialogActive = true;
                try
                {
                    files = FilePasteDialog.Choose(clip, (available, missing) => FilePasteDialog.Confirm(this, available, missing, paste));
                }
                finally { modalDialogActive = false; }
                if (files == null) return;
            }
            IntPtr destination = target;
            clip.Copy(plain, files, paste && !plain && IsWordWindow(destination));
            ownSequence = GetClipboardSequenceNumber();
            if (emoji == null)
            {
                store.Touch(entry.Id);
            }
            else
            {
                store.Remember(clip);
                string updatedRecent = Emoji.RecordRecent(store.Setting("recent_emojis", ""), emoji.Symbol);
                store.SetSetting("recent_emojis", updatedRecent);
            }

            if (!paste || (destination == IntPtr.Zero && pinnedWindow))
            {
                ShowInlineToast("Скопировано в буфер обмена.");
                return;
            }

            int session = panelSession;
            uint sequence = ownSequence;
            if (!pinnedWindow) HidePanel();

            if (destination != IntPtr.Zero)
            {
                if (GetForegroundWindow() != destination) SetForegroundWindow(destination);
                await System.Threading.Tasks.Task.Delay(25);
                bool hadFocus = false;
                for (int attempt = 0; attempt < 30; attempt++)
                {
                    if (IsDisposed || session != panelSession || sequence != GetClipboardSequenceNumber()) return;
                    bool focused = GetForegroundWindow() == destination;
                    if (focused && PasteInput.IsReady())
                    {
                        if (PasteInput.TrySend()) return;
                        break;
                    }
                    if (hadFocus && !focused) break;
                    hadFocus = focused;
                    await System.Threading.Tasks.Task.Delay(25);
                }
            }
            Notify("Запись скопирована. Нажмите Ctrl+V в нужном окне.");
        }
        catch (ExternalException) { Notify("Буфер обмена занят. Повторите действие."); }
        catch (IOException ex) { Notify(ex.Message); }
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; HidePanel(); }
        base.OnFormClosing(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !cleanupStarted)
        {
            cleanupStarted = true;
            SystemEvents.UserPreferenceChanged -= themePreferenceHandler;
            if (countdown != null) countdown.Cancel();
            if (previewPopup != null) previewPopup.Dispose();
            foreach (int id in shortcutIds)
                if (id != 0) HistoryShortcut.UnregisterHotKey(Handle, id);
            if (listening) RemoveClipboardFormatListener(Handle);
            ClearThumbnails();
            retry.Dispose();
            toastTimer.Dispose();
            migrationTimer.Dispose();
            ocrTimer.Dispose();
            retentionTimer.Dispose();
            updateTimer.Dispose();
            heading.Dispose();
            cardTitleFont.Dispose();
            colorEmoji.Dispose();
            tray.Visible = false;
            tray.Dispose();
        }
        base.Dispose(disposing);
    }

    sealed class FilterChipBar : Control
    {
        static readonly string[] Labels = { "Все", "Текст", "Снимки", "Файлы" };
        HistoryStore.ContentFilter selected = HistoryStore.ContentFilter.All;
        int hovered = -1;

        internal event Action<HistoryStore.ContentFilter> FilterChanged;

        internal FilterChipBar()
        {
            DoubleBuffered = true;
            TabStop = false;
        }

        internal void SetSelected(HistoryStore.ContentFilter next)
        {
            if (selected == next) return;
            selected = next;
            Invalidate();
        }

        Rectangle[] ChipRects(Graphics g)
        {
            var rects = new Rectangle[Labels.Length];
            int x = UiTheme.Scale(this, 4);
            int padH = UiTheme.Scale(this, 10);
            int gap = UiTheme.Scale(this, 5);
            int h = Math.Max(18, Height - UiTheme.Scale(this, 6));
            int y = (Height - h) / 2;
            for (int i = 0; i < Labels.Length; i++)
            {
                int textW = TextRenderer.MeasureText(g, Labels[i], UiTheme.Small).Width;
                int w = textW + padH * 2;
                rects[i] = new Rectangle(x, y, w, h);
                x += w + gap;
            }
            return rects;
        }

        int HitIndex(Point pt)
        {
            using (var g = CreateGraphics())
            {
                var rects = ChipRects(g);
                for (int i = 0; i < rects.Length; i++)
                    if (rects[i].Contains(pt)) return i;
            }
            return -1;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int idx = HitIndex(e.Location);
            if (idx != hovered)
            {
                hovered = idx;
                Cursor = idx >= 0 ? Cursors.Hand : Cursors.Default;
                Invalidate();
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (hovered != -1)
            {
                hovered = -1;
                Cursor = Cursors.Default;
                Invalidate();
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button != MouseButtons.Left) return;
            int idx = HitIndex(e.Location);
            if (idx < 0) return;
            var next = (HistoryStore.ContentFilter)idx;
            if (selected != next)
            {
                selected = next;
                Invalidate();
                if (FilterChanged != null) FilterChanged(selected);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            using (var bg = new SolidBrush(BackColor))
                e.Graphics.FillRectangle(bg, ClientRectangle);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            var rects = ChipRects(e.Graphics);
            for (int i = 0; i < Labels.Length; i++)
            {
                bool isSel = (int)selected == i;
                bool isHov = hovered == i;
                Color fill = isSel ? UiTheme.Selection : isHov ? UiTheme.SurfaceHover : UiTheme.Surface;
                Color edge = isSel ? UiTheme.Accent : UiTheme.Border;
                Color textCol = isSel ? UiTheme.Accent : UiTheme.Muted;
                Font font = isSel ? UiTheme.SmallBold : UiTheme.Small;
                using (var path = RoundedRect(rects[i], rects[i].Height))
                using (var b = new SolidBrush(fill))
                using (var p = new Pen(edge, isSel ? 1.4f : 1f))
                {
                    e.Graphics.FillPath(b, path);
                    e.Graphics.DrawPath(p, path);
                }
                TextRenderer.DrawText(e.Graphics, Labels[i], font, rects[i], textCol,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
            }
        }
    }

    sealed class SmoothListBox : ListBox
    {
        internal SmoothListBox()
        {
            DoubleBuffered = true;
        }
    }

    sealed class NavigationStrip : ToolStrip
    {
        internal ToolStripButton CloseButton { get; set; }

        protected override void WndProc(ref Message message)
        {
            const int WM_MOUSEACTIVATE = 0x0021, MA_ACTIVATE = 1, MA_ACTIVATEANDEAT = 2;
            base.WndProc(ref message);
            if (message.Msg == WM_MOUSEACTIVATE && message.Result == new IntPtr(MA_ACTIVATEANDEAT) &&
                CloseButton != null && GetItemAt(PointToClient(Cursor.Position)) == CloseButton)
                message.Result = new IntPtr(MA_ACTIVATE);
        }
    }

    sealed class NavigationRenderer : ToolStripSystemRenderer
    {
        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e) { }

        protected override void OnRenderButtonBackground(ToolStripItemRenderEventArgs e)
        {
            var button = (ToolStripButton)e.Item;
            DrawFeedback(e, button.Checked && button.Tag == null);
            if (button.Checked && button.Tag != null)
            {
                using (var accent = new SolidBrush(UiTheme.Accent))
                    e.Graphics.FillRectangle(accent, (button.Width - 18) / 2, button.Height - 3, 18, 2);
            }
        }

        protected override void OnRenderDropDownButtonBackground(ToolStripItemRenderEventArgs e)
        {
            DrawFeedback(e, false);
        }

        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
        {
            e.ArrowColor = UiTheme.Ink;
            base.OnRenderArrow(e);
        }

        static void DrawFeedback(ToolStripItemRenderEventArgs e, bool toggled)
        {
            if (!e.Item.Selected && !e.Item.Pressed && !toggled) return;
            var rect = Rectangle.Inflate(e.Item.ContentRectangle, -1, -1);
            Color c = e.Item.Pressed || toggled ? UiTheme.Selection : UiTheme.SurfaceHover;
            using (var path = RoundedRect(rect, 6))
            using (var brush = new SolidBrush(c))
            {
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                e.Graphics.FillPath(brush, path);
            }
        }
    }

    sealed class EmojiGridControl : ScrollableControl
    {
        readonly ColorEmoji renderer;
        List<Emoji> items = new List<Emoji>();
        int selectedIndex = -1;
        int hoverIndex = -1;
        int columns = 6;
        int cellSize = 46;

        internal event Action<Emoji> HoveredChanged;
        internal event Action<Emoji, bool> EmojiActivated;

        internal int Count { get { return items.Count; } }
        internal Emoji SelectedEmoji { get { return selectedIndex >= 0 && selectedIndex < items.Count ? items[selectedIndex] : null; } }

        internal EmojiGridControl(ColorEmoji emojiRenderer)
        {
            renderer = emojiRenderer;
            DoubleBuffered = true;
            AutoScroll = true;
        }

        internal void UpdateCellSize(int nextSize)
        {
            int clamped = Math.Max(36, nextSize);
            if (cellSize == clamped) return;
            cellSize = clamped;
            RecalculateLayout();
            Invalidate();
        }

        internal void SetItems(List<Emoji> next)
        {
            items = next ?? new List<Emoji>();
            selectedIndex = items.Count > 0 ? 0 : -1;
            hoverIndex = -1;
            RecalculateLayout();
            Invalidate();
        }

        void RecalculateLayout()
        {
            int availW = Math.Max(cellSize, ClientSize.Width - SystemInformation.VerticalScrollBarWidth - 8);
            columns = Math.Max(4, availW / cellSize);
            int rows = (items.Count + columns - 1) / columns;
            AutoScrollMinSize = new Size(0, rows * cellSize + 8);
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            RecalculateLayout();
            Invalidate();
        }

        Rectangle CellBounds(int index)
        {
            int col = index % columns;
            int row = index / columns;
            int totalW = columns * cellSize;
            int startX = Math.Max(4, (ClientSize.Width - totalW) / 2);
            Point scrollPos = AutoScrollPosition;
            return new Rectangle(startX + col * cellSize, 4 + row * cellSize + scrollPos.Y, cellSize - 4, cellSize - 4);
        }

        int IndexAt(Point p)
        {
            for (int i = 0; i < items.Count; i++)
                if (CellBounds(i).Contains(p)) return i;
            return -1;
        }

        internal void MoveSelection(Keys key)
        {
            if (items.Count == 0) return;
            int next = Math.Max(0, selectedIndex);
            if (key == Keys.Left) next = Math.Max(0, next - 1);
            else if (key == Keys.Right) next = Math.Min(items.Count - 1, next + 1);
            else if (key == Keys.Up) next = Math.Max(0, next - columns);
            else if (key == Keys.Down) next = Math.Min(items.Count - 1, next + columns);
            if (next != selectedIndex)
            {
                selectedIndex = next;
                EnsureVisible(selectedIndex);
                Invalidate();
                if (HoveredChanged != null) HoveredChanged(SelectedEmoji);
            }
        }

        void EnsureVisible(int index)
        {
            if (index < 0 || index >= items.Count) return;
            var rect = CellBounds(index);
            int currentScroll = -AutoScrollPosition.Y;
            if (rect.Top < 4)
                AutoScrollPosition = new Point(0, Math.Max(0, currentScroll + rect.Top - 4));
            else if (rect.Bottom > ClientSize.Height - 4)
                AutoScrollPosition = new Point(0, currentScroll + (rect.Bottom - ClientSize.Height + 4));
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int idx = IndexAt(e.Location);
            if (idx != hoverIndex)
            {
                hoverIndex = idx;
                Cursor = idx >= 0 ? Cursors.Hand : Cursors.Default;
                Invalidate();
                if (HoveredChanged != null)
                    HoveredChanged(idx >= 0 ? items[idx] : SelectedEmoji);
            }
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (hoverIndex != -1)
            {
                hoverIndex = -1;
                Cursor = Cursors.Default;
                Invalidate();
                if (HoveredChanged != null) HoveredChanged(SelectedEmoji);
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button != MouseButtons.Left) return;
            int idx = IndexAt(e.Location);
            if (idx < 0) return;
            selectedIndex = idx;
            Invalidate();
            if (EmojiActivated != null) EmojiActivated(items[idx], true);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            using (var bg = new SolidBrush(BackColor))
                e.Graphics.FillRectangle(bg, ClientRectangle);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            for (int i = 0; i < items.Count; i++)
            {
                var cell = CellBounds(i);
                if (cell.Bottom < 0 || cell.Top > ClientSize.Height) continue;
                bool sel = i == selectedIndex;
                bool hov = i == hoverIndex;
                using (var path = RoundedRect(cell, 8))
                {
                    Color fill = sel ? UiTheme.Selection : hov ? UiTheme.SurfaceHover : UiTheme.Surface;
                    Color border = sel ? UiTheme.Accent : UiTheme.Border;
                    using (var b = new SolidBrush(fill))
                    using (var p = new Pen(border, sel ? 1.5f : 1f))
                    {
                        e.Graphics.FillPath(b, path);
                        e.Graphics.DrawPath(p, path);
                    }
                }
                var iconArea = Rectangle.Inflate(cell, -6, -6);
                if (!renderer.TryDraw(e.Graphics, items[i].Symbol, iconArea))
                {
                    TextRenderer.DrawText(e.Graphics, items[i].Symbol, UiTheme.Body, iconArea, UiTheme.Ink,
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                }
            }
        }
    }

    sealed class PreviewPopup : Form
    {
        Bitmap previewImage;
        string headerText = "";
        string bodyText = "";

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= 0x00000008 | 0x00000080 | 0x08000000; // TOPMOST | TOOLWINDOW | NOACTIVATE
                return cp;
            }
        }

        internal PreviewPopup()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            DoubleBuffered = true;
            Size = new Size(380, 310);
            UiTheme.Window(this, true);
        }

        internal void Display(HistoryEntry entry, ClipContent clip, bool masked, Rectangle hostBounds)
        {
            if (previewImage != null) { previewImage.Dispose(); previewImage = null; }
            BackColor = UiTheme.Surface;
            ForeColor = UiTheme.Ink;
            UiTheme.ApplyDwm(this, true);

            headerText = (!string.IsNullOrEmpty(entry.Title) ? entry.Title + " · " : "") + entry.MetaSummary(null);
            if (masked)
            {
                bodyText = "Скрытая запись замаскирована.\r\nНажмите на значок глаза на карточке, чтобы показать содержимое.";
                Size = new Size(UiTheme.Scale(this, 340), UiTheme.Scale(this, 140));
            }
            else if (clip != null && clip.Png != null)
            {
                previewImage = ClipContent.Decode(clip.Png);
                string extra = !string.IsNullOrEmpty(entry.Content) ? entry.Content
                    : !string.IsNullOrEmpty(entry.OcrText) ? "OCR: " + entry.OcrText : "";
                bodyText = extra.Length > 320 ? extra.Substring(0, 320) + "…" : extra;
                Size = new Size(UiTheme.Scale(this, 440), UiTheme.Scale(this, string.IsNullOrEmpty(bodyText) ? 330 : 390));
            }
            else
            {
                string raw = entry.Content;
                bodyText = raw.Length > 1400 ? raw.Substring(0, 1400) + "\r\n…" : raw;
                Size = new Size(UiTheme.Scale(this, 400), UiTheme.Scale(this, 320));
            }
            RepositionNextTo(hostBounds);
            Invalidate();
        }

        internal void RepositionNextTo(Rectangle hostBounds)
        {
            var area = Screen.FromRectangle(hostBounds).WorkingArea;
            int gap = 8;
            int x = hostBounds.Right + gap + Width <= area.Right
                ? hostBounds.Right + gap
                : Math.Max(area.Left + 4, hostBounds.Left - gap - Width);
            int y = Math.Max(area.Top + 4, Math.Min(hostBounds.Top, area.Bottom - Height - 4));
            Location = new Point(x, y);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            using (var bg = new SolidBrush(UiTheme.Surface))
                e.Graphics.FillRectangle(bg, ClientRectangle);
            using (var border = new Pen(UiTheme.Accent, 1.2f))
                e.Graphics.DrawRectangle(border, 0, 0, Width - 1, Height - 1);

            var topBar = new Rectangle(12, 8, Width - 24, 20);
            TextRenderer.DrawText(e.Graphics, headerText, UiTheme.SmallBold, topBar, UiTheme.Accent,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

            using (var sep = new Pen(UiTheme.Border))
                e.Graphics.DrawLine(sep, 10, 32, Width - 10, 32);

            var contentArea = new Rectangle(12, 40, Width - 24, Height - 52);
            if (previewImage != null)
            {
                int textReserve = string.IsNullOrEmpty(bodyText) ? 0 : 62;
                var imgBox = new Rectangle(contentArea.X, contentArea.Y, contentArea.Width, Math.Max(60, contentArea.Height - textReserve));
                using (var canvasBg = new SolidBrush(UiTheme.Canvas))
                    e.Graphics.FillRectangle(canvasBg, imgBox);
                float scale = Math.Min((float)(imgBox.Width - 8) / previewImage.Width, (float)(imgBox.Height - 8) / previewImage.Height);
                scale = Math.Min(1f, scale);
                float dw = previewImage.Width * scale, dh = previewImage.Height * scale;
                e.Graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
                e.Graphics.DrawImage(previewImage, imgBox.X + (imgBox.Width - dw) / 2f, imgBox.Y + (imgBox.Height - dh) / 2f, dw, dh);
                if (textReserve > 0)
                {
                    var captionBox = new Rectangle(contentArea.X, imgBox.Bottom + 6, contentArea.Width, textReserve - 6);
                    TextRenderer.DrawText(e.Graphics, bodyText, UiTheme.Small, captionBox, UiTheme.Muted,
                        TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                }
            }
            else
            {
                TextRenderer.DrawText(e.Graphics, bodyText, UiTheme.Body, contentArea, UiTheme.Ink,
                    TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.TextBoxControl);
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && previewImage != null) { previewImage.Dispose(); previewImage = null; }
            base.Dispose(disposing);
        }
    }

    [STAThread]
    static void Main(string[] args)
    {
        if (args != null && args.Length > 0 && string.Equals(args[0], "--quit", StringComparison.OrdinalIgnoreCase))
        {
            if (QuitMessage != 0)
                PostMessage(new IntPtr(0xFFFF), QuitMessage, IntPtr.Zero, IntPtr.Zero);
            for (int i = 0; i < 30; i++)
            {
                Mutex existing;
                if (!Mutex.TryOpenExisting(@"Local\ClipToolset.History", out existing)) break;
                existing.Dispose();
                Thread.Sleep(100);
            }
            return;
        }
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        bool first;
        using (var mutex = new Mutex(true, @"Local\ClipToolset.History", out first))
        {
            if (!first) { MessageBox.Show("ClipToolset уже работает в трее."); return; }
            AppUpdater.CleanupOldUpdateBinary();
            try
            {
                using (var history = new HistoryStore(AppUpdater.PrepareDataDirectory(AppDomain.CurrentDomain.BaseDirectory,
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData))))
                {
                    if (!AppUpdater.IsInstalledDeployment())
                    {
                        try { AppUpdater.SyncPortableDocuments(AppDomain.CurrentDomain.BaseDirectory, history, AppUpdater.FormatShortVersion(AppUpdater.CurrentVersion())); }
                        catch (Exception ex) { MessageBox.Show("Не удалось обновить документы portable-версии: " + ex.Message, "ClipToolset"); }
                    }
                    using (var panel = new HistoryPanel(history))
                        Application.Run();
                }
            }
            catch (Exception ex) { MessageBox.Show(ex.Message, "ClipToolset"); }
        }
        AppUpdater.LaunchPendingIfAny();
    }
}
