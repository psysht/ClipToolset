using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Linq;
using System.Runtime.InteropServices;
using Windows.Foundation;
using Windows.Storage.Streams;
using System.Threading.Tasks;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;

public static class Recognition
{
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

    internal static async Task<string> ReadForSearch(byte[] png)
    {
        using (var original = ClipContent.Decode(png))
        {
            int longestSide = Math.Max(original.Width, original.Height);
            int limit = (int)OcrEngine.MaxImageDimension;
            if (longestSide <= limit) return await Read(original);
            double scale = (double)limit / longestSide;
            using (var resized = new Bitmap(Math.Max(1, (int)(original.Width * scale)), Math.Max(1, (int)(original.Height * scale))))
            {
                using (var graphics = Graphics.FromImage(resized))
                {
                    graphics.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                    graphics.DrawImage(original, 0, 0, resized.Width, resized.Height);
                }
                return await Read(resized);
            }
        }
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
        int scale = Math.Min(4, maxDimension / Math.Max(source.Width, source.Height));
        // Bound the extra working memory when enlarging a large selection.
        while (scale > 1 && (long)source.Width * source.Height * scale * scale > 6000000)
            scale--;
        var lines = await ReadLines(source, engine, scale);
        if (scale > 1)
        {
            // Increasing character size can make the engine skip a long filename.
            // Recover rows missing from the enlarged pass at the original resolution.
            foreach (var row in await ReadLines(source, engine, 1))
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

    static async Task<List<Row>> ReadLines(Bitmap source, OcrEngine engine, int scale)
    {
        int width = source.Width * scale, height = source.Height * scale;
        byte[] pixels = new byte[checked(width * height * 4)];
        using (var bitmap = new Bitmap(width, height, PixelFormat.Format32bppArgb))
        {
            using (var g = Graphics.FromImage(bitmap))
            {
                g.Clear(Color.White);
                g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.Half;
                g.DrawImage(source, new Rectangle(0, 0, width, height), 0, 0, source.Width, source.Height, GraphicsUnit.Pixel);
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
                        Text = line.Text, Left = boxes.Min(x => x.Left) / scale,
                        Right = boxes.Max(x => x.Right) / scale,
                        Center = (top + bottom) / (2 * scale), Height = (bottom - top) / scale
                    });
                }
                return rows;
            }
        }
    }
}
