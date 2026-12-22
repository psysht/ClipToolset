using System;
using System.IO;
using Microsoft.Win32;

internal static class StartupRegistration
{
    internal const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string Name = "ClipToolset";

    internal static bool Matches(RegistryKey key, string executable)
    {
        if (key == null) return false;
        string command = key.GetValue(Name) as string;
        return string.Equals(command, QuotePath(executable), StringComparison.OrdinalIgnoreCase);
    }

    static string QuotePath(string executable)
    {
        return "\"" + Path.GetFullPath(executable) + "\"";
    }

    internal static void Set(RegistryKey key, string executable, bool enabled)
    {
        if (enabled)
        {
            string command = QuotePath(executable);
            if (command.Length > 260) throw new IOException("Для автозапуска перенесите программу в папку с более коротким путём.");
            key.SetValue(Name, command, RegistryValueKind.String);
        }
        else if (Matches(key, executable)) key.DeleteValue(Name, false);
    }

    internal static void SaveSettings(HistoryStore store, SettingsValues values, bool previousStartup)
    {
        if (values.StartWithWindows == previousStartup)
        {
            store.SaveSettings(values, null);
            return;
        }

        using (var key = Registry.CurrentUser.CreateSubKey(RunKey))
        {
            object previous = key.GetValue(Name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
            RegistryValueKind kind = previous == null ? RegistryValueKind.Unknown : key.GetValueKind(Name);
            bool updated = false;
            try
            {
                store.SaveSettings(values, delegate {
                    Set(key, System.Windows.Forms.Application.ExecutablePath, values.StartWithWindows);
                    updated = true;
                });
            }
            catch
            {
                if (updated)
                {
                    if (previous == null) key.DeleteValue(Name, false);
                    else key.SetValue(Name, previous, kind);
                }
                throw;
            }
        }
    }
}
