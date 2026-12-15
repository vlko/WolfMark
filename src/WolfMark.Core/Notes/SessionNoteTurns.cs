using WolfMark.Core.Markdown;
using WolfMark.Core.Text;

namespace WolfMark.Core.Notes;

/// <summary>
/// One prompt of a Claude Code session note and what followed it: the lines of the prompt under
/// <c>### HH:mm</c>, the quote with the turn's line (<c>&gt; 14:03 – 14:41 · 38 min · files 2</c>), the trace and the
/// answer, and what else stands before the next prompt (a compaction's quote). Lines are 0-based, of the note's file.
/// </summary>
/// <param name="HeadingLine">The line of <c>### HH:mm</c>.</param>
/// <param name="Start">When the prompt was written, minutes of the day.</param>
/// <param name="PromptLine">First line of the prompt; <paramref name="PromptCount"/> 0 when it is empty.</param>
/// <param name="QuoteLine">The turn's line, -1 when the turn left none (a local command, an older note).</param>
/// <param name="QuoteCount">Lines of the turn's quote, the turn's line included.</param>
/// <param name="End">When the turn ended, minutes of the day; null while it is open or when it left no line.</param>
/// <param name="Duration">"38 min" as written, null without an end.</param>
/// <param name="Mark">The word after the duration (interrupted, unfinished), in the language the note was written in.</param>
/// <param name="Counts">"files 2 · commands 12" as written, empty when the turn used no tools.</param>
/// <param name="TailLine">What follows the quote before the next prompt; <paramref name="TailCount"/> 0 when nothing does.</param>
public sealed record SessionTurn(
    int HeadingLine,
    int Start,
    int PromptLine,
    int PromptCount,
    int QuoteLine,
    int QuoteCount,
    int? End,
    string? Duration,
    string? Mark,
    string Counts,
    int TailLine,
    int TailCount)
{
    /// <summary>The turn has a line but no end yet: Claude still works, or the transcript ends in the turn.</summary>
    public bool IsOpen => QuoteLine >= 0 && End is null;

    /// <summary>
    /// The turn was stopped by the user: its mark is the word the import writes for that
    /// (<see cref="SessionNoteTurns.InterruptedWords"/>). The day page shows such a turn as its prompt alone.
    /// </summary>
    public bool IsInterrupted => End is not null && Mark is not null && SessionNoteTurns.InterruptedWords.Contains(Mark, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// How much the note knows of the turn: 0 a prompt nothing followed, 1 a turn still open, 2 one that has an end
    /// but never finished (its transcript stopped in it), 3 a turn that ended – finished or stopped by the user.
    /// Of two copies of a prompt the one that knows more is the one to keep (the import, the day page).
    /// </summary>
    public int Completeness =>
        QuoteLine < 0 ? 0
        : End is null ? 1
        : Mark is not null && SessionNoteTurns.UnfinishedWords.Contains(Mark, StringComparer.OrdinalIgnoreCase) ? 2
        : 3;

    /// <summary>How long Claude worked, in seconds, read back from <see cref="Duration"/>; 0 when it cannot be read.</summary>
    public int WorkedSeconds => SessionNoteTurns.ParseDuration(Duration);
}

/// <summary>The turns of a session note and the project in its heading.</summary>
public sealed record SessionNote(string? Project, IReadOnlyList<SessionTurn> Turns);

/// <summary>
/// Reads the prompts of a <c>ClaudeCode_HHmm.md</c> note back from its text (M9-02): the day page puts each of them
/// on the day's timeline at its own time. The shape is what <c>SessionNoteRenderer</c> writes; it is read
/// tolerantly – a note without <c>### HH:mm</c> headings (an older shape, one edited by hand) has no turns and is
/// shown as any other note. A heading inside front matter or a code block is text, not a prompt.
/// The same rule in Kotlin (<c>SessionNoteTurns.kt</c>), held together by <c>testdata/session-turns.json</c>.
/// </summary>
public static class SessionNoteTurns
{
    /// <summary>
    /// "interrupted" in the languages of the app, as the import writes it after a turn's duration (the resource
    /// <c>Claude_TurnInterrupted</c>). A note keeps the word of the language it was imported in, so all are known here.
    /// </summary>
    public static readonly IReadOnlyList<string> InterruptedWords = ["interrupted", "prerušené"];

    /// <summary>"unfinished" likewise (<c>Claude_TurnUnfinished</c>): a turn that has an end but never finished – the transcript stopped in it.</summary>
    public static readonly IReadOnlyList<string> UnfinishedWords = ["unfinished", "nedokončené"];

    private const string Dash = " – ";
    private const string Dot = " · ";

    public static SessionNote Parse(IReadOnlyList<string> lines)
    {
        // Which lines are plain text: a heading or a quote counts only outside front matter and code.
        var plain = new bool[lines.Count];
        var tokens = new List<MarkdownToken>();
        var state = LineState.DocumentStart;
        for (var i = 0; i < lines.Count; i++)
        {
            tokens.Clear();
            var next = MarkdownLineLexer.Tokenize(lines[i], state, tokens);
            plain[i] = state.Kind is LineStateKind.Normal or LineStateKind.DocumentStart
                && next.Kind is LineStateKind.Normal;
            state = next;
        }

        string? project = null;
        var headings = new List<(int Line, int Minutes)>();
        for (var i = 0; i < lines.Count; i++)
        {
            if (!plain[i])
            {
                continue;
            }

            var line = lines[i];
            if (line.StartsWith("### ", StringComparison.Ordinal) && ParseTime(line.AsSpan(4).TrimEnd()) is { } minutes)
            {
                headings.Add((i, minutes));
            }
            else if (project is null && headings.Count == 0 && line.StartsWith("# ", StringComparison.Ordinal))
            {
                var name = line[2..].Trim();
                project = name.Length > 0 ? name : null;
            }
        }

        var turns = new List<SessionTurn>(headings.Count);
        for (var h = 0; h < headings.Count; h++)
        {
            var (heading, start) = headings[h];
            var end = h + 1 < headings.Count ? headings[h + 1].Line : lines.Count;
            turns.Add(ReadTurn(lines, plain, heading, start, end));
        }

        return new SessionNote(project, turns);
    }

    /// <summary>Lines of front matter at the start of a note – the day page leaves them out.</summary>
    public static int FrontMatterLines(IReadOnlyList<string> lines) => FrontMatter.Parse(lines).LineCount;

    private static SessionTurn ReadTurn(IReadOnlyList<string> lines, bool[] plain, int heading, int start, int end)
    {
        var quote = -1;
        int? ended = null;
        string? duration = null;
        string? mark = null;
        var counts = string.Empty;
        for (var i = heading + 1; i < end; i++)
        {
            if (plain[i] && ReadTurnLine(lines[i], start, out ended, out duration, out mark, out counts))
            {
                quote = i;
                break;
            }
        }

        var (promptLine, promptCount) = Trim(lines, heading + 1, quote >= 0 ? quote : end);
        if (quote < 0)
        {
            return new SessionTurn(heading, start, promptLine, promptCount, -1, 0, null, null, null, string.Empty, end, 0);
        }

        var quoteEnd = quote + 1;
        while (quoteEnd < end && lines[quoteEnd].StartsWith('>'))
        {
            quoteEnd++;
        }

        var (tailLine, tailCount) = Trim(lines, quoteEnd, end);
        return new SessionTurn(heading, start, promptLine, promptCount, quote, quoteEnd - quote, ended, duration, mark, counts, tailLine, tailCount);
    }

    /// <summary><c>&gt; 14:03 – 14:41 · 38 min · interrupted · files 2</c> or <c>&gt; 14:03 – … · unfinished</c> of the prompt written at <paramref name="start"/>.</summary>
    private static bool ReadTurnLine(string line, int start, out int? end, out string? duration, out string? mark, out string counts)
    {
        end = null;
        duration = null;
        mark = null;
        counts = string.Empty;
        if (!line.StartsWith("> ", StringComparison.Ordinal) || line.Length < 7 + Dash.Length || ParseTime(line.AsSpan(2, 5)) != start
            || !line.AsSpan(7).StartsWith(Dash, StringComparison.Ordinal))
        {
            return false;
        }

        var rest = line[(7 + Dash.Length)..];
        var cut = rest.IndexOf(Dot, StringComparison.Ordinal);
        var to = cut < 0 ? rest : rest[..cut];
        var parts = cut < 0 ? [] : rest[(cut + Dot.Length)..].Split(Dot);
        var first = 0;
        if (to == "…")
        {
            // An open turn: no end, no duration – only the word.
        }
        else if (ParseTime(to) is { } minutes && parts.Length > 0)
        {
            end = minutes;
            duration = parts[0].Trim();
            first = 1;
        }
        else
        {
            return false;
        }

        if (first < parts.Length && !IsCount(parts[first]))
        {
            mark = parts[first].Trim();
            first++;
        }

        counts = string.Join(Dot, parts.Skip(first).Select(p => p.Trim()));
        return true;
    }

    /// <summary>"files 2": a word and a number – what tells a count from the word that marks the turn.</summary>
    private static bool IsCount(string part)
    {
        var text = part.AsSpan().Trim();
        var space = text.LastIndexOf(' ');
        if (space <= 0 || space == text.Length - 1)
        {
            return false;
        }

        foreach (var c in text[(space + 1)..])
        {
            if (!char.IsAsciiDigit(c))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>"HH:mm" as minutes of the day, null for anything else.</summary>
    private static int? ParseTime(ReadOnlySpan<char> text)
    {
        if (text.Length != 5 || text[2] != ':' || !char.IsAsciiDigit(text[0]) || !char.IsAsciiDigit(text[1])
            || !char.IsAsciiDigit(text[3]) || !char.IsAsciiDigit(text[4]))
        {
            return null;
        }

        var hours = ((text[0] - '0') * 10) + (text[1] - '0');
        var minutes = ((text[3] - '0') * 10) + (text[4] - '0');
        return hours < 24 && minutes < 60 ? (hours * 60) + minutes : null;
    }

    /// <summary>"12 s", "38 min", "2 h", "2 h 5 min" in seconds; 0 for anything else.</summary>
    public static int ParseDuration(string? duration)
    {
        if (string.IsNullOrWhiteSpace(duration))
        {
            return 0;
        }

        var words = duration.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length % 2 != 0)
        {
            return 0;
        }

        var seconds = 0;
        for (var i = 0; i < words.Length; i += 2)
        {
            if (!int.TryParse(words[i], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var number))
            {
                return 0;
            }

            switch (words[i + 1])
            {
                case "s": seconds += number; break;
                case "min": seconds += number * 60; break;
                case "h": seconds += number * 3600; break;
                default: return 0;
            }
        }

        return seconds;
    }

    /// <summary>The lines of [from, to) without the empty ones at both ends.</summary>
    private static (int Line, int Count) Trim(IReadOnlyList<string> lines, int from, int to)
    {
        while (from < to && string.IsNullOrWhiteSpace(lines[from]))
        {
            from++;
        }

        while (to > from && string.IsNullOrWhiteSpace(lines[to - 1]))
        {
            to--;
        }

        return (from, to - from);
    }
}
