using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Printing;
using System.Windows.Forms;

internal sealed class MarkupEditor : Form
{
    static readonly KeyValuePair<string, Color>[] PalettePresets = {
        new KeyValuePair<string, Color>("Красный", Color.FromArgb(229, 57, 53)),
        new KeyValuePair<string, Color>("Оранжевый", Color.FromArgb(251, 140, 0)),
        new KeyValuePair<string, Color>("Жёлтый", Color.FromArgb(253, 216, 53)),
        new KeyValuePair<string, Color>("Зелёный", Color.FromArgb(67, 160, 71)),
        new KeyValuePair<string, Color>("Бирюзовый", Color.FromArgb(0, 137, 123)),
        new KeyValuePair<string, Color>("Синий", Color.FromArgb(30, 136, 229)),
        new KeyValuePair<string, Color>("Чёрный", Color.FromArgb(33, 33, 33)),
        new KeyValuePair<string, Color>("Белый", Color.White)
    };

    readonly HistoryStore store;
    readonly Action restoreFocus;
    readonly Action<ClipContent> copyImage;
    readonly Markup document;
    readonly PictureBox canvas = new PictureBox { Cursor = Cursors.Cross };
    readonly ToolStripButton[] modes = new ToolStripButton[10];
    readonly ToolStripLabel widthLabel = new ToolStripLabel("Толщина");
    readonly ToolStripLabel sizeLabel = new ToolStripLabel("Размер текста");
    readonly ToolStripComboBox width = new ToolStripComboBox(), size = new ToolStripComboBox();
    readonly ToolStripButton textBgToggle;
    readonly ToolStripButton undo;
    readonly ToolStripButton redo;
    readonly ToolStripDropDownButton colorButton;
    readonly ToolStripButton copyButton, saveButton, printButton;
    readonly Label hint = new Label { Dock = DockStyle.Bottom, Height = 26 };
    Color ink = Color.FromArgb(229, 57, 53);
    Bitmap colorSwatchImage;
    MarkTool mode;
    Mark draft;
    Mark selectedMark;
    bool movingSelected;
    Point moveLastImagePoint;
    int moveAccumDx, moveAccumDy;

    int activeHandle = -1;
    Point[] handleInitialPoints;

    bool spaceHeld, panning;
    Point panMouseStart;
    Point panScrollStart;

    TextBox inlineText;
    Point inlineImagePoint;
    Mark editingTextMark;

    bool exportedSinceEdit = true;
    bool syncingControls;

    readonly Panel scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
    readonly Panel viewport = new Panel { Dock = DockStyle.Fill };
    readonly ToolStripComboBox zoom;
    bool fitActive;
    Point dragStart;
    readonly OcrPane ocr;
    readonly Panel ocrArea = new Panel { Dock = DockStyle.Bottom, Height = 176, Visible = false, Padding = new Padding(6) };
    readonly Splitter ocrSplitter = new Splitter { Dock = DockStyle.Bottom, Height = 5, Visible = false, MinExtra = 140, MinSize = 96 };
    readonly ToolStripButton ocrToggle;
    Rectangle ocrSelection;
    bool selectingText;

    internal MarkupEditor(byte[] png, HistoryStore history, Action<ClipContent> copy, Action focus,
        Action<int, Form> startCapture, bool startInOcrMode = false)
    {
        store = history;
        restoreFocus = focus;
        copyImage = copy;
        ocr = new OcrPane(history, delegate {
            exportedSinceEdit = true;
            Close();
            if (restoreFocus != null) restoreFocus();
        });
        ocrArea.BackColor = UiTheme.Surface;
        ocrSplitter.BackColor = UiTheme.Border;
        ocrArea.Controls.Add(ocr);
        UiTheme.Window(this);
        UiTheme.Footer(hint);
        scroll.BackColor = UiTheme.Canvas;

        document = new Markup(png == null ? null : ClipContent.Decode(png));
        Text = "ClipToolset — редактор снимка";
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        ClientSize = new Size(990, 640);
        KeyPreview = true;
        AllowDrop = true;
        DragEnter += OnFileDragEnter;
        DragDrop += OnFileDragDrop;

        if (document.HasImage) canvas.Size = document.View.Size;
        scroll.Controls.Add(canvas);
        viewport.Controls.Add(scroll);

        // Row 1: Actions, Undo/Redo, Zoom
        var actions = UiTheme.Toolbar();
        actions.CanOverflow = true;
        actions.ImageScalingSize = new Size(18, 18);
        if (startCapture != null)
            actions.Items.Add(CaptureTimer.Button(delegate(int delay) { startCapture(delay, this); }));
        actions.Items.Add("Открыть…", UiIcons.Get("window"), delegate { OpenImageFromDisk(); }).ToolTipText =
            "Открыть изображение с диска (Ctrl+O), вставить из буфера (Ctrl+V) или перетащить файл.";

        copyButton = new ToolStripButton("Копировать", UiIcons.Get("copy"), delegate { Export(true); }) {
            ToolTipText = "Копировать снимок в буфер и закрыть редактор (Ctrl+C)."
        };
        saveButton = new ToolStripButton("Сохранить…", UiIcons.Get("save"), delegate { Export(false); }) {
            ToolTipText = "Сохранить снимок (Ctrl+S). В поле «Тип файла» выберите PNG или качество JPEG: 95, 85 или 60."
        };
        printButton = new ToolStripButton("Печать…", UiIcons.Get("print"), delegate { PrintScreenshot(); }) {
            ToolTipText = "Напечатать снимок с пометками (Ctrl+P)."
        };
        ocrToggle = new ToolStripButton("Распознать текст", UiIcons.Get("ocr"), delegate { SetOcrMode(!ocrToggle.Checked); }) {
            ToolTipText = "Выделить текст на снимке или закрыть панель распознавания (Ctrl+R / Esc)."
        };
        actions.Items.AddRange(new ToolStripItem[] { copyButton, saveButton, printButton, ocrToggle, new ToolStripSeparator() });

        undo = new ToolStripButton("Отменить", UiIcons.Get("undo"), delegate { ReplayEdit(false); }) {
            Enabled = false, DisplayStyle = ToolStripItemDisplayStyle.Image,
            ToolTipText = "Отменить последнее действие (Ctrl+Z)"
        };
        redo = new ToolStripButton("Повторить", UiIcons.Get("redo"), delegate { ReplayEdit(true); }) {
            Enabled = false, DisplayStyle = ToolStripItemDisplayStyle.Image,
            ToolTipText = "Повторить отменённое действие (Ctrl+Y или Ctrl+Shift+Z)"
        };
        actions.Items.Add(undo);
        actions.Items.Add(redo);
        actions.Items.Add(new ToolStripSeparator());

        var zoomOut = new ToolStripButton("−") { AccessibleName = "Уменьшить", ToolTipText = "Уменьшить (Ctrl+−)", Overflow = ToolStripItemOverflow.Never };
        var zoomIn = new ToolStripButton("+") { AccessibleName = "Увеличить", ToolTipText = "Увеличить (Ctrl++)", Overflow = ToolStripItemOverflow.Never };
        zoomOut.Click += delegate { StepZoom(false); };
        zoomIn.Click += delegate { StepZoom(true); };
        actions.Items.Add(zoomOut);
        zoom = ImageZoom.AddControl(actions, true);
        zoom.Overflow = ToolStripItemOverflow.Never;
        actions.Items.Add(zoomIn);
        zoom.SelectedIndexChanged += delegate { UpdateZoom(); };
        viewport.SizeChanged += delegate { if (zoom.SelectedIndex == ImageZoom.FitIndex) UpdateZoom(); };

        // Row 2: Drawing Tools & Contextual Properties
        var tools = UiTheme.Toolbar();
        tools.ImageScalingSize = new Size(18, 18);
        string[] labels = { "Выбор", "Стрелка", "Шаг", "Перо", "Рамка", "Маркер", "Текст", "Размытие", "Ластик", "Обрезка" };
        string[] symbols = { "select", "arrow", "step", "pen", "rectangle", "highlight", "text", "blur", "eraser", "crop" };
        string[] hotkeys = { "V", "A", "N", "P", "R", "H", "T", "B", "E", "C" };
        for (int i = 0; i < labels.Length; i++)
        {
            MarkTool tool = (MarkTool)i;
            modes[i] = new ToolStripButton(labels[i], UiIcons.Get(symbols[i]), delegate { SelectTool(tool); }) {
                ToolTipText = labels[i] + " (" + hotkeys[i] + ")"
            };
            tools.Items.Add(modes[i]);
        }

        tools.Items.Add(new ToolStripSeparator());
        colorButton = new ToolStripDropDownButton("Цвет");
        colorButton.ToolTipText = "Выбрать цвет разметки";
        BuildColorMenu();
        UpdateColorSwatch();
        tools.Items.Add(colorButton);

        AddChoice(tools, widthLabel, width, new[] { "2", "4", "8" }, 1);
        AddChoice(tools, sizeLabel, size, new[] { "12", "16", "20", "28", "36", "48" }, 2);

        textBgToggle = new ToolStripButton("Фон текста") {
            CheckOnClick = true,
            Checked = store.Setting("markup_text_bg", "0") == "1",
            ToolTipText = "Рисовать контрастную цветную плашку под текстом"
        };
        textBgToggle.CheckedChanged += delegate {
            if (!syncingControls)
            {
                try { store.SetSetting("markup_text_bg", textBgToggle.Checked ? "1" : "0"); } catch { }
                ApplyStyleToSelected();
            }
        };
        tools.Items.Add(textBgToggle);

        width.SelectedIndexChanged += delegate { if (!syncingControls) ApplyStyleToSelected(); };
        size.SelectedIndexChanged += delegate { if (!syncingControls) ApplyStyleToSelected(); };

        Controls.Add(viewport);
        Controls.Add(ocrSplitter);
        Controls.Add(ocrArea);
        Controls.Add(hint);
        Controls.Add(tools);
        Controls.Add(actions);

        canvas.Paint += delegate(object sender, PaintEventArgs e) {
            if (!document.HasImage) return;
            document.Paint(e.Graphics, draft, canvas.ClientSize,
                mode == MarkTool.Select ? selectedMark : null,
                editingTextMark);
            if (ocrToggle.Checked && !ocrSelection.IsEmpty)
                UiTheme.DrawSelection(e.Graphics, ImageZoom.MapRectangle(ocrSelection, document.View.Size, canvas.ClientSize));
        };
        viewport.Paint += delegate(object sender, PaintEventArgs e) {
            if (!document.HasImage)
                TextRenderer.DrawText(e.Graphics, "Нажмите «Открыть…» (Ctrl+O), вставьте из буфера (Ctrl+V) или перетащите изображение в окно",
                    UiTheme.Body, viewport.ClientRectangle, UiTheme.Muted,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        };

        canvas.MouseDown += Begin;
        canvas.MouseDoubleClick += OnCanvasDoubleClick;
        canvas.MouseMove += MovePointer;
        canvas.MouseUp += End;
        canvas.MouseWheel += HandleCanvasWheel;
        scroll.MouseWheel += HandleCanvasWheel;
        canvas.MouseCaptureChanged += delegate {
            if (!canvas.Capture)
            {
                if (panning) { panning = false; UpdateCanvasCursor(); }
                FinishHandleOrMove();
                if (selectingText) ocrSelection = Rectangle.Empty;
                selectingText = false;
                draft = null;
                canvas.Invalidate();
            }
        };

        SelectTool(MarkTool.Arrow);
        UpdateImageAvailability();
        if (startInOcrMode) SetOcrMode(true);
        UpdateZoom();
    }

    void FinishHandleOrMove()
    {
        if (activeHandle >= 0)
        {
            if (selectedMark != null && handleInitialPoints != null)
            {
                Point[] after = selectedMark.Points.ToArray();
                document.Reshape(selectedMark, handleInitialPoints, after);
                exportedSinceEdit = false;
            }
            activeHandle = -1;
            handleInitialPoints = null;
            RefreshEdit(false);
        }
        if (movingSelected)
        {
            if (selectedMark != null && (moveAccumDx != 0 || moveAccumDy != 0))
            {
                selectedMark.Offset(-moveAccumDx, -moveAccumDy);
                document.Move(selectedMark, moveAccumDx, moveAccumDy);
                exportedSinceEdit = false;
            }
            movingSelected = false;
            moveAccumDx = moveAccumDy = 0;
            RefreshEdit(false);
        }
    }

    void BuildColorMenu()
    {
        colorButton.DropDown.Renderer = UiTheme.StripRenderer;
        foreach (var preset in PalettePresets)
        {
            Color presetColor = preset.Value;
            var item = new ToolStripMenuItem(preset.Key, UiIcons.Swatch(presetColor, 16), delegate {
                SetInkColor(presetColor);
            });
            colorButton.DropDownItems.Add(item);
        }
        colorButton.DropDownItems.Add(new ToolStripSeparator());
        colorButton.DropDownItems.Add("Другой цвет…", null, delegate {
            using (var dialog = new ColorDialog { Color = ink, FullOpen = true })
                if (dialog.ShowDialog(this) == DialogResult.OK) SetInkColor(dialog.Color);
        });
    }

    void SetInkColor(Color next)
    {
        ink = next;
        UpdateColorSwatch();
        if (inlineText != null) inlineText.ForeColor = ink;
        if (!syncingControls) ApplyStyleToSelected();
    }

    void UpdateColorSwatch()
    {
        if (colorSwatchImage != null) colorSwatchImage.Dispose();
        colorSwatchImage = UiIcons.Swatch(ink, 18);
        colorButton.Image = colorSwatchImage;
    }

    void SyncToolbarFromSelected()
    {
        if (selectedMark == null) return;
        syncingControls = true;
        try
        {
            if (selectedMark.Tool != MarkTool.Blur)
            {
                ink = selectedMark.Color;
                UpdateColorSwatch();
            }
            int wIdx = width.Items.IndexOf(selectedMark.Width.ToString());
            if (wIdx >= 0) width.SelectedIndex = wIdx;
            int sIdx = size.Items.IndexOf(selectedMark.FontSize.ToString());
            if (sIdx >= 0) size.SelectedIndex = sIdx;
            if (selectedMark.Tool == MarkTool.Text)
                textBgToggle.Checked = selectedMark.TextBackground;
        }
        finally { syncingControls = false; }
    }

    void ApplyStyleToSelected()
    {
        if (mode != MarkTool.Select || selectedMark == null || !document.ContainsMark(selectedMark)) return;
        int w, fs;
        if (!int.TryParse(width.Text, out w)) w = selectedMark.Width;
        if (!int.TryParse(size.Text, out fs)) fs = selectedMark.FontSize;
        bool bg = selectedMark.Tool == MarkTool.Text ? textBgToggle.Checked : selectedMark.TextBackground;
        document.UpdateStyle(selectedMark, ink, w, fs, bg);
        RefreshEdit(true);
    }

    internal void ShowOn(Screen screen)
    {
        StartPosition = FormStartPosition.Manual;
        Rectangle area = screen.WorkingArea;
        Bounds = PanelPlacement.Center(area, Size);
        WindowState = FormWindowState.Maximized;
        Show();
    }

    static void AddChoice(ToolStrip strip, ToolStripLabel label, ToolStripComboBox combo, string[] values, int index)
    {
        strip.Items.Add(label);
        combo.AutoSize = false;
        combo.Width = 54;
        combo.DropDownStyle = ComboBoxStyle.DropDownList;
        combo.ComboBox.BackColor = UiTheme.Surface;
        combo.ComboBox.ForeColor = UiTheme.Ink;
        combo.Items.AddRange(values);
        combo.SelectedIndex = index;
        strip.Items.Add(combo);
    }

    void UpdateImageAvailability()
    {
        bool hasImg = document.HasImage;
        canvas.Visible = hasImg;
        copyButton.Enabled = saveButton.Enabled = printButton.Enabled = zoom.Enabled = hasImg;
        if (!hasImg) hint.Text = "Откройте изображение (Ctrl+O), вставьте из буфера (Ctrl+V) или снимите экран.";
    }

    void SelectTool(MarkTool tool)
    {
        CommitInlineText();
        if (ocrToggle.Checked) SetOcrMode(false);
        mode = tool;
        if (mode != MarkTool.Select) selectedMark = null;
        for (int i = 0; i < modes.Length; i++) modes[i].Checked = i == (int)mode;

        bool usesWidth = mode == MarkTool.Pen || mode == MarkTool.Arrow || mode == MarkTool.Frame ||
            mode == MarkTool.Highlight || mode == MarkTool.Blur || mode == MarkTool.Select;
        bool usesSize = mode == MarkTool.Text || mode == MarkTool.Select;
        bool usesColor = mode != MarkTool.Erase && mode != MarkTool.Crop && mode != MarkTool.Blur;

        widthLabel.Text = mode == MarkTool.Blur ? "Зерно" : "Толщина";
        width.Enabled = widthLabel.Enabled = usesWidth;
        size.Enabled = sizeLabel.Enabled = usesSize;
        textBgToggle.Enabled = usesSize;
        colorButton.Enabled = usesColor;
        UpdateCanvasCursor();

        string[] instructions = {
            "Перетаскивайте пометки или их узлы. Двойной щелчок по тексту — изменить надпись. Delete — удалить.",
            "Протяните стрелку от начала к острию. Пробел + мышь — перемещение холста.",
            "Щёлкните в месте следующего шага.",
            "Рисуйте с нажатой кнопкой мыши.",
            "Протяните рамку. Удерживайте Shift для квадрата.",
            "Проведите полупрозрачным маркером по фрагменту.",
            "Щёлкните на снимке, введите текст (Enter — готово, Shift+Enter — перенос). Двойной щелчок — правка.",
            "Выделите область, чтобы скрыть пароли или личные данные мозаикой.",
            "Щёлкните по пометке, чтобы удалить её.",
            "Выделите прямоугольник, который нужно оставить."
        };
        if (document.HasImage) hint.Text = instructions[(int)mode];
        canvas.Invalidate();
    }

    void UpdateCanvasCursor()
    {
        if (panning || spaceHeld) canvas.Cursor = Cursors.Hand;
        else if (ocrToggle.Checked) canvas.Cursor = Cursors.Cross;
        else if (mode == MarkTool.Select) canvas.Cursor = Cursors.Default;
        else if (mode == MarkTool.Text) canvas.Cursor = Cursors.IBeam;
        else canvas.Cursor = Cursors.Cross;
    }

    Point ImagePoint(Point local)
    {
        return ImageZoom.ToSourcePoint(local, canvas.ClientSize, document.View);
    }

    int HandleHitTolerance()
    {
        if (!document.HasImage || canvas.ClientSize.Width <= 0) return 6;
        return Math.Max(4, (int)Math.Ceiling(8.0 * document.View.Width / canvas.ClientSize.Width));
    }

    void OnCanvasDoubleClick(object sender, MouseEventArgs e)
    {
        if (!document.HasImage || e.Button != MouseButtons.Left || ocrToggle.Checked) return;
        if (mode != MarkTool.Select && mode != MarkTool.Text) return;
        Point pt = ImagePoint(e.Location);
        Mark hit = document.HitTest(pt);
        if (hit != null && hit.Tool == MarkTool.Text)
        {
            FinishHandleOrMove();
            canvas.Capture = false;
            selectedMark = hit;
            SyncToolbarFromSelected();
            Point displayPos = new Point(
                (int)((long)(hit.Points[0].X - document.View.X) * canvas.ClientSize.Width / Math.Max(1, document.View.Width)),
                (int)((long)(hit.Points[0].Y - document.View.Y) * canvas.ClientSize.Height / Math.Max(1, document.View.Height)));
            BeginInlineText(displayPos, hit.Points[0], hit);
        }
    }

    void Begin(object sender, MouseEventArgs e)
    {
        if (!document.HasImage) return;
        CommitInlineText();

        if (e.Button == MouseButtons.Middle || (e.Button == MouseButtons.Left && spaceHeld))
        {
            if (!fitActive)
            {
                panning = canvas.Capture = true;
                panMouseStart = canvas.PointToScreen(e.Location);
                panScrollStart = new Point(-scroll.AutoScrollPosition.X, -scroll.AutoScrollPosition.Y);
                UpdateCanvasCursor();
            }
            return;
        }

        if (e.Button != MouseButtons.Left) return;
        if (ocrToggle.Checked)
        {
            if (ocr.Busy) return;
            dragStart = e.Location;
            ocrSelection = Rectangle.Empty;
            ocr.ResetSelection("Выделите фрагмент для распознавания.");
            selectingText = canvas.Capture = true;
            canvas.Invalidate();
            return;
        }

        var point = ImagePoint(e.Location);
        if (mode == MarkTool.Select)
        {
            if (selectedMark != null && document.ContainsMark(selectedMark))
            {
                int handleIdx = selectedMark.HitHandle(point, HandleHitTolerance());
                if (handleIdx >= 0)
                {
                    activeHandle = handleIdx;
                    handleInitialPoints = selectedMark.Points.ToArray();
                    canvas.Capture = true;
                    return;
                }
            }
            selectedMark = document.HitTest(point);
            if (selectedMark != null)
            {
                SyncToolbarFromSelected();
                movingSelected = canvas.Capture = true;
                moveLastImagePoint = point;
                moveAccumDx = moveAccumDy = 0;
            }
            canvas.Invalidate();
            return;
        }

        if (mode == MarkTool.Erase)
        {
            if (document.Erase(point) != null) RefreshEdit(true);
            return;
        }

        if (mode == MarkTool.Text)
        {
            Mark existing = document.HitTest(point);
            if (existing != null && existing.Tool == MarkTool.Text && e.Clicks >= 2)
            {
                BeginInlineText(e.Location, existing.Points[0], existing);
                return;
            }
            BeginInlineText(e.Location, point, null);
            return;
        }

        var mark = new Mark {
            Tool = mode, Color = ink,
            Width = int.Parse(width.Text), FontSize = int.Parse(size.Text),
            TextBackground = textBgToggle.Checked
        };
        mark.Points.Add(point);
        if (mode == MarkTool.Step)
        {
            document.Add(mark);
            RefreshEdit(true);
            return;
        }

        dragStart = e.Location;
        draft = mark;
        canvas.Capture = true;
        RefreshEdit(false);
    }

    void BeginInlineText(Point canvasPos, Point imagePos, Mark existing)
    {
        CommitInlineText();
        editingTextMark = existing;
        inlineImagePoint = imagePos;
        int baseFont = existing != null ? existing.FontSize : int.Parse(size.Text);
        float scale = document.View.Width > 0 ? (float)canvas.ClientSize.Width / document.View.Width : 1f;
        float pixelFont = Math.Max(11f, Math.Min(96f, baseFont * scale));

        inlineText = new TextBox {
            Multiline = true,
            AcceptsReturn = true,
            BorderStyle = BorderStyle.FixedSingle,
            BackColor = UiTheme.Surface,
            ForeColor = existing != null ? existing.Color : ink,
            Text = existing != null ? existing.Text : "",
            Font = new Font(SystemFonts.MessageBoxFont.FontFamily, pixelFont, FontStyle.Regular, GraphicsUnit.Pixel),
            Location = new Point(
                Math.Max(0, Math.Min(canvasPos.X, Math.Max(0, canvas.ClientSize.Width - 160))),
                Math.Max(0, Math.Min(canvasPos.Y, Math.Max(0, canvas.ClientSize.Height - 36)))),
            Size = new Size(Math.Min(280, Math.Max(140, canvas.ClientSize.Width - canvasPos.X - 4)),
                (int)Math.Ceiling(pixelFont * 1.6) + 10)
        };
        Action resizeBox = delegate {
            if (inlineText == null) return;
            Size measured = TextRenderer.MeasureText(inlineText.Text + "W", inlineText.Font);
            int maxW = Math.Max(140, canvas.ClientSize.Width - inlineText.Left - 4);
            int maxH = Math.Max(36, canvas.ClientSize.Height - inlineText.Top - 4);
            inlineText.Size = new Size(
                Math.Min(maxW, Math.Max(140, measured.Width + 18)),
                Math.Min(maxH, Math.Max((int)Math.Ceiling(pixelFont * 1.6) + 10, measured.Height + 12)));
        };
        inlineText.TextChanged += delegate { resizeBox(); };
        inlineText.KeyDown += delegate(object sender, KeyEventArgs e) {
            if (e.KeyCode == Keys.Escape)
            {
                e.SuppressKeyPress = true;
                CancelInlineText();
            }
            else if (e.KeyCode == Keys.Enter && !e.Shift)
            {
                e.SuppressKeyPress = true;
                CommitInlineText();
            }
        };
        resizeBox();
        hint.Text = "Введите текст: Enter — применить, Shift+Enter — новая строка, Esc — отмена.";
        canvas.Controls.Add(inlineText);
        inlineText.BringToFront();
        inlineText.Focus();
        inlineText.SelectAll();
        canvas.Invalidate();
    }

    void CommitInlineText()
    {
        if (inlineText == null) return;
        var box = inlineText;
        var targetMark = editingTextMark;
        inlineText = null;
        editingTextMark = null;
        string value = box.Text;
        Font boxFont = box.Font;
        canvas.Controls.Remove(box);
        box.Dispose();
        boxFont.Dispose();

        if (targetMark != null)
        {
            if (string.IsNullOrWhiteSpace(value)) document.Remove(targetMark);
            else document.UpdateText(targetMark, value);
            RefreshEdit(true);
        }
        else if (!string.IsNullOrWhiteSpace(value) && document.HasImage)
        {
            var mark = new Mark {
                Tool = MarkTool.Text,
                Color = ink,
                Width = int.Parse(width.Text),
                FontSize = int.Parse(size.Text),
                TextBackground = textBgToggle.Checked,
                Text = value
            };
            mark.Points.Add(inlineImagePoint);
            document.Add(mark);
            RefreshEdit(true);
        }
        else
        {
            canvas.Invalidate();
        }

        if (mode == MarkTool.Text && document.HasImage)
            hint.Text = "Щёлкните на снимке, введите текст (Enter — готово, Shift+Enter — перенос). Двойной щелчок — правка.";
    }

    void CancelInlineText()
    {
        if (inlineText == null) return;
        var box = inlineText;
        inlineText = null;
        editingTextMark = null;
        Font boxFont = box.Font;
        canvas.Controls.Remove(box);
        box.Dispose();
        boxFont.Dispose();
        canvas.Invalidate();
        if (mode == MarkTool.Text && document.HasImage)
            hint.Text = "Щёлкните на снимке, введите текст (Enter — готово, Shift+Enter — перенос). Двойной щелчок — правка.";
    }

    void MovePointer(object sender, MouseEventArgs e)
    {
        if (!document.HasImage) return;
        if (panning)
        {
            Point screenNow = canvas.PointToScreen(e.Location);
            int dx = screenNow.X - panMouseStart.X;
            int dy = screenNow.Y - panMouseStart.Y;
            scroll.AutoScrollPosition = new Point(
                Math.Max(0, panScrollStart.X - dx),
                Math.Max(0, panScrollStart.Y - dy));
            return;
        }
        if (selectingText)
        {
            UpdateOcrSelection(e.Location);
            return;
        }
        if (activeHandle >= 0 && selectedMark != null && handleInitialPoints != null)
        {
            selectedMark.ApplyHandleDrag(activeHandle, handleInitialPoints, ImagePoint(e.Location), (ModifierKeys & Keys.Shift) != 0);
            canvas.Invalidate();
            return;
        }
        if (movingSelected && selectedMark != null)
        {
            Point now = ImagePoint(e.Location);
            int dx = now.X - moveLastImagePoint.X;
            int dy = now.Y - moveLastImagePoint.Y;
            if (dx != 0 || dy != 0)
            {
                selectedMark.Offset(dx, dy);
                moveAccumDx += dx;
                moveAccumDy += dy;
                moveLastImagePoint = now;
                canvas.Invalidate();
            }
            return;
        }
        if (mode == MarkTool.Select && !spaceHeld && !ocrToggle.Checked)
        {
            Point pt = ImagePoint(e.Location);
            if (selectedMark != null && document.ContainsMark(selectedMark))
            {
                int h = selectedMark.HitHandle(pt, HandleHitTolerance());
                if (h >= 0)
                {
                    if (selectedMark.Tool == MarkTool.Arrow) canvas.Cursor = Cursors.Cross;
                    else canvas.Cursor = (h == 0 || h == 2) ? Cursors.SizeNWSE : Cursors.SizeNESW;
                    return;
                }
            }
            canvas.Cursor = document.HitTest(pt) != null ? Cursors.SizeAll : Cursors.Default;
            return;
        }
        UpdateDraft(e.Location);
    }

    void UpdateDraft(Point local)
    {
        if (draft == null) return;
        Point p = ImagePoint(local), start = draft.Points[0];
        if ((mode == MarkTool.Frame || mode == MarkTool.Blur) && (ModifierKeys & Keys.Shift) != 0)
        {
            int dx = p.X - start.X, dy = p.Y - start.Y;
            int side = Math.Min(Math.Abs(dx), Math.Abs(dy));
            p = new Point(start.X + Math.Sign(dx) * side, start.Y + Math.Sign(dy) * side);
        }
        if (p == draft.Points[draft.Points.Count - 1]) return;
        if (draft.Points.Count == 1 || mode == MarkTool.Pen || mode == MarkTool.Highlight) draft.Points.Add(p);
        else draft.Points[1] = p;
        canvas.Invalidate();
    }

    async void End(object sender, MouseEventArgs e)
    {
        if (panning && (e.Button == MouseButtons.Middle || e.Button == MouseButtons.Left))
        {
            panning = canvas.Capture = false;
            UpdateCanvasCursor();
            return;
        }
        if (e.Button != MouseButtons.Left) return;
        if (activeHandle >= 0 || movingSelected)
        {
            canvas.Capture = false;
            return;
        }
        if (selectingText)
        {
            selectingText = false;
            canvas.Capture = false;
            UpdateOcrSelection(e.Location);
            if (ocrSelection.Width >= 2 && ocrSelection.Height >= 2)
            {
                Rectangle area = ocrSelection;
                await ocr.RecognizeRegion(() => document.RenderRegion(area));
            }
            return;
        }
        if (draft == null) return;
        UpdateDraft(e.Location);
        var mark = draft;
        draft = null;
        canvas.Capture = false;
        bool edited = false;
        if (mode == MarkTool.Crop && dragStart != e.Location)
        {
            var display = Rectangle.FromLTRB(Math.Min(dragStart.X, e.X), Math.Min(dragStart.Y, e.Y),
                Math.Max(dragStart.X, e.X) + 1, Math.Max(dragStart.Y, e.Y) + 1);
            var view = document.View;
            var bounds = ImageZoom.MapRectangle(display, canvas.ClientSize, view.Size);
            bounds.Offset(view.Location);
            if (bounds.Width > 0 && bounds.Height > 0 && bounds != view)
            {
                document.Crop(bounds);
                edited = true;
                UpdateZoom(true);
            }
        }
        else if (mode != MarkTool.Crop &&
            (mode != MarkTool.Arrow || mark.Points.Count > 1) &&
            ((mode != MarkTool.Frame && mode != MarkTool.Blur) || (mark.Bounds.Width > 1 && mark.Bounds.Height > 1)))
        {
            document.Add(mark);
            edited = true;
        }
        RefreshEdit(edited);
    }

    void HandleCanvasWheel(object sender, MouseEventArgs e)
    {
        if (!document.HasImage || (ModifierKeys & Keys.Control) == 0) return;
        var handled = e as HandledMouseEventArgs;
        if (handled != null) handled.Handled = true;
        CommitInlineText();

        Point canvasLocal = sender == canvas ? e.Location : canvas.PointToClient(scroll.PointToScreen(e.Location));
        int nextIndex = ImageZoom.StepIndex(zoom.SelectedIndex, document.View.Size, canvas.ClientSize, e.Delta > 0);
        if (nextIndex == zoom.SelectedIndex || nextIndex == ImageZoom.FitIndex) return;

        fitActive = false;
        scroll.AutoScroll = true;
        Size targetSize = ImageZoom.ScaledSize(document.View.Size, nextIndex);
        ImageZoom.ZoomTowardPoint(scroll, canvas, targetSize, canvasLocal);
        if (zoom.SelectedIndex != nextIndex)
        {
            suppressZoomEvent = true;
            try { zoom.SelectedIndex = nextIndex; }
            finally { suppressZoomEvent = false; }
        }
    }

    bool suppressZoomEvent;

    void UpdateOcrSelection(Point end)
    {
        ocrSelection = ImageZoom.MapRectangle(Rectangle.FromLTRB(
            Math.Min(dragStart.X, end.X), Math.Min(dragStart.Y, end.Y),
            Math.Max(dragStart.X, end.X), Math.Max(dragStart.Y, end.Y)),
            canvas.ClientSize, document.View.Size);
        canvas.Invalidate();
    }

    void SetOcrMode(bool enabled)
    {
        CommitInlineText();
        if (ocrToggle.Checked == enabled) return;
        ocrToggle.Checked = enabled;
        ocrArea.Visible = enabled;
        ocrSplitter.Visible = enabled;
        selectingText = false;
        draft = null;
        canvas.Capture = false;
        ocrSelection = Rectangle.Empty;
        ocr.ResetSelection(document.HasImage ? "Выделите фрагмент для распознавания." : "Откройте снимок (Ctrl+O / Ctrl+V) и выделите текст мышью.");
        if (enabled)
        {
            UpdateCanvasCursor();
            hint.Text = "Выделите область с текстом. Esc — закрыть панель распознавания.";
        }
        else SelectTool(mode);
        if (zoom.SelectedIndex == ImageZoom.FitIndex) UpdateZoom();
        canvas.Invalidate();
    }

    void RefreshEdit(bool markEdited)
    {
        if (markEdited && document.Changed) exportedSinceEdit = false;
        if (!document.Changed) exportedSinceEdit = true;
        if (selectedMark != null && !document.ContainsMark(selectedMark)) selectedMark = null;
        undo.Enabled = document.CanUndo;
        redo.Enabled = document.CanRedo;
        canvas.Invalidate();
    }

    void UpdateZoom(bool resetScroll = false)
    {
        if (suppressZoomEvent || !document.HasImage) return;
        CommitInlineText();
        if (zoom.SelectedIndex == ImageZoom.FitIndex)
        {
            Size available = viewport.ClientSize;
            Size size = ImageZoom.FitSize(document.View.Size, available);
            if (size.IsEmpty) return;
            fitActive = true;
            scroll.AutoScrollPosition = Point.Empty;
            scroll.AutoScroll = false;
            canvas.Bounds = PanelPlacement.Center(new Rectangle(Point.Empty, available), size);
            canvas.Invalidate();
            return;
        }

        Size manual = ImageZoom.ScaledSize(document.View.Size, zoom.SelectedIndex);
        PointF? center = fitActive ? new PointF(0.5f, 0.5f) : (PointF?)null;
        if (fitActive)
        {
            fitActive = false;
            canvas.Location = Point.Empty;
            scroll.AutoScroll = true;
        }
        ImageZoom.Resize(scroll, canvas, manual, center);
        if (resetScroll) scroll.AutoScrollPosition = Point.Empty;
    }

    void StepZoom(bool larger)
    {
        if (!document.HasImage) return;
        zoom.SelectedIndex = ImageZoom.StepIndex(zoom.SelectedIndex, document.View.Size, canvas.ClientSize, larger);
    }

    void ReplayEdit(bool redoEdit)
    {
        CommitInlineText();
        if (draft != null)
        {
            draft = null;
            canvas.Capture = false;
            canvas.Invalidate();
            return;
        }
        if (ocrToggle.Checked) SetOcrMode(false);
        Rectangle before = document.View;
        if (redoEdit) document.Redo(); else document.Undo();
        if (document.View != before) UpdateZoom(true);
        RefreshEdit(true);
    }

    void PasteImageFromClipboard()
    {
        try
        {
            var data = Clipboard.GetDataObject();
            var clip = ClipContent.Capture(data, false);
            Bitmap pasted = null;
            if (clip != null && clip.Png != null)
                pasted = ClipContent.Decode(clip.Png);
            else if (clip != null && clip.IsFiles)
            {
                List<string> missing;
                string[] files = clip.AvailableFiles(out missing);
                pasted = ClipContent.FileBitmap(files);
            }
            if (pasted == null)
            {
                hint.Text = "В буфере обмена нет изображения для вставки.";
                return;
            }
            if (document.HasImage && document.Changed && !exportedSinceEdit)
            {
                var confirm = MessageBox.Show(this,
                    "Заменить текущий снимок изображением из буфера? Несохранённые пометки будут сброшены.",
                    Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question);
                if (confirm != DialogResult.Yes) { pasted.Dispose(); return; }
            }
            ReplaceDocumentBitmap(pasted);
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, Text); }
    }

    void ReplaceDocumentBitmap(Bitmap bitmap)
    {
        CommitInlineText();
        document.SetBitmap(bitmap);
        selectedMark = null;
        draft = null;
        ocrSelection = Rectangle.Empty;
        exportedSinceEdit = true;
        UpdateImageAvailability();
        RefreshEdit(false);
        zoom.SelectedIndex = ImageZoom.FitIndex;
        UpdateZoom(true);
        viewport.Invalidate();
        if (ocrToggle.Checked) ocr.ResetSelection("Выделите фрагмент для распознавания.", true);
        else SelectTool(mode);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        CommitInlineText();
        if (e.CloseReason == CloseReason.UserClosing && document.HasImage && document.Changed && !exportedSinceEdit)
        {
            var choice = MessageBox.Show(this,
                "На снимке есть несохранённые пометки. Скопировать результат в буфер обмена перед закрытием?",
                Text, MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
            if (choice == DialogResult.Cancel)
            {
                e.Cancel = true;
                return;
            }
            if (choice == DialogResult.Yes)
            {
                if (!TryCopyToClipboardOnly())
                {
                    e.Cancel = true;
                    return;
                }
            }
        }
        base.OnFormClosing(e);
    }

    bool TryCopyToClipboardOnly()
    {
        try
        {
            using (var bitmap = document.Render())
            {
                var clip = new ClipContent();
                clip.SetImage(bitmap);
                if (copyImage != null) copyImage(clip);
                else { clip.Copy(false, null); store.Remember(clip); }
                exportedSinceEdit = true;
                return true;
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, Text);
            return false;
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Space && inlineText == null && !ocr.ContainsFocus && !spaceHeld)
        {
            spaceHeld = true;
            UpdateCanvasCursor();
        }
        base.OnKeyDown(e);
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        if (e.KeyCode == Keys.Space && spaceHeld)
        {
            spaceHeld = false;
            if (!panning) UpdateCanvasCursor();
        }
        base.OnKeyUp(e);
    }

    protected override void OnDeactivate(EventArgs e)
    {
        spaceHeld = false;
        if (!panning) UpdateCanvasCursor();
        base.OnDeactivate(e);
    }

    protected override bool ProcessCmdKey(ref Message message, Keys key)
    {
        if (inlineText != null && inlineText.Focused)
            return base.ProcessCmdKey(ref message, key);

        if (key == Keys.Escape)
        {
            if (draft != null) { draft = null; canvas.Capture = false; canvas.Invalidate(); return true; }
            if (ocrToggle.Checked) { SetOcrMode(false); return true; }
            if (selectedMark != null) { selectedMark = null; canvas.Invalidate(); return true; }
        }
        if (key == (Keys.Control | Keys.O)) { OpenImageFromDisk(); return true; }
        if (key == (Keys.Control | Keys.R)) { SetOcrMode(!ocrToggle.Checked); return true; }
        if (key == (Keys.Control | Keys.S) && document.HasImage) { Export(false); return true; }
        if (key == (Keys.Control | Keys.P) && document.HasImage) { PrintScreenshot(); return true; }

        if (ocr.ContainsFocus) return base.ProcessCmdKey(ref message, key);

        if (key == (Keys.Control | Keys.V)) { PasteImageFromClipboard(); return true; }
        if (key == (Keys.Control | Keys.C) && document.HasImage) { Export(true); return true; }
        if (key == (Keys.Control | Keys.D0) || key == (Keys.Control | Keys.NumPad0))
        {
            if (document.HasImage) zoom.SelectedIndex = ImageZoom.FitIndex;
            return true;
        }
        if (key == (Keys.Control | Keys.Add) || key == (Keys.Control | Keys.Oemplus) ||
            key == (Keys.Control | Keys.Shift | Keys.Oemplus))
        {
            StepZoom(true);
            return true;
        }
        if (key == (Keys.Control | Keys.Subtract) || key == (Keys.Control | Keys.OemMinus))
        {
            StepZoom(false);
            return true;
        }
        if (key == (Keys.Control | Keys.Z)) { ReplayEdit(false); return true; }
        if (key == (Keys.Control | Keys.Y) || key == (Keys.Control | Keys.Shift | Keys.Z))
        {
            ReplayEdit(true);
            return true;
        }
        if ((key == Keys.Delete || key == Keys.Back) && mode == MarkTool.Select && selectedMark != null)
        {
            if (document.Remove(selectedMark)) { selectedMark = null; RefreshEdit(true); }
            return true;
        }

        switch (key)
        {
            case Keys.V: SelectTool(MarkTool.Select); return true;
            case Keys.A: SelectTool(MarkTool.Arrow); return true;
            case Keys.N: SelectTool(MarkTool.Step); return true;
            case Keys.P: SelectTool(MarkTool.Pen); return true;
            case Keys.R: SelectTool(MarkTool.Frame); return true;
            case Keys.H: SelectTool(MarkTool.Highlight); return true;
            case Keys.T: SelectTool(MarkTool.Text); return true;
            case Keys.B: SelectTool(MarkTool.Blur); return true;
            case Keys.E: SelectTool(MarkTool.Erase); return true;
            case Keys.C: SelectTool(MarkTool.Crop); return true;
        }
        return base.ProcessCmdKey(ref message, key);
    }

    void OpenImageFromDisk()
    {
        using (var dialog = new OpenFileDialog { Filter = "Изображения|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff" })
        {
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            LoadFile(dialog.FileName);
        }
    }

    void LoadFile(string filePath)
    {
        try
        {
            Bitmap loaded;
            using (var original = Image.FromFile(filePath))
                loaded = new Bitmap(original);
            ReplaceDocumentBitmap(loaded);
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Не удалось открыть снимок"); }
    }

    void OnFileDragEnter(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop)) e.Effect = DragDropEffects.Copy;
    }

    void OnFileDragDrop(object sender, DragEventArgs e)
    {
        var files = e.Data.GetData(DataFormats.FileDrop) as string[];
        if (files != null && files.Length > 0) LoadFile(files[0]);
    }

    void Export(bool copy)
    {
        if (!document.HasImage) return;
        CommitInlineText();
        try
        {
            using (var bitmap = document.Render())
            {
                var clip = new ClipContent();
                clip.SetImage(bitmap);
                if (copy)
                {
                    if (copyImage != null) copyImage(clip);
                    else
                    {
                        clip.Copy(false, null);
                        store.Remember(clip);
                    }
                    exportedSinceEdit = true;
                }
                else using (var dialog = new SaveFileDialog {
                    Filter = ScreenshotExport.Filter, AddExtension = true,
                    FileName = "Снимок " + DateTime.Now.ToString("yyyy-MM-dd HH-mm-ss")
                })
                {
                    dialog.FileOk += delegate(object sender, System.ComponentModel.CancelEventArgs e) {
                        if (ScreenshotExport.MatchesExtension(dialog.FileName, dialog.FilterIndex)) return;
                        e.Cancel = true;
                        MessageBox.Show(this, "Выберите тип файла, соответствующий расширению имени.", Text);
                    };
                    if (dialog.ShowDialog(this) != DialogResult.OK) return;
                    ScreenshotExport.Save(bitmap, dialog.FileName, dialog.FilterIndex);
                    exportedSinceEdit = true;
                }
                if (!copy && document.Changed) store.Remember(clip);
                if (copy) { Close(); if (restoreFocus != null) restoreFocus(); }
            }
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, Text); }
    }

    void PrintScreenshot()
    {
        if (!document.HasImage) return;
        CommitInlineText();
        try
        {
            using (var job = new PrintDocument { DocumentName = "Снимок — ClipToolset" })
            using (var dialog = new PrintDialog { Document = job, UseEXDialog = true })
            {
                job.DefaultPageSettings.Landscape = document.View.Width > document.View.Height;
                if (dialog.ShowDialog(this) != DialogResult.OK) return;

                using (var bitmap = document.Render())
                {
                    job.PrintPage += delegate(object sender, PrintPageEventArgs e) {
                        var margins = (RectangleF)e.MarginBounds;
                        margins.Offset(-e.PageSettings.HardMarginX, -e.PageSettings.HardMarginY);
                        var area = RectangleF.Intersect(margins, e.Graphics.VisibleClipBounds);
                        if (area.Width <= 0 || area.Height <= 0)
                            throw new InvalidOperationException("У выбранного формата бумаги нет места для печати с этими полями.");

                        var destination = FitOnPrintPage(bitmap.Size, area);
                        e.Graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        using (var attributes = new ImageAttributes())
                        {
                            attributes.SetWrapMode(WrapMode.TileFlipXY);
                            var corners = new[] { destination.Location, new PointF(destination.Right, destination.Top),
                                new PointF(destination.Left, destination.Bottom) };
                            e.Graphics.DrawImage(bitmap, corners, new RectangleF(PointF.Empty, bitmap.Size),
                                GraphicsUnit.Pixel, attributes);
                        }
                    };
                    job.Print();
                }
            }
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "Печать снимка", MessageBoxButtons.OK, MessageBoxIcon.Error); }
    }

    static RectangleF FitOnPrintPage(Size image, RectangleF area)
    {
        float scale = Math.Min(area.Width / image.Width, area.Height / image.Height);
        float width = image.Width * scale, height = image.Height * scale;
        return new RectangleF(area.X + (area.Width - width) / 2, area.Y + (area.Height - height) / 2, width, height);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            CancelInlineText();
            if (colorSwatchImage != null) colorSwatchImage.Dispose();
            if (document != null) document.Dispose();
        }
        base.Dispose(disposing);
    }
}
