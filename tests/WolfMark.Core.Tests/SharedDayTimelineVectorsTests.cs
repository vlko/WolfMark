using System.Text.Json;
using WolfMark.Core.Notes;

namespace WolfMark.Core.Tests;

/// <summary>
/// <c>testdata/day-timeline.json</c> is also what the Android app's <c>DayPage</c> and <c>DayStrip</c> are tested
/// against (M12-30): the same day is the same timeline – events, lanes, folds – and the same strip on the computer
/// and on the phone. A change of the rule is a change of both implementations and of the vector.
/// </summary>
public sealed class SharedDayTimelineVectorsTests
{
    private static JsonElement Load()
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "testdata", "day-timeline.json")));
        return doc.RootElement.Clone();
    }

    private static int? Int(JsonElement e, string name) => e.GetProperty(name).ValueKind == JsonValueKind.Null ? null : e.GetProperty(name).GetInt32();

    private static string? Text(JsonElement e, string name) => e.GetProperty(name).ValueKind == JsonValueKind.Null ? null : e.GetProperty(name).GetString();

    [Fact]
    public void A_day_is_the_timeline_and_the_strip_listed()
    {
        var count = 0;
        foreach (var c in Load().GetProperty("cases").EnumerateArray())
        {
            var name = c.GetProperty("name").GetString()!;
            var notes = c.GetProperty("notes").EnumerateArray().Select(n => new DayNote(
                n.GetProperty("path").GetString()!, n.GetProperty("created").GetInt32(), Text(n, "tag"), n.GetProperty("title").GetString()!,
                n.GetProperty("session").GetBoolean(), Text(n, "text"), Int(n, "modified"), n.GetProperty("createdToday").GetBoolean())).ToList();

            var page = DayPage.Compose(notes);
            var strip = DayStrip.From(page, Int(c, "now"));

            var expected = c.GetProperty("events").EnumerateArray().Select(e =>
                $"{e.GetProperty("time").GetString()} {e.GetProperty("kind").GetString()} [{e.GetProperty("lanes").GetString()}] p{e.GetProperty("partner").GetInt32()} " +
                $"{(e.GetProperty("joined").GetBoolean() ? "joined " : string.Empty)}{e.GetProperty("path").GetString()}:{e.GetProperty("line").GetInt32()} " +
                $"fold {Int(e, "fold")?.ToString() ?? "-"} | {e.GetProperty("header").GetString()} | {string.Join("⏎", e.GetProperty("body").EnumerateArray().Select(l => l.GetString()))}").ToList();
            var actual = page.Sections.Select((s, i) =>
            {
                var bodyCount = s.LineCount - 1 - (i == page.Sections.Count - 1 ? 0 : 1);
                var lanes = string.Concat(s.Lanes.Select(l => l switch { DayLane.Start => 'S', DayLane.Run => '|', DayLane.End => 'E', DayLane.Open => 'O', DayLane.Interrupted => 'X', _ => '.' }));
                return $"{s.TimeText} {s.Kind} [{lanes}] p{s.Partner} {(s.Joined ? "joined " : string.Empty)}{s.Path}:{s.SourceLine} " +
                       $"fold {page.FoldStartingAt(s.FirstLine + 1)?.ShownCount.ToString() ?? "-"} | {page.Lines[s.FirstLine]} | {string.Join("⏎", page.Lines.Skip(s.FirstLine + 1).Take(bodyCount))}";
            }).ToList();
            Assert.True(expected.SequenceEqual(actual), $"{name}:\n expected\n  {string.Join("\n  ", expected)}\n actual\n  {string.Join("\n  ", actual)}");

            Assert.True(c.GetProperty("laneCount").GetInt32() == page.LaneCount, name);
            Assert.True(c.GetProperty("noteCount").GetInt32() == page.NoteCount, name);
            Assert.True(c.GetProperty("turnCount").GetInt32() == page.TurnCount, name);
            Assert.True(c.GetProperty("workedSeconds").GetInt32() == page.WorkedSeconds, name);

            var bands = strip.Bands.Select(b => $"{b.Kind} {b.Start}-{b.End} r{b.Row} e{b.Section}{(b.Open ? " open" : string.Empty)}{(b.Interrupted ? " interrupted" : string.Empty)}").ToList();
            Assert.True(c.GetProperty("bands").EnumerateArray().Select(b => b.GetString()).SequenceEqual(bands), $"{name}: bands {string.Join(", ", bands)}");
            Assert.True(c.GetProperty("noteRows").GetInt32() == strip.NoteRows, name);
            Assert.True(c.GetProperty("turnRows").GetInt32() == strip.TurnRows, name);
            count++;
        }

        Assert.True(count >= 18);
    }
}
