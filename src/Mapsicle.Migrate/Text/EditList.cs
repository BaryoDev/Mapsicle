using System.Text;

namespace Mapsicle.Migrate.Text;

/// <summary>Replacements against one text, collected first and applied together.</summary>
internal sealed class EditList
{
    private readonly List<(int Start, int End, string Text)> _edits = [];

    public bool IsEmpty => _edits.Count == 0;

    public void Replace(int start, int end, string text)
    {
        foreach (var edit in _edits)
        {
            if (edit.Start == start && edit.End == end && edit.Text == text)
                return;
            // Two insertions at one point are fine, and so is an insertion at the edge of a change.
            if (start < edit.End && edit.Start < end)
                throw new InvalidOperationException($"Two edits overlap at {start}.");
        }
        _edits.Add((start, end, text));
    }

    public void Insert(int position, string text) => Replace(position, position, text);

    /// <summary>Removes the span, and the whole line when nothing else is on it.</summary>
    public void RemoveLines(string text, int start, int end)
    {
        var lineStart = start;
        while (lineStart > 0 && text[lineStart - 1] is ' ' or '\t')
            lineStart--;
        var lineEnd = end;
        while (lineEnd < text.Length && text[lineEnd] is ' ' or '\t')
            lineEnd++;

        var startsLine = lineStart == 0 || text[lineStart - 1] == '\n';
        var endsLine = lineEnd == text.Length || text[lineEnd] is '\r' or '\n';
        if (!startsLine || !endsLine)
        {
            // In the middle of a line one of the two blanks around it goes too.
            Replace(start, startsLine || (!endsLine && lineStart < start) ? lineEnd : end, "");
            return;
        }
        if (lineEnd < text.Length && text[lineEnd] == '\r')
            lineEnd++;
        if (lineEnd < text.Length && text[lineEnd] == '\n')
            lineEnd++;
        Replace(lineStart, lineEnd, "");
    }

    public string Apply(string text)
    {
        var result = new StringBuilder(text.Length);
        var position = 0;
        foreach (var (start, end, replacement) in _edits.OrderBy(e => e.Start).ThenBy(e => e.End))
        {
            result.Append(text, position, start - position).Append(replacement);
            position = end;
        }
        return result.Append(text, position, text.Length - position).ToString();
    }
}
