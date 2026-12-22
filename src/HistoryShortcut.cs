using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.InteropServices;

internal static class HistoryShortcut
{
    internal static readonly string[] Modifiers = {
        "Alt", "Ctrl", "Alt+Ctrl", "Shift", "Alt+Shift", "Ctrl+Shift", "Alt+Ctrl+Shift",
        "Win+Shift", "Alt+Win", "Ctrl+Win", "Без модификатора"
    };

    static readonly uint[] ModifierFlags = {
        0x0001, // MOD_ALT
        0x0002, // MOD_CONTROL
        0x0003, // MOD_ALT | MOD_CONTROL
        0x0004, // MOD_SHIFT
        0x0005, // MOD_ALT | MOD_SHIFT
        0x0006, // MOD_CONTROL | MOD_SHIFT
        0x0007, // MOD_ALT | MOD_CONTROL | MOD_SHIFT
        0x000C, // MOD_WIN | MOD_SHIFT
        0x0009, // MOD_ALT | MOD_WIN
        0x000A, // MOD_CONTROL | MOD_WIN
        0x0000  // None (special keys only)
    };

    static readonly KeyValuePair<string, uint>[] SpecialKeys = {
        new KeyValuePair<string, uint>("PrintScreen", 0x2C),
        new KeyValuePair<string, uint>("Insert", 0x2D),
        new KeyValuePair<string, uint>("Pause", 0x13),
        new KeyValuePair<string, uint>("Home", 0x24),
        new KeyValuePair<string, uint>("End", 0x23),
        new KeyValuePair<string, uint>("PageUp", 0x21),
        new KeyValuePair<string, uint>("PageDown", 0x22),
        new KeyValuePair<string, uint>("Space", 0x20),
        new KeyValuePair<string, uint>("~", 0xC0),
        new KeyValuePair<string, uint>("F1", 0x70),
        new KeyValuePair<string, uint>("F2", 0x71),
        new KeyValuePair<string, uint>("F3", 0x72),
        new KeyValuePair<string, uint>("F4", 0x73),
        new KeyValuePair<string, uint>("F5", 0x74),
        new KeyValuePair<string, uint>("F6", 0x75),
        new KeyValuePair<string, uint>("F7", 0x76),
        new KeyValuePair<string, uint>("F8", 0x77),
        new KeyValuePair<string, uint>("F9", 0x78),
        new KeyValuePair<string, uint>("F10", 0x79),
        new KeyValuePair<string, uint>("F11", 0x7A),
        new KeyValuePair<string, uint>("F12", 0x7B)
    };

    internal static string[] AvailableKeys()
    {
        var list = new List<string>();
        foreach (var pair in SpecialKeys) list.Add(pair.Key);
        foreach (char symbol in "ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789") list.Add(symbol.ToString());
        return list.ToArray();
    }

    internal static bool CanUseWithoutModifier(string keyName)
    {
        if (string.IsNullOrEmpty(keyName)) return false;
        if (string.Equals(keyName, "PrintScreen", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(keyName, "Pause", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(keyName, "Insert", StringComparison.OrdinalIgnoreCase)) return true;
        if (keyName.Length >= 2 && (keyName[0] == 'F' || keyName[0] == 'f'))
        {
            int num;
            return int.TryParse(keyName.Substring(1), out num) && num >= 1 && num <= 12;
        }
        return false;
    }

    internal static string Format(string modifier, string key)
    {
        if (string.IsNullOrEmpty(modifier) || modifier == "Без модификатора") return key;
        return modifier + "+" + key;
    }

    internal static void Split(string shortcut, out string modifier, out string key)
    {
        modifier = null;
        key = "";
        if (string.IsNullOrWhiteSpace(shortcut)) return;
        string trimmed = shortcut.Trim();
        uint vk;
        if (TryResolveKey(trimmed, out vk))
        {
            modifier = "Без модификатора";
            key = CanonicalKeyName(trimmed);
            return;
        }
        int split = trimmed.LastIndexOf('+');
        if (split <= 0 || split >= trimmed.Length - 1) return;
        modifier = trimmed.Substring(0, split);
        key = CanonicalKeyName(trimmed.Substring(split + 1));
    }

    static string CanonicalKeyName(string raw)
    {
        foreach (var pair in SpecialKeys)
            if (string.Equals(pair.Key, raw, StringComparison.OrdinalIgnoreCase)) return pair.Key;
        return raw.Length == 1 ? raw.ToUpperInvariant() : raw;
    }

    static bool TryResolveKey(string keyName, out uint virtualKey)
    {
        virtualKey = 0;
        if (string.IsNullOrEmpty(keyName)) return false;
        foreach (var pair in SpecialKeys)
        {
            if (string.Equals(pair.Key, keyName, StringComparison.OrdinalIgnoreCase))
            {
                virtualKey = pair.Value;
                return true;
            }
        }
        if (keyName.Length == 1)
        {
            char c = char.ToUpperInvariant(keyName[0]);
            if ((c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9'))
            {
                virtualKey = c;
                return true;
            }
        }
        return false;
    }

    internal static bool TryParse(string shortcut, out uint modifiers, out uint virtualKey, out string error)
    {
        modifiers = 0;
        virtualKey = 0;
        error = null;
        string modName, keyName;
        Split(shortcut, out modName, out keyName);
        int modIndex = modName == null ? -1 : Array.IndexOf(Modifiers, modName);
        if (modIndex < 0 || !TryResolveKey(keyName, out virtualKey))
        {
            error = "Неизвестное сочетание клавиш.";
            return false;
        }
        uint modBits = ModifierFlags[modIndex];
        if (modBits == 0 && !CanUseWithoutModifier(keyName))
        {
            error = "Одиночная клавиша доступна только для PrintScreen, Pause, Insert и F1–F12.";
            return false;
        }
        modifiers = modBits;
        return true;
    }

    [DllImport("user32.dll", SetLastError = true)]
    static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);
    [DllImport("user32.dll")]
    internal static extern bool UnregisterHotKey(IntPtr window, int id);

    internal static bool TryRegister(IntPtr window, int id, string shortcut, out string error)
    {
        uint modifiers, vk;
        if (!TryParse(shortcut, out modifiers, out vk, out error)) return false;
        if (RegisterHotKey(window, id, modifiers | 0x4000, vk)) return true;
        int code = Marshal.GetLastWin32Error();
        error = code == 1409 ? shortcut + " уже занято другим приложением." :
            shortcut + " — " + new Win32Exception(code).Message + " (код " + code + ").";
        return false;
    }
}
