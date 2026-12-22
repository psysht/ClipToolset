using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Xml;

internal static class UiIcons
{
    static readonly Dictionary<string, Bitmap> images = new Dictionary<string, Bitmap>();

    internal static Bitmap Get(string name, int pixelSize = 24)
    {
        return GetColored(name, UiTheme.Ink, pixelSize);
    }

    internal static Bitmap GetForDpi(string name, int logicalSize, int dpi)
    {
        int pixels = Math.Max(12, (int)Math.Round(logicalSize * Math.Max(96, dpi) / 96.0));
        return GetColored(name, UiTheme.Ink, pixels);
    }

    internal static Bitmap GetColored(string name, System.Drawing.Color ink, int pixelSize = 24)
    {
        if (pixelSize < 8) pixelSize = 8;
        string key = name + ":" + pixelSize + ":" + ink.ToArgb();
        Bitmap image;
        if (images.TryGetValue(key, out image)) return image;

        var svg = new XmlDocument { XmlResolver = null };
        using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("icons." + name + ".svg"))
        {
            if (stream == null) throw new InvalidDataException("Missing icon resource: " + name);
            svg.Load(stream);
        }

        var brush = new SolidColorBrush(System.Windows.Media.Color.FromArgb(ink.A, ink.R, ink.G, ink.B));
        var pen = new System.Windows.Media.Pen(brush, 1.8) {
            StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round
        };
        var visual = new DrawingVisual();
        using (var drawing = visual.RenderOpen())
        {
            if (pixelSize != 24)
            {
                double scale = pixelSize / 24.0;
                drawing.PushTransform(new ScaleTransform(scale, scale));
            }
            foreach (XmlNode node in svg.DocumentElement.ChildNodes)
            {
                var shape = node as XmlElement;
                if (shape != null) drawing.DrawGeometry(null, pen, ReadShape(shape));
            }
            if (pixelSize != 24) drawing.Pop();
        }

        var rendered = new RenderTargetBitmap(pixelSize, pixelSize, 96, 96, PixelFormats.Pbgra32);
        rendered.Render(visual);
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(rendered));
        using (var stream = new MemoryStream())
        {
            png.Save(stream);
            stream.Position = 0;
            using (var decoded = new Bitmap(stream)) image = new Bitmap(decoded);
        }
        images[key] = image;
        return image;
    }

    internal static Bitmap Swatch(System.Drawing.Color fill, int pixelSize = 18)
    {
        if (pixelSize < 10) pixelSize = 10;
        var bmp = new Bitmap(pixelSize, pixelSize);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            var rect = new Rectangle(1, 1, pixelSize - 3, pixelSize - 3);
            using (var brush = new SolidBrush(fill)) g.FillEllipse(brush, rect);
            using (var border = new System.Drawing.Pen(UiTheme.Border, 1.2f)) g.DrawEllipse(border, rect);
        }
        return bmp;
    }

    static Geometry ReadShape(XmlElement shape)
    {
        switch (shape.LocalName)
        {
            case "path":
                return Geometry.Parse(shape.GetAttribute("d"));
            case "circle":
                double radius = Number(shape, "r");
                return new EllipseGeometry(new System.Windows.Point(Number(shape, "cx"), Number(shape, "cy")), radius, radius);
            case "rect":
                var bounds = new Rect(Number(shape, "x"), Number(shape, "y"), Number(shape, "width"), Number(shape, "height"));
                double corner = Number(shape, "rx");
                return new RectangleGeometry(bounds, corner, corner);
            case "line":
                return new LineGeometry(
                    new System.Windows.Point(Number(shape, "x1"), Number(shape, "y1")),
                    new System.Windows.Point(Number(shape, "x2"), Number(shape, "y2")));
            default:
                throw new InvalidDataException("Unsupported icon shape: " + shape.LocalName);
        }
    }

    static double Number(XmlElement shape, string name)
    {
        return shape.HasAttribute(name) ? XmlConvert.ToDouble(shape.GetAttribute(name)) : 0;
    }
}
