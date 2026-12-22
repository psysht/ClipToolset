using System;
using System.Drawing;
using System.Runtime.InteropServices;

internal sealed class ColorEmoji : IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    struct TargetProperties
    {
        public int Type, Format, AlphaMode;
        public float DpiX, DpiY;
        public int Usage, MinimumFeatureLevel;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct PixelRect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)]
    struct FloatRect { public float Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)]
    struct Rgba { public float R, G, B, A; }

    [DllImport("d2d1.dll")] static extern int D2D1CreateFactory(int type, ref Guid iid, IntPtr options, out IntPtr factory);
    [DllImport("dwrite.dll")] static extern int DWriteCreateFactory(int type, ref Guid iid, out IntPtr factory);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int CreateTarget(IntPtr self, ref TargetProperties properties, out IntPtr target);
    [UnmanagedFunctionPointer(CallingConvention.StdCall, CharSet = CharSet.Unicode)]
    delegate int CreateFormat(IntPtr self, string family, IntPtr collection, int weight, int style, int stretch, float size, string locale, out IntPtr format);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int CreateBrush(IntPtr self, ref Rgba color, IntPtr properties, out IntPtr brush);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int Bind(IntPtr self, IntPtr dc, ref PixelRect rect);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate void Begin(IntPtr self);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate int End(IntPtr self, IntPtr firstTag, IntPtr secondTag);
    [UnmanagedFunctionPointer(CallingConvention.StdCall, CharSet = CharSet.Unicode)]
    delegate void Draw(IntPtr self, string text, uint length, IntPtr format, ref FloatRect bounds, IntPtr brush, int options, int measuringMode);

    IntPtr target, format, brush;
    Bind bind;
    Begin begin;
    End end;
    Draw draw;
    float fontSize;
    string fontFamily;
    Color foreground;

    static T Method<T>(IntPtr instance, int slot) where T : class
    {
        IntPtr address = Marshal.ReadIntPtr(Marshal.ReadIntPtr(instance), slot * IntPtr.Size);
        return (T)(object)Marshal.GetDelegateForFunctionPointer(address, typeof(T));
    }

    void Initialize(float size, string family, Color ink)
    {
        Dispose();
        var drawing = new Guid("06152247-6f50-465a-9245-118bfd3b6007");
        var writing = new Guid("b859ee5a-d838-4b5b-a2e8-1adc7d93db48");
        IntPtr d2d = IntPtr.Zero, dwrite = IntPtr.Zero;
        try
        {
            Marshal.ThrowExceptionForHR(D2D1CreateFactory(0, ref drawing, IntPtr.Zero, out d2d));
            Marshal.ThrowExceptionForHR(DWriteCreateFactory(0, ref writing, out dwrite));
            var properties = new TargetProperties { Format = 87, AlphaMode = 3, DpiX = 96, DpiY = 96 };
            // Slots from ID2D1Factory, IDWriteFactory and ID2D1DCRenderTarget in the Windows SDK.
            Marshal.ThrowExceptionForHR(Method<CreateTarget>(d2d, 16)(d2d, ref properties, out target));
            Marshal.ThrowExceptionForHR(Method<CreateFormat>(dwrite, 15)(dwrite, family, IntPtr.Zero, 400, 0, 5, size, "en-us", out format));
            var color = new Rgba { R = ink.R / 255f, G = ink.G / 255f, B = ink.B / 255f, A = 1 };
            Marshal.ThrowExceptionForHR(Method<CreateBrush>(target, 8)(target, ref color, IntPtr.Zero, out brush));
            draw = Method<Draw>(target, 27);
            begin = Method<Begin>(target, 48);
            end = Method<End>(target, 49);
            bind = Method<Bind>(target, 57);
            fontSize = size;
            fontFamily = family;
            foreground = ink;
        }
        finally { Release(ref dwrite); Release(ref d2d); }
    }

    internal bool TryDraw(Graphics graphics, string symbol, Rectangle area)
    {
        return TryDrawText(graphics, symbol, area, Math.Min(area.Width - 2, area.Height - 5), "Segoe UI Emoji", UiTheme.Ink);
    }

    internal static bool MayContainEmoji(string text)
    {
        if (string.IsNullOrEmpty(text)) return false;
        foreach (char character in text)
            if ((character >= '\ud83c' && character <= '\ud83e') ||
                (character >= '\u2600' && character <= '\u27bf') || character == '\ufe0f' || character == '\u20e3')
                return true;
        return false;
    }

    internal bool TryDrawText(Graphics graphics, string text, Rectangle area, float size, string family, Color ink)
    {
        try
        {
            if (size <= 0 || area.Width <= 0 || area.Height <= 0) return false;
            if (target == IntPtr.Zero || size != fontSize || family != fontFamily || ink != foreground)
                Initialize(size, family, ink);
            IntPtr dc = graphics.GetHdc();
            try
            {
                var clip = new PixelRect { Left = area.Left, Top = area.Top, Right = area.Right, Bottom = area.Bottom };
                Marshal.ThrowExceptionForHR(bind(target, dc, ref clip));
                var layout = new FloatRect { Right = area.Width, Bottom = area.Height };
                begin(target);
                const int clipToBounds = 2, enableColorFont = 4;
                draw(target, text, (uint)text.Length, format, ref layout, brush, clipToBounds | enableColorFont, 0);
                Marshal.ThrowExceptionForHR(end(target, IntPtr.Zero, IntPtr.Zero));
                return true;
            }
            finally { graphics.ReleaseHdc(dc); }
        }
        catch (ExternalException) { Dispose(); return false; }
    }

    static void Release(ref IntPtr pointer)
    {
        if (pointer == IntPtr.Zero) return;
        Marshal.Release(pointer);
        pointer = IntPtr.Zero;
    }

    public void Dispose()
    {
        Release(ref brush);
        Release(ref format);
        Release(ref target);
    }
}
