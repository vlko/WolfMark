using WolfMark.App;
using WolfMark.App.ViewModels;
using WolfMark.Core.Calendar;
using WolfMark.Core.Notes;

namespace WolfMark.Presentation.Tests;

/// <summary>
/// M9-02: the day page – a day as one read-only page that fills the window. ‹ › move by days that have notes, a
/// picked line opens its note and brings the usual layout back.
/// </summary>
public sealed class DayPageTests : IAsyncLifetime
{
    // Days far from the demo data, so that only the notes written here are on them.
    private static readonly DateTime First = new(2021, 3, 9, 9, 27, 0, DateTimeKind.Local);
    private static readonly DateTime Second = new(2021, 3, 12, 8, 0, 0, DateTimeKind.Local);
    private static readonly DateTime Third = new(2021, 3, 20, 10, 0, 0, DateTimeKind.Local);
    private readonly string _demo = Directory.CreateTempSubdirectory("wolfmark-day-").FullName;
    private AppHost _host = null!;
    private MainViewModel _vm = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static DateOnly DayOf(DateTime time) => DateOnly.FromDateTime(time);

    public async ValueTask InitializeAsync()
    {
        _host = await AppHost.CreateAsync(_demo);
        _vm = new MainViewModel(_host);
        _host.StartBackground();
        await _host.DatabaseReady.WaitAsync(TimeSpan.FromSeconds(30), Ct);
        await _host.Indexer.FullScanAsync(null, Ct);
        await _vm.InitializeAsync();
    }

    public async ValueTask DisposeAsync()
    {
        await _host.DisposeAsync();
        try
        {
            Directory.Delete(_demo, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private async Task<NotePath> WriteAsync(DateTime created, string? tag, string text, DateTime? modified = null)
    {
        var path = await _host.Engine.CreateAsync(created, tag, text, Ct);
        File.SetLastWriteTime(_host.Engine.GetFullPath(path), modified ?? created);
        return path;
    }

    private async Task<NotePath> WriteSessionAsync(DateTime created, string body)
    {
        var text = "---\nsource: claudecode\nsession: abc\n---\n# WolfMark\n\n> Claude Code · /src/WolfMark · abc\n" + body;
        return await WriteAsync(created, "ClaudeCode", text);
    }

    private string[] Headers() =>
        [.. _vm.Day.Page.Sections.Select(s => $"{s.TimeText} {s.Kind} {_vm.Day.Page.Text.Split('\n')[s.FirstLine]}")];

    [Fact]
    public async Task The_page_shows_the_day_as_a_timeline_of_notes_turns_and_later_changes()
    {
        await WriteAsync(First, "praca", "# Plán\n\ntext", modified: First.AddHours(6));
        await WriteAsync(First.AddHours(2), null, "Krátka");
        await WriteSessionAsync(First.AddHours(1), "\n### 10:30\n\nZrefaktoruj indexer.\n\n> 10:30 – 11:40 · 1 h 10 min · súbory 2\n> - súbory: `a.cs`, `b.cs`\n");
        await WriteAsync(First.AddDays(-2), "doma", "# Staršia", modified: First.AddHours(5));
        await _host.Indexer.FullScanAsync(null, Ct);
        await _vm.SelectDayAsync(DayOf(First));

        await _vm.ToggleDayPageAsync();

        Assert.True(_vm.IsDayPage);
        Assert.False(_vm.Day.IsEmpty);
        Assert.Equal(
        [
            "09:27 Note praca",
            "10:30 TurnStart ClaudeCode · WolfMark",
            "11:27 Note " + Strings("Tag_None"),
            "11:40 TurnEnd WolfMark · " + Strings("Day_Finished") + " · 1 h 10 min",
            "14:27 NoteEdit doma · " + Strings("Day_Edited"),
            "15:27 NoteEdit praca · " + Strings("Day_Edited"),
        ], Headers());
        Assert.Contains("Claude Code 1", _vm.Day.Summary);
        Assert.Contains("1 h 10 min", _vm.Day.Summary);
    }

    private static string Strings(string key) => WolfMark.App.Infrastructure.Strings.Get(key);

    [Fact]
    public async Task Arrows_move_between_days_that_have_notes_and_stop_at_the_ends()
    {
        // The demo data are of this month; these three days lie years before them.
        await WriteAsync(First, "praca", "A");
        await WriteAsync(Second, "doma", "B");
        await WriteAsync(Third, "praca", "C");
        await _host.Indexer.FullScanAsync(null, Ct);
        await _vm.SelectDayAsync(DayOf(Second));
        await _vm.ToggleDayPageAsync();

        Assert.Equal(DayOf(First), _vm.Day.PreviousDay);
        Assert.Equal(DayOf(Third), _vm.Day.NextDay);

        await _vm.MoveCalendarAsync(-1);
        Assert.Equal(DayOf(First), _vm.SelectedDay);
        Assert.Equal(DayOf(First), _vm.Day.Day);
        Assert.Null(_vm.Day.PreviousDay); // nothing older: ‹ has nowhere to go

        await _vm.MoveCalendarAsync(-1);
        Assert.Equal(DayOf(First), _vm.SelectedDay);

        await _vm.MoveCalendarAsync(1);
        await _vm.MoveCalendarAsync(1);
        Assert.Equal(DayOf(Third), _vm.SelectedDay);
        Assert.Contains("C", _vm.Day.Page.Text);
    }

    [Fact]
    public async Task The_active_tag_narrows_the_page_and_the_days_the_arrows_stop_on()
    {
        await WriteAsync(First, "praca", "A");
        await WriteAsync(Second, "doma", "B");
        await WriteAsync(Second.AddHours(1), "praca", "B2");
        await WriteAsync(Third, "doma", "C");
        await _host.Indexer.FullScanAsync(null, Ct);
        await _vm.SelectDayAsync(DayOf(Second));
        await _vm.ToggleDayPageAsync();
        Assert.Equal(2, _vm.Day.Page.NoteCount);

        await _vm.SetActiveTagAsync("praca");

        Assert.Equal(1, _vm.Day.Page.NoteCount);
        Assert.Equal(DayOf(First), _vm.Day.PreviousDay);
        Assert.NotEqual(DayOf(Third), _vm.Day.NextDay); // the 20th has no note of the tag
        Assert.Contains("#praca", _vm.Day.Summary);
    }

    [Fact]
    public async Task A_picked_line_opens_its_note_on_that_line_and_closes_the_page()
    {
        await WriteAsync(First, "praca", "# Plán\n\nprvý\ndruhý");
        var session = await WriteSessionAsync(First.AddHours(1), "\n### 10:30\n\nPrompt.\n\n> 10:30 – 10:40 · 10 min\n");
        await _host.Indexer.FullScanAsync(null, Ct);
        await _vm.SelectDayAsync(DayOf(First));
        await _vm.ToggleDayPageAsync();

        var prompt = _vm.Day.Page.Sections.Single(s => s.Kind == DayEventKind.TurnStart);
        Assert.Equal((session.RelativePath, 8), _vm.Day.Resolve(prompt.FirstLine));

        await _vm.OpenDayPageLineAsync(prompt.FirstLine);

        Assert.False(_vm.IsDayPage);
        Assert.Equal(session.RelativePath, _vm.Editor.Path?.RelativePath);
        Assert.Equal(DayOf(First), _vm.SelectedDay);
        Assert.Equal(CalendarMath.WeekOf(DayOf(First)).Monday, _vm.Week.Monday);
    }

    [Fact]
    public async Task Closing_the_page_shows_the_day_it_ended_on()
    {
        var first = await WriteAsync(First, "praca", "A");
        await WriteAsync(Second, "doma", "B");
        await _host.Indexer.FullScanAsync(null, Ct);
        await _vm.SelectDayAsync(DayOf(Second));
        await _vm.ToggleDayPageAsync();
        await _vm.MoveCalendarAsync(-1);

        await _vm.ToggleDayPageAsync();

        Assert.False(_vm.IsDayPage);
        Assert.Equal(DayOf(First), _vm.SelectedDay);
        Assert.Equal(first.RelativePath, _vm.Editor.Path?.RelativePath);
        Assert.Equal(CalendarMath.WeekOf(DayOf(First)).Monday, _vm.Week.Monday);
    }

    [Fact]
    public async Task An_empty_day_says_where_the_arrows_lead_and_today_and_a_new_note_work_from_the_page()
    {
        await WriteAsync(First, "praca", "A");
        await _host.Indexer.FullScanAsync(null, Ct);
        await _vm.SelectDayAsync(DayOf(First).AddDays(1));
        await _vm.ToggleDayPageAsync();

        Assert.True(_vm.Day.IsEmpty);
        Assert.Equal(DayOf(First), _vm.Day.PreviousDay);
        Assert.StartsWith("‹ ", _vm.Day.EmptyHint);

        await _vm.GoToTodayAsync();
        Assert.True(_vm.IsDayPage);
        Assert.Equal(_vm.Today, _vm.Day.Day);

        await _vm.NewNoteAsync();
        Assert.False(_vm.IsDayPage);
    }

    [Fact]
    public async Task The_strip_of_the_day_has_a_band_for_the_note_and_for_the_turn_and_says_what_they_are()
    {
        await WriteAsync(First, "praca", "# Plán\n\ntext", modified: First.AddHours(6));
        await WriteSessionAsync(First.AddHours(1), "\n### 10:30\n\nZrefaktoruj indexer.\n\n> 10:30 – 11:40 · 1 h 10 min\n\n### 16:00\n\nĎalší.\n\n> 16:00 – … · nedokončené\n");
        await _host.Indexer.FullScanAsync(null, Ct);
        await _vm.SelectDayAsync(DayOf(First));

        await _vm.ToggleDayPageAsync();

        var strip = _vm.Day.Strip;
        Assert.Null(strip.Now); // a day of years ago
        Assert.Equal((1, 1), (strip.NoteRows, strip.TurnRows));
        Assert.Equal(
        [
            "09:27 – 15:27 · praca · Plán",
            "10:30 – 11:40 · ClaudeCode · WolfMark · 1 h 10 min",
            "16:00 – … · ClaudeCode · WolfMark · " + Strings("Claude_TurnUnfinished"),
        ], strip.Bands.Select(b => DayPageViewModel.BandTip(_vm.Day.Page, b)));
    }

    [Fact]
    public async Task The_page_knows_what_of_its_day_is_outside_the_working_hours()
    {
        // 9 March 2021 is a Tuesday, the 13th a Saturday.
        await _vm.SelectDayAsync(DayOf(First));
        await _vm.ToggleDayPageAsync();
        Assert.Equal([(0, 480), (1020, 1440)], _vm.Day.OffHours);

        await _vm.Day.LoadAsync(DayOf(First).AddDays(4), null);
        Assert.Equal([(0, 1440)], _vm.Day.OffHours);

        // Changed in the settings while the page is open.
        _host.Settings.Current.WorkHours.Days = [6];
        _host.Settings.Current.WorkHours.From = 600;
        _vm.Day.RefreshOffHours();
        Assert.Equal([(0, 600), (1020, 1440)], _vm.Day.OffHours);

        _host.Settings.Current.WorkHours.Enabled = false;
        _vm.Day.RefreshOffHours();
        Assert.Empty(_vm.Day.OffHours);
    }

    [Fact]
    public async Task A_reload_of_the_same_day_says_so_and_another_day_does_not()
    {
        // What the window keeps its scroll position by: an index change reloads the shown day.
        await WriteAsync(First, "praca", "A");
        await WriteAsync(Second, "praca", "B");
        await _host.Indexer.FullScanAsync(null, Ct);
        await _vm.SelectDayAsync(DayOf(First));
        await _vm.ToggleDayPageAsync();
        var changes = new List<bool>();
        _vm.Day.PageChanged += (_, same) => changes.Add(same);

        await WriteAsync(First.AddHours(1), "doma", "Nová počas čítania");
        await _host.Indexer.FullScanAsync(null, Ct);
        await _vm.Day.LoadAsync(DayOf(First), null);
        await _vm.MoveCalendarAsync(1);

        Assert.Equal([true, false], changes);
    }
}
