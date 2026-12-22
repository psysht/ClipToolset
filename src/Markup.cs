using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;

internal enum MarkTool { Select, Arrow, Step, Pen, Frame, Highlight, Text, Blur, Erase, Crop }

internal sealed class Mark
{
    internal MarkTool Tool;
    internal Color Color;
    internal int Width, FontSize, Number;
    internal bool TextBackground;
    internal string Text;
    internal readonly List<Point> Points = new List<Point>();
    Point First { get { return Points[0]; } }
    Point Last { get { return Points[Points.Count - 1]; } }

    internal Rectangle Bounds
    {
        get
        {
            return Rectangle.FromLTRB(
                Math.Min(First.X, Last.X), Math.Min(First.Y, Last.Y),
                Math.Max(First.X, Last.X), Math.Max(First.Y, Last.Y));
        }
    }

    internal Rectangle VisualBounds()
    {
        if (Points.Count == 0) return Rectangle.Empty;
        if (Tool == MarkTool.Blur || Tool == MarkTool.Frame || Tool == MarkTool.Crop)
            return Rectangle.Inflate(Bounds, Width + 2, Width + 2);
        if (Tool == MarkTool.Text)
        {
            RectangleF pill = TextPillBounds();
            return Rectangle.Round(TextBackground ? pill : RectangleF.Inflate(pill, -2, -2));
        }
        using (var path = Shape())
        {
            if (Tool == MarkTool.Step)
                return Rectangle.Round(path.GetBounds());
            using (var pen = Stroke())
                return Rectangle.Round(path.GetBounds(null, pen));
        }
    }

    RectangleF TextPillBounds()
    {
        using (var path = Shape())
        {
            RectangleF raw = path.GetBounds();
            if (raw.Width <= 0 || raw.Height <= 0)
                raw = new RectangleF(First.X, First.Y, Math.Max(12, FontSize), Math.Max(12, FontSize));
            float padX = Math.Max(6f, FontSize * 0.42f);
            float padY = Math.Max(4f, FontSize * 0.25f);
            return RectangleF.Inflate(raw, padX, padY);
        }
    }

    internal Point[] GetHandles()
    {
        if (Points.Count < 2) return new Point[0];
        if (Tool == MarkTool.Arrow)
            return new[] { First, Last };
        if (Tool == MarkTool.Frame || Tool == MarkTool.Blur)
        {
            Rectangle b = Bounds;
            return new[] {
                new Point(b.Left, b.Top),
                new Point(b.Right, b.Top),
                new Point(b.Right, b.Bottom),
                new Point(b.Left, b.Bottom)
            };
        }
        return new Point[0];
    }

    internal int HitHandle(Point point, int tolerance)
    {
        Point[] handles = GetHandles();
        int limitSq = tolerance * tolerance;
        for (int i = 0; i < handles.Length; i++)
        {
            long dx = point.X - handles[i].X;
            long dy = point.Y - handles[i].Y;
            if (dx * dx + dy * dy <= limitSq) return i;
        }
        return -1;
    }

    internal void ApplyHandleDrag(int handleIndex, Point[] initialPoints, Point target, bool constrainSquare)
    {
        if (initialPoints == null || initialPoints.Length < 2) return;
        if (Tool == MarkTool.Arrow)
        {
            Points.Clear();
            if (handleIndex == 0)
            {
                Points.Add(target);
                Points.Add(initialPoints[initialPoints.Length - 1]);
            }
            else
            {
                Points.Add(initialPoints[0]);
                Points.Add(target);
            }
            return;
        }
        if (Tool == MarkTool.Frame || Tool == MarkTool.Blur)
        {
            int left = Math.Min(initialPoints[0].X, initialPoints[initialPoints.Length - 1].X);
            int top = Math.Min(initialPoints[0].Y, initialPoints[initialPoints.Length - 1].Y);
            int right = Math.Max(initialPoints[0].X, initialPoints[initialPoints.Length - 1].X);
            int bottom = Math.Max(initialPoints[0].Y, initialPoints[initialPoints.Length - 1].Y);

            Point anchor;
            switch (handleIndex)
            {
                case 0: anchor = new Point(right, bottom); break;
                case 1: anchor = new Point(left, bottom); break;
                case 2: anchor = new Point(left, top); break;
                default: anchor = new Point(right, top); break;
            }
            Point moving = target;
            if (constrainSquare)
            {
                int dx = moving.X - anchor.X;
                int dy = moving.Y - anchor.Y;
                int side = Math.Min(Math.Abs(dx), Math.Abs(dy));
                moving = new Point(anchor.X + Math.Sign(dx) * side, anchor.Y + Math.Sign(dy) * side);
            }
            Points.Clear();
            Points.Add(anchor);
            Points.Add(moving);
        }
    }

    internal void Offset(int dx, int dy)
    {
        for (int i = 0; i < Points.Count; i++)
            Points[i] = new Point(Points[i].X + dx, Points[i].Y + dy);
    }

    GraphicsPath Shape()
    {
        var path = new GraphicsPath();
        switch (Tool)
        {
            case MarkTool.Step:
                int radius = Math.Max(13, Number.ToString().Length * 6 + 4);
                path.AddEllipse(First.X - radius, First.Y - radius, radius * 2, radius * 2);
                break;
            case MarkTool.Text:
                path.AddString(Text ?? "", SystemFonts.MessageBoxFont.FontFamily, (int)FontStyle.Regular,
                    FontSize, First, StringFormat.GenericTypographic);
                break;
            case MarkTool.Frame:
            case MarkTool.Blur:
                path.AddRectangle(Bounds);
                break;
            default:
                if (Points.Count > 1) path.AddLines(Points.ToArray());
                break;
        }
        return path;
    }

    Pen Stroke()
    {
        var pen = new Pen(Tool == MarkTool.Highlight ? Color.FromArgb(86, Color) : Color,
            Tool == MarkTool.Highlight ? Width + 12 : Math.Max(1, Width));
        pen.StartCap = pen.EndCap = LineCap.Round;
        pen.LineJoin = LineJoin.Round;
        if (Tool == MarkTool.Arrow)
        {
            using (var cap = new AdjustableArrowCap(4, 5, true)) pen.CustomEndCap = cap;
        }
        return pen;
    }

    static bool IsLightColor(Color c)
    {
        return (c.R * 299 + c.G * 587 + c.B * 114) / 1000 >= 165;
    }

    static GraphicsPath RoundedPill(RectangleF rect, float radius)
    {
        var path = new GraphicsPath();
        float d = Math.Min(radius * 2f, Math.Min(rect.Width, rect.Height));
        if (d <= 1f) { path.AddRectangle(rect); return path; }
        path.AddArc(rect.Left, rect.Top, d, d, 180, 90);
        path.AddArc(rect.Right - d, rect.Top, d, d, 270, 90);
        path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
        path.AddArc(rect.Left, rect.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    internal void Draw(Graphics g, Bitmap sourceImage)
    {
        if (Points.Count == 0) return;
        if (Tool == MarkTool.Blur)
        {
            DrawPixelated(g, sourceImage, Bounds, Math.Max(6, Width * 3));
            return;
        }
        using (var path = Shape())
        {
            if (Tool == MarkTool.Text)
            {
                bool lightFill = IsLightColor(Color);
                if (TextBackground)
                {
                    RectangleF pillRect = TextPillBounds();
                    using (var pill = RoundedPill(pillRect, Math.Max(4f, FontSize * 0.28f)))
                    using (var bg = new SolidBrush(Color.FromArgb(242, Color)))
                    using (var border = new Pen(lightFill ? Color.FromArgb(110, 0, 0, 0) : Color.FromArgb(110, 255, 255, 255), 1f))
                    using (var fg = new SolidBrush(lightFill ? Color.FromArgb(22, 24, 28) : Color.White))
                    {
                        g.FillPath(bg, pill);
                        g.DrawPath(border, pill);
                        g.FillPath(fg, path);
                    }
                }
                else
                {
                    Color haloColor = lightFill ? Color.FromArgb(170, 20, 20, 20) : Color.FromArgb(185, 255, 255, 255);
                    using (var halo = new Pen(haloColor, Math.Max(2f, FontSize * 0.11f)) { LineJoin = LineJoin.Round })
                    using (var brush = new SolidBrush(Color))
                    {
                        g.DrawPath(halo, path);
                        g.FillPath(brush, path);
                    }
                }
                return;
            }

            if (Tool == MarkTool.Step)
            {
                bool lightStep = IsLightColor(Color);
                using (var brush = new SolidBrush(Color))
                using (var ring = new Pen(lightStep ? Color.FromArgb(120, 0, 0, 0) : Color.White, 1.5f))
                using (var textBrush = new SolidBrush(lightStep ? Color.FromArgb(22, 24, 28) : Color.White))
                using (var font = new Font(SystemFonts.MessageBoxFont.FontFamily, 16, FontStyle.Bold, GraphicsUnit.Pixel))
                using (var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                {
                    g.FillPath(brush, path);
                    g.DrawPath(ring, path);
                    g.DrawString(Number.ToString(), font, textBrush, new PointF(First.X, First.Y), format);
                }
                return;
            }

            using (var pen = Stroke())
            {
                if ((Tool == MarkTool.Pen || Tool == MarkTool.Highlight) && Points.Count == 1)
                    using (var dot = new SolidBrush(pen.Color))
                        g.FillEllipse(dot, First.X - pen.Width / 2, First.Y - pen.Width / 2, pen.Width, pen.Width);
                else if (path.PointCount > 0) g.DrawPath(pen, path);
            }
        }
    }

    static void DrawPixelated(Graphics g, Bitmap source, Rectangle bounds, int cellSize)
    {
        if (source == null || bounds.Width <= 0 || bounds.Height <= 0) return;
        var area = Rectangle.Intersect(bounds, new Rectangle(Point.Empty, source.Size));
        if (area.Width <= 0 || area.Height <= 0) return;

        int smallW = Math.Max(1, (area.Width + cellSize - 1) / cellSize);
        int smallH = Math.Max(1, (area.Height + cellSize - 1) / cellSize);
        using (var mosaic = new Bitmap(smallW, smallH, PixelFormat.Format32bppArgb))
        {
            using (var mg = Graphics.FromImage(mosaic))
            {
                mg.InterpolationMode = InterpolationMode.Bilinear;
                mg.PixelOffsetMode = PixelOffsetMode.Half;
                using (var attr = new ImageAttributes())
                {
                    attr.SetWrapMode(WrapMode.TileFlipXY);
                    mg.DrawImage(source, new Rectangle(0, 0, smallW, smallH),
                        area.X, area.Y, area.Width, area.Height, GraphicsUnit.Pixel, attr);
                }
            }
            var oldInterp = g.InterpolationMode;
            var oldOffset = g.PixelOffsetMode;
            var oldSmooth = g.SmoothingMode;
            try
            {
                g.SmoothingMode = SmoothingMode.None;
                g.InterpolationMode = InterpolationMode.NearestNeighbor;
                g.PixelOffsetMode = PixelOffsetMode.Half;
                g.DrawImage(mosaic, area, new Rectangle(0, 0, smallW, smallH), GraphicsUnit.Pixel);
            }
            finally
            {
                g.InterpolationMode = oldInterp;
                g.PixelOffsetMode = oldOffset;
                g.SmoothingMode = oldSmooth;
            }
        }
    }

    internal bool Hit(Point point)
    {
        if (Points.Count == 0) return false;
        if (Tool == MarkTool.Blur)
            return Rectangle.Inflate(Bounds, 3, 3).Contains(point);
        if (Tool == MarkTool.Text)
            return RectangleF.Inflate(TextPillBounds(), 2, 2).Contains(point);
        using (var path = Shape())
        using (var pen = Stroke())
        {
            if (Tool == MarkTool.Step)
                return path.IsVisible(point) || Rectangle.Inflate(Rectangle.Round(path.GetBounds()), 4, 4).Contains(point);
            pen.Width += 6;
            if (Points.Count == 1)
                return Math.Abs(First.X - point.X) <= pen.Width / 2 && Math.Abs(First.Y - point.Y) <= pen.Width / 2;
            return path.PointCount > 0 && path.IsOutlineVisible(point, pen);
        }
    }
}

internal sealed class Markup : IDisposable
{
    Bitmap original;
    readonly List<Mark> marks = new List<Mark>();
    readonly Stack<Edit> undo = new Stack<Edit>();
    readonly Stack<Edit> redo = new Stack<Edit>();

    sealed class Edit
    {
        internal readonly Action Apply, Revert;
        internal Edit(Action apply, Action revert) { Apply = apply; Revert = revert; }
    }

    internal bool CanUndo { get { return undo.Count > 0; } }
    internal bool CanRedo { get { return redo.Count > 0; } }
    internal Rectangle View { get; private set; }
    internal int NextStep { get { return ComputeNextStep(); } }
    internal bool Changed { get { return marks.Count != 0 || (original != null && View != new Rectangle(Point.Empty, original.Size)); } }
    internal bool HasImage { get { return original != null; } }

    internal Markup(Bitmap bitmap)
    {
        SetBitmap(bitmap);
    }

    internal void SetBitmap(Bitmap bitmap)
    {
        if (original != null) original.Dispose();
        original = bitmap;
        marks.Clear();
        undo.Clear();
        redo.Clear();
        View = bitmap == null ? Rectangle.Empty : new Rectangle(Point.Empty, bitmap.Size);
    }

    int ComputeNextStep()
    {
        int max = 0;
        for (int i = 0; i < marks.Count; i++)
            if (marks[i].Tool == MarkTool.Step && marks[i].Number > max)
                max = marks[i].Number;
        return max + 1;
    }

    internal void Add(Mark mark)
    {
        int position = marks.Count;
        int assignedNumber = mark.Tool == MarkTool.Step ? ComputeNextStep() : 0;
        Record(new Edit(
            delegate {
                if (mark.Tool == MarkTool.Step) mark.Number = assignedNumber;
                marks.Insert(position, mark);
            },
            delegate {
                marks.RemoveAt(position);
            }));
    }

    internal Mark HitTest(Point point)
    {
        for (int i = marks.Count - 1; i >= 0; i--)
            if (marks[i].Hit(point)) return marks[i];
        return null;
    }

    internal bool ContainsMark(Mark mark)
    {
        return mark != null && marks.Contains(mark);
    }

    internal void Move(Mark mark, int dx, int dy)
    {
        if (mark == null || (dx == 0 && dy == 0) || !marks.Contains(mark)) return;
        Record(new Edit(
            delegate { mark.Offset(dx, dy); },
            delegate { mark.Offset(-dx, -dy); }));
    }

    internal void Reshape(Mark mark, Point[] before, Point[] after)
    {
        if (mark == null || before == null || after == null || !marks.Contains(mark)) return;
        if (before.Length == after.Length)
        {
            bool same = true;
            for (int i = 0; i < before.Length; i++)
                if (before[i] != after[i]) { same = false; break; }
            if (same) return;
        }
        Point[] oldCopy = (Point[])before.Clone();
        Point[] newCopy = (Point[])after.Clone();
        Record(new Edit(
            delegate { mark.Points.Clear(); mark.Points.AddRange(newCopy); },
            delegate { mark.Points.Clear(); mark.Points.AddRange(oldCopy); }));
    }

    internal void UpdateText(Mark mark, string nextText)
    {
        if (mark == null || mark.Tool != MarkTool.Text || !marks.Contains(mark)) return;
        string oldText = mark.Text;
        if (oldText == nextText) return;
        Record(new Edit(
            delegate { mark.Text = nextText; },
            delegate { mark.Text = oldText; }));
    }

    internal void UpdateStyle(Mark mark, Color color, int width, int fontSize, bool textBackground)
    {
        if (mark == null || !marks.Contains(mark)) return;
        Color oldColor = mark.Color;
        int oldWidth = mark.Width;
        int oldFont = mark.FontSize;
        bool oldBg = mark.TextBackground;
        if (oldColor.ToArgb() == color.ToArgb() && oldWidth == width && oldFont == fontSize && oldBg == textBackground)
            return;
        Record(new Edit(
            delegate { mark.Color = color; mark.Width = width; mark.FontSize = fontSize; mark.TextBackground = textBackground; },
            delegate { mark.Color = oldColor; mark.Width = oldWidth; mark.FontSize = oldFont; mark.TextBackground = oldBg; }));
    }

    internal bool Remove(Mark target)
    {
        int index = marks.IndexOf(target);
        if (index < 0) return false;
        Record(new Edit(
            delegate { marks.RemoveAt(index); },
            delegate { marks.Insert(index, target); }));
        return true;
    }

    internal Mark Erase(Point point)
    {
        for (int position = marks.Count - 1; position >= 0; position--)
        {
            Mark mark = marks[position];
            if (!mark.Hit(point)) continue;
            int index = position;
            Record(new Edit(delegate { marks.RemoveAt(index); }, delegate { marks.Insert(index, mark); }));
            return mark;
        }
        return null;
    }

    internal void Crop(Rectangle area)
    {
        var previous = View;
        area.Intersect(previous);
        if (area.Width <= 0 || area.Height <= 0 || area == previous) return;
        Record(new Edit(delegate { View = area; }, delegate { View = previous; }));
    }

    void Record(Edit edit)
    {
        edit.Apply();
        undo.Push(edit);
        redo.Clear();
    }

    internal void Undo()
    {
        if (!CanUndo) return;
        var edit = undo.Pop();
        edit.Revert();
        redo.Push(edit);
    }

    internal void Redo()
    {
        if (!CanRedo) return;
        var edit = redo.Pop();
        edit.Apply();
        undo.Push(edit);
    }

    internal void Paint(Graphics g, Mark draft, Size displaySize, Mark selected = null, Mark hiddenWhileEditing = null)
    {
        if (original == null || View.Width <= 0 || View.Height <= 0) return;
        var state = g.Save();
        try
        {
            float scaleX = (float)displaySize.Width / View.Width;
            float scaleY = (float)displaySize.Height / View.Height;
            bool scaled = displaySize != View.Size;
            if (scaled) g.ScaleTransform(scaleX, scaleY);
            g.TranslateTransform(-View.X, -View.Y);
            g.SetClip(View, CombineMode.Intersect);
            if (scaled)
            {
                bool shrinking = displaySize.Width < View.Width || displaySize.Height < View.Height;
                g.InterpolationMode = shrinking ? InterpolationMode.HighQualityBicubic : InterpolationMode.NearestNeighbor;
                g.PixelOffsetMode = PixelOffsetMode.Half;
                var source = new Rectangle(Point.Empty, original.Size);
                if (shrinking)
                {
                    using (var attributes = new ImageAttributes())
                    {
                        attributes.SetWrapMode(WrapMode.TileFlipXY);
                        g.DrawImage(original, source, 0, 0, source.Width, source.Height, GraphicsUnit.Pixel, attributes);
                    }
                }
                else g.DrawImage(original, source, source, GraphicsUnit.Pixel);
                g.PixelOffsetMode = PixelOffsetMode.Default;
            }
            else g.DrawImageUnscaled(original, Point.Empty);

            g.SmoothingMode = SmoothingMode.AntiAlias;
            foreach (var mark in marks)
            {
                if (mark != hiddenWhileEditing && mark.Tool == MarkTool.Blur)
                    mark.Draw(g, original);
            }
            if (draft != null && draft.Tool == MarkTool.Blur)
            {
                draft.Draw(g, original);
                UiTheme.DrawSelection(g, draft.Bounds);
            }
            foreach (var mark in marks)
            {
                if (mark != hiddenWhileEditing && mark.Tool != MarkTool.Blur)
                    mark.Draw(g, original);
            }
            if (draft != null && draft.Tool != MarkTool.Blur)
            {
                if (draft.Tool == MarkTool.Crop)
                    UiTheme.DrawSelection(g, draft.Bounds);
                else draft.Draw(g, original);
            }
            if (selected != null && selected != hiddenWhileEditing && marks.Contains(selected))
            {
                if (selected.Tool != MarkTool.Arrow)
                {
                    var box = Rectangle.Inflate(selected.VisualBounds(), 3, 3);
                    if (box.Width > 0 && box.Height > 0)
                        UiTheme.DrawSelection(g, box);
                }
                Point[] handles = selected.GetHandles();
                if (handles.Length > 0)
                {
                    float invScale = 1f / Math.Max(0.1f, Math.Min(scaleX, scaleY));
                    float r = Math.Max(3.5f, 4.5f * invScale);
                    using (var hPen = new Pen(Color.FromArgb(0, 103, 192), Math.Max(1f, 1.5f * invScale)))
                    {
                        for (int i = 0; i < handles.Length; i++)
                        {
                            var hr = new RectangleF(handles[i].X - r, handles[i].Y - r, r * 2f, r * 2f);
                            g.FillEllipse(Brushes.White, hr);
                            g.DrawEllipse(hPen, hr);
                        }
                    }
                }
            }
        }
        finally { g.Restore(state); }
    }

    internal Bitmap Render()
    {
        return RenderRegion(new Rectangle(Point.Empty, View.Size));
    }

    internal Bitmap RenderRegion(Rectangle area)
    {
        if (original == null) throw new InvalidOperationException("Откройте снимок.");
        area.Intersect(new Rectangle(Point.Empty, View.Size));
        if (area.Width <= 0 || area.Height <= 0) throw new ArgumentException("Выделите фрагмент снимка.");
        var result = new Bitmap(area.Width, area.Height, PixelFormat.Format32bppArgb);
        try
        {
            using (var graphics = Graphics.FromImage(result))
            {
                graphics.TranslateTransform(-area.X, -area.Y);
                Paint(graphics, null, View.Size, null, null);
            }
            return result;
        }
        catch { result.Dispose(); throw; }
    }

    public void Dispose()
    {
        if (original != null) { original.Dispose(); original = null; }
    }
}
