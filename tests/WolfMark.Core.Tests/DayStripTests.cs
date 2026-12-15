using WolfMark.Core.Notes;

namespace WolfMark.Core.Tests;

public sealed class DayStripTests
{
    private const string Head = "---\nsource: claudecode\n---\n";

    private static int Minutes(string time) => (int.Parse(time[..2]) * 60) + int.Parse(time[3..]);

    private static DayNote Note(string path, string time, string? tag, string? modified = null) =>
        new(path, Minutes(time), tag, path, false, "text", modified is null ? null : Minutes(modified));

    private static DayNote Session(string path, string project, params (string From, string To)[] turns) =>
        new(path, 0, "ClaudeCode", project, true, Head + "# " + project + "\n" + string.Concat(turns.Select(t =>
            $"\n### {t.From}\n\nPrompt.\n\n> {t.From} – {t.To} · {(t.To == "…" ? "nedokončené" : "5 min")}\n")));

    private static string[] Shape(DayStrip strip) =>
        [.. strip.Bands.Select(b => $"{b.Kind} {b.Start / 60:00}:{b.Start % 60:00}-{b.End / 60:00}:{b.End % 60:00} r{b.Row}{(b.Open ? " open" : string.Empty)} {b.Project ?? b.Tag}")];

    [Fact]
    public void An_empty_day_has_no_bands_and_leads_nowhere()
    {
        var strip = DayStrip.From(DayPage.Empty, null);
        Assert.Empty(strip.Bands);
        Assert.Equal(-1, strip.SectionAt(600));
        Assert.Null(DayStrip.VisibleSpan(DayPage.Empty, 0, 10));
        Assert.Equal(615, DayStrip.From(DayPage.Empty, 615).Now);
    }

    [Fact]
    public void A_note_is_a_band_from_where_it_was_created_to_where_it_was_changed()
    {
        var page = DayPage.Compose(
        [
            Note("a.md", "09:27", "praca", modified: "15:30"),
            Note("b.md", "10:00", "napady"),
            Note("c.md", "16:00", null),
            new DayNote("old.md", Minutes("08:00"), "doma", "old", false, null, Minutes("12:00"), CreatedToday: false),
        ]);

        var strip = DayStrip.From(page, null);

        Assert.Equal(
        [
            "Note 09:27-15:30 r0 praca",
            "Note 10:00-10:00 r1 napady", // inside the first one's time: a row of its own
            "Note 12:00-12:00 r1 doma",   // a note of another day: only where it was changed
            "Note 16:00-16:00 r0 ",
        ], Shape(strip));
        Assert.Equal(2, strip.NoteRows);
        Assert.Equal(0, strip.TurnRows);

        // The note and its change know each other.
        var created = page.Sections.Single(s => s.Path == "a.md" && s.Kind == DayEventKind.Note);
        var edited = page.Sections.Single(s => s.Path == "a.md" && s.Kind == DayEventKind.NoteEdit);
        Assert.Same(edited, page.Sections[created.Partner]);
        Assert.Same(created, page.Sections[edited.Partner]);
        Assert.Equal(-1, page.Sections.Single(s => s.Path == "old.md").Partner);
    }

    [Fact]
    public void A_session_keeps_its_row_and_sessions_at_once_get_one_each()
    {
        var page = DayPage.Compose(
        [
            Session("wm.md", "WolfMark", ("09:00", "09:30"), ("10:00", "11:00"), ("13:00", "13:10")),
            Session("api.md", "billing-api", ("09:10", "09:20"), ("10:30", "10:40")),
            Session("tf.md", "infra", ("12:00", "12:30")),
        ]);

        var strip = DayStrip.From(page, null);

        Assert.Equal(
        [
            "Turn 09:00-09:30 r0 WolfMark",
            "Turn 09:10-09:20 r1 billing-api",
            "Turn 10:00-11:00 r0 WolfMark",
            "Turn 10:30-10:40 r1 billing-api",
            "Turn 12:00-12:30 r0 infra", // nothing runs: the lowest row
            "Turn 13:00-13:10 r0 WolfMark",
        ], Shape(strip));
        Assert.Equal(2, strip.TurnRows);

        // A band leads to its prompt, and the prompt knows its end.
        var band = strip.Bands[1];
        var prompt = page.Sections[band.Section];
        Assert.Equal((DayEventKind.TurnStart, "api.md"), (prompt.Kind, prompt.Path));
        Assert.Equal(DayEventKind.TurnEnd, page.Sections[prompt.Partner].Kind);
        Assert.Equal(band.Section, page.Sections[prompt.Partner].Partner);
    }

    [Fact]
    public void Ten_sessions_at_once_are_ten_rows_whatever_the_lanes_of_the_page()
    {
        var notes = Enumerable.Range(0, 10).Select(i => Session($"s{i}.md", $"p{i}", ($"10:0{i}", "11:00"))).ToList();

        var page = DayPage.Compose(notes);
        var strip = DayStrip.From(page, null);

        Assert.Equal(DayPage.MaxLanes, page.LaneCount);
        Assert.Equal(10, strip.TurnRows);
        Assert.Equal(Enumerable.Range(0, 10), strip.Bands.Select(b => b.Row));
        Assert.True(strip.TurnRows <= DayStrip.MaxDrawnRows);
    }

    [Fact]
    public void An_open_turn_runs_to_now_today_and_is_a_mark_on_another_day()
    {
        var page = DayPage.Compose([Session("wm.md", "WolfMark", ("14:10", "…"))]);

        Assert.Equal(["Turn 14:10-15:00 r0 open WolfMark"], Shape(DayStrip.From(page, Minutes("15:00"))));
        Assert.Equal(["Turn 14:10-14:10 r0 open WolfMark"], Shape(DayStrip.From(page, null)));
        Assert.Equal(["Turn 14:10-14:10 r0 open WolfMark"], Shape(DayStrip.From(page, Minutes("09:00")))); // a clock set back
    }

    [Fact]
    public void A_turn_over_midnight_ends_with_the_day_and_a_prompt_without_a_turn_has_no_band()
    {
        var page = DayPage.Compose(
        [
            Session("wm.md", "WolfMark", ("23:50", "00:20")),
            new DayNote("cmd.md", 0, "ClaudeCode", "p", true, Head + "# p\n\n### 08:00\n\n/clear\n"),
        ]);

        var strip = DayStrip.From(page, null);

        Assert.Equal(["Turn 23:50-24:00 r0 WolfMark"], Shape(strip));
        Assert.Equal(0, strip.SectionAt(Minutes("07:00"))); // the prompt without a band is still where a click of its time leads
        Assert.Equal(DayEventKind.TurnStart, page.Sections[0].Kind);
    }

    [Fact]
    public void A_minute_leads_to_the_first_event_from_it_on()
    {
        var page = DayPage.Compose([Note("a.md", "09:00", null), Note("b.md", "12:00", null), Note("c.md", "18:00", null)]);
        var strip = DayStrip.From(page, null);

        Assert.Equal(0, strip.SectionAt(0));
        Assert.Equal(0, strip.SectionAt(Minutes("09:00")));
        Assert.Equal(1, strip.SectionAt(Minutes("09:01")));
        Assert.Equal(2, strip.SectionAt(Minutes("17:59")));
        Assert.Equal(2, strip.SectionAt(Minutes("23:00"))); // after the last one: the last
    }

    [Fact]
    public void The_lines_in_view_are_a_span_of_the_day()
    {
        var page = DayPage.Compose(
        [
            Note("a.md", "09:00", null),
            Note("b.md", "12:00", null),
            Session("wm.md", "WolfMark", ("23:50", "00:20")),
        ]);
        var b = page.Sections[1];

        Assert.Equal((Minutes("09:00"), Minutes("09:00")), DayStrip.VisibleSpan(page, 0, 1));
        Assert.Equal((Minutes("09:00"), Minutes("12:00")), DayStrip.VisibleSpan(page, 1, b.FirstLine));
        Assert.Equal((Minutes("12:00"), DayStrip.DayMinutes), DayStrip.VisibleSpan(page, b.FirstLine + 1, page.LineCount + 50));
        Assert.Equal((Minutes("09:00"), Minutes("09:00")), DayStrip.VisibleSpan(page, -5, -1));
    }
}
