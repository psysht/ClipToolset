using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Windows.Foundation;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;

public static class Recognition
{
    static readonly ColorMatrix LuminanceMatrix = new ColorMatrix(new float[][] {
        new float[] { 0.2126f, 0.2126f, 0.2126f, 0f, 0f },
        new float[] { 0.7152f, 0.7152f, 0.7152f, 0f, 0f },
        new float[] { 0.0722f, 0.0722f, 0.0722f, 0f, 0f },
        new float[] { 0f,      0f,      0f,      1f, 0f },
        new float[] { 0f,      0f,      0f,      0f, 1f }
    });

    static async Task<T> Complete<T>(IAsyncOperation<T> operation)
    {
        try
        {
            while (operation.Status == AsyncStatus.Started)
                await Task.Delay(20);
            return operation.GetResults();
        }
        finally { operation.Close(); }
    }

    internal static Color EstimateBackdropGray(Bitmap source)
    {
        if (source == null || source.Width <= 0 || source.Height <= 0) return Color.White;
        long sum = 0;
        int samples = 0;
        int stepX = Math.Max(1, source.Width / 16);
        int stepY = Math.Max(1, source.Height / 16);
        for (int x = 0; x < source.Width; x += stepX)
        {
            Color top = source.GetPixel(x, 0);
            Color bottom = source.GetPixel(x, source.Height - 1);
            sum += (top.R * 2126 + top.G * 7152 + top.B * 722) / 10000;
            sum += (bottom.R * 2126 + bottom.G * 7152 + bottom.B * 722) / 10000;
            samples += 2;
        }
        for (int y = 0; y < source.Height; y += stepY)
        {
            Color left = source.GetPixel(0, y);
            Color right = source.GetPixel(source.Width - 1, y);
            sum += (left.R * 2126 + left.G * 7152 + left.B * 722) / 10000;
            sum += (right.R * 2126 + right.G * 7152 + right.B * 722) / 10000;
            samples += 2;
        }
        int gray = samples == 0 ? 255 : Math.Max(0, Math.Min(255, (int)(sum / samples)));
        return Color.FromArgb(gray, gray, gray);
    }

    internal static void DrawPreparedForOcr(Graphics g, Bitmap source, Rectangle destination, Color backdrop)
    {
        g.Clear(backdrop);
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.PixelOffsetMode = PixelOffsetMode.Half;
        using (var attributes = new ImageAttributes())
        {
            attributes.SetWrapMode(WrapMode.TileFlipXY);
            attributes.SetColorMatrix(LuminanceMatrix);
            g.DrawImage(source, destination, 0, 0, source.Width, source.Height, GraphicsUnit.Pixel, attributes);
        }
    }

    internal static async Task<string> ReadForSearch(byte[] png)
    {
        string raw;
        using (var original = ClipContent.Decode(png))
        {
            int longestSide = Math.Max(original.Width, original.Height);
            int limit = (int)OcrEngine.MaxImageDimension;
            if (longestSide <= limit) raw = await Read(original);
            else
            {
                double scale = (double)limit / longestSide;
                using (var resized = new Bitmap(Math.Max(1, (int)(original.Width * scale)), Math.Max(1, (int)(original.Height * scale))))
                {
                    using (var graphics = Graphics.FromImage(resized))
                    {
                        graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        graphics.DrawImage(original, 0, 0, resized.Width, resized.Height);
                    }
                    raw = await Read(resized);
                }
            }
        }
        int corrected;
        return WindowsErrorCodes.Normalize(raw, out corrected);
    }

    public static async Task<string> Read(Bitmap source, string preferredLanguage = "ru")
    {
        var languages = OcrEngine.AvailableRecognizerLanguages;
        var language = languages.FirstOrDefault(x => x.LanguageTag.Equals(preferredLanguage, StringComparison.OrdinalIgnoreCase))
            ?? languages.FirstOrDefault(x => x.LanguageTag.Split('-')[0] == preferredLanguage)
            ?? languages.FirstOrDefault(x => x.LanguageTag.Split('-')[0] == "en")
            ?? languages.FirstOrDefault();
        var engine = language == null ? null : OcrEngine.TryCreateFromLanguage(language);
        if (engine == null)
            throw new InvalidOperationException("Установите компонент распознавания текста для русского или английского языка в параметрах языка Windows.");
        if (source.Width > OcrEngine.MaxImageDimension || source.Height > OcrEngine.MaxImageDimension)
            throw new InvalidOperationException("Выделите меньший фрагмент. Предел Windows OCR по каждой стороне — " + OcrEngine.MaxImageDimension + " пикселей.");

        int maxDimension = (int)OcrEngine.MaxImageDimension;
        int longest = Math.Max(1, Math.Max(source.Width, source.Height));
        int scale = Math.Max(1, Math.Min(4, (maxDimension - 40) / longest));
        while (scale > 1 && (long)source.Width * source.Height * scale * scale > 6000000)
            scale--;

        Color backdrop = EstimateBackdropGray(source);
        var lines = await ReadLines(source, engine, scale, maxDimension, backdrop);
        if (scale > 1)
        {
            foreach (var row in await ReadLines(source, engine, 1, maxDimension, backdrop))
            {
                if (!lines.Any(x => Math.Abs(x.Center - row.Center) < Math.Max(x.Height, row.Height) * 0.6
                    && x.Right >= row.Left && x.Left <= row.Right))
                    lines.Add(row);
            }
        }
        return string.Join(Environment.NewLine, lines.OrderBy(x => x.Center).ThenBy(x => x.Left).Select(x => x.Text));
    }

    sealed class Row
    {
        public string Text;
        public double Left, Right, Center, Height;
    }

    static async Task<List<Row>> ReadLines(Bitmap source, OcrEngine engine, int scale, int maxDimension, Color backdrop)
    {
        int rawW = source.Width * scale;
        int rawH = source.Height * scale;
        int padX = Math.Max(0, Math.Min(10 * scale, (maxDimension - rawW) / 2));
        int padY = Math.Max(0, Math.Min(10 * scale, (maxDimension - rawH) / 2));
        int width = rawW + padX * 2;
        int height = rawH + padY * 2;

        byte[] pixels = new byte[checked(width * height * 4)];
        using (var bitmap = new Bitmap(width, height, PixelFormat.Format32bppArgb))
        {
            using (var g = Graphics.FromImage(bitmap))
            {
                DrawPreparedForOcr(g, source, new Rectangle(padX, padY, rawW, rawH), backdrop);
            }
            var data = bitmap.LockBits(new Rectangle(System.Drawing.Point.Empty, bitmap.Size), ImageLockMode.ReadOnly, bitmap.PixelFormat);
            try
            {
                for (int y = 0; y < bitmap.Height; y++)
                    Marshal.Copy(IntPtr.Add(data.Scan0, y * data.Stride), pixels, y * bitmap.Width * 4, bitmap.Width * 4);
            }
            finally { bitmap.UnlockBits(data); }
        }
        using (var writer = new DataWriter())
        {
            writer.WriteBytes(pixels);
            using (var input = SoftwareBitmap.CreateCopyFromBuffer(writer.DetachBuffer(), BitmapPixelFormat.Bgra8, width, height, BitmapAlphaMode.Ignore))
            {
                var result = await Complete(engine.RecognizeAsync(input));
                var rows = new List<Row>();
                foreach (var line in result.Lines.Where(x => x.Words.Count > 0))
                {
                    var boxes = line.Words.Select(x => x.BoundingRect).ToArray();
                    double top = boxes.Min(x => x.Top), bottom = boxes.Max(x => x.Bottom);
                    rows.Add(new Row {
                        Text = line.Text,
                        Left = (boxes.Min(x => x.Left) - padX) / scale,
                        Right = (boxes.Max(x => x.Right) - padX) / scale,
                        Center = ((top + bottom) / 2.0 - padY) / scale,
                        Height = (bottom - top) / scale
                    });
                }
                return rows;
            }
        }
    }
}
