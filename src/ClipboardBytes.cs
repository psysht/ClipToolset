using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Windows.Forms;
using ComData = System.Runtime.InteropServices.ComTypes.IDataObject;

internal static class ClipboardBytes
{
    const int MaxStreamBytes = 128 * 1024 * 1024;
    [DllImport("kernel32.dll")] static extern UIntPtr GlobalSize(IntPtr memory);
    [DllImport("kernel32.dll")] static extern IntPtr GlobalLock(IntPtr memory);
    [DllImport("kernel32.dll")] static extern bool GlobalUnlock(IntPtr memory);
    [DllImport("ole32.dll")] static extern void ReleaseStgMedium(ref STGMEDIUM medium);

    // Keep RTF binary runs and CF_HTML byte offsets intact across clipboard owners.
    internal static byte[] Read(System.Windows.Forms.IDataObject source, string name)
    {
        if (!source.GetDataPresent(name, false)) return null;
        var com = source as ComData;
        if (com != null)
        {
            var format = new FORMATETC { cfFormat = unchecked((short)DataFormats.GetFormat(name).Id),
                tymed = TYMED.TYMED_HGLOBAL, dwAspect = DVASPECT.DVASPECT_CONTENT, lindex = -1 };
            byte[] data = ReadMedium(com, ref format);
            if (data != null) return data;
            format.tymed = TYMED.TYMED_ISTREAM;
            return ReadMedium(com, ref format);
        }
        var stream = source.GetData(name, false) as MemoryStream;
        return stream == null ? null : stream.ToArray();
    }

    static byte[] ReadMedium(ComData source, ref FORMATETC format)
    {
        STGMEDIUM medium;
        try { source.GetData(ref format, out medium); }
        catch (COMException) { return null; }
        try
        {
            if (medium.unionmember == IntPtr.Zero) return null;
            if (medium.tymed == TYMED.TYMED_HGLOBAL) return ReadGlobal(medium.unionmember);
            if (medium.tymed == TYMED.TYMED_ISTREAM) return ReadStream(medium.unionmember);
            return null;
        }
        finally { ReleaseStgMedium(ref medium); }
    }

    static byte[] ReadGlobal(IntPtr memory)
    {
        int size = checked((int)GlobalSize(memory).ToUInt64());
        if (size == 0) return null;
        IntPtr pointer = GlobalLock(memory);
        if (pointer == IntPtr.Zero) return null;
        try
        {
            var bytes = new byte[size];
            Marshal.Copy(pointer, bytes, 0, size);
            return bytes;
        }
        finally { GlobalUnlock(memory); }
    }

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    delegate int StreamRead(IntPtr stream, [Out] byte[] buffer, uint count, out uint read);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    delegate int StreamSeek(IntPtr stream, long offset, uint origin, out long position);

    static byte[] ReadStream(IntPtr stream)
    {
        // Use the IStream interface owned by the STGMEDIUM without creating a separate COM wrapper.
        IntPtr vtable = Marshal.ReadIntPtr(stream);
        var read = (StreamRead)Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(vtable, 3 * IntPtr.Size), typeof(StreamRead));
        var seek = (StreamSeek)Marshal.GetDelegateForFunctionPointer(Marshal.ReadIntPtr(vtable, 5 * IntPtr.Size), typeof(StreamSeek));
        long written, ignored;
        bool atEnd = seek(stream, 0, 1, out written) >= 0 && written > 0;
        if (seek(stream, 0, 0, out ignored) < 0 && atEnd) return null;
        if (atEnd && written > MaxStreamBytes) return null;
        long remaining = atEnd ? written : MaxStreamBytes + 1L;
        var buffer = new byte[65536];
        using (var output = new MemoryStream())
        {
            while (remaining > 0)
            {
                uint count = (uint)Math.Min(buffer.Length, remaining);
                uint got;
                int status = read(stream, buffer, count, out got);
                if (status < 0 || got > count || output.Length + got > MaxStreamBytes) return null;
                if (got == 0) break;
                output.Write(buffer, 0, (int)got);
                remaining -= got;
                if (status == 1) break; // S_FALSE indicates the stream ended before the requested count.
            }
            if (output.Length == 0 || (atEnd && remaining != 0)) return null;
            return output.ToArray();
        }
    }
}
