internal sealed class OcrResultVersions
{
    internal sealed class Result
    {
        internal string Text;
        internal int SelectionStart, SelectionLength;
        internal readonly string Source;
        internal readonly int Corrected;

        internal Result(string text, string source, int corrected)
        {
            Text = text;
            Source = source;
            Corrected = corrected;
        }

        internal void SaveEdits(string text, int start, int length)
        {
            Text = text;
            SelectionStart = System.Math.Max(0, System.Math.Min(start, text.Length));
            SelectionLength = System.Math.Max(0, System.Math.Min(length, text.Length - SelectionStart));
        }
    }

    Result recent, previous;
    internal bool ShowingPrevious { get; private set; }
    internal bool HasResult { get { return recent != null; } }
    internal bool HasAlternative { get { return previous != null; } }

    Result Shown { get { return ShowingPrevious ? previous : recent; } }

    internal void Add(Result next, string editedText, int start, int length)
    {
        previous = Shown;
        if (previous != null) previous.SaveEdits(editedText, start, length);
        recent = next;
        ShowingPrevious = false;
    }

    internal Result Switch(string editedText, int start, int length)
    {
        Shown.SaveEdits(editedText, start, length);
        ShowingPrevious = !ShowingPrevious;
        return Shown;
    }

    internal void Reset()
    {
        recent = previous = null;
        ShowingPrevious = false;
    }
}
