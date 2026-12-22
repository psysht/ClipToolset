using System;
using System.Drawing;
using System.IO;

internal static class ClipboardDib
{
    internal static Bitmap Decode(byte[] dib)
    {
        if (dib == null || dib.Length < 40) return null;
        int headerSize = BitConverter.ToInt32(dib, 0);
        if ((headerSize != 40 && headerSize != 108 && headerSize != 124) || headerSize > dib.Length) return null;

        int width = BitConverter.ToInt32(dib, 4);
        long height = Math.Abs((long)BitConverter.ToInt32(dib, 8));
        int planes = BitConverter.ToUInt16(dib, 12);
        int bits = BitConverter.ToUInt16(dib, 14);
        uint compression = BitConverter.ToUInt32(dib, 16);
        uint colorCount = BitConverter.ToUInt32(dib, 32);
        if (planes != 1 || width <= 0 || height == 0 || width * height > 64000000) return null;
        if (bits != 1 && bits != 4 && bits != 8 && bits != 16 && bits != 24 && bits != 32) return null;
        if (compression != 0 && (compression != 3 || (bits != 16 && bits != 32))) return null;
        if (headerSize == 124 && BitConverter.ToUInt32(dib, 116) != 0) return null;

        if (bits <= 8)
        {
            if (colorCount == 0) colorCount = (uint)(1 << bits);
            if (colorCount > (1u << bits)) return null;
        }
        // BITMAPINFOHEADER stores masks after the header. V4 and V5 include them in the header.
        long offset = headerSize + (compression == 3 && headerSize == 40 ? 12 : 0) + colorCount * 4L;
        long rowBytes = ((long)width * bits + 31) / 32 * 4;
        if (offset + rowBytes * height > dib.Length || dib.Length > int.MaxValue - 14) return null;

        // A packed DIB becomes a BMP stream once it has the 14-byte file header.
        using (var stream = new MemoryStream(14 + dib.Length))
        using (var writer = new BinaryWriter(stream))
        {
            writer.Write((ushort)0x4d42);
            writer.Write(14 + dib.Length);
            writer.Write(0);
            writer.Write(14 + (int)offset);
            writer.Write(dib);
            writer.Flush();
            stream.Position = 0;
            using (var image = Image.FromStream(stream)) return new Bitmap(image);
        }
    }
}
