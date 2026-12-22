using System;
using System.Drawing;
using System.Windows.Forms;

internal static class ImageZoom
{
    static readonly int[] Percentages = { 10, 25, 33, 50, 75, 100, 150, 200, 300, 400 };
    internal const int ActualSizeIndex = 5;
    internal static readonly int FitIndex = Percentages.Length;

    internal static ToolStripComboBox AddControl(ToolStrip strip, bool fitInitially = false)
    {
        strip.Items.Add(new ToolStripLabel("Масштаб"));
        var zoom = new ToolStripComboBox {
            DropDownStyle = ComboBoxStyle.DropDownList, AutoSize = false, Width = fitInitially ? 136 : 75,
            AccessibleName = "Масштаб снимка", ToolTipText = "Изменить масштаб просмотра (Ctrl + колесо мыши, Ctrl+0 — вписать)."
        };
        zoom.ComboBox.BackColor = UiTheme.Surface;
        zoom.ComboBox.ForeColor = UiTheme.Ink;
        foreach (int percent in Percentages) zoom.Items.Add(percent + "%");
        if (fitInitially) zoom.Items.Add("Вписать в окно");
        zoom.SelectedIndex = fitInitially ? FitIndex : ActualSizeIndex;
        strip.Items.Add(zoom);
        return zoom;
    }

    internal static Size ScaledSize(Size original, int index)
    {
        double factor = Percentages[index] / 100.0;
        return new Size(Math.Max(1, (int)Math.Round(original.Width * factor)),
            Math.Max(1, (int)Math.Round(original.Height * factor)));
    }

    internal static Size FitSize(Size original, Size available)
    {
        if (available.Width <= 0 || available.Height <= 0 || original.Width <= 0 || original.Height <= 0)
            return Size.Empty;
        if (original.Width <= available.Width && original.Height <= available.Height) return original;
        if ((long)available.Width * original.Height <= (long)available.Height * original.Width)
            return new Size(available.Width, Math.Max(1, (int)((long)original.Height * available.Width / original.Width)));
        return new Size(Math.Max(1, (int)((long)original.Width * available.Height / original.Height)), available.Height);
    }

    internal static int StepIndex(int index, Size original, Size displayed, bool larger)
    {
        if (original.Width <= 0 || original.Height <= 0) return index;
        if (index != FitIndex) return Math.Max(0, Math.Min(FitIndex - 1, index + (larger ? 1 : -1)));
        double percent = Math.Max((double)displayed.Width / original.Width,
            (double)displayed.Height / original.Height) * 100;
        if (larger)
        {
            int higher = Array.FindIndex(Percentages, p => p > percent + 0.1);
            return higher < 0 ? FitIndex - 1 : higher;
        }
        int lower = Array.FindLastIndex(Percentages, p => p < percent - 0.1);
        return lower < 0 ? 0 : lower;
    }

    internal static void Resize(Panel scroll, Control canvas, Size displaySize, PointF? center = null)
    {
        Size previous = canvas.ClientSize;
        Size viewport = scroll.ClientSize;
        Point offset = scroll.AutoScrollPosition;
        double x = center.HasValue ? center.Value.X : previous.Width == 0 ? 0.5 : (viewport.Width / 2.0 - offset.X) / previous.Width;
        double y = center.HasValue ? center.Value.Y : previous.Height == 0 ? 0.5 : (viewport.Height / 2.0 - offset.Y) / previous.Height;
        canvas.ClientSize = displaySize;
        scroll.AutoScrollPosition = new Point(
            Math.Max(0, (int)Math.Round(x * displaySize.Width - viewport.Width / 2.0)),
            Math.Max(0, (int)Math.Round(y * displaySize.Height - viewport.Height / 2.0)));
        canvas.Invalidate();
    }

    internal static void ZoomTowardPoint(Panel scroll, Control canvas, Size newSize, Point canvasPoint)
    {
        Size oldSize = canvas.ClientSize;
        if (oldSize.Width <= 0 || oldSize.Height <= 0)
        {
            Resize(scroll, canvas, newSize, new PointF(0.5f, 0.5f));
            return;
        }
        Point offset = scroll.AutoScrollPosition;
        // Current position of canvasPoint inside the scroll viewport
        int viewX = canvasPoint.X + canvas.Left + offset.X;
        int viewY = canvasPoint.Y + canvas.Top + offset.Y;
        // When switching out of Fit mode, canvas.Location becomes (0,0)
        if (canvas.Left != 0 || canvas.Top != 0)
        {
            viewX = canvasPoint.X + canvas.Left;
            viewY = canvasPoint.Y + canvas.Top;
        }
        double ratioX = (double)canvasPoint.X / oldSize.Width;
        double ratioY = (double)canvasPoint.Y / oldSize.Height;
        canvas.Location = Point.Empty;
        canvas.ClientSize = newSize;
        scroll.AutoScrollPosition = new Point(
            Math.Max(0, (int)Math.Round(ratioX * newSize.Width - viewX)),
            Math.Max(0, (int)Math.Round(ratioY * newSize.Height - viewY)));
        canvas.Invalidate();
    }

    internal static Rectangle MapRectangle(Rectangle area, Size from, Size to)
    {
        if (area.Width <= 0 || area.Height <= 0 || from.Width <= 0 || from.Height <= 0)
            return Rectangle.Empty;
        area = Rectangle.Intersect(area, new Rectangle(Point.Empty, from));
        if (area.Width <= 0 || area.Height <= 0) return Rectangle.Empty;
        return Rectangle.FromLTRB(
            (int)((long)area.Left * to.Width / from.Width),
            (int)((long)area.Top * to.Height / from.Height),
            (int)(((long)area.Right * to.Width + from.Width - 1) / from.Width),
            (int)(((long)area.Bottom * to.Height + from.Height - 1) / from.Height));
    }

    internal static Point ToSourcePoint(Point local, Size display, Rectangle source)
    {
        if (display.Width <= 0 || display.Height <= 0) return source.Location;
        int x = Math.Max(0, Math.Min(local.X, display.Width - 1));
        int y = Math.Max(0, Math.Min(local.Y, display.Height - 1));
        return new Point(source.X + (int)((long)x * source.Width / display.Width),
            source.Y + (int)((long)y * source.Height / display.Height));
    }
}
