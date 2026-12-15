using WolfMark.Core.Notes;

namespace WolfMark.Sync.ClaudeCode.Tests;

/// <summary>
/// What the import writes, the day page reads back (M9-02): <see cref="SessionNoteTurns"/> knows the shape of a
/// session note only from its text, so a change of <see cref="SessionNoteRenderer"/> must show here.
/// </summary>
public sealed class SessionTurnsRoundTripTests
{
    private static readonly DateTimeOffset Day = new(2026, 10, 15, 0, 0, 0, TimeSpan.Zero);

    private static (DateTime, ClaudePrompt) Prompt(string time, string text, TurnTrace? turn = null, Compaction? compaction = null)
    {
        var at = Day + TimeSpan.Parse(time, System.Globalization.CultureInfo.InvariantCulture);
        return (at.DateTime, new ClaudePrompt("4f1c2d3e-0000", Guid.NewGuid().ToString(), at, "/home/u/src/WolfMark", "main", text) { Turn = turn, Compaction = compaction });
    }

    private static TurnTrace Turn(string end, int seconds, TurnOutcome outcome, TurnActivity? activity = null, string? answer = null) =>
        new(Day + TimeSpan.Parse(end, System.Globalization.CultureInfo.InvariantCulture), TimeSpan.FromSeconds(seconds), outcome) { Activity = activity, Answer = answer };

    [Fact]
    public void Every_kind_of_turn_the_renderer_writes_is_read_back()
    {
        var activity = new TurnActivity(["a.cs", "b.cs"], 3, ["Run tests", "Build"], 2, ["Fix the importer"], ["explore"], 1);
        var labels = new TurnLabels("prerušené", "nedokončené");
        var note = SessionNoteRenderer.Render("4f1c2d3e-0000",
        [
            Prompt("08:00", "/clear"),
            Prompt("09:05", "Zrefaktoruj indexer.\n\n```md\n### 09:30\n```", Turn("09:43", 38 * 60, TurnOutcome.Completed, activity, "Hotovo.\n\n> citát v odpovedi")),
            Prompt("10:00", "Druhý.", Turn("10:11", 11 * 60, TurnOutcome.Interrupted, activity)),
            Prompt("11:00", "Tretí.", Turn("11:00", 12, TurnOutcome.Completed, answer: "Áno."), new Compaction("Zhrnutie práce.", Manual: false)),
            Prompt("12:00", "Štvrtý.", Turn("14:05", 7500, TurnOutcome.Unfinished)),
            Prompt("23:50", "Cez polnoc.", Turn("1.00:20", 30 * 60, TurnOutcome.Completed)),
            Prompt("23:55", "Otvorený.", Turn("23:55", 0, TurnOutcome.Open)),
        ], TimeZoneInfo.Utc, labels);

        var lines = note.Split('\n');
        var session = SessionNoteTurns.Parse(lines);

        Assert.Equal("WolfMark", session.Project);
        Assert.Equal(
        [
            "08:00 - [] [] []",
            "09:05 09:43 [38 min] [] [files 2 · commands 3 · tests 2 · commit 1 · subagents 1 · web 1]",
            "10:00 10:11 [11 min] [prerušené] [files 2 · commands 3 · tests 2 · commit 1 · subagents 1 · web 1]",
            "11:00 11:00 [12 s] [] []",
            "12:00 14:05 [2 h 5 min] [nedokončené] []",
            "23:50 00:20 [30 min] [] []",
            "23:55 - [] [nedokončené] []",
        ], session.Turns.Select(t => $"{Time(t.Start)} {(t.End is { } end ? Time(end) : "-")} [{t.Duration}] [{t.Mark}] [{t.Counts}]"));

        // The prompt keeps its code block; the heading inside it starts no turn.
        var second = session.Turns[1];
        Assert.Equal("Zrefaktoruj indexer.", lines[second.PromptLine]);
        Assert.Equal(5, second.PromptCount);
        Assert.Equal("> citát v odpovedi", lines[second.QuoteLine + second.QuoteCount - 1].Replace("> > ", "> "));

        // The compaction's quote is what follows the turn's.
        var fourth = session.Turns[3];
        Assert.True(fourth.TailCount >= 3);
        Assert.StartsWith("> ", lines[fourth.TailLine]);
        Assert.Contains("Zhrnutie práce.", lines[fourth.TailLine + fourth.TailCount - 1]);

        Assert.True(session.Turns[^1].IsOpen);
        Assert.Equal(7500, session.Turns[4].WorkedSeconds);

        static string Time(int minutes) => $"{minutes / 60:00}:{minutes % 60:00}";
    }
}
