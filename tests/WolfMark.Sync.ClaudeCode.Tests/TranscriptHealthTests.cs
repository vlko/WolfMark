namespace WolfMark.Sync.ClaudeCode.Tests;

/// <summary>M13-07: a transcript the parser no longer understands is told from one that is merely short. M13-09: prompts sent during the work.</summary>
public sealed class TranscriptHealthTests
{
    private static string Day(string time) => "2026-10-15T" + time + "Z";

    private static (List<ClaudePrompt> Prompts, TranscriptHealth Health) Read(IEnumerable<string> lines)
    {
        var health = new TranscriptHealth();
        return ([.. TranscriptParser.Parse(lines, health)], health);
    }

    /// <summary>Four turns the way Claude Code writes them today.</summary>
    private static IEnumerable<string> Session()
    {
        for (var i = 0; i < 4; i++)
        {
            yield return Samples.User("u" + i, Day($"1{i}:00:00"), Samples.Text("Prompt " + i));
            yield return Samples.Assistant("a" + i, Day($"1{i}:00:05"));
            yield return Samples.ToolResult("r" + i, Day($"1{i}:00:10"));
            yield return Samples.Assistant("e" + i, Day($"1{i}:01:00"), "end_turn");
        }
    }

    [Fact]
    public void An_ordinary_transcript_has_no_problems()
    {
        var (prompts, health) = Read(Session());

        Assert.Equal(4, prompts.Count);
        Assert.Empty(health.Problems);
        Assert.Equal("2.1.0", health.Version);
        Assert.Empty(Read(Samples.MixedTranscript).Health.Problems); // several versions, a broken line, noise
    }

    [Fact]
    public void Short_or_unlucky_sessions_do_not_raise_the_alarm()
    {
        // One open turn; one unfinished turn before a resume; a transcript of prompts only.
        Assert.Empty(Read(Session().Take(2)).Health.Problems);
        Assert.Empty(Read(Session().Where(l => !l.Contains("end_turn", StringComparison.Ordinal)).Take(6)).Health.Problems);
        Assert.Empty(Read(Session().Where(l => l.Contains("Prompt ", StringComparison.Ordinal))).Health.Problems);
    }

    [Fact]
    public void A_renamed_stop_reason_shows_as_turns_without_an_end()
    {
        var (prompts, health) = Read(Session().Select(l => l.Replace("\"stop_reason\"", "\"stopReason\"", StringComparison.Ordinal)));

        Assert.Equal(4, prompts.Count);
        Assert.Equal([TranscriptProblem.NoTurnEnd], health.Problems);
    }

    [Fact]
    public void A_renamed_timestamp_shows_as_unreadable_records()
    {
        var (prompts, health) = Read(Session().Select(l => l.Replace("\"timestamp\"", "\"time\"", StringComparison.Ordinal)));

        Assert.Empty(prompts);
        Assert.Equal([TranscriptProblem.UnreadableRecords], health.Problems);
    }

    [Fact]
    public void Prompts_that_moved_elsewhere_show_as_answers_without_prompts()
    {
        var (prompts, health) = Read(Session().Select(l => l.Replace("\"type\":\"user\"", "\"type\":\"human\"", StringComparison.Ordinal)));

        Assert.Empty(prompts);
        Assert.Equal([TranscriptProblem.NoPrompts], health.Problems);
    }

    [Fact]
    public void The_warning_is_written_under_the_header_of_the_note()
    {
        var prompt = new ClaudePrompt("s1", "u", DateTimeOffset.UnixEpoch, "/work/app", "main", "text");
        var labels = new TurnLabels("prerušené", "nedokončené") { FormatWarning = "Nerozumiem (Claude Code {0}): {1}.", NoTurnEnd = "bez konca ťahu", UnreadableRecords = "bez času" };

        var note = SessionNoteRenderer.Render("s1", [(DateTime.UnixEpoch, prompt)], null, labels, [TranscriptProblem.UnreadableRecords, TranscriptProblem.NoTurnEnd], "2.4.0");
        Assert.Contains("· s1\n\n> ⚠ Nerozumiem (Claude Code 2.4.0): bez času, bez konca ťahu.\n\n### 00:00\n", note);

        Assert.DoesNotContain("⚠", SessionNoteRenderer.Render("s1", [(DateTime.UnixEpoch, prompt)], null, labels, [], "2.4.0"));
        Assert.Equal("Nerozumiem (Claude Code ?): bez času.", SessionNoteRenderer.FormatWarning(labels, [TranscriptProblem.UnreadableRecords], null));
    }

    [Fact]
    public void A_message_sent_during_the_work_is_a_prompt_and_a_task_notification_is_not()
    {
        var (prompts, _) = Read(
        [
            Samples.User("u1", Day("14:03:00"), Samples.Text("Oprav testy")),
            Samples.Assistant("a1", Day("14:03:05")),
            Samples.ToolResult("r1", Day("14:04:00")),
            Samples.QueuedPrompt("q1", Day("14:03:40"), Day("14:04:00"), "A pridaj aj benchmark"),
            Samples.QueuedPrompt("q2", Day("14:04:10"), Day("14:04:20"), "<task-notification>done</task-notification>", mode: "task-notification", origin: "task-notification"),
            Samples.Assistant("a2", Day("14:05:00")),
            Samples.ToolResult("r2", Day("14:06:00")),
            Samples.Assistant("a3", Day("14:10:00"), "end_turn"),
        ]);

        Assert.Equal(["Oprav testy", "A pridaj aj benchmark"], prompts.Select(p => p.Text));
        Assert.Equal(DateTimeOffset.Parse(Day("14:03:40"), System.Globalization.CultureInfo.InvariantCulture), prompts[1].Timestamp); // when it was typed
        Assert.Equal("q1", prompts[1].Uuid);
        Assert.Equal([TurnOutcome.Continued, TurnOutcome.Completed], prompts.Select(p => p.Turn!.Outcome));
    }
}
