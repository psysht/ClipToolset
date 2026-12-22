using System;
using System.Collections.Specialized;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Forms;

internal sealed class ClipContent
{
    internal string Text = "", Html = "", Rtf = "", ImageKey = "";
    internal byte[] Png, Thumbnail, NativeRtf, NativeHtml;
    internal bool LocalOnly;
    internal int ImageWidth, ImageHeight;
    const string ExcludeFromMonitor = "ExcludeClipboardContentFromMonitorProcessing";
    const string IncludeInHistory = "CanIncludeInClipboardHistory";
    internal bool IsFiles { get { return ImageKey == "files"; } }

    internal int FormatFlags
    {
        get
        {
            int flags = 0;
            if ((NativeHtml != null && NativeHtml.Length > 0) || Html.Length > 0) flags |= 1;
            if ((NativeRtf != null && NativeRtf.Length > 0) || Rtf.Length > 0) flags |= 2;
            return flags;
        }
    }

    internal string[] AvailableFiles(out List<string> missing)
    {
        missing = new List<string>();
        var available = new List<string>();
        foreach (string path in Text.Split(new[] { "\r\n" }, StringSplitOptions.RemoveEmptyEntries))
            if (PathExists(path)) available.Add(path); else missing.Add(path);
        return available.ToArray();
    }

    internal static bool PathExists(string path) { return File.Exists(path) || Directory.Exists(path); }

    static string ReadFormat(IDataObject data, string format, Encoding encoding)
    {
        if (!data.GetDataPresent(format, false)) return "";
        object value = data.GetData(format, false);
        var stream = value as MemoryStream;
        return stream == null ? value as string ?? "" : encoding.GetString(stream.ToArray()).TrimEnd('\0');
    }

    internal static ClipContent Capture(IDataObject data, bool ignoreExcluded = false)
    {
        if (data == null) return null;
        byte[] historyFlag = ClipboardBytes.Read(data, IncludeInHistory);
        bool excluded = data.GetDataPresent(ExcludeFromMonitor, false) ||
            (historyFlag != null && historyFlag.Length >= 4 && BitConverter.ToUInt32(historyFlag, 0) == 0);
        if (excluded)
        {
            if (ignoreExcluded) return null;
            string text = data.GetData(DataFormats.UnicodeText) as string;
            return string.IsNullOrEmpty(text) ? null : new ClipContent { Text = text, LocalOnly = true };
        }

        var clip = new ClipContent();
        if (data.GetDataPresent(DataFormats.FileDrop, false))
        {
            var files = data.GetData(DataFormats.FileDrop, false) as string[];
            if (files != null && files.Length != 0)
                return new ClipContent { Text = string.Join("\r\n", files), ImageKey = "files" };
        }
        clip.Text = data.GetData(DataFormats.UnicodeText) as string ?? "";
        clip.NativeHtml = ClipboardBytes.Read(data, DataFormats.Html);
        clip.NativeRtf = ClipboardBytes.Read(data, DataFormats.Rtf);
        clip.Html = clip.NativeHtml == null ? ReadFormat(data, DataFormats.Html, Encoding.UTF8) :
            Encoding.UTF8.GetString(clip.NativeHtml).TrimEnd('\0');
        clip.Rtf = clip.NativeRtf == null ? ReadFormat(data, DataFormats.Rtf, Encoding.Default) :
            Encoding.GetEncoding(28591).GetString(clip.NativeRtf).TrimEnd('\0');
        clip.TrySetImage(delegate {
            byte[] png = ClipboardBytes.Read(data, "PNG");
            return png == null ? null : Decode(png);
        });
        if (clip.Png == null && data.GetDataPresent(DataFormats.Bitmap))
        {
            try
            {
                var image = data.GetData(DataFormats.Bitmap) as Image;
                if (image != null) clip.SetImage(image);
            }
            catch (ArgumentException) { }
            catch (System.Runtime.InteropServices.ExternalException) { }
        }
        if (clip.Png == null)
            clip.TrySetImage(() => ClipboardDib.Decode(ClipboardBytes.Read(data, DataFormats.Dib)));
        if (clip.Png == null && clip.Rtf.IndexOf(@"\pict", StringComparison.Ordinal) >= 0)
            using (var preview = RtfPicture.Preview(clip.Rtf))
                if (preview != null) clip.SetImage(preview);
        if (clip.Text.Length == 0 && clip.Png == null)
        {
            if (clip.Html.Length == 0 && clip.Rtf.Length == 0) return null;
            using (var hash = SHA256.Create())
                clip.ImageKey = "format:" + Convert.ToBase64String(hash.ComputeHash(Encoding.UTF8.GetBytes(clip.Html + "\0" + clip.Rtf)));
        }
        return clip;
    }

    void TrySetImage(Func<Bitmap> decode)
    {
        try
        {
            using (var image = decode())
                if (image != null) SetImage(image);
        }
        catch (ArgumentException) { }
        catch (System.Runtime.InteropServices.ExternalException) { }
    }

    internal void SetImage(Image image)
    {
        ImageWidth = image.Width;
        ImageHeight = image.Height;
        using (var buffer = new MemoryStream())
        {
            image.Save(buffer, ImageFormat.Png);
            Png = buffer.ToArray();
        }
        using (var hash = SHA256.Create()) ImageKey = Convert.ToBase64String(hash.ComputeHash(Png));
        double scale = Math.Min(1, 96.0 / Math.Max(image.Width, image.Height));
        using (var thumb = new Bitmap(Math.Max(1, (int)(image.Width * scale)), Math.Max(1, (int)(image.Height * scale))))
        using (var buffer = new MemoryStream())
        {
            using (var g = Graphics.FromImage(thumb))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.DrawImage(image, 0, 0, thumb.Width, thumb.Height);
            }
            thumb.Save(buffer, ImageFormat.Png);
            Thumbnail = buffer.ToArray();
        }
    }

    internal static Bitmap Decode(byte[] png)
    {
        using (var stream = new MemoryStream(png))
        using (var image = Image.FromStream(stream)) return new Bitmap(image);
    }

    internal DataObject Formats(bool plain, Bitmap bitmap, MemoryStream pngStream, bool forWord = false)
    {
        var data = new DataObject();
        if (LocalOnly)
            data.SetData(ExcludeFromMonitor, false, new MemoryStream(new byte[4]));
        if (plain)
        {
            if (Text.Length > 0) data.SetText(Text, TextDataFormat.UnicodeText);
            return data;
        }
        if (NativeRtf != null) data.SetData(DataFormats.Rtf, false, new MemoryStream(NativeRtf));
        else if (Rtf.Length > 0) data.SetData(DataFormats.Rtf, false, Rtf);
        if (!forWord || !HasEmbeddedRtfPicture())
        {
            if (NativeHtml != null) data.SetData(DataFormats.Html, false, new MemoryStream(NativeHtml));
            else if (Html.Length > 0) data.SetData(DataFormats.Html, false, Html);
        }
        if (Text.Length > 0) data.SetText(Text, TextDataFormat.UnicodeText);
        if (bitmap != null)
        {
            data.SetImage(bitmap);
            data.SetData("PNG", false, pngStream);
        }
        return data;
    }

    bool HasEmbeddedRtfPicture()
    {
        string document = NativeRtf == null ? Rtf : Encoding.GetEncoding(28591).GetString(NativeRtf);
        return RtfPicture.ContainsEmbeddedImage(document);
    }

    internal static Bitmap FileBitmap(string[] files)
    {
        if (files.Length != 1) return null;
        switch (Path.GetExtension(files[0]).ToLowerInvariant())
        {
            case ".png": case ".jpeg": case ".jpg": case ".gif": case ".bmp": case ".tif": case ".tiff":
                try
                {
                    using (var source = Image.FromFile(files[0])) return new Bitmap(source);
                }
                catch (ArgumentException) { return null; }
                catch (OutOfMemoryException) { return null; }
                catch (IOException) { return null; }
                catch (UnauthorizedAccessException) { return null; }
            default: return null;
        }
    }

    internal static DataObject FileFormats(string[] files, Bitmap bitmap)
    {
        var data = new DataObject();
        var paths = new StringCollection();
        paths.AddRange(files);
        data.SetFileDropList(paths);
        if (bitmap != null) data.SetImage(bitmap);
        return data;
    }

    internal void Copy(bool plain, string[] files, bool forWord = false)
    {
        if (IsFiles && !plain)
        {
            using (var bitmap = FileBitmap(files))
            {
                var data = FileFormats(files, bitmap);
                Clipboard.SetDataObject(data, true, 5, 50);
            }
            return;
        }
        using (var bitmap = plain || Png == null ? null : Decode(Png))
        using (var stream = bitmap == null ? null : new MemoryStream(Png))
            Clipboard.SetDataObject(Formats(plain, bitmap, stream, forWord), true, 5, 50);
    }
}
