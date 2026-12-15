using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.Logging;
using WolfMark.App.Infrastructure;
using WolfMark.Core.Notes;
using WolfMark.Index.Queries;

namespace WolfMark.App.ViewModels;

/// <summary>
/// The day page (M9-02, ADR 0022): a day as one read-only page – its notes whole, the prompts of its Claude Code
/// sessions between them at their own times, and where a note was changed later. The files are read here, off the
/// UI thread; the page itself is composed by <see cref="DayPage"/>.
/// </summary>
internal sealed partial class DayPageViewModel : ObservableObject
{
    /// <summary>Notes of other days changed on the shown one that get an event: a bulk change (a sync, a renamed tag) is not a day's work.</summary>
    private const int MaxChangedElsewhere = 20;

    private readonly AppHost _host;
    private readonly ILogger _logger;
    private int _generation;

    public DayPageViewModel(AppHost host)
    {
        _host = host;
        _logger = host.Loggers.CreateLogger<DayPageViewModel>();
    }

    /// <summary>The page was composed anew. True: the same day as before (a refresh) – the view stays where it is.</summary>
    public event EventHandler<bool>? PageChanged;

    public DateOnly Day { get; private set; }

    /// <summary>The tag the page is narrowed to, null for all.</summary>
    public string? Tag { get; private set; }

    public DayPage Page { get; private set; } = DayPage.Empty;

    /// <summary>The 24 hours of the shown day as bands, for the strip above the page.</summary>
    public DayStrip Strip { get; private set; } = DayStrip.Empty;

    /// <summary>The stretches of the shown day outside the working hours of the settings (minutes of the day): the strip shades them.</summary>
    public IReadOnlyList<(int From, int To)> OffHours { get; private set; } = [];

    /// <summary>The working hours were changed in the settings: what is outside them on the shown day, anew.</summary>
    public void RefreshOffHours() =>
        OffHours = WolfMark.Core.Calendar.WorkHours.OffSpans(_host.Settings.Current.WorkHours, Day.DayOfWeek);

    /// <summary>The nearest day with notes before the shown one; null when there is none – ‹ has nowhere to go.</summary>
    [ObservableProperty]
    public partial DateOnly? PreviousDay { get; private set; }

    [ObservableProperty]
    public partial DateOnly? NextDay { get; private set; }

    /// <summary>"DAY PAGE · NOTES 2 · CLAUDE CODE 3 · 46 MIN" under the buttons.</summary>
    [ObservableProperty]
    public partial string Summary { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsEmpty { get; private set; } = true;

    /// <summary>What the page says when the day has no notes: where ‹ › lead.</summary>
    [ObservableProperty]
    public partial string EmptyHint { get; private set; } = string.Empty;

    /// <summary>The note and its line behind a line of the page.</summary>
    public (string Path, int Line)? Resolve(int line) => Page.Resolve(line);

    public async Task LoadAsync(DateOnly day, string? tag)
    {
        var generation = ++_generation;
        var same = day == Day && TagEquals(tag, Tag) && !ReferenceEquals(Page, DayPage.Empty);
        var ct = _host.ShutdownToken;
        DayPage page;
        DateOnly? previous, next;
        try
        {
            await _host.DatabaseReady;
            (page, previous, next) = await Task.Run(() => ReadAsync(day, tag, ct), ct);
        }
        catch (OperationCanceledException)
        {
            return; // shutting down
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Microsoft.Data.Sqlite.SqliteException or ObjectDisposedException)
        {
            // The index is being rebuilt or moved: the next index change loads the page again.
            _logger.LogWarning(ex, "Day page of {Day} could not be read", day);
            return;
        }

        if (generation != _generation)
        {
            return;
        }

        Day = day;
        Tag = tag;
        Page = page;
        var now = _host.Time.GetLocalNow();
        Strip = DayStrip.From(page, DateOnly.FromDateTime(now.DateTime) == day ? (now.Hour * 60) + now.Minute : null);
        RefreshOffHours();
        PreviousDay = previous;
        NextDay = next;
        IsEmpty = page.IsEmpty;
        Summary = Summarize(page, tag);
        EmptyHint = page.IsEmpty ? Hint(previous, next) : string.Empty;
        PageChanged?.Invoke(this, same);
    }

    private async Task<(DayPage Page, DateOnly? Previous, DateOnly? Next)> ReadAsync(DateOnly day, string? tag, CancellationToken ct)
    {
        var history = _host.History;
        var summaries = await history.GetDayAsync(day, ct, tag).ConfigureAwait(false);
        var from = day.ToDateTime(TimeOnly.MinValue, DateTimeKind.Local).ToUniversalTime().Ticks;
        var to = day.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Local).ToUniversalTime().Ticks;
        var changed = await history.GetChangedOnDayAsync(day, from, to, tag, MaxChangedElsewhere, ct).ConfigureAwait(false);

        var notes = new List<DayNote>(summaries.Count + changed.Count);
        foreach (var s in summaries)
        {
            string? text = null;
            // A cloud-only file is not downloaded for the page: it is shown by its title.
            if (!s.IsPlaceholder && NotePath.TryParse(s.RelativePath, out var path))
            {
                try
                {
                    text = await _host.Engine.ReadAsync(path, ct).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    _logger.LogDebug(ex, "Day page: {Path} could not be read", s.RelativePath);
                }
            }

            notes.Add(new DayNote(s.RelativePath, MinutesOf(s.CreatedAt), s.PrimaryTag, s.Title, s.IsClaudeCode, text, ModifiedOn(s, day)));
        }

        foreach (var s in changed)
        {
            if (ModifiedOn(s, day) is { } modified)
            {
                notes.Add(new DayNote(s.RelativePath, MinutesOf(s.CreatedAt), s.PrimaryTag, s.Title, false, null, modified, CreatedToday: false));
            }
        }

        var labels = new DayPageLabels(Strings.Get(R.Tag_None), Strings.Get(R.Claude_TurnUnfinished), Strings.Get(R.Day_Finished), Strings.Get(R.Day_Edited));
        var page = DayPage.Compose(notes, labels);
        var previous = await history.GetAdjacentDayAsync(day, forward: false, tag, ct).ConfigureAwait(false);
        var next = await history.GetAdjacentDayAsync(day, forward: true, tag, ct).ConfigureAwait(false);
        return (page, previous, next);
    }

    private static int MinutesOf(DateTime time) => (time.Hour * 60) + time.Minute;

    /// <summary>The minute of the day the file was last changed, when that was on <paramref name="day"/>.</summary>
    private static int? ModifiedOn(NoteSummary note, DateOnly day)
    {
        var modified = note.ModifiedAt;
        return DateOnly.FromDateTime(modified) == day ? MinutesOf(modified) : null;
    }

    private static bool TagEquals(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    /// <summary>The word before the number, as in the trace of a turn: the same form for every count.</summary>
    private static string Summarize(DayPage page, string? tag)
    {
        var parts = new List<string> { Strings.Get(R.Day_Title) };
        if (tag is not null)
        {
            parts.Add("#" + tag);
        }

        if (page.NoteCount > 0)
        {
            parts.Add(Strings.Get(R.Day_Notes) + " " + page.NoteCount.ToString(CultureInfo.CurrentCulture));
        }

        if (page.TurnCount > 0)
        {
            parts.Add("Claude Code " + page.TurnCount.ToString(CultureInfo.CurrentCulture));
            if (page.WorkedSeconds >= 60)
            {
                parts.Add(FormatWorked(page.WorkedSeconds));
            }
        }

        return string.Join(" · ", parts);
    }

    /// <summary>"46 min", "2 h 5 min" – the units of a turn's own duration.</summary>
    internal static string FormatWorked(int seconds)
    {
        var minutes = (seconds + 30) / 60;
        if (minutes < 60)
        {
            return minutes.ToString(CultureInfo.InvariantCulture) + " min";
        }

        var hours = (minutes / 60).ToString(CultureInfo.InvariantCulture) + " h";
        return minutes % 60 == 0 ? hours : hours + " " + (minutes % 60).ToString(CultureInfo.InvariantCulture) + " min";
    }

    /// <summary>
    /// What a band of the strip says under the pointer: "09:27 – 15:30 · praca · Plán", "11:20 – 11:58 · ClaudeCode ·
    /// WolfMark · 38 min", "14:10 – … · ClaudeCode · WolfMark · unfinished".
    /// </summary>
    internal static string BandTip(DayPage page, DayBand band)
    {
        static string Time(int minute) => (minute / 60 % 24).ToString("00", CultureInfo.InvariantCulture) + ":" + (minute % 60).ToString("00", CultureInfo.InvariantCulture);

        var parts = new List<string>(4);
        if (band.Kind == DayBandKind.Turn)
        {
            var section = page.Sections[band.Section];
            var end = section.Partner >= 0 ? page.Sections[section.Partner] : null;
            parts.Add(Time(band.Start) + " – " + (band.Interrupted ? Time(band.End) : end is null ? "…" : end.TimeText));
            parts.Add(string.IsNullOrEmpty(band.Tag) ? "Claude Code" : band.Tag);
            if (!string.IsNullOrEmpty(band.Project))
            {
                parts.Add(band.Project);
            }

            parts.Add(band.Interrupted ? Strings.Get(R.Claude_TurnInterrupted)
                : end is null ? Strings.Get(R.Claude_TurnUnfinished)
                : FormatWorked(Math.Max(0, end.Time - section.Time) * 60));
            return string.Join(" · ", parts);
        }

        parts.Add(band.End > band.Start ? Time(band.Start) + " – " + Time(band.End) : Time(band.Start));
        parts.Add(string.IsNullOrEmpty(band.Tag) ? Strings.Get(R.Tag_None) : band.Tag);
        var note = page.Sections[band.Section];
        if (note.FirstLine + 1 <= note.LastLine && page.Lines[note.FirstLine + 1].TrimStart('#', ' ') is { Length: > 0 } title)
        {
            parts.Add(title.Length > 60 ? title[..60] + "…" : title);
        }

        return string.Join(" · ", parts);
    }

    private static string Hint(DateOnly? previous, DateOnly? next)
    {
        var culture = CultureInfo.CurrentCulture;
        var parts = new List<string>(2);
        if (previous is { } p)
        {
            parts.Add("‹ " + p.ToString("D", culture));
        }

        if (next is { } n)
        {
            parts.Add(n.ToString("D", culture) + " ›");
        }

        return string.Join("   ·   ", parts);
    }
}
