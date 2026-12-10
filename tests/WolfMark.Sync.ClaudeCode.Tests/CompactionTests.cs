namespace WolfMark.Sync.ClaudeCode.Tests;

/// <summary>M13-04: the summary Claude Code writes when the context is compacted is kept under the prompt it happened at.</summary>
public sealed class CompactionTests
{
    private const string Summary = "1. Primary Request and Intent:\n   - Fix the importer.\n\n7. Pending Tasks:\n   - Push the branch.";

    private static string Day(string time) => "2026-10-15T" + time + "Z";

    private static List<ClaudePrompt> Parse(params string[] lines) => [.. TranscriptParser.Parse(lines)];

    [Fact]
    public void A_summary_asked_for_belongs_to_its_compact_command_which_is_imported_once()
    {
        // As newer versions write it: /compact as typed, the compaction, then the command's own record – same moment.
        var prompts = Parse(
            Samples.User("u1", Day("14:03:00"), Samples.Text("Oprav testy")),
            Samples.Assistant("a1", Day("14:05:00"), "end_turn"),
            Samples.User("u2", Day("14:11:56"), Samples.Text("/compact")),
            Samples.CompactBoundary(Day("14:13:56")),
            Samples.CompactSummary(Day("14:13:55"), Summary),
            Samples.Command("u3", Day("14:11:56"), "compact"),
            Samples.User("u4", Day("14:20:00"), Samples.Text("Pokračuj")));

        Assert.Equal(["Oprav testy", "/compact", "Pokračuj"], prompts.Select(p => p.Text));
        Assert.Equal(new Compaction(Summary, Manual: true), prompts[1].Compaction);
        Assert.Null(prompts[0].Compaction);
        Assert.Null(prompts[2].Compaction);
        Assert.Equal(TurnOutcome.Completed, prompts[0].Turn?.Outcome); // the compaction is no work of the turn before it
    }

    [Fact]
    public void Older_versions_write_only_the_commands_record_after_the_summary()
    {
        var prompts = Parse(
            Samples.User("u1", Day("14:03:00"), Samples.Text("Oprav testy")),
            Samples.Assistant("a1", Day("14:05:00"), "end_turn"),
            Samples.CompactBoundary(Day("14:12:18")),
            Samples.CompactSummary(Day("14:12:17"), Summary),
            Samples.Command("u2", Day("14:11:28"), "compact"));

        Assert.Equal(["Oprav testy", "/compact"], prompts.Select(p => p.Text));
        Assert.Null(prompts[0].Compaction);
        Assert.Equal(Summary, prompts[1].Compaction?.Summary);
    }

    [Fact]
    public void A_compaction_claude_code_made_itself_stays_with_the_prompt_it_happened_under()
    {
        var prompts = Parse(
            Samples.User("u1", Day("14:03:00"), Samples.Text("Dlhá úloha")),
            Samples.Assistant("a1", Day("14:05:00")),
            Samples.ToolResult("r1", Day("14:06:00")),
            Samples.CompactBoundary(Day("14:30:00"), "auto"),
            Samples.CompactSummary(Day("14:30:00"), Summary),
            Samples.Assistant("a2", Day("14:40:00"), "end_turn"),
            Samples.User("u2", Day("15:00:00"), Samples.Text("Ďalej")));

        Assert.Equal(new Compaction(Summary, Manual: false), prompts[0].Compaction);
        Assert.Equal(TurnOutcome.Completed, prompts[0].Turn?.Outcome);
        Assert.Null(prompts[1].Compaction);

        // The transcript ends right after it: still the prompt it happened under.
        var open = Parse(
            Samples.User("u1", Day("14:03:00"), Samples.Text("Dlhá úloha")),
            Samples.Assistant("a1", Day("14:05:00")),
            Samples.CompactBoundary(Day("14:30:00"), "auto"),
            Samples.CompactSummary(Day("14:30:00"), Summary));
        Assert.Equal(Summary, Assert.Single(open).Compaction?.Summary);
    }

    [Fact]
    public void Any_slash_command_written_twice_at_the_same_moment_is_one_prompt()
    {
        var prompts = Parse(
            Samples.User("u1", Day("14:00:00"), Samples.Text("/clear")),
            Samples.Command("u2", Day("14:00:00"), "clear"),
            Samples.User("u3", Day("14:05:00"), Samples.Text("/clear")), // typed again later: another one
            Samples.User("u4", Day("14:06:00"), Samples.Text("ahoj")),
            Samples.User("u5", Day("14:06:00"), Samples.Text("ahoj"))); // not a command: both stay

        Assert.Equal(["/clear", "/clear", "ahoj", "ahoj"], prompts.Select(p => p.Text));
    }

    [Theory]
    [InlineData("This session is being continued from a previous conversation that ran out of context. The summary below covers it.\n\nSummary:\n## Project\n- WolfMark\n\nContinue the conversation from where it left off without asking.", "## Project\n- WolfMark")]
    [InlineData("## Free form\n- no frame at all", "## Free form\n- no frame at all")]
    [InlineData("Summary:\r\n1. One\r\n\r\nIf you need specific details from before compaction, read the full transcript at: /x.jsonl", "1. One")]
    [InlineData("1. Tell the user: Continue the conversation from where it left off tomorrow.", "1. Tell the user: Continue the conversation from where it left off tomorrow.")] // inside a line: not the closing
    [InlineData("This session is being continued from a previous conversation.", "")]
    public void The_frame_meant_for_the_model_is_taken_off_the_summary(string text, string expected)
    {
        Assert.Equal(expected, CompactSummaryText.Clean(text));
    }

    [Fact]
    public void The_summary_is_a_quote_of_its_own_under_the_prompt()
    {
        var prompts = Parse(
            Samples.User("u1", Day("14:03:00"), Samples.Text("Dlhá úloha")),
            Samples.CompactBoundary(Day("14:30:00"), "auto"),
            Samples.CompactSummary(Day("14:30:00"), Summary),
            Samples.Assistant("a2", Day("14:40:00"), "end_turn"),
            Samples.User("u2", Day("14:50:00"), Samples.Text("/compact")),
            Samples.CompactBoundary(Day("14:51:00")),
            Samples.CompactSummary(Day("14:51:00"), "Free form with a key ghp_abcdefghijklmnopqrstuvwxyz0123456789."),
            Samples.Command("u3", Day("14:50:00"), "compact"));
        var items = prompts.Select(p => (p.Timestamp.UtcDateTime, SecretRedactor.Redact(p))).ToList();
        var labels = new TurnLabels("prerušené", "nedokončené") { Compacted = "kontext zhustený", CompactManual = "ručne", CompactAuto = "automaticky" };

        var note = SessionNoteRenderer.Render(Samples.Session, items, TimeZoneInfo.Utc, labels);

        Assert.EndsWith(
            """
            ### 14:03

            Dlhá úloha

            > 14:03 – 14:40 · 37 min
            >
            > Hotovo.

            > kontext zhustený (automaticky)
            >
            > 1. Primary Request and Intent:
            >    - Fix the importer.
            >
            > 7. Pending Tasks:
            >    - Push the branch.

            ### 14:50

            /compact

            > kontext zhustený (ručne)
            >
            > Free form with a key [REDACTED].

            """.ReplaceLineEndings("\n"),
            note);

        // Turned off (Settings → Claude Code): the prompts stay, the summaries go.
        var bare = SessionNoteRenderer.Render(Samples.Session, items, TimeZoneInfo.Utc, labels, compactions: false);
        Assert.DoesNotContain("kontext zhustený", bare);
        Assert.EndsWith("### 14:50\n\n/compact\n", bare);
    }
}
