using System.Globalization;
using System.Text;
using WolfMark.Core.Markdown;

namespace WolfMark.Core.Notes;

/// <summary>A note of the day as the day page reads it. <paramref name="Text"/> null: not read (a cloud-only file) – shown by its title.</summary>
/// <param name="Created">When the note was created, minutes of the day.</param>
/// <param name="IsSession">A Claude Code session note: its prompts go on the timeline one by one.</param>
/// <param name="Modified">
/// When the note was last changed, minutes of the day – only when that was on this day; null otherwise. The page
/// shows it as an event of its own (<see cref="DayEventKind.NoteEdit"/>) when it is at least
/// <see cref="DayPage.MinEditGap"/> minutes after <paramref name="Created"/>.
/// </param>
/// <param name="CreatedToday">False for a note of another day that was changed on this one: only its change is shown.</param>
public sealed record DayNote(string Path, int Created, string? Tag, string Title, bool IsSession, string? Text, int? Modified = null, bool CreatedToday = true);

public enum DayEventKind
{
    /// <summary>A note, whole, where it was created.</summary>
    Note,

    /// <summary>Where a note was last changed: its title, leading to it. No line joins it to where the note was created.</summary>
    NoteEdit,

    /// <summary>A prompt of a Claude Code session.</summary>
    TurnStart,

    /// <summary>The end of the turn: how long it took, the trace, the answer.</summary>
    TurnEnd,
}

/// <summary>What a session's lane does beside an event of the timeline.</summary>
public enum DayLane : byte
{
    None,

    /// <summary>The turn starts here and runs on.</summary>
    Start,

    /// <summary>The turn runs past this event.</summary>
    Run,

    /// <summary>The turn ends here.</summary>
    End,

    /// <summary>The turn starts here and has no end yet.</summary>
    Open,

    /// <summary>The turn starts here and was stopped by the user: a mark of its own, no lane and no end of its own.</summary>
    Interrupted,
}

/// <summary>
/// An event of the day page: its lines in the composed text (the header line first) and where it came from.
/// </summary>
/// <param name="Time">Minutes of the day; an end after midnight is past 24 h.</param>
/// <param name="SourceLine">The line of the note the header leads to (0-based).</param>
/// <param name="Joined">The end of a turn right under its own prompt: one block, no rule between them.</param>
/// <param name="Lanes">One mark per lane of the day (<see cref="DayPage.LaneCount"/>).</param>
/// <param name="Partner">
/// The index of the event this one belongs with, -1 when it stands alone: a prompt and the end of its turn, a
/// note and where it was changed later that day.
/// </param>
/// <param name="Until">When an interrupted turn was stopped (as <paramref name="Time"/>): it has no end event to say so.</param>
public sealed record DaySection(
    DayEventKind Kind,
    int FirstLine,
    int LineCount,
    int Time,
    string Path,
    int SourceLine,
    string? Tag,
    string? Project,
    bool Joined,
    IReadOnlyList<DayLane> Lanes,
    int Partner = -1,
    int? Until = null)
{
    public int LastLine => FirstLine + LineCount - 1;

    /// <summary>"09:27" – the hour of an end after midnight starts from 00 again.</summary>
    public string TimeText => Hours.ToString("00", CultureInfo.InvariantCulture) + ":" + Minutes.ToString("00", CultureInfo.InvariantCulture);

    public int Hours => Time / 60 % 24;

    public int Minutes => Time % 60;
}

/// <summary>Words the composed text needs, in the language of the app.</summary>
public sealed record DayPageLabels(string Untagged, string Unfinished, string Finished, string Edited)
{
    public static DayPageLabels Default { get; } = new("no tag", "unfinished", "finished", "edited");
}

/// <summary>
/// A day as one page (M9-02, ADR 0022): the day's notes whole and, between them, the prompts of its Claude Code
/// sessions – each at its own time, with the end of its turn (duration, trace, answer) as an event of its own, so
/// that what happened while Claude worked stands between the two. Sessions that run at the same time get a lane
/// each. Read-only: the text is composed for the editor to show, <see cref="Resolve"/> leads from a line back to
/// the note it came from. Pure – the caller reads the files.
/// </summary>
public sealed class DayPage
{
    /// <summary>Lanes drawn side by side; a session past them runs without a lane.</summary>
    public const int MaxLanes = 4;

    /// <summary>
    /// Minutes between a note's creation and its last change from which the change is an event of its own: writing
    /// the note down is not coming back to it.
    /// </summary>
    public const int MinEditGap = 10;

    /// <summary>An event's text folds from this many lines on (a note, a prompt) …</summary>
    public const int FoldFrom = 8;

    /// <summary>… to this many; the rest waits behind the toggle under the event's time.</summary>
    public const int FoldShown = 5;

    private readonly int[] _source;

    private DayPage(IReadOnlyList<string> lines, IReadOnlyList<DaySection> sections, IReadOnlyList<QuoteFold> folds, int[] source, int laneCount, int noteCount, int turnCount, int workedSeconds)
    {
        Lines = lines;
        Text = string.Join('\n', lines);
        Sections = sections;
        Folds = folds;
        _source = source;
        LaneCount = laneCount;
        NoteCount = noteCount;
        TurnCount = turnCount;
        WorkedSeconds = workedSeconds;
    }

    public static DayPage Empty { get; } = new([], [], [], [], 0, 0, 0, 0);

    /// <summary>The composed Markdown, lines joined by <c>\n</c>.</summary>
    public string Text { get; }

    /// <summary>The lines of <see cref="Text"/>.</summary>
    public IReadOnlyList<string> Lines { get; }

    public IReadOnlyList<DaySection> Sections { get; }

    /// <summary>
    /// The long events, folded when shown: the lines under the header of a note or a prompt of at least
    /// <see cref="FoldFrom"/> lines, of which <see cref="FoldShown"/> stay (a table is not cut, as in a quote). The
    /// end of a turn has none: its quote folds by the rule of quotes.
    /// </summary>
    public IReadOnlyList<QuoteFold> Folds { get; }

    /// <summary>Lines of <see cref="Text"/>.</summary>
    public int LineCount => _source.Length;

    /// <summary>The fold of the event whose text starts at a line.</summary>
    public QuoteFold? FoldStartingAt(int line)
    {
        foreach (var fold in Folds)
        {
            if (fold.FirstLine == line)
            {
                return fold;
            }

            if (fold.FirstLine > line)
            {
                break;
            }
        }

        return null;
    }

    /// <summary>Lanes the day needs (0 when no turn has an end to run to).</summary>
    public int LaneCount { get; }

    /// <summary>Notes shown whole (not the sessions).</summary>
    public int NoteCount { get; }

    /// <summary>Prompts of Claude Code sessions.</summary>
    public int TurnCount { get; }

    /// <summary>How long Claude worked that day, from the turns' own durations.</summary>
    public int WorkedSeconds { get; }

    public bool IsEmpty => Sections.Count == 0;

    /// <summary>The section a line of the composed text belongs to.</summary>
    public DaySection? SectionAt(int line)
    {
        int lo = 0, hi = Sections.Count - 1;
        while (lo <= hi)
        {
            var mid = (lo + hi) / 2;
            var s = Sections[mid];
            if (line < s.FirstLine)
            {
                hi = mid - 1;
            }
            else if (line > s.LastLine)
            {
                lo = mid + 1;
            }
            else
            {
                return s;
            }
        }

        return null;
    }

    /// <summary>The section whose header is <paramref name="line"/>.</summary>
    public DaySection? HeaderAt(int line) => SectionAt(line) is { } s && s.FirstLine == line ? s : null;

    /// <summary>The note and its line a line of the page came from; a header or an empty line leads to the start of its event.</summary>
    public (string Path, int Line)? Resolve(int line)
    {
        if (SectionAt(line) is not { } section)
        {
            return null;
        }

        var source = line < _source.Length ? _source[line] : -1;
        return (section.Path, source >= 0 ? source : section.SourceLine);
    }

    public static DayPage Compose(IReadOnlyList<DayNote> notes, DayPageLabels? labels = null)
    {
        labels ??= DayPageLabels.Default;
        var events = new List<Event>();
        int noteCount = 0, turnCount = 0, worked = 0;
        var parsed = new (string[]? Lines, SessionNote? Session)[notes.Count];
        for (var n = 0; n < notes.Count; n++)
        {
            var noteLines = notes[n].Text is null ? null : SplitLines(notes[n].Text!);
            parsed[n] = (noteLines, notes[n].IsSession && noteLines is not null ? SessionNoteTurns.Parse(noteLines) : null);
        }

        var unique = OneOfEach(parsed);
        for (var n = 0; n < notes.Count; n++)
        {
            var note = notes[n];
            var (lines, session) = parsed[n];
            if (session is null || session.Turns.Count == 0)
            {
                if (note.CreatedToday)
                {
                    noteCount++;
                    events.Add(new Event(DayEventKind.Note, note.Created, 1, events.Count, note, lines, null, null, -1));
                }

                // A session note is rewritten by the import, not by its reader: its last change is no event.
                if (!note.IsSession && note.Modified is { } modified && (!note.CreatedToday || modified - note.Created >= MinEditGap))
                {
                    events.Add(new Event(DayEventKind.NoteEdit, modified, 1, events.Count, note, lines, null, null, -1));
                }

                continue;
            }

            for (var t = 0; t < session.Turns.Count; t++)
            {
                var turn = session.Turns[t];
                if (!unique.Contains((n, t)))
                {
                    continue; // the same prompt of the same project at the same time is in another session note too
                }

                turnCount++;
                worked += turn.WorkedSeconds;
                var start = new Event(DayEventKind.TurnStart, turn.Start, 2, events.Count, note, lines, session.Project, turn, -1);
                events.Add(start);
                // A turn the user stopped is its prompt alone: no end of its own, no lane to it.
                if (turn.End is { } end && !turn.IsInterrupted)
                {
                    // An end before its start is past midnight; one in the same minute still comes after its prompt.
                    var time = end < turn.Start ? end + (24 * 60) : end;
                    events.Add(new Event(DayEventKind.TurnEnd, time, time == turn.Start ? 3 : 0, events.Count, note, lines, session.Project, turn, start.Seq));
                }
            }
        }

        // Times are minutes. Within one: what ends there and began earlier first, then the notes, then the prompts in
        // the order they were written – each with its own end right under it when the turn took less than a minute.
        // (All such ends after all the prompts of the minute made three quick turns in a row look like three at once.)
        events.Sort(static (a, b) =>
        {
            if (a.Time != b.Time)
            {
                return a.Time.CompareTo(b.Time);
            }

            var (groupA, groupB) = (Math.Min(a.Order, 2), Math.Min(b.Order, 2));
            if (groupA != groupB)
            {
                return groupA.CompareTo(groupB);
            }

            var (keyA, keyB) = (a.Order == 3 ? a.StartSeq : a.Seq, b.Order == 3 ? b.StartSeq : b.Seq);
            return keyA != keyB ? keyA.CompareTo(keyB) : a.Order.CompareTo(b.Order);
        });

        var laneOf = AssignLanes(events, out var laneCount);
        var text = new List<string>();
        var source = new List<int>();
        var sections = new List<DaySection>(events.Count);
        var folds = new List<QuoteFold>();
        var running = new int[laneCount]; // the start (Seq) running in each lane, -1 when free
        Array.Fill(running, -1);
        for (var e = 0; e < events.Count; e++)
        {
            var ev = events[e];
            var lanes = new DayLane[laneCount];
            for (var l = 0; l < laneCount; l++)
            {
                lanes[l] = running[l] >= 0 ? DayLane.Run : DayLane.None;
            }

            var key = ev.Kind == DayEventKind.TurnEnd ? ev.StartSeq : ev.Seq;
            if (laneOf.TryGetValue(key, out var lane))
            {
                if (ev.Kind == DayEventKind.TurnEnd)
                {
                    lanes[lane] = DayLane.End;
                    running[lane] = -1;
                }
                else if (ev.Turn!.IsOpen)
                {
                    lanes[lane] = DayLane.Open;
                }
                else if (ev.Turn.IsInterrupted)
                {
                    lanes[lane] = DayLane.Interrupted;
                }
                else
                {
                    lanes[lane] = DayLane.Start;
                    running[lane] = ev.Seq;
                }
            }

            if (text.Count > 0)
            {
                text.Add(string.Empty); // room between two events; belongs to the one above
                source.Add(-1);
                sections[^1] = sections[^1] with { LineCount = sections[^1].LineCount + 1 };
            }

            var first = text.Count;
            var joined = ev.Kind == DayEventKind.TurnEnd && e > 0 && events[e - 1].Seq == ev.StartSeq;
            var sourceLine = Append(ev, labels, text, source);
            if (ev.Kind is DayEventKind.Note or DayEventKind.TurnStart)
            {
                var body = text.Count - first - 1;
                if (body >= FoldFrom)
                {
                    var shown = QuoteFold.ShownOff(first + 1, text.Count - 1, FoldShown, i => text[i]);
                    if (body - shown >= FoldFrom - FoldShown)
                    {
                        folds.Add(new QuoteFold(first + 1, body, shown));
                    }
                }
            }
            int? until = ev.Kind == DayEventKind.TurnStart && ev.Turn is { IsInterrupted: true, End: { } stopped }
                ? (stopped < ev.Turn.Start ? stopped + (24 * 60) : stopped)
                : null;
            sections.Add(new DaySection(ev.Kind, first, text.Count - first, ev.Time, ev.Note.Path, sourceLine, ev.Note.Tag, ev.Project, joined, lanes, -1, until));
        }

        // Who belongs with whom: the end of a turn and its prompt, a note and its later change.
        var indexOf = new Dictionary<int, int>(events.Count);
        var noteAt = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var e = 0; e < events.Count; e++)
        {
            indexOf[events[e].Seq] = e;
            if (events[e].Kind == DayEventKind.Note)
            {
                noteAt[events[e].Note.Path] = e;
            }
        }

        for (var e = 0; e < events.Count; e++)
        {
            var ev = events[e];
            var partner = ev.Kind switch
            {
                DayEventKind.TurnEnd => indexOf[ev.StartSeq],
                DayEventKind.NoteEdit => noteAt.GetValueOrDefault(ev.Note.Path, -1),
                _ => -1,
            };
            if (partner >= 0)
            {
                sections[e] = sections[e] with { Partner = partner };
                sections[partner] = sections[partner] with { Partner = e };
            }
        }

        return new DayPage(text, sections, folds, [.. source], laneCount, noteCount, turnCount, worked);
    }

    /// <summary>
    /// The turns to show, one of each. A session that Claude Code carries on in a new transcript takes its whole
    /// history along, and the import makes a note of each transcript – so the same prompt is in two session notes
    /// (or three). The same prompt is one of the same project, written at the same minute, with the same text; of
    /// its copies the one that knows most is shown: one with an end before one still open before one without a turn
    /// (the older transcript often stops in the middle of the turn the newer one finished), the first among equals.
    /// </summary>
    private static HashSet<(int Note, int Turn)> OneOfEach((string[]? Lines, SessionNote? Session)[] parsed)
    {
        var best = new Dictionary<string, (int Note, int Turn, int Rank)>(StringComparer.Ordinal);
        for (var n = 0; n < parsed.Length; n++)
        {
            if (parsed[n] is not { Lines: { } lines, Session: { } session })
            {
                continue;
            }

            for (var t = 0; t < session.Turns.Count; t++)
            {
                var turn = session.Turns[t];
                var key = string.Join('\n', [session.Project ?? string.Empty, turn.Start.ToString(CultureInfo.InvariantCulture), .. lines.Skip(turn.PromptLine).Take(turn.PromptCount)]);
                var rank = turn.End is not null ? 2 : turn.IsOpen ? 1 : 0;
                if (!best.TryGetValue(key, out var known) || rank > known.Rank)
                {
                    best[key] = (n, t, rank);
                }
            }
        }

        return [.. best.Values.Select(b => (b.Note, b.Turn))];
    }

    /// <summary>
    /// A lane for every turn that has an end: the lowest one free at its start, kept until its end. An open turn
    /// and one the user stopped take a lane for their own event only. Past <see cref="MaxLanes"/> a turn has none.
    /// </summary>
    private static Dictionary<int, int> AssignLanes(List<Event> events, out int laneCount)
    {
        var laneOf = new Dictionary<int, int>();
        var busy = new bool[MaxLanes];
        laneCount = 0;
        foreach (var ev in events)
        {
            if (ev.Kind == DayEventKind.TurnEnd)
            {
                if (laneOf.TryGetValue(ev.StartSeq, out var used))
                {
                    busy[used] = false;
                }

                continue;
            }

            if (ev.Kind != DayEventKind.TurnStart || ev.Turn!.QuoteLine < 0)
            {
                continue;
            }

            var lane = Array.IndexOf(busy, false);
            if (lane < 0)
            {
                continue;
            }

            laneOf[ev.Seq] = lane;
            laneCount = Math.Max(laneCount, lane + 1);
            busy[lane] = !ev.Turn.IsOpen && !ev.Turn.IsInterrupted;
        }

        return laneOf;
    }

    /// <summary>Adds the event's header and body; returns the line of the note its header leads to.</summary>
    private static int Append(Event ev, DayPageLabels labels, List<string> text, List<int> source)
    {
        var note = ev.Note;
        var lines = ev.Lines;
        var tag = string.IsNullOrEmpty(note.Tag) ? labels.Untagged : note.Tag;
        switch (ev.Kind)
        {
            case DayEventKind.Note:
            {
                text.Add(tag);
                source.Add(-1);
                if (lines is null)
                {
                    text.Add(note.Title);
                    source.Add(-1);
                    return 0;
                }

                var from = SessionNoteTurns.FrontMatterLines(lines);
                var (first, count) = Trim(lines, from, lines.Length);
                AppendBody(lines, first, count, text, source);
                return count > 0 ? first : 0;
            }

            case DayEventKind.NoteEdit:
            {
                text.Add(tag + " · " + labels.Edited);
                source.Add(-1);
                text.Add(note.Title);
                source.Add(-1);
                return 0;
            }

            case DayEventKind.TurnStart:
            {
                var turn = ev.Turn!;
                var header = new StringBuilder(tag);
                if (!string.IsNullOrEmpty(ev.Project))
                {
                    header.Append(" · ").Append(ev.Project);
                }

                if (turn.IsOpen)
                {
                    header.Append(" · ").Append(turn.Mark ?? labels.Unfinished);
                }
                else if (turn.IsInterrupted)
                {
                    header.Append(" · ").Append(turn.Mark).Append(" · ").Append(turn.Duration);
                }

                text.Add(header.ToString());
                source.Add(-1);
                AppendBody(lines!, turn.PromptLine, turn.PromptCount, text, source);
                if (turn.IsInterrupted && (turn.Counts.Length > 0 || turn.QuoteCount > 1))
                {
                    // No end event: what the turn did before it was stopped stands under its prompt.
                    text.Add(string.Empty);
                    source.Add(-1);
                    AppendTrace(turn, lines!, text, source);
                }

                if ((turn.End is null || turn.IsInterrupted) && turn.TailCount > 0)
                {
                    // No end event to carry what follows the prompt (a compaction's summary).
                    text.Add(string.Empty);
                    source.Add(-1);
                    AppendBody(lines!, turn.TailLine, turn.TailCount, text, source);
                }

                return turn.HeadingLine;
            }

            default:
            {
                var turn = ev.Turn!;
                var header = new StringBuilder(string.IsNullOrEmpty(ev.Project) ? tag : ev.Project);
                header.Append(" · ").Append(turn.Mark ?? labels.Finished).Append(" · ").Append(turn.Duration);
                text.Add(header.ToString());
                source.Add(-1);

                AppendTrace(turn, lines!, text, source);
                if (turn.TailCount > 0)
                {
                    text.Add(string.Empty);
                    source.Add(-1);
                    AppendBody(lines!, turn.TailLine, turn.TailCount, text, source);
                }

                return turn.QuoteLine;
            }
        }
    }

    /// <summary>
    /// The quote of a turn without its first line's times: the turn's line says the times and the duration again –
    /// the header has them – so only its counts stay, as the quote's first line; the names and the answer follow.
    /// </summary>
    private static void AppendTrace(SessionTurn turn, string[] lines, List<string> text, List<int> source)
    {
        if (turn.Counts.Length > 0)
        {
            text.Add("> " + turn.Counts);
            source.Add(turn.QuoteLine);
        }

        var rest = turn.QuoteLine + 1;
        var restCount = turn.QuoteCount - 1;
        if (turn.Counts.Length == 0 && restCount > 0 && lines[rest].TrimEnd() == ">")
        {
            rest++; // the empty quote line that parted the counts from the answer
            restCount--;
        }

        AppendBody(lines, rest, restCount, text, source);
    }

    /// <summary>
    /// Lines of a note as they are. A code block left open would take the next event with it: it is closed here.
    /// </summary>
    private static void AppendBody(IReadOnlyList<string> lines, int first, int count, List<string> text, List<int> source)
    {
        var tokens = new List<MarkdownToken>();
        var state = LineState.Normal;
        for (var i = first; i < first + count; i++)
        {
            tokens.Clear();
            state = MarkdownLineLexer.Tokenize(lines[i], state, tokens);
            text.Add(lines[i]);
            source.Add(i);
        }

        if (state.Kind == LineStateKind.FencedCode)
        {
            text.Add(new string(state.FenceChar == '\0' ? '`' : state.FenceChar, Math.Max(3, state.FenceLength)));
            source.Add(-1);
        }
    }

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

    private static string[] SplitLines(string text) => text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n');

    private sealed record Event(DayEventKind Kind, int Time, int Order, int Seq, DayNote Note, string[]? Lines, string? Project, SessionTurn? Turn, int StartSeq);
}
