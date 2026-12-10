namespace WolfMark.Core.Markdown;

public enum DiffKind
{
    /// <summary>The line is in both versions.</summary>
    Same,

    /// <summary>Only in the first version (the one being edited here).</summary>
    Mine,

    /// <summary>Only in the second version (the one that arrived).</summary>
    Theirs,

    /// <summary>Unchanged lines left out between two changes; <see cref="DiffLine.Text"/> is their count.</summary>
    Gap,
}

public readonly record struct DiffLine(DiffKind Kind, string Text);

/// <summary>
/// A line-by-line difference of two versions of a note, for the conflict of an open note (ADR 0020): what only the
/// editor has, what only the file has, and the unchanged lines around. The same rule in Kotlin (<c>LineDiff.kt</c>,
/// the phone's conflict screen), held together by <c>testdata/line-diff.json</c>.
/// </summary>
public static class LineDiff
{
    public const string MarkMine = "<<<<<<<";

    public const string MarkBetween = "=======";

    public const string MarkTheirs = ">>>>>>>";

    private const long MaxCells = 4_000_000L;

    /// <summary>Every line of both texts in order, each marked as shared or as belonging to one side.</summary>
    public static List<DiffLine> Diff(string mine, string theirs)
    {
        var a = mine.Split('\n');
        var b = theirs.Split('\n');
        var head = 0;
        while (head < a.Length && head < b.Length && a[head] == b[head])
        {
            head++;
        }

        var tail = 0;
        while (tail < a.Length - head && tail < b.Length - head && a[a.Length - 1 - tail] == b[b.Length - 1 - tail])
        {
            tail++;
        }

        var result = new List<DiffLine>(a.Length + b.Length);
        for (var i = 0; i < head; i++)
        {
            result.Add(new DiffLine(DiffKind.Same, a[i]));
        }

        Middle(a.AsSpan(head, a.Length - tail - head), b.AsSpan(head, b.Length - tail - head), result);
        for (var i = a.Length - tail; i < a.Length; i++)
        {
            result.Add(new DiffLine(DiffKind.Same, a[i]));
        }

        return result;
    }

    /// <summary>Longest common subsequence of the differing middle; texts too large for the table are shown as replaced whole.</summary>
    private static void Middle(ReadOnlySpan<string> a, ReadOnlySpan<string> b, List<DiffLine> result)
    {
        var n = a.Length;
        var m = b.Length;
        if (n == 0 || m == 0 || (long)n * m > MaxCells)
        {
            foreach (var line in a)
            {
                result.Add(new DiffLine(DiffKind.Mine, line));
            }

            foreach (var line in b)
            {
                result.Add(new DiffLine(DiffKind.Theirs, line));
            }

            return;
        }

        var width = m + 1;
        var table = new int[(n + 1) * width];
        for (var x = n - 1; x >= 0; x--)
        {
            for (var y = m - 1; y >= 0; y--)
            {
                table[(x * width) + y] = a[x] == b[y]
                    ? table[((x + 1) * width) + y + 1] + 1
                    : Math.Max(table[((x + 1) * width) + y], table[(x * width) + y + 1]);
            }
        }

        var i = 0;
        var j = 0;
        while (i < n && j < m)
        {
            if (a[i] == b[j])
            {
                result.Add(new DiffLine(DiffKind.Same, a[i]));
                i++;
                j++;
            }
            else if (table[((i + 1) * width) + j] >= table[(i * width) + j + 1])
            {
                result.Add(new DiffLine(DiffKind.Mine, a[i++]));
            }
            else
            {
                result.Add(new DiffLine(DiffKind.Theirs, b[j++]));
            }
        }

        while (i < n)
        {
            result.Add(new DiffLine(DiffKind.Mine, a[i++]));
        }

        while (j < m)
        {
            result.Add(new DiffLine(DiffKind.Theirs, b[j++]));
        }
    }

    /// <summary>
    /// Both versions in one text, to be put right by hand: what they share once, and every place where they differ
    /// as a block between markers, the way version control shows a conflict. A side that has nothing at such a place
    /// leaves its half empty.
    /// </summary>
    public static string Merged(string mine, string theirs, string mineLabel, string theirsLabel)
    {
        var lines = new List<string>();
        var mineRun = new List<string>();
        var theirsRun = new List<string>();

        void Flush()
        {
            if (mineRun.Count == 0 && theirsRun.Count == 0)
            {
                return;
            }

            lines.Add($"{MarkMine} {mineLabel}");
            lines.AddRange(mineRun);
            lines.Add(MarkBetween);
            lines.AddRange(theirsRun);
            lines.Add($"{MarkTheirs} {theirsLabel}");
            mineRun.Clear();
            theirsRun.Clear();
        }

        foreach (var line in Diff(mine, theirs))
        {
            switch (line.Kind)
            {
                case DiffKind.Mine:
                    mineRun.Add(line.Text);
                    break;
                case DiffKind.Theirs:
                    theirsRun.Add(line.Text);
                    break;
                default:
                    Flush();
                    lines.Add(line.Text);
                    break;
            }
        }

        Flush();
        return string.Join('\n', lines);
    }

    /// <summary>
    /// True while a text still has a block of <see cref="Merged"/> in it – a note in that state is not finished.
    /// (A lone line of equals signs is ordinary Markdown: only the opening and the closing marker together count.)
    /// </summary>
    public static bool HasMarkers(string text)
    {
        var opened = false;
        foreach (var range in text.AsSpan().Split('\n'))
        {
            var line = text.AsSpan(range);
            if (IsMarker(line, MarkMine))
            {
                opened = true;
            }

            if (opened && IsMarker(line, MarkTheirs))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsMarker(ReadOnlySpan<char> line, string mark) =>
        line.StartsWith(mark, StringComparison.Ordinal) && (line.Length == mark.Length || line[mark.Length] == ' ');

    /// <summary>
    /// The difference with long unchanged stretches folded: <paramref name="context"/> lines stay around every
    /// change, the rest become one <see cref="DiffKind.Gap"/> line carrying their count.
    /// </summary>
    public static List<DiffLine> Compact(IReadOnlyList<DiffLine> lines, int context = 2)
    {
        var keep = new bool[lines.Count];
        for (var i = 0; i < lines.Count; i++)
        {
            if (lines[i].Kind != DiffKind.Same)
            {
                for (var k = Math.Max(0, i - context); k <= Math.Min(lines.Count - 1, i + context); k++)
                {
                    keep[k] = true;
                }
            }
        }

        var result = new List<DiffLine>();
        var skipped = 0;
        for (var i = 0; i < lines.Count; i++)
        {
            if (keep[i])
            {
                if (skipped > 0)
                {
                    result.Add(new DiffLine(DiffKind.Gap, skipped.ToString(System.Globalization.CultureInfo.InvariantCulture)));
                }

                skipped = 0;
                result.Add(lines[i]);
            }
            else
            {
                skipped++;
            }
        }

        if (skipped > 0)
        {
            result.Add(new DiffLine(DiffKind.Gap, skipped.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        }

        return result;
    }
}
