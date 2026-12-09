namespace WolfMark.Sync.ClaudeCode.Tests;

/// <summary>M13-01: the time Claude worked after a prompt, read from the records of the turn.</summary>
public sealed class TurnTraceTests
{
    private static DateTimeOffset At(string time) => DateTimeOffset.Parse("2026-10-15T" + time + "Z", System.Globalization.CultureInfo.InvariantCulture);

    private static string Day(string time) => "2026-10-15T" + time + "Z";

    private static List<ClaudePrompt> Parse(params string[] lines) => [.. TranscriptParser.Parse(lines)];

    /// <summary>The time, duration and outcome alone (M13-01) – without the trace and the answer of M13-02/03.</summary>
    private static TurnTrace? Bare(TurnTrace? turn) => turn is null ? null : turn with { Activity = null, Answer = null };

    [Fact]
    public void A_turn_with_tools_ends_with_its_last_record_and_takes_claude_codes_own_duration()
    {
        var prompt = Assert.Single(Parse(
            Samples.User("u1", Day("14:03:00"), Samples.Text("Oprav testy")),
            Samples.Assistant("a1", Day("14:03:05")),
            Samples.ToolResult("r1", Day("14:03:06")),
            Samples.Assistant("a2", Day("14:03:20")), // asks for a permission …
            Samples.ToolResult("r2", Day("14:39:00")), // … granted half an hour later
            Samples.Assistant("a3", Day("14:41:00"), "end_turn"),
            Samples.TurnDuration(Day("14:41:00"), 140_000),
            Samples.Bookkeeping(Day("15:30:00"))));

        Assert.Equal(new TurnTrace(At("14:41:00"), TimeSpan.FromSeconds(140), TurnOutcome.Completed), Bare(prompt.Turn));
    }

    [Fact]
    public void Without_a_turn_duration_the_time_is_the_span_from_the_prompt()
    {
        var prompt = Assert.Single(Parse(
            Samples.User("u1", Day("14:03:00"), Samples.Text("Oprav testy")),
            Samples.Assistant("a1", Day("14:03:05")),
            Samples.ToolResult("r1", Day("14:10:00")),
            Samples.Assistant("a2", Day("14:41:00"), "end_turn")));

        Assert.Equal(new TurnTrace(At("14:41:00"), TimeSpan.FromMinutes(38), TurnOutcome.Completed), Bare(prompt.Turn));
    }

    [Fact]
    public void An_interrupted_turn_is_marked()
    {
        var prompts = Parse(
            Samples.User("u1", Day("14:03:00"), Samples.Text("Oprav testy")),
            Samples.Assistant("a1", Day("14:03:05")),
            Samples.ToolResult("r1", Day("14:04:00")),
            Samples.Interruption("i1", Day("14:04:01")),
            Samples.User("u2", Day("14:05:00"), Samples.Text("Nie takto")));

        Assert.Equal(new TurnTrace(At("14:04:01"), TimeSpan.FromSeconds(61), TurnOutcome.Interrupted), Bare(prompts[0].Turn));
        Assert.Null(prompts[1].Turn);
    }

    [Fact]
    public void A_transcript_that_ends_inside_a_turn_leaves_it_open()
    {
        var prompt = Assert.Single(Parse(
            Samples.User("u1", Day("14:03:00"), Samples.Text("Oprav testy")),
            Samples.Assistant("a1", Day("14:03:05")),
            Samples.ToolResult("r1", Day("14:04:00"))));

        Assert.Equal(TurnOutcome.Open, prompt.Turn?.Outcome);
    }

    [Fact]
    public void A_prompt_typed_during_the_work_continues_the_turn_and_any_other_leaves_it_unfinished()
    {
        var prompts = Parse(
            Samples.User("u1", Day("14:03:00"), Samples.Text("Oprav testy")),
            Samples.Assistant("a1", Day("14:03:05")),
            Samples.ToolResult("r1", Day("14:04:00")),
            Samples.User("u2", Day("14:04:10"), Samples.Text("A pridaj aj benchmark"), ""","promptSource":"queued" """.TrimEnd()),
            Samples.Assistant("a2", Day("14:04:30")),
            Samples.ToolResult("r2", Day("14:06:00")),
            Samples.User("u3", Day("16:00:00"), Samples.Text("Kde sme skončili?"), ""","promptSource":"typed" """.TrimEnd()),
            Samples.Assistant("a3", Day("16:00:20"), "end_turn"));

        Assert.Equal(
            [TurnOutcome.Continued, TurnOutcome.Unfinished, TurnOutcome.Completed],
            prompts.Select(p => p.Turn!.Outcome));
        Assert.Equal(At("14:06:00"), prompts[1].Turn!.End);
    }

    [Fact]
    public void A_subagents_records_are_not_the_turns_own()
    {
        var prompt = Assert.Single(Parse(
            Samples.User("u1", Day("14:03:00"), Samples.Text("Prehľadaj kód")),
            Samples.Assistant("a1", Day("14:03:05")),
            Samples.User("s1", Day("14:03:06"), Samples.Text("Search the codebase for X")).Replace("\"isSidechain\":false", "\"isSidechain\":true"),
            Samples.Assistant("s2", Day("14:20:00"), "end_turn", sidechain: true),
            Samples.ToolResult("r1", Day("14:10:00")),
            Samples.Assistant("a2", Day("14:10:30"), "end_turn")));

        Assert.Equal("Prehľadaj kód", prompt.Text);
        Assert.Equal(new TurnTrace(At("14:10:30"), TimeSpan.FromSeconds(450), TurnOutcome.Completed), Bare(prompt.Turn));
    }

    [Fact]
    public void Work_that_goes_on_after_a_background_task_reports_back_belongs_to_the_same_prompt()
    {
        var prompt = Assert.Single(Parse(
            Samples.User("u1", Day("14:03:00"), Samples.Text("Spusti build na pozadí")),
            Samples.Assistant("a1", Day("14:03:10"), "end_turn"),
            Samples.TurnDuration(Day("14:03:10"), 10_000),
            Samples.User("n1", Day("14:20:00"), Samples.Text("<task-notification>build done</task-notification>")),
            Samples.Assistant("a2", Day("14:20:05")),
            Samples.ToolResult("r1", Day("14:20:30")),
            Samples.Assistant("a3", Day("14:21:00"), "end_turn"),
            Samples.TurnDuration(Day("14:21:00"), 5_000_000))); // longer than the turn itself: not believed

        Assert.Equal(new TurnTrace(At("14:21:00"), TimeSpan.FromMinutes(18), TurnOutcome.Completed), Bare(prompt.Turn));
    }

    [Fact]
    public void Records_out_of_time_order_do_not_move_the_end_back()
    {
        var prompt = Assert.Single(Parse(
            Samples.User("u1", Day("14:03:00"), Samples.Text("Oprav testy")),
            Samples.Assistant("a1", Day("14:05:00"), "end_turn"),
            Samples.Assistant("a0", Day("14:04:00"), "end_turn")));

        Assert.Equal(At("14:05:00"), prompt.Turn?.End);
    }

    [Fact]
    public void A_prompt_nothing_followed_has_no_turn()
    {
        var prompts = Parse(
            Samples.User("u1", Day("14:03:00"), Samples.Text("<command-name>/clear</command-name>\n<command-args></command-args>")),
            """{"type":"system","subtype":"local_command","content":"<local-command-stdout></local-command-stdout>","timestamp":"2026-10-15T14:03:00Z","sessionId":"4f1c2d3e-0000-4000-8000-000000000001"}""",
            Samples.User("u2", Day("14:03:01"), Samples.Text("<local-command-stdout></local-command-stdout>")),
            Samples.Bookkeeping(Day("14:30:00")));

        Assert.Null(Assert.Single(prompts).Turn);
    }

    [Theory]
    [InlineData(0, "0 s")]
    [InlineData(12.4, "12 s")]
    [InlineData(59.4, "59 s")]
    [InlineData(59.6, "1 min")]
    [InlineData(38 * 60, "38 min")]
    [InlineData((59 * 60) + 40, "1 h")]
    [InlineData((2 * 3600) + (5 * 60), "2 h 5 min")]
    [InlineData(26 * 3600, "26 h")]
    public void Duration_is_written_in_the_largest_fitting_units(double seconds, string expected)
    {
        Assert.Equal(expected, SessionNoteRenderer.FormatDuration(TimeSpan.FromSeconds(seconds)));
    }

    [Theory]
    [InlineData(TurnOutcome.Completed, "14:03 – 14:41 · 38 min")]
    [InlineData(TurnOutcome.Continued, "14:03 – 14:41 · 38 min")]
    [InlineData(TurnOutcome.Interrupted, "14:03 – 14:41 · 38 min · prerušené")]
    [InlineData(TurnOutcome.Unfinished, "14:03 – 14:41 · 38 min · nedokončené")]
    [InlineData(TurnOutcome.Open, "14:03 – … · nedokončené")]
    public void The_line_under_a_prompt(TurnOutcome outcome, string expected)
    {
        var start = new DateTime(2026, 10, 15, 14, 3, 0);
        var turn = new TurnTrace(At("14:41:10"), TimeSpan.FromMinutes(38), outcome);

        Assert.Equal(expected, SessionNoteRenderer.TurnLine(start, turn, TimeZoneInfo.Utc, new TurnLabels("prerušené", "nedokončené")));
    }

    [Fact]
    public void The_end_is_shown_in_the_zone_of_the_prompts()
    {
        var zone = TimeZoneInfo.CreateCustomTimeZone("test+2", TimeSpan.FromHours(2), "test+2", "test+2");
        var turn = new TurnTrace(At("22:20:00"), TimeSpan.FromMinutes(30), TurnOutcome.Completed);

        Assert.Equal("23:50 – 00:20 · 30 min", SessionNoteRenderer.TurnLine(new DateTime(2026, 10, 15, 23, 50, 0), turn, zone, TurnLabels.Default));
    }
}
