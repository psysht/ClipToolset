using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;

internal static class ScreenshotExport
{
    internal const string Filter = "PNG без потерь (*.png)|*.png|JPEG — качество 95 (*.jpg)|*.jpg;*.jpeg|JPEG — качество 85 (*.jpg)|*.jpg;*.jpeg|JPEG — качество 60 (*.jpg)|*.jpg;*.jpeg";

    internal static bool MatchesExtension(string file, int filterIndex)
    {
        string ext = Path.GetExtension(file);
        if (filterIndex == 1) return ext.Equals(".png", StringComparison.OrdinalIgnoreCase);
        return ext.Equals(".jpg", StringComparison.OrdinalIgnoreCase) || ext.Equals(".jpeg", StringComparison.OrdinalIgnoreCase);
    }

    internal static void Save(Bitmap image, string path, int filterIndex)
    {
        if (filterIndex < 1 || filterIndex > 4 || !MatchesExtension(path, filterIndex))
            throw new ArgumentException("Расширение файла должно соответствовать выбранному типу.");
        if (filterIndex == 1)
        {
            image.Save(path, ImageFormat.Png);
            return;
        }

        long quality = filterIndex == 2 ? 95 : filterIndex == 3 ? 85 : 60;
        var codec = ImageCodecInfo.GetImageEncoders().First(x => x.FormatID == ImageFormat.Jpeg.Guid);
        using (var opaque = new Bitmap(image.Width, image.Height, PixelFormat.Format24bppRgb))
        using (var options = new EncoderParameters(1))
        {
            using (var g = Graphics.FromImage(opaque))
            {
                g.Clear(Color.White);
                g.DrawImageUnscaled(image, 0, 0);
            }
            options.Param[0] = new EncoderParameter(Encoder.Quality, quality);
            opaque.Save(path, codec, options);
        }
    }
}
