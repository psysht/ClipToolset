using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;

internal sealed class CapturedScreenshot : IDisposable
{
    internal readonly Bitmap Image;
    internal readonly Rectangle Bounds;
    internal readonly Point Pointer;
    internal readonly bool AllScreens;

    internal CapturedScreenshot(Bitmap image, Rectangle bounds, Point pointer, bool allScreens)
    {
        Image = image;
        Bounds = bounds;
        Pointer = pointer;
        AllScreens = allScreens;
    }

    public void Dispose() { Image.Dispose(); }
}

internal sealed class CaptureOverlay : Form
{
    [StructLayout(LayoutKind.Sequential)]
    struct NativeRect { public int Left, Top, Right, Bottom; }
    delegate bool WindowVisitor(IntPtr hwnd, IntPtr context);
    [DllImport("user32")] static extern bool EnumWindows(WindowVisitor visitor, IntPtr context);
    [DllImport("user32")] static extern bool IsWindowVisible(IntPtr hwnd);
    [DllImport("user32")] static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32")] static extern bool IsHungAppWindow(IntPtr hwnd);
    [DllImport("user32")] static extern IntPtr GetShellWindow();
    [DllImport("user32")] static extern bool PrintWindow(IntPtr hwnd, IntPtr deviceContext, uint flags);
    [DllImport("user32")] static extern bool GetWindowRect(IntPtr hwnd, out NativeRect bounds);
    [DllImport("dwmapi")] static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out NativeRect value, int size);
    [DllImport("dwmapi")] static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out int value, int size);

    readonly Bitmap desktop;
    sealed class CaptureWindow
    {
        internal readonly IntPtr Handle;
        internal readonly Rectangle Bounds;
        internal CaptureWindow(IntPtr handle, Rectangle bounds) { Handle = handle; Bounds = bounds; }
    }

    readonly List<CaptureWindow> windows = new List<CaptureWindow>();
    readonly Rectangle desktopBounds;
    CaptureWindow selectedWindow;
    static Task<Bitmap> pendingWindowRender;
    readonly ToolStrip bar = UiTheme.Toolbar();
    readonly ToolStripButton region;
    readonly ToolStripButton window;
    readonly Font badgeFont = new Font("Segoe UI Semibold", 9f);
    readonly Font loupeFont = new Font("Consolas", 8.25f);
    Point start;
    Point pointerLocal;
    Rectangle selection;
    bool dragging, allScreens;
    bool showLoupe = true;
    Point selectionPointer;

    CaptureOverlay(Bitmap bitmap, Rectangle screen)
    {
        desktop = bitmap;
        desktopBounds = screen;
        FormBorderStyle = FormBorderStyle.None;
        AutoScaleMode = AutoScaleMode.None;
        StartPosition = FormStartPosition.Manual;
        ShowInTaskbar = false;
        TopMost = true;
        DoubleBuffered = true;
        KeyPreview = true;
        Cursor = Cursors.Cross;
        MaximumSize = screen.Size;
        Bounds = screen;
        pointerLocal = new Point(Cursor.Position.X - screen.Left, Cursor.Position.Y - screen.Top);

        IntPtr shell = GetShellWindow();
        EnumWindows(delegate(IntPtr hwnd, IntPtr unused) {
            if (hwnd == shell || !IsWindowVisible(hwnd) || IsIconic(hwnd)) return true;
            int cloaked;
            if (DwmGetWindowAttribute(hwnd, 14, out cloaked, 4) == 0 && cloaked != 0) return true;
            NativeRect rect;
            if (DwmGetWindowAttribute(hwnd, 9, out rect, 16) != 0 && !GetWindowRect(hwnd, out rect)) return true;
            var bounds = Rectangle.FromLTRB(rect.Left, rect.Top, rect.Right, rect.Bottom);
            if (bounds.IntersectsWith(screen)) windows.Add(new CaptureWindow(hwnd, bounds));
            return true;
        }, IntPtr.Zero);

        bar.ImageScalingSize = new Size(18, 18);
        bar.Padding = new Padding(8, 5, 8, 5);
        region = new ToolStripButton("Область", UiIcons.Get("region")) { ToolTipText = "Выделить область мышью (R или 1)" };
        window = new ToolStripButton("Окно", UiIcons.Get("window")) { ToolTipText = "Щёлкнуть по окну (W или 2)" };
        var fullScreen = new ToolStripButton("Весь экран", UiIcons.Get("screen"), delegate {
            Finish(new Rectangle(Point.Empty, desktop.Size), true);
        }) { ToolTipText = "Снять все мониторы (F или 3)" };
        var cancel = new ToolStripButton("Отмена", UiIcons.Get("close"), delegate {
            DialogResult = DialogResult.Cancel;
        }) { ToolTipText = "Отменить съёмку (Esc или правая кнопка мыши)" };

        bar.Items.Add(region);
        bar.Items.Add(window);
        bar.Items.Add(fullScreen);
        bar.Items.Add(new ToolStripSeparator());
        bar.Items.Add(cancel);
        bar.Paint += delegate(object sender, PaintEventArgs e) {
            using (var pen = new Pen(UiTheme.Border))
                e.Graphics.DrawRectangle(pen, 0, 0, bar.Width - 1, bar.Height - 1);
        };
        region.Click += delegate { SetMode(false); };
        window.Click += delegate { SetMode(true); };
        bar.Dock = DockStyle.None;
        Controls.Add(bar);
        var monitor = Screen.FromPoint(Cursor.Position).WorkingArea;
        bar.Location = new Point(monitor.Left - screen.Left + (monitor.Width - bar.PreferredSize.Width) / 2,
            monitor.Top - screen.Top + 14);
        SetMode(false);
    }

    void SetMode(bool selectWindow)
    {
        window.Checked = selectWindow;
        region.Checked = !selectWindow;
        selection = selectWindow ? VisibleBounds(WindowAt(pointerLocal)) : Rectangle.Empty;
        Invalidate();
    }

    internal static Rectangle SelectionBounds(Point a, Point b, Size size)
    {
        return Rectangle.Intersect(new Rectangle(Point.Empty, size),
            Rectangle.FromLTRB(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Max(a.X, b.X), Math.Max(a.Y, b.Y)));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.DrawImageUnscaled(desktop, 0, 0);
        using (var shade = new SolidBrush(Color.FromArgb(92, Color.Black)))
            e.Graphics.FillRectangle(shade, ClientRectangle);

        if (selection.Width > 0 && selection.Height > 0)
        {
            e.Graphics.DrawImage(desktop, selection, selection, GraphicsUnit.Pixel);
            var frame = new Rectangle(selection.X, selection.Y, Math.Max(1, selection.Width - 1), Math.Max(1, selection.Height - 1));
            using (var accentPen = new Pen(Color.FromArgb(0, 120, 212), 1.5f))
                e.Graphics.DrawRectangle(accentPen, frame);
            UiTheme.DrawSelection(e.Graphics, frame);
            DrawDimensionsBadge(e.Graphics, selection);
        }

        if (showLoupe && region.Checked && (!bar.Visible || !bar.Bounds.Contains(pointerLocal)))
            DrawMagnifier(e.Graphics, pointerLocal);
    }

    void DrawDimensionsBadge(Graphics g, Rectangle area)
    {
        string text = area.Width + " × " + area.Height + " px";
        Size measured = TextRenderer.MeasureText(g, text, badgeFont);
        int padX = 8, padY = 4;
        int w = measured.Width + padX * 2;
        int h = measured.Height + padY * 2;
        int x = Math.Max(6, Math.Min(area.Left, ClientSize.Width - w - 6));
        int y = area.Top - h - 6;
        if (y < 6) y = Math.Min(ClientSize.Height - h - 6, area.Bottom + 6);
        if (y + h > ClientSize.Height - 6) y = Math.Max(6, area.Top + 6);

        var pill = new Rectangle(x, y, w, h);
        using (var bg = new SolidBrush(Color.FromArgb(225, 24, 26, 30)))
        using (var border = new Pen(Color.FromArgb(140, 255, 255, 255)))
        {
            g.FillRectangle(bg, pill);
            g.DrawRectangle(border, pill);
        }
        TextRenderer.DrawText(g, text, badgeFont, pill, Color.White,
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
    }

    void DrawMagnifier(Graphics g, Point p)
    {
        if (p.X < 0 || p.Y < 0 || p.X >= desktop.Width || p.Y >= desktop.Height) return;
        const int sampleRadius = 12; // 25x25 pixels magnified 4x -> 100x100
        const int zoom = 4;
        const int viewSide = (sampleRadius * 2 + 1) * zoom; // 100
        const int footerHeight = 22;
        int boxW = viewSide + 4;
        int boxH = viewSide + footerHeight + 4;

        var monitor = Screen.FromPoint(new Point(desktopBounds.Left + p.X, desktopBounds.Top + p.Y)).Bounds;
        monitor.Offset(-desktopBounds.Left, -desktopBounds.Top);

        int x = p.X + 22;
        int y = p.Y + 22;
        if (x + boxW > monitor.Right - 8) x = p.X - boxW - 22;
        if (y + boxH > monitor.Bottom - 8) y = p.Y - boxH - 22;

        var outer = new Rectangle(x, y, boxW, boxH);
        var view = new Rectangle(x + 2, y + 2, viewSide, viewSide);

        using (var bg = new SolidBrush(Color.FromArgb(238, 22, 24, 28)))
            g.FillRectangle(bg, outer);

        var state = g.Save();
        try
        {
            g.SetClip(view);
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            var src = new Rectangle(p.X - sampleRadius, p.Y - sampleRadius, sampleRadius * 2 + 1, sampleRadius * 2 + 1);
            // Clamp source rectangle if cursor is near desktop edge
            int dstX = view.X, dstY = view.Y, dstW = view.Width, dstH = view.Height;
            if (src.Left < 0) { int cut = -src.Left; src.X = 0; src.Width -= cut; dstX += cut * zoom; dstW -= cut * zoom; }
            if (src.Top < 0) { int cut = -src.Top; src.Y = 0; src.Height -= cut; dstY += cut * zoom; dstH -= cut * zoom; }
            if (src.Right > desktop.Width) { int cut = src.Right - desktop.Width; src.Width -= cut; dstW -= cut * zoom; }
            if (src.Bottom > desktop.Height) { int cut = src.Bottom - desktop.Height; src.Height -= cut; dstH -= cut * zoom; }
            if (src.Width > 0 && src.Height > 0)
                g.DrawImage(desktop, new Rectangle(dstX, dstY, dstW, dstH), src, GraphicsUnit.Pixel);
        }
        finally { g.Restore(state); }

        int cx = view.X + sampleRadius * zoom;
        int cy = view.Y + sampleRadius * zoom;
        using (var cross = new Pen(Color.FromArgb(140, 76, 194, 255)))
        {
            g.DrawLine(cross, cx + zoom / 2, view.Top, cx + zoom / 2, view.Bottom);
            g.DrawLine(cross, view.Left, cy + zoom / 2, view.Right, cy + zoom / 2);
        }
        using (var centerBox = new Pen(Color.White))
            g.DrawRectangle(centerBox, cx, cy, zoom, zoom);

        using (var border = new Pen(Color.FromArgb(180, 90, 96, 108)))
            g.DrawRectangle(border, outer.X, outer.Y, outer.Width - 1, outer.Height - 1);

        Color pixel = desktop.GetPixel(p.X, p.Y);
        string hex = string.Format("#{0:X2}{1:X2}{2:X2}", pixel.R, pixel.G, pixel.B);
        var swatchRect = new Rectangle(x + 6, y + viewSide + 6, 12, 12);
        using (var sb = new SolidBrush(pixel)) g.FillRectangle(sb, swatchRect);
        g.DrawRectangle(Pens.Gray, swatchRect);

        TextRenderer.DrawText(g, hex, loupeFont,
            new Rectangle(x + 22, y + viewSide + 3, boxW - 24, footerHeight - 2),
            Color.FromArgb(230, 235, 242),
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Right)
        {
            if (dragging)
            {
                dragging = Capture = false;
                selection = Rectangle.Empty;
                bar.Show();
                Invalidate();
            }
            else DialogResult = DialogResult.Cancel;
            return;
        }
        if (e.Button != MouseButtons.Left) return;
        if (window.Checked) { selectedWindow = WindowAt(e.Location); Finish(VisibleBounds(selectedWindow)); return; }
        start = e.Location;
        pointerLocal = e.Location;
        dragging = Capture = true;
        bar.Hide();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        pointerLocal = e.Location;
        if (dragging)
        {
            Point end = e.Location;
            if ((ModifierKeys & Keys.Shift) != 0)
            {
                int dx = end.X - start.X, dy = end.Y - start.Y;
                int side = Math.Min(Math.Abs(dx), Math.Abs(dy));
                end = new Point(start.X + Math.Sign(dx) * side, start.Y + Math.Sign(dy) * side);
            }
            selection = SelectionBounds(start, end, desktop.Size);
        }
        else if (window.Checked) selection = VisibleBounds(WindowAt(e.Location));
        Invalidate();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (!dragging || e.Button != MouseButtons.Left) return;
        dragging = Capture = false;
        Point end = e.Location;
        if ((ModifierKeys & Keys.Shift) != 0)
        {
            int dx = end.X - start.X, dy = end.Y - start.Y;
            int side = Math.Min(Math.Abs(dx), Math.Abs(dy));
            end = new Point(start.X + Math.Sign(dx) * side, start.Y + Math.Sign(dy) * side);
        }
        var rect = SelectionBounds(start, end, desktop.Size);
        if (rect.Width < 2 || rect.Height < 2)
        {
            selection = Rectangle.Empty;
            bar.Show();
            Invalidate();
            return;
        }
        Finish(rect);
        bar.Show();
    }

    CaptureWindow WindowAt(Point local)
    {
        var screenPoint = new Point(desktopBounds.Left + local.X, desktopBounds.Top + local.Y);
        return windows.Find(candidate => candidate.Bounds.Contains(screenPoint));
    }

    Rectangle VisibleBounds(CaptureWindow candidate)
    {
        if (candidate == null) return Rectangle.Empty;
        var bounds = Rectangle.Intersect(desktopBounds, candidate.Bounds);
        bounds.Offset(-desktopBounds.Left, -desktopBounds.Top);
        return bounds;
    }

    bool NeedsWindowRender(CaptureWindow candidate)
    {
        if (!desktopBounds.Contains(candidate.Bounds)) return true;
        foreach (var covering in windows)
        {
            if (covering == candidate) break;
            if (covering.Bounds.IntersectsWith(candidate.Bounds)) return true;
        }
        return false;
    }

    void Finish(Rectangle bounds, bool entireDesktop = false)
    {
        if (bounds.Width < 1 || bounds.Height < 1) return;
        selection = bounds;
        allScreens = entireDesktop;
        selectionPointer = Cursor.Position;
        DialogResult = DialogResult.OK;
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys key)
    {
        Keys bare = key & Keys.KeyCode;
        if (key == Keys.Escape)
        {
            if (dragging)
            {
                dragging = Capture = false;
                selection = Rectangle.Empty;
                bar.Show();
                Invalidate();
            }
            else DialogResult = DialogResult.Cancel;
            return true;
        }
        if (key == Keys.R || key == Keys.D1) { SetMode(false); return true; }
        if (key == Keys.W || key == Keys.D2) { SetMode(true); return true; }
        if (key == Keys.M) { showLoupe = !showLoupe; Invalidate(); return true; }
        if (key == Keys.F || key == Keys.D3)
        {
            Finish(new Rectangle(Point.Empty, desktop.Size), true);
            return true;
        }
        if (key == Keys.Enter)
        {
            if (window.Checked)
            {
                selectedWindow = WindowAt(pointerLocal);
                if (selectedWindow != null) Finish(VisibleBounds(selectedWindow));
            }
            else Finish(new Rectangle(Point.Empty, desktop.Size), true);
            return true;
        }
        if (bare == Keys.Left || bare == Keys.Right || bare == Keys.Up || bare == Keys.Down)
        {
            int step = (key & Keys.Shift) != 0 ? 10 : 1;
            int dx = bare == Keys.Left ? -step : bare == Keys.Right ? step : 0;
            int dy = bare == Keys.Up ? -step : bare == Keys.Down ? step : 0;
            Cursor.Position = new Point(Cursor.Position.X + dx, Cursor.Position.Y + dy);
            return true;
        }
        return base.ProcessCmdKey(ref msg, key);
    }

    internal static Rectangle WindowRenderCrop(Rectangle outer, Rectangle frame)
    {
        Rectangle area = Rectangle.Intersect(outer, frame);
        if (area.Width <= 0 || area.Height <= 0) return Rectangle.Empty;
        area.Offset(-outer.Left, -outer.Top);
        return area;
    }

    static Bitmap RenderWindow(IntPtr handle)
    {
        NativeRect rect;
        if (!IsWindowVisible(handle) || IsIconic(handle) || IsHungAppWindow(handle) ||
            !GetWindowRect(handle, out rect)) return null;
        var outer = Rectangle.FromLTRB(rect.Left, rect.Top, rect.Right, rect.Bottom);
        if (outer.Width <= 0 || outer.Height <= 0 || (long)outer.Width * outer.Height > 50000000) return null;
        if (DwmGetWindowAttribute(handle, 9, out rect, 16) != 0)
            rect = new NativeRect { Left = outer.Left, Top = outer.Top, Right = outer.Right, Bottom = outer.Bottom };
        var crop = WindowRenderCrop(outer, Rectangle.FromLTRB(rect.Left, rect.Top, rect.Right, rect.Bottom));
        if (crop.IsEmpty) return null;

        var marker = Color.FromArgb(239, 7, 173);
        using (var bitmap = new Bitmap(outer.Width, outer.Height, PixelFormat.Format24bppRgb))
        {
            using (var graphics = Graphics.FromImage(bitmap))
            {
                graphics.Clear(marker);
                IntPtr deviceContext = graphics.GetHdc();
                try { if (!PrintWindow(handle, deviceContext, 2)) return null; }
                finally { graphics.ReleaseHdc(deviceContext); }
            }

            int untouched = 0;
            for (int y = 1; y < 5; y++)
                for (int x = 1; x < 5; x++)
                    if (bitmap.GetPixel(crop.Left + x * crop.Width / 5, crop.Top + y * crop.Height / 5).ToArgb() == marker.ToArgb())
                        untouched++;
            return untouched >= 4 ? null : bitmap.Clone(crop, bitmap.PixelFormat);
        }
    }

    static async Task<Bitmap> TryRenderWindow(IntPtr handle)
    {
        if (pendingWindowRender != null && !pendingWindowRender.IsCompleted) return null;
        var render = Task.Run(() => RenderWindow(handle));
        pendingWindowRender = render;
        if (await Task.WhenAny(render, Task.Delay(750)) != render)
        {
            var cleanup = render.ContinueWith(task => {
                if (task.Status == TaskStatus.RanToCompletion && task.Result != null) task.Result.Dispose();
                if (task.IsFaulted) return task.Exception;
                return null;
            }, TaskScheduler.Default);
            return null;
        }
        try { return await render; }
        catch (ArgumentException) { return null; }
        catch (ExternalException) { return null; }
    }

    internal static async Task<CapturedScreenshot> SelectCapture(Action windowFallback)
    {
        Rectangle area = SystemInformation.VirtualScreen;
        Point cursorAtCapture = Cursor.Position;
        using (var desktop = new Bitmap(area.Width, area.Height, PixelFormat.Format24bppRgb))
        {
            using (var g = Graphics.FromImage(desktop))
                g.CopyFromScreen(area.Location, Point.Empty, area.Size, CopyPixelOperation.SourceCopy);
            Rectangle selection;
            CaptureWindow selected;
            bool renderWindow, allScreens;
            Point pointer;
            using (var overlay = new CaptureOverlay(desktop, area))
            {
                if (overlay.ShowDialog() != DialogResult.OK) return null;
                selection = overlay.selection;
                allScreens = overlay.allScreens;
                pointer = allScreens ? cursorAtCapture : overlay.selectionPointer;
                selected = overlay.selectedWindow;
                renderWindow = selected != null && overlay.NeedsWindowRender(selected);
            }
            if (renderWindow)
            {
                var image = await TryRenderWindow(selected.Handle);
                if (image != null) return new CapturedScreenshot(image, selected.Bounds, pointer, false);
                windowFallback();
            }
            Rectangle screenSelection = selection;
            screenSelection.Offset(area.Location);
            return new CapturedScreenshot(desktop.Clone(selection, desktop.PixelFormat), screenSelection, pointer, allScreens);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            badgeFont.Dispose();
            loupeFont.Dispose();
        }
        base.Dispose(disposing);
    }
}
