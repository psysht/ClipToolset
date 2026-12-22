using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

internal static class CaptureTimer
{
    internal static void AddDelays(ToolStripItemCollection items, Action<int> start)
    {
        foreach (int seconds in new[] { 3, 5, 10 })
        {
            int delay = seconds;
            items.Add("Через " + seconds + " с", null, delegate { start(delay); });
        }
    }

    internal static ToolStripDropDownButton Button(Action<int> start)
    {
        var button = new ToolStripDropDownButton("Снять экран", UiIcons.Get("region")) {
            ToolTipText = "Снять сразу или дать время раскрыть меню. Во время отсчёта виден индикатор таймера."
        };
        button.DropDownItems.Add("Сразу", null, delegate { start(0); });
        AddDelays(button.DropDownItems, start);
        return button;
    }

    internal static async Task WaitAsync(int seconds, Action<int> tick, CancellationToken token, string cancelHint = null)
    {
        if (seconds == 0)
        {
            await Task.Delay(150, token);
            return;
        }

        using (var banner = new CountdownBanner(cancelHint))
        {
            banner.Show();
            try
            {
                for (int remaining = seconds; remaining > 0; remaining--)
                {
                    token.ThrowIfCancellationRequested();
                    if (tick != null) tick(remaining);
                    banner.UpdateRemaining(remaining);
                    await Task.Delay(1000, token);
                }
            }
            finally
            {
                banner.Hide();
            }
        }
        // Let DWM finish hiding the countdown banner before capturing desktop pixels.
        await Task.Delay(120, token);
    }

    sealed class CountdownBanner : Form
    {
        int remaining;
        readonly string hint;
        readonly Font mainFont = new Font("Segoe UI Semibold", 10.5f);
        readonly Font subFont = new Font("Segoe UI", 8.25f);

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                // WS_EX_TOPMOST (0x8) | WS_EX_TRANSPARENT (0x20) | WS_EX_TOOLWINDOW (0x80) | WS_EX_NOACTIVATE (0x08000000)
                cp.ExStyle |= 0x00000008 | 0x00000020 | 0x00000080 | 0x08000000;
                return cp;
            }
        }

        internal CountdownBanner(string cancelShortcut)
        {
            hint = string.IsNullOrEmpty(cancelShortcut)
                ? "Отмена — через иконку в трее"
                : cancelShortcut + " — отменить таймер";
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            DoubleBuffered = true;
            BackColor = Color.FromArgb(28, 30, 35);
            ForeColor = Color.White;
            Opacity = 0.92;
            Size = new Size(276, 56);
            var area = Screen.FromPoint(Cursor.Position).WorkingArea;
            Location = new Point(area.Right - Width - 18, area.Top + 18);
            UiTheme.ApplyDwm(this, true);
        }

        internal void UpdateRemaining(int seconds)
        {
            remaining = seconds;
            Invalidate();
            Update();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            var rect = new Rectangle(0, 0, Width - 1, Height - 1);
            using (var bg = new SolidBrush(Color.FromArgb(28, 30, 35)))
                e.Graphics.FillRectangle(bg, ClientRectangle);
            using (var border = new Pen(Color.FromArgb(76, 194, 255), 1.5f))
                e.Graphics.DrawRectangle(border, rect);

            var badge = new Rectangle(12, 12, 32, 32);
            using (var accent = new SolidBrush(Color.FromArgb(0, 114, 206)))
                e.Graphics.FillEllipse(accent, badge);
            TextRenderer.DrawText(e.Graphics, remaining.ToString(), mainFont, badge, Color.White,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);

            TextRenderer.DrawText(e.Graphics, "Снимок через " + remaining + " с", mainFont,
                new Rectangle(54, 8, Width - 62, 22), Color.White,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            TextRenderer.DrawText(e.Graphics, hint, subFont,
                new Rectangle(54, 29, Width - 62, 18), Color.FromArgb(190, 196, 206),
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                mainFont.Dispose();
                subFont.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
