using WolfMark.App.ViewModels;
using WolfMark.Core.Notes;

namespace WolfMark.Presentation.Tests;

/// <summary>M9-02: the strip of the day is always as high; its zones share their height among what runs at once.</summary>
public sealed class DayStripLayoutTests
{
    private const double Width = 1440; // a pixel a minute

    private static DayNote Session(int i, string from, string to) =>
        new($"s{i}.md", 0, "ClaudeCode", $"p{i}", true, $"# p{i}\n\n### {from}\n\nPrompt.\n\n> {from} – {to} · 5 min\n");

    private static DayStrip Strip(params DayNote[] notes) => DayStrip.From(DayPage.Compose(notes), null);

    private static readonly DayNote Plain = new("n.md", 540, "praca", "n", false, "text", Modified: 600);

    private const double Bottom = DayStripLayout.ZonesTop + DayStripLayout.ZonesHeight;

    [Fact]
    public void The_strip_is_as_high_whatever_the_day_holds_and_a_zone_exists_only_for_what_it_has()
    {
        // Constant, with the frame of what is in view inside it – its lower edge is not the strip's.
        Assert.True(DayStripLayout.FrameTop + DayStripLayout.FrameHeight < DayStripLayout.Height);
        Assert.True(DayStripLayout.FrameTop >= DayStripLayout.LabelHeight);

        // Both: the notes above, Claude Code under them.
        var both = DayStripLayout.Zones(Strip(Plain, Session(0, "10:00", "11:00")));
        Assert.Equal((DayStripLayout.ZonesTop, DayStripLayout.NotesShare), (both.NotesTop, both.NotesHeight));
        Assert.Equal(Bottom, both.TurnsTop + both.TurnsHeight);
        Assert.True(both.TurnsTop >= both.NotesTop + both.NotesHeight);

        // A day of notes alone – or a notebook without Claude Code: no room is kept for sessions.
        var notes = DayStripLayout.Zones(Strip(Plain));
        Assert.Equal((DayStripLayout.ZonesHeight, 0d), (notes.NotesHeight, notes.TurnsHeight));

        var turns = DayStripLayout.Zones(Strip(Session(0, "10:00", "11:00")));
        Assert.Equal((0d, DayStripLayout.ZonesHeight), (turns.NotesHeight, turns.TurnsHeight));

        var none = DayStripLayout.Zones(DayStrip.Empty);
        Assert.Equal((0d, 0d), (none.NotesHeight, none.TurnsHeight));
    }

    [Fact]
    public void One_band_alone_keeps_a_thickness_and_stands_in_the_middle()
    {
        var note = Assert.Single(DayStripLayout.Bars(Strip(Plain), Width));
        Assert.Equal(DayStripLayout.MaxBarHeight - 1, note.Height);
        Assert.Equal(DayStripLayout.ZonesTop + ((DayStripLayout.ZonesHeight - DayStripLayout.MaxBarHeight) / 2), note.Y);
        Assert.Equal((540, 60), (note.X, note.Width));

        var turn = Assert.Single(DayStripLayout.Bars(Strip(Session(0, "10:00", "11:00")), Width));
        Assert.Equal((600d, note.Y, 60d, note.Height), (turn.X, turn.Y, turn.Width, turn.Height));
    }

    [Fact]
    public void Ten_sessions_at_once_share_the_zone()
    {
        var ten = DayStripLayout.Bars(Strip([.. Enumerable.Range(0, 10).Select(i => Session(i, $"10:0{i}", "11:00"))]), Width);
        Assert.Equal(10, ten.Count);
        Assert.All(ten, b => Assert.Equal(DayStripLayout.ZonesHeight / 10, b.Height + 1, 3));
        Assert.Equal(10, ten.Select(b => b.Y).Distinct().Count());
        Assert.True(ten.Min(b => b.Y) >= DayStripLayout.ZonesTop - 0.001);
        Assert.True(ten.Max(b => b.Y + b.Height) <= Bottom + 0.001);
        Assert.All(ten, b => Assert.Equal(1, b.Opacity));

        // With notes in the day too, the sessions share what is left under them.
        var both = DayStripLayout.Bars(Strip([Plain, .. Enumerable.Range(0, 10).Select(i => Session(i, $"10:0{i}", "11:00"))]), Width);
        var zones = DayStripLayout.Zones(Strip(Plain, Session(0, "10:00", "11:00")));
        Assert.All(both.Where(b => b.Band.Kind == DayBandKind.Turn), b => Assert.True(b.Y >= zones.TurnsTop - 0.001 && b.Y + b.Height <= Bottom + 0.001));
        Assert.All(both.Where(b => b.Band.Kind == DayBandKind.Note), b => Assert.True(b.Y + b.Height <= zones.NotesTop + zones.NotesHeight + 0.001));
    }

    [Fact]
    public void Past_the_rows_that_can_be_told_apart_the_rest_shares_the_last_one_see_through()
    {
        var count = DayStrip.MaxDrawnRows + 3;
        var bars = DayStripLayout.Bars(Strip([.. Enumerable.Range(0, count).Select(i => Session(i, $"10:{i:00}", "11:00"))]), Width);

        Assert.Equal(DayStrip.MaxDrawnRows, bars.Select(b => b.Y).Distinct().Count());
        Assert.True(bars.Max(b => b.Y + b.Height) <= Bottom + 0.001);
        Assert.Equal(4, bars.Count(b => b.Opacity < 1)); // the last row and the three over it
    }

    [Fact]
    public void A_band_of_a_minute_can_still_be_hit_and_the_last_one_stays_inside()
    {
        var bars = DayStripLayout.Bars(Strip(
            new DayNote("a.md", 600, "praca", "a", false, "text"),
            new DayNote("b.md", 1439, null, "b", false, "text")), Width);

        Assert.All(bars, b => Assert.Equal(DayStripLayout.MinBandWidth, b.Width));
        Assert.True(bars[1].X + bars[1].Width <= Width);
    }

    [Fact]
    public void A_click_leads_to_the_band_under_it_else_to_the_next_event()
    {
        var strip = Strip(
            new DayNote("a.md", 540, "praca", "a", false, "text", Modified: 720),
            Session(0, "10:00", "11:00"));
        var bars = DayStripLayout.Bars(strip, Width);
        var page = DayPage.Compose(
        [
            new DayNote("a.md", 540, "praca", "a", false, "text", Modified: 720),
            Session(0, "10:00", "11:00"),
        ]);
        string At(double x, double y) => page.Sections[DayStripLayout.SectionAt(strip, bars, x, y, Width)] is var s ? $"{s.Kind} {s.TimeText}" : string.Empty;

        var note = bars.Single(b => b.Band.Kind == DayBandKind.Note);
        var turn = bars.Single(b => b.Band.Kind == DayBandKind.Turn);
        Assert.Equal("Note 09:00", At(700, note.Y + 1));                // on the note's band, far from its start
        Assert.Equal("TurnStart 10:00", At(630, turn.Y + 1));           // on the turn's band
        Assert.Equal("TurnEnd 11:00", At(650, 2));                      // above the zones: the first event from that time on
        Assert.Equal("NoteEdit 12:00", At(690, turn.Y + 1));            // beside the band: the first event from there on
        Assert.Equal("NoteEdit 12:00", At(1300, 2));                    // after everything: the last
        Assert.Equal(-1, DayStripLayout.SectionAt(DayStrip.Empty, [], 10, 10, Width));
    }

    [Fact]
    public void The_frame_of_what_is_in_view_is_never_thinner_than_a_band()
    {
        Assert.Equal((599, 120), DayStripLayout.Frame(600, 720, Width));
        Assert.Equal(DayStripLayout.MinBandWidth + 2, DayStripLayout.Frame(600, 600, Width).Width);
        var (x, w) = DayStripLayout.Frame(1440, 1440, Width);
        Assert.True(x + w <= Width);
    }
}
