using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

internal static class RtfPicture
{
    static readonly Regex Embedded = new Regex(@"\\pict(?=[\\\s{])[\s\S]{0,256}?\\(?:pngblip|jpegblip|emfblip|wmetafile\d*|dibitmap\d*)\b",
        RegexOptions.CultureInvariant);

    internal static bool ContainsEmbeddedImage(string rtf) { return Embedded.IsMatch(rtf); }

    // Word can put a blipuid subgroup before either form of image payload.
    static readonly Regex Picture = new Regex(@"\\(pngblip|jpegblip|emfblip)\b", RegexOptions.CultureInvariant);
    internal static Bitmap Preview(string rtf)
    {
        foreach (Match match in Picture.Matches(rtf))
        {
            int depth = 0;
            byte[] binaryPayload = null;
            var hex = new StringBuilder();
            for (int i = match.Index + match.Length; i < rtf.Length; i++)
            {
                char c = rtf[i];
                if (c == '}') { if (depth == 0) break; depth--; continue; }
                if (c == '{') { depth++; continue; }
                if (c == '\\')
                {
                    if (i + 1 < rtf.Length && !char.IsLetter(rtf[i + 1])) { i++; continue; }
                    int start = ++i;
                    while (i < rtf.Length && char.IsLetter(rtf[i])) i++;
                    bool binary = i - start == 3 && string.CompareOrdinal(rtf, start, "bin", 0, 3) == 0;
                    int numberStart = i;
                    if (i < rtf.Length && rtf[i] == '-') i++;
                    while (i < rtf.Length && rtf[i] >= '0' && rtf[i] <= '9') i++;
                    if (binary)
                    {
                        int length;
                        if (!int.TryParse(rtf.Substring(numberStart, i - numberStart), NumberStyles.None,
                            CultureInfo.InvariantCulture, out length)) break;
                        // Latin-1 preserves the byte count of the native RTF. Only a space ends the control word.
                        if (i < rtf.Length && rtf[i] == ' ') i++;
                        if (length <= 0 || length > rtf.Length - i) break;
                        if (depth == 0)
                        {
                            binaryPayload = Encoding.GetEncoding(28591).GetBytes(rtf.Substring(i, length));
                            break;
                        }
                        i += length;
                    }
                    i--;
                    continue;
                }
                if (depth == 0 && Uri.IsHexDigit(c)) hex.Append(c);
            }
            byte[] bytes = binaryPayload;
            if (bytes == null)
            {
                if (hex.Length < 16 || hex.Length % 2 != 0) continue;
                bytes = new byte[hex.Length / 2];
                for (int i = 0; i < bytes.Length; i++)
                    bytes[i] = (byte)((Uri.FromHex(hex[i * 2]) << 4) | Uri.FromHex(hex[i * 2 + 1]));
            }
            try
            {
                return match.Groups[1].Value == "emfblip" ? RenderMetafile(bytes) : ClipContent.Decode(bytes);
            }
            catch (ArgumentException) { }
            catch (ExternalException) { }
        }
        return null;
    }

    static Bitmap RenderMetafile(byte[] bytes)
    {
        const int maxPreviewSide = 2048;
        using (var stream = new MemoryStream(bytes, false))
        using (var image = new Metafile(stream))
        {
            double scale = Math.Min(1, (double)maxPreviewSide / Math.Max(image.Width, image.Height));
            var bitmap = new Bitmap(Math.Max(1, (int)Math.Round(image.Width * scale)),
                Math.Max(1, (int)Math.Round(image.Height * scale)), PixelFormat.Format32bppArgb);
            try
            {
                using (var graphics = Graphics.FromImage(bitmap))
                    graphics.DrawImage(image, new Rectangle(Point.Empty, bitmap.Size));
                return bitmap;
            }
            catch { bitmap.Dispose(); throw; }
        }
    }
}
