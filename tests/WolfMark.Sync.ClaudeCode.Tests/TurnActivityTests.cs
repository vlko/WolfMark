namespace WolfMark.Sync.ClaudeCode.Tests;

/// <summary>M13-02: the trace of a turn's tool calls. M13-03: Claude's final answer.</summary>
public sealed class TurnActivityTests
{
    private static string Day(string time) => "2026-10-15T" + time + "Z";

    private static readonly string[] Turn =
    [
        Samples.User("u1", Day("14:03:00"), Samples.Text("Oprav testy")),
        Samples.AssistantBlocks("a1", Day("14:03:05"), "m1", "tool_use", Samples.TextBlock("Pozriem sa na to.")),
        Samples.AssistantBlocks("a2", Day("14:03:06"), "m1", "tool_use", Samples.Tool("t1", "Read", """{"file_path":"/work/WolfMark/src/Parser.cs"}""")),
        Samples.ToolResult("r1", Day("14:03:07")),
        Samples.AssistantBlocks("a3", Day("14:04:00"), "m2", "tool_use", Samples.Tool("t2", "Edit", """{"file_path":"/work/WolfMark/src/Parser.cs","old_string":"a","new_string":"b"}""")),
        Samples.AssistantBlocks("a3", Day("14:04:00"), "m2", "tool_use", Samples.Tool("t2", "Edit", """{"file_path":"/work/WolfMark/src/Parser.cs","old_string":"a","new_string":"b"}""")), // written twice
        Samples.AssistantBlocks("a4", Day("14:04:10"), "m3", "tool_use", Samples.Tool("t3", "Write", """{"file_path":"C:\\work\\WolfMark\\tests\\ParserTests.cs","content":"x"}""")),
        Samples.AssistantBlocks("a5", Day("14:04:20"), "m4", "tool_use", Samples.Tool("t4", "Edit", """{"file_path":"/work/WolfMark/src/Parser.cs","old_string":"c","new_string":"d"}""")),
        Samples.AssistantBlocks("a6", Day("14:05:00"), "m5", "tool_use", Samples.Bash("t5", "dotnet test --solution WolfMark.CrossPlatform.slnf", "Run all tests")),
        Samples.AssistantBlocks("a7", Day("14:06:00"), "m6", "tool_use", Samples.Bash("t6", "cd android && ./gradlew :core:test :app:assembleDebug")),
        Samples.AssistantBlocks("a8", Day("14:07:00"), "m7", "tool_use", Samples.Bash("t7", "git add -A && git -c user.name=x commit -q -m \"Parser: read the time of the attachment\n\nLonger text.\" && git log", "Commit the fix")),
        Samples.AssistantBlocks("a9", Day("14:08:00"), "m8", "tool_use", Samples.Tool("t8", "Agent", """{"description":"Find callers of Parse","subagent_type":"Explore","prompt":"…"}""")),
        Samples.AssistantBlocks("a10", Day("14:09:00"), "m9", "tool_use", Samples.Tool("t9", "WebSearch", """{"query":"x"}"""), Samples.Tool("t10", "WebFetch", """{"url":"https://example.com"}""")),
        Samples.ToolResult("r2", Day("14:09:30")),
        Samples.AssistantBlocks("a11", Day("14:10:00"), "m10", "end_turn", Samples.TextBlock("Testy prechádzajú.")),
        Samples.AssistantBlocks("a12", Day("14:10:01"), "m10", "end_turn", Samples.TextBlock("- `Parser.cs`: číta čas prílohy\n- 12 testov")),
    ];

    [Fact]
    public void Tool_calls_are_counted_into_files_commands_tests_commits_subagents_and_web()
    {
        var turn = Assert.Single(TranscriptParser.Parse(Turn)).Turn!;
        var activity = turn.Activity!;

        Assert.Equal(["Parser.cs", "ParserTests.cs"], activity.Files); // names only, each once, a call written twice once
        Assert.Equal(3, activity.CommandCount);
        Assert.Equal(["Run all tests", "cd android && ./gradlew :core:test :app:assembleDebug", "Commit the fix"], activity.Commands);
        Assert.Equal(2, activity.TestRuns);
        Assert.Equal(["Parser: read the time of the attachment"], activity.Commits);
        Assert.Equal(["Find callers of Parse"], activity.Agents);
        Assert.Equal(2, activity.Web);
    }

    [Fact]
    public void The_answer_is_the_text_of_the_last_message_of_a_finished_turn()
    {
        var turn = Assert.Single(TranscriptParser.Parse(Turn)).Turn!;
        Assert.Equal("Testy prechádzajú.\n\n- `Parser.cs`: číta čas prílohy\n- 12 testov", turn.Answer); // not "Pozriem sa na to."

        // Interrupted or still open: what was said so far is no answer.
        var open = Assert.Single(TranscriptParser.Parse(Turn.Take(4))).Turn!;
        Assert.Equal(TurnOutcome.Open, open.Outcome);
        Assert.Null(open.Answer);
        Assert.Null(open.Activity); // reading a file leaves no trace
    }

    [Theory]
    [InlineData("git commit -m \"Subject line\"", "Subject line")]
    [InlineData("git add . && git commit -q -m 'Single quotes'", "Single quotes")]
    [InlineData("git -c user.name=vlko -c user.email=a@b.c commit -am \"With flags\"", "With flags")]
    [InlineData("git commit -m \"$(cat <<'EOF'\nFrom a here-document\n\nBody\nEOF\n)\"", "From a here-document")]
    [InlineData("git status\ngit commit -m \"On its own line\"", "On its own line")]
    [InlineData("git commit --amend --no-edit", null)]
    [InlineData("git commit -m \"$MESSAGE\"", "$MESSAGE")]
    [InlineData("git commit -m $MESSAGE", null)]
    [InlineData("echo \"run git commit -m \\\"x\\\" later\"", null)]
    [InlineData("git log --grep commit -m 3", null)]
    public void The_commit_message_is_read_from_the_command(string command, string? expected)
    {
        Assert.Equal(expected, ToolUses.CommitSubject(command));
    }

    [Fact]
    public void The_trace_and_the_answer_are_written_under_the_prompt()
    {
        var prompt = Assert.Single(TranscriptParser.Parse(Turn));
        var labels = new TurnLabels("prerušené", "nedokončené") { Files = "súbory", Commands = "príkazy", Tests = "testy", Agents = "podagenti" };

        var note = SessionNoteRenderer.Render(Samples.Session, [(new DateTime(2026, 10, 15, 14, 3, 0), prompt)], TimeZoneInfo.Utc, labels);

        Assert.EndsWith(
            """
            ### 14:03

            Oprav testy

            > 14:03 – 14:10 · 7 min · súbory 2 · príkazy 3 · testy 2 · commit 1 · podagenti 1 · web 2
            > - súbory: `Parser.cs`, `ParserTests.cs`
            > - príkazy: Run all tests · cd android && ./gradlew :core:test :app:assembleDebug · Commit the fix
            > - commit: Parser: read the time of the attachment
            > - podagenti: Find callers of Parse
            >
            > Testy prechádzajú.
            >
            > - `Parser.cs`: číta čas prílohy
            > - 12 testov

            """.ReplaceLineEndings("\n"),
            note);

        // Without the answers (Settings → Claude Code) the trace stays.
        var bare = SessionNoteRenderer.Render(Samples.Session, [(new DateTime(2026, 10, 15, 14, 3, 0), prompt)], TimeZoneInfo.Utc, labels, answers: false);
        Assert.EndsWith("> - podagenti: Find callers of Parse\n", bare);
    }

    [Fact]
    public void Long_lists_are_cut_to_a_few_names_and_a_count()
    {
        var activity = new TurnActivity(
            [.. Enumerable.Range(1, 9).Select(i => $"F{i}.cs")],
            12,
            [.. Enumerable.Range(1, 6).Select(i => $"Step {i} | piped")],
            0,
            [.. Enumerable.Range(1, 5).Select(i => $"Commit {i}")],
            [],
            0);
        var prompt = new ClaudePrompt("s", "u", DateTimeOffset.UnixEpoch, "/w", null, "text")
        {
            Turn = new TurnTrace(DateTimeOffset.UnixEpoch.AddMinutes(1), TimeSpan.FromMinutes(1), TurnOutcome.Interrupted) { Activity = activity, Answer = "not shown: the turn did not finish" },
        };

        var note = SessionNoteRenderer.Render("s", [(DateTime.UnixEpoch, prompt)]);

        Assert.Contains("> 00:00 – 00:01 · 1 min · interrupted · files 9 · commands 12 · commit 5\n", note);
        Assert.Contains("> - files: `F1.cs`, `F2.cs`, `F3.cs`, `F4.cs`, `F5.cs`, `F6.cs`, +3\n", note);
        Assert.Contains("> - commands: Step 1 / piped · Step 2 / piped · Step 3 / piped · Step 4 / piped +8\n", note);
        Assert.Contains("> - commit: Commit 3\n> - commit: +2\n", note);
        Assert.DoesNotContain("|", note.Split("###")[1]); // a quote line with pipes could be taken for a table row
    }

    [Fact]
    public void Secrets_are_removed_from_the_trace_and_the_answer_too()
    {
        var lines = new[]
        {
            Samples.User("u1", Day("14:03:00"), Samples.Text("Nasaď to")),
            Samples.AssistantBlocks("a1", Day("14:03:05"), "m1", "tool_use", Samples.Bash("t1", "curl -H 'Authorization: token ghp_abcdefghijklmnopqrstuvwxyz0123456789' https://api.example.com")),
            Samples.AssistantBlocks("a2", Day("14:03:06"), "m2", "tool_use", Samples.Bash("t2", "git commit -m \"Set api_key=supersecretvalue\"", "Commit")),
            Samples.ToolResult("r1", Day("14:03:07")),
            Samples.AssistantBlocks("a3", Day("14:04:00"), "m3", "end_turn", Samples.TextBlock("Hotovo, token je ghp_abcdefghijklmnopqrstuvwxyz0123456789.")),
        };

        var prompt = SecretRedactor.Redact(Assert.Single(TranscriptParser.Parse(lines)));
        var note = SessionNoteRenderer.Render(Samples.Session, [(new DateTime(2026, 10, 15, 14, 3, 0), prompt)]);

        Assert.DoesNotContain("ghp_", note);
        Assert.DoesNotContain("supersecretvalue", note);
        Assert.Contains(">\n> Hotovo, token je [REDACTED].", note);
    }
}
