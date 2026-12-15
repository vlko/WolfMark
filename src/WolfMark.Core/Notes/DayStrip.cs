namespace WolfMark.Core.Notes;

public enum DayBandKind
{
    /// <summary>A note, from where it was created to where it was last changed that day.</summary>
    Note,

    /// <summary>A turn of a Claude Code session, from its prompt to its end.</summary>
    Turn,
}

/// <summary>A stretch of the day on the strip. Minutes of the day, <paramref name="End"/> at most 24 h.</summary>
/// <param name="Row">The row within its zone (notes, turns): what overlaps in time is in different rows.</param>
/// <param name="Section">The event of the page a click on the band leads to: the note, the prompt.</param>
/// <param name="Open">A turn with no end yet: it runs to now (today) or is a mark at its start.</param>
/// <param name="Interrupted">A turn the user stopped: it runs to where it was stopped, drawn fainter than one that finished.</param>
public sealed record DayBand(DayBandKind Kind, int Start, int End, int Row, string? Tag, string? Project, int Section, bool Open, bool Interrupted = false);

/// <summary>
/// The day at a glance (M9-02, ADR 0022): the 24 hours as one strip above the day page – what was worked on from
/// when to when, by tag. A turn of a Claude Code session is a band from its prompt to its end; a note is one from
/// where it was created to where it was last changed that day (an estimate: the file knows no more). An event
/// without a stretch of time (a prompt nothing followed) is not on it. The strip has two zones, notes and turns;
/// a zone has as many rows as the day needs at once – no limit, ten sessions side by side are ten rows – and
/// whoever draws it shares the zone's height among them. Pure: made from the page.
/// </summary>
public sealed class DayStrip
{
    public const int DayMinutes = 24 * 60;

    /// <summary>Rows drawn apart in a zone; bands of the rows past them are drawn over the last one.</summary>
    public const int MaxDrawnRows = 12;

    private readonly int[] _times;

    private DayStrip(IReadOnlyList<DayBand> bands, int noteRows, int turnRows, int[] times, int? now)
    {
        Bands = bands;
        NoteRows = noteRows;
        TurnRows = turnRows;
        _times = times;
        Now = now;
    }

    public static DayStrip Empty { get; } = new([], 0, 0, [], null);

    public IReadOnlyList<DayBand> Bands { get; }

    /// <summary>Rows the notes need (0 without notes).</summary>
    public int NoteRows { get; }

    /// <summary>Rows the turns need: the most sessions that ran at once.</summary>
    public int TurnRows { get; }

    /// <summary>The minute of now when the day is today, for the mark of the present; null for another day.</summary>
    public int? Now { get; }

    /// <param name="nowMinute">The minute of the day it is now, when the page is today's: an open turn runs up to it.</param>
    public static DayStrip From(DayPage page, int? nowMinute)
    {
        var sections = page.Sections;
        if (sections.Count == 0)
        {
            return nowMinute is null ? Empty : new DayStrip([], 0, 0, [], Clamp(nowMinute.Value));
        }

        var bands = new List<DayBand>();
        var times = new int[sections.Count];
        var noteRows = new List<RowState>(); // the last band of each row
        var turnRows = new List<RowState>();
        var rowOfSession = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < sections.Count; i++)
        {
            var s = sections[i];
            var start = Clamp(s.Time);
            times[i] = start;
            switch (s.Kind)
            {
                case DayEventKind.Note:
                {
                    var end = s.Partner >= 0 ? Math.Max(start, Clamp(sections[s.Partner].Time)) : start;
                    bands.Add(new DayBand(DayBandKind.Note, start, end, Row(noteRows, start, end, -1, null), s.Tag, null, i, false));
                    break;
                }

                case DayEventKind.NoteEdit when s.Partner < 0:
                    // A note of another day, changed on this one: only where it was changed is known here.
                    bands.Add(new DayBand(DayBandKind.Note, start, start, Row(noteRows, start, start, -1, null), s.Tag, null, i, false));
                    break;

                case DayEventKind.TurnStart:
                {
                    var open = s.Partner < 0 && s.Lanes.Contains(DayLane.Open);
                    var interrupted = s.Partner < 0 && s.Until is not null;
                    if (s.Partner < 0 && !open && !interrupted)
                    {
                        break; // a prompt nothing followed (a local command): no stretch of time to show
                    }

                    var end = open ? Math.Max(start, Clamp(nowMinute ?? start))
                        : interrupted ? Math.Max(start, Clamp(s.Until!.Value))
                        : Math.Max(start, Clamp(sections[s.Partner].Time));
                    var row = Row(turnRows, start, end, rowOfSession.GetValueOrDefault(s.Path, -1), s.Path);
                    rowOfSession[s.Path] = row;
                    bands.Add(new DayBand(DayBandKind.Turn, start, end, row, s.Tag, s.Project, i, open, interrupted));
                    break;
                }
            }
        }

        return new DayStrip(bands, noteRows.Count, turnRows.Count, times, nowMinute is { } now ? Clamp(now) : null);
    }

    /// <summary>The event a minute of the strip leads to: the first one at or after it, else the last; -1 on an empty day.</summary>
    public int SectionAt(int minute)
    {
        for (var i = 0; i < _times.Length; i++)
        {
            if (_times[i] >= minute)
            {
                return i;
            }
        }

        return _times.Length - 1;
    }

    /// <summary>
    /// The part of the day in view: from the time of the event the first visible line belongs to, to that of the
    /// last one's. Null for an empty page.
    /// </summary>
    public static (int From, int To)? VisibleSpan(DayPage page, int firstLine, int lastLine)
    {
        if (page.Sections.Count == 0)
        {
            return null;
        }

        var last = page.Sections[^1];
        var first = page.SectionAt(Math.Max(0, firstLine)) ?? last;
        var end = page.SectionAt(Math.Max(0, lastLine)) ?? last;
        var from = Clamp(first.Time);
        return (from, Math.Max(from, Clamp(end.Time)));
    }

    private static int Clamp(int minute) => Math.Clamp(minute, 0, DayMinutes);

    /// <summary>
    /// The row of a band: the one it would like (its session's last) when that is free, else the lowest free one,
    /// else a new one. Times are minutes: a band of no length still takes its minute – two notes of the same
    /// minute get a row each – but not against its own session, whose quick turns of one minute follow each other
    /// in one row.
    /// </summary>
    private static int Row(List<RowState> rows, int start, int end, int preferred, string? owner)
    {
        var row = -1;
        if (preferred >= 0 && preferred < rows.Count)
        {
            var last = rows[preferred];
            if (last.BusyUntil <= start || (owner is not null && last.Owner == owner && last.End <= start))
            {
                row = preferred;
            }
        }

        for (var r = 0; row < 0 && r < rows.Count; r++)
        {
            if (rows[r].BusyUntil <= start)
            {
                row = r;
            }
        }

        var state = new RowState(Math.Max(end, start + 1), end, owner);
        if (row < 0)
        {
            rows.Add(state);
            return rows.Count - 1;
        }

        rows[row] = state;
        return row;
    }

    /// <summary>The last band of a row: until when the row is taken, when the band really ended, whose it was.</summary>
    private readonly record struct RowState(int BusyUntil, int End, string? Owner);
}
