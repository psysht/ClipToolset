using System;
using System.Runtime.InteropServices;

internal static class PasteInput
{
    const ushort LeftControl = 0xa2;
    const ushort V = 0x56;
    const uint Keyboard = 1;
    const uint KeyUp = 2;

    [StructLayout(LayoutKind.Sequential)]
    internal struct Input
    {
        internal uint Type;
        internal InputData Data;
    }

    [StructLayout(LayoutKind.Explicit)]
    internal struct InputData
    {
        [FieldOffset(0)] internal KeyInput Key;
        [FieldOffset(0)] internal MouseInput Mouse;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct KeyInput
    {
        internal ushort VirtualKey, ScanCode;
        internal uint Flags, Time;
        internal IntPtr ExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct MouseInput
    {
        internal int X, Y;
        internal uint Data, Flags, Time;
        internal IntPtr ExtraInfo;
    }

    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll", SetLastError = true)]
    static extern uint SendInput(uint count, [In] Input[] input, int inputSize);

    static bool IsDown(int key) { return (GetAsyncKeyState(key) & 0x8000) != 0; }

    internal static bool IsReady()
    {
        // Wait for the initiating double-click and physical modifiers to be released.
        return !IsDown(0x01) && !IsDown(0x02) && !IsDown(0x10) && !IsDown(0x11) &&
            !IsDown(0x12) && !IsDown(0x5b) && !IsDown(0x5c);
    }

    internal static Input[] BuildSequence()
    {
        return new[] { Key(LeftControl, 0), Key(V, 0), Key(V, KeyUp), Key(LeftControl, KeyUp) };
    }

    static Input Key(ushort virtualKey, uint flags)
    {
        return new Input {
            Type = Keyboard,
            Data = new InputData { Key = new KeyInput { VirtualKey = virtualKey, Flags = flags } }
        };
    }

    internal static bool TrySend()
    {
        var sequence = BuildSequence();
        int size = Marshal.SizeOf(typeof(Input));
        uint sent = SendInput((uint)sequence.Length, sequence, size);
        if (sent == sequence.Length) return true;
        if (sent > 0)
        {
            // Complete the releases if Windows accepted only part of the batch.
            var release = sent == 2 ? new[] { Key(V, KeyUp), Key(LeftControl, KeyUp) } : new[] { Key(LeftControl, KeyUp) };
            SendInput((uint)release.Length, release, size);
        }
        return false;
    }
}
