using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

internal static class PanelPlacement
{
    [StructLayout(LayoutKind.Sequential)]
    struct GuiThreadInfo
    {
        public int Size, Flags;
        public IntPtr Active, Focus, Capture, MenuOwner, MoveSize, Caret;
        public int Left, Top, Right, Bottom;
    }

    [DllImport("user32")] static extern uint GetWindowThreadProcessId(IntPtr window, IntPtr processId);
    [DllImport("user32")] static extern bool GetGUIThreadInfo(uint threadId, ref GuiThreadInfo info);
    [DllImport("user32")] static extern bool ClientToScreen(IntPtr window, ref Point point);
    [DllImport("user32")] static extern IntPtr GetWindowDpiAwarenessContext(IntPtr window);
    [DllImport("user32")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
    [DllImport("user32")] static extern bool LogicalToPhysicalPointForPerMonitorDPI(IntPtr window, ref Point point);

    internal static Point Anchor(bool atCaret, IntPtr previous, Point mouse)
    {
        if (!atCaret || previous == IntPtr.Zero) return mouse;
        uint thread = GetWindowThreadProcessId(previous, IntPtr.Zero);
        var info = new GuiThreadInfo { Size = Marshal.SizeOf(typeof(GuiThreadInfo)) };
        if (thread == 0 || !GetGUIThreadInfo(thread, ref info) || info.Caret == IntPtr.Zero || info.Bottom <= info.Top)
            return mouse;

        Point point = new Point(info.Left, info.Bottom - 1);
        // rcCaret is expressed in the caret owner's logical coordinate system.
        IntPtr oldContext = IntPtr.Zero;
        try
        {
            oldContext = SetThreadDpiAwarenessContext(GetWindowDpiAwarenessContext(info.Caret));
            if (oldContext == IntPtr.Zero || !ClientToScreen(info.Caret, ref point) ||
                !LogicalToPhysicalPointForPerMonitorDPI(info.Caret, ref point)) return mouse;
        }
        catch (EntryPointNotFoundException) { return mouse; }
        finally { if (oldContext != IntPtr.Zero) SetThreadDpiAwarenessContext(oldContext); }
        return Screen.FromPoint(point).Bounds.Contains(point) ? point : mouse;
    }

    internal static Screen ScreenshotScreen(CapturedScreenshot screenshot)
    {
        var pointerScreen = Screen.FromPoint(screenshot.Pointer);
        if (screenshot.AllScreens) return pointerScreen;
        Screen[] screens = Screen.AllScreens;
        var bounds = Array.ConvertAll(screens, screen => screen.Bounds);
        int index = MonitorWithMostOverlap(screenshot.Bounds, bounds, screenshot.Pointer);
        return index >= 0 ? screens[index] : pointerScreen;
    }

    internal static int MonitorWithMostOverlap(Rectangle selection, Rectangle[] monitors, Point pointer)
    {
        long largest = 0;
        int best = -1;
        for (int i = 0; i < monitors.Length; i++)
        {
            Rectangle overlap = Rectangle.Intersect(selection, monitors[i]);
            long area = (long)overlap.Width * overlap.Height;
            if (area > largest || (area == largest && area > 0 && monitors[i].Contains(pointer)))
            {
                best = i;
                largest = area;
            }
        }
        return best;
    }

    internal static Rectangle Center(Rectangle area, Size requested)
    {
        int width = Math.Min(requested.Width, area.Width);
        int height = Math.Min(requested.Height, area.Height);
        return new Rectangle(area.Left + (area.Width - width) / 2, area.Top + (area.Height - height) / 2, width, height);
    }
    internal static Rectangle Fit(Point anchor, Rectangle area, Size requested)
    {
        int w = Math.Min(requested.Width, area.Width), h = Math.Min(requested.Height, area.Height);
        return new Rectangle(Math.Max(area.Left, Math.Min(anchor.X, area.Right - w)),
            Math.Max(area.Top, Math.Min(anchor.Y + 1, area.Bottom - h)), w, h);
    }
}
