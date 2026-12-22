using System;
using System.Windows.Forms;

internal static class Editor
{
    internal static void OpenOcrEditor(HistoryStore store, Action<ClipContent> copyImage, Action<int, Form> startCapture)
    {
        var editor = new MarkupEditor(null, store, copyImage, null, startCapture, true);
        editor.ShowOn(Screen.FromPoint(Cursor.Position));
    }
}
