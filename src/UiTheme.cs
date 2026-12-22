using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

internal static class UiTheme
{
    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    [DllImport("user32.dll")]
    static extern uint GetDpiForWindow(IntPtr hwnd);

    static string mode = "system";

    internal static string Mode
    {
        get { return mode; }
    }

    internal static void SetMode(string nextMode)
    {
        if (string.Equals(nextMode, "light", StringComparison.OrdinalIgnoreCase)) mode = "light";
        else if (string.Equals(nextMode, "dark", StringComparison.OrdinalIgnoreCase)) mode = "dark";
        else mode = "system";
    }

    internal static bool IsDark
    {
        get
        {
            if (SystemInformation.HighContrast) return false;
            if (mode == "dark") return true;
            if (mode == "light") return false;
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                {
                    if (key != null)
                    {
                        object val = key.GetValue("AppsUseLightTheme");
                        if (val is int) return ((int)val) == 0;
                    }
                }
            }
            catch { }
            return false;
        }
    }

    static Color Tone(Color light, Color dark, Color accessible)
    {
        if (SystemInformation.HighContrast) return accessible;
        return IsDark ? dark : light;
    }

    internal static Color Canvas
    {
        get { return Tone(Color.FromArgb(243, 244, 246), Color.FromArgb(26, 27, 30), SystemColors.AppWorkspace); }
    }

    internal static Color Surface
    {
        get { return Tone(Color.White, Color.FromArgb(37, 39, 44), SystemColors.Window); }
    }

    internal static Color SurfaceHover
    {
        get { return Tone(Color.FromArgb(247, 249, 252), Color.FromArgb(48, 51, 58), SystemColors.Window); }
    }

    internal static Color SubtleFill
    {
        get { return Tone(Color.FromArgb(234, 237, 242), Color.FromArgb(55, 58, 66), SystemColors.Control); }
    }

    internal static Color Ink
    {
        get { return Tone(Color.FromArgb(28, 30, 33), Color.FromArgb(240, 242, 245), SystemColors.WindowText); }
    }

    internal static Color Muted
    {
        get { return Tone(Color.FromArgb(104, 110, 118), Color.FromArgb(158, 164, 174), SystemColors.GrayText); }
    }

    internal static Color Accent
    {
        get { return Tone(Color.FromArgb(0, 103, 192), Color.FromArgb(76, 194, 255), SystemColors.Highlight); }
    }

    internal static Color AccentFill
    {
        get { return Tone(Color.FromArgb(0, 103, 192), Color.FromArgb(0, 114, 206), SystemColors.Highlight); }
    }

    internal static Color Selection
    {
        get { return Tone(Color.FromArgb(230, 240, 252), Color.FromArgb(44, 62, 84), SystemColors.Highlight); }
    }

    internal static Color Border
    {
        get { return Tone(Color.FromArgb(212, 216, 222), Color.FromArgb(64, 68, 76), SystemColors.WindowFrame); }
    }

    internal static readonly Font Body = new Font("Segoe UI", 9.5f);
    internal static readonly Font Small = new Font("Segoe UI", 8.25f);
    internal static readonly Font SmallBold = new Font("Segoe UI Semibold", 8.25f);

    internal static int Dpi(Control control)
    {
        if (control != null && control.IsHandleCreated)
        {
            try
            {
                uint dpi = GetDpiForWindow(control.Handle);
                if (dpi >= 72) return (int)dpi;
            }
            catch { }
        }
        using (var g = Graphics.FromHwnd(IntPtr.Zero))
            return Math.Max(96, (int)Math.Round(g.DpiX));
    }

    internal static int Scale(Control control, int logical)
    {
        return (int)Math.Round(logical * Dpi(control) / 96.0);
    }

    internal static void ApplyDwm(Form form, bool roundCorners = false)
    {
        if (form == null || !form.IsHandleCreated || SystemInformation.HighContrast) return;
        try
        {
            int dark = IsDark ? 1 : 0;
            if (DwmSetWindowAttribute(form.Handle, 20, ref dark, 4) != 0)
                DwmSetWindowAttribute(form.Handle, 19, ref dark, 4);
            if (roundCorners)
            {
                int round = 2; // DWMWCP_ROUND
                DwmSetWindowAttribute(form.Handle, 33, ref round, 4);
            }
        }
        catch { }
    }

    internal static void Window(Form form, bool roundCorners = false)
    {
        form.Font = Body;
        form.BackColor = Surface;
        form.ForeColor = Ink;
        form.HandleCreated += delegate { ApplyDwm(form, roundCorners); };
        if (form.IsHandleCreated) ApplyDwm(form, roundCorners);
    }

    internal static ToolStrip Toolbar(ToolStrip strip = null)
    {
        if (strip == null) strip = new ToolStrip();
        strip.Font = Body;
        strip.GripStyle = ToolStripGripStyle.Hidden;
        strip.Renderer = StripRenderer;
        strip.BackColor = Surface;
        strip.ForeColor = Ink;
        strip.Padding = new Padding(6, 4, 6, 4);
        return strip;
    }

    internal static ToolStripRenderer StripRenderer
    {
        get
        {
            return SystemInformation.HighContrast
                ? (ToolStripRenderer)new ToolStripSystemRenderer()
                : new ThemedStripRenderer();
        }
    }

    sealed class ThemedStripRenderer : ToolStripProfessionalRenderer
    {
        internal ThemedStripRenderer() : base(new DynamicStripColors())
        {
            RoundedEdges = false;
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = e.Item.Enabled ? Ink : Muted;
            base.OnRenderItemText(e);
        }

        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
        {
            e.ArrowColor = e.Item.Enabled ? Ink : Muted;
            base.OnRenderArrow(e);
        }
    }

    sealed class DynamicStripColors : ProfessionalColorTable
    {
        public override Color ButtonSelectedHighlight { get { return SurfaceHover; } }
        public override Color ButtonSelectedGradientBegin { get { return SurfaceHover; } }
        public override Color ButtonSelectedGradientMiddle { get { return SurfaceHover; } }
        public override Color ButtonSelectedGradientEnd { get { return SurfaceHover; } }
        public override Color ButtonSelectedBorder { get { return Border; } }
        public override Color ButtonCheckedHighlight { get { return Selection; } }
        public override Color ButtonCheckedGradientBegin { get { return Selection; } }
        public override Color ButtonCheckedGradientMiddle { get { return Selection; } }
        public override Color ButtonCheckedGradientEnd { get { return Selection; } }
        public override Color ButtonPressedGradientBegin { get { return Selection; } }
        public override Color ButtonPressedGradientMiddle { get { return Selection; } }
        public override Color ButtonPressedGradientEnd { get { return Selection; } }
        public override Color ButtonPressedBorder { get { return Accent; } }
        public override Color CheckBackground { get { return Selection; } }
        public override Color CheckSelectedBackground { get { return Selection; } }
        public override Color CheckPressedBackground { get { return Selection; } }
        public override Color MenuItemSelected { get { return Selection; } }
        public override Color MenuItemSelectedGradientBegin { get { return Selection; } }
        public override Color MenuItemSelectedGradientEnd { get { return Selection; } }
        public override Color MenuItemBorder { get { return Border; } }
        public override Color MenuItemPressedGradientBegin { get { return SurfaceHover; } }
        public override Color MenuItemPressedGradientMiddle { get { return SurfaceHover; } }
        public override Color MenuItemPressedGradientEnd { get { return SurfaceHover; } }
        public override Color MenuBorder { get { return Border; } }
        public override Color ToolStripBorder { get { return Border; } }
        public override Color ToolStripDropDownBackground { get { return Surface; } }
        public override Color ToolStripGradientBegin { get { return Surface; } }
        public override Color ToolStripGradientMiddle { get { return Surface; } }
        public override Color ToolStripGradientEnd { get { return Surface; } }
        public override Color ImageMarginGradientBegin { get { return Canvas; } }
        public override Color ImageMarginGradientMiddle { get { return Canvas; } }
        public override Color ImageMarginGradientEnd { get { return Canvas; } }
        public override Color SeparatorDark { get { return Border; } }
        public override Color SeparatorLight { get { return Surface; } }
    }

    internal static void DrawSelection(Graphics graphics, Rectangle bounds)
    {
        graphics.DrawRectangle(Pens.White, bounds);
        using (var edge = new Pen(Color.FromArgb(40, 40, 40)) { DashStyle = DashStyle.Dash })
            graphics.DrawRectangle(edge, bounds);
    }

    internal static void Footer(Label label)
    {
        label.BackColor = Surface;
        label.ForeColor = Muted;
        label.Padding = new Padding(10, 0, 6, 0);
        label.TextAlign = ContentAlignment.MiddleLeft;
    }

    internal static void ActionButton(Button button)
    {
        button.FlatStyle = FlatStyle.Flat;
        button.FlatAppearance.BorderSize = 0;
        button.BackColor = AccentFill;
        button.ForeColor = SystemInformation.HighContrast ? SystemColors.HighlightText : Color.White;
        button.Height = 32;
    }

    internal static void SecondaryButton(Button button)
    {
        button.FlatStyle = FlatStyle.Flat;
        button.FlatAppearance.BorderSize = 1;
        button.FlatAppearance.BorderColor = Border;
        button.BackColor = Surface;
        button.ForeColor = Ink;
        button.FlatAppearance.MouseOverBackColor = SurfaceHover;
        button.FlatAppearance.MouseDownBackColor = Selection;
        button.Height = 32;
    }
}
