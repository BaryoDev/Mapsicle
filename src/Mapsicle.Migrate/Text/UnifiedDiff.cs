using System.Text;

namespace Mapsicle.Migrate.Text;

/// <summary>A unified diff of two versions of one file, enough for a person to read and for git to apply.</summary>
internal static class UnifiedDiff
{
    private const int Context = 3;

    public static string Create(string name, string before, string after)
    {
        var a = Lines(before);
        var b = Lines(after);
        var operations = Compare(a, b);
        var result = new StringBuilder($"--- a/{name}\n+++ b/{name}\n");
        for (var i = 0; i < operations.Count; i++)
        {
            if (operations[i].Kind == ' ')
                continue;
            var start = Math.Max(0, i - Context);
            var end = i;
            for (var j = i; j < operations.Count && j <= end + (2 * Context) + 1; j++)
            {
                if (operations[j].Kind != ' ')
                    end = j;
            }
            var stop = Math.Min(operations.Count, end + Context + 1);
            var hunk = operations.GetRange(start, stop - start);
            var oldLine = operations.Take(start).Count(o => o.Kind != '+') + 1;
            var newLine = operations.Take(start).Count(o => o.Kind != '-') + 1;
            result.Append($"@@ -{oldLine},{hunk.Count(o => o.Kind != '+')} +{newLine},{hunk.Count(o => o.Kind != '-')} @@\n");
            foreach (var (kind, line) in hunk)
            {
                result.Append(kind).Append(line);
                if (!line.EndsWith('\n'))
                    result.Append("\n\\ No newline at end of file\n");
            }
            i = stop - 1;
        }
        return result.ToString();
    }

    private static List<string> Lines(string text)
    {
        var lines = new List<string>();
        for (var i = 0; i < text.Length;)
        {
            var end = text.IndexOf('\n', i);
            end = end < 0 ? text.Length : end + 1;
            lines.Add(text[i..end]);
            i = end;
        }
        return lines;
    }

    private static List<(char Kind, string Line)> Compare(List<string> a, List<string> b)
    {
        var head = 0;
        while (head < a.Count && head < b.Count && a[head] == b[head])
            head++;
        var tail = 0;
        while (tail < a.Count - head && tail < b.Count - head && a[^(tail + 1)] == b[^(tail + 1)])
            tail++;

        var n = a.Count - head - tail;
        var m = b.Count - head - tail;
        var result = a.Take(head).Select(l => (' ', l)).ToList();
        // The table is quadratic. A stretch this long is shown as removed and added instead.
        if ((long)n * m > 16_000_000)
        {
            result.AddRange(a.Skip(head).Take(n).Select(l => ('-', l)));
            result.AddRange(b.Skip(head).Take(m).Select(l => ('+', l)));
        }
        else
        {
            var common = new int[n + 1, m + 1];
            for (var i = n - 1; i >= 0; i--)
            {
                for (var j = m - 1; j >= 0; j--)
                    common[i, j] = a[head + i] == b[head + j] ? common[i + 1, j + 1] + 1 : Math.Max(common[i + 1, j], common[i, j + 1]);
            }
            int x = 0, y = 0;
            while (x < n || y < m)
            {
                if (x < n && y < m && a[head + x] == b[head + y])
                {
                    result.Add((' ', a[head + x]));
                    x++;
                    y++;
                }
                else if (x < n && (y == m || common[x + 1, y] >= common[x, y + 1]))
                    result.Add(('-', a[head + x++]));
                else
                    result.Add(('+', b[head + y++]));
            }
        }
        result.AddRange(a.Skip(a.Count - tail).Select(l => (' ', l)));
        return result;
    }
}
