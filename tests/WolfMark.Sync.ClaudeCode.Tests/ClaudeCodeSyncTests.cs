using Microsoft.Extensions.Logging.Abstractions;
using WolfMark.Index.Database;
using WolfMark.Storage;
using WolfMark.Storage.Trash;

namespace WolfMark.Sync.ClaudeCode.Tests;

public sealed class ClaudeCodeSyncTests : IAsyncLifetime
{
    private readonly string _base = Path.Combine(Path.GetTempPath(), "wolfmark-sync-tests", Guid.NewGuid().ToString("N"));
    private IndexDatabase _db = null!;
    private DirectoryEngine _engine = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private string Root => Path.Combine(_base, "notes");

    private string Claude => Path.Combine(_base, ".claude");

    private string ProjectDir => Path.Combine(Claude, "projects", "-work-WolfMark");

    public async ValueTask InitializeAsync()
    {
        Directory.CreateDirectory(ProjectDir);
        _engine = new DirectoryEngine(Root, new FolderRecycleBin(Root), new NoteEventHub(), new SelfWriteRegistry(), NullLogger<DirectoryEngine>.Instance);
        await OpenDbAsync();
    }

    public async ValueTask DisposeAsync()
    {
        await _db.DisposeAsync();
        try
        {
            Directory.Delete(_base, true);
        }
        catch (IOException)
        {
        }
    }

    private async Task OpenDbAsync()
    {
        _db = new IndexDatabase(Path.Combine(_base, "index.db"), NullLogger<IndexDatabase>.Instance);
        await _db.OpenAsync(Ct);
    }

    private ClaudeCodeSync CreateSync(params string[] excluded) => CreateSync(TurnLabels.Default, excluded);

    private ClaudeCodeSync CreateSync(TurnLabels labels, params string[] excluded) => new(
        _engine,
        _db,
        new ClaudeCodeSyncOptions { ClaudeDirectory = Claude, ExcludedProjects = excluded, Labels = labels },
        new UtcTimeProvider(),
        NullLogger<ClaudeCodeSync>.Instance);

    private string Transcript => Path.Combine(ProjectDir, Samples.Session + ".jsonl");

    private string[] NoteFiles() =>
        Directory.Exists(Root) ? [.. Directory.GetFiles(Root, "*.md", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(Root, f).Replace('\\', '/')).Order()] : [];

    [Fact]
    public async Task Demo_data_is_valid_notes_and_imports_as_claude_projects()
    {
        var now = new DateTime(2026, 10, 16, 15, 30, 0, DateTimeKind.Local);
        Assert.True(await WolfMark.Storage.Demo.DemoDataSeeder.SeedAsync(Root, Claude, now, Ct));
        Assert.False(await WolfMark.Storage.Demo.DemoDataSeeder.SeedAsync(Root, Claude, now, Ct)); // only into an empty folder

        var userNotes = NoteFiles();
        Assert.True(userNotes.Length > 40);
        Assert.All(userNotes, f => Assert.True(WolfMark.Core.Notes.NotePath.Parse(f).IsStandard, f));
        Assert.Contains(userNotes, f => f.StartsWith("2026/10/16/work_", StringComparison.Ordinal));
        Assert.True(File.Exists(Path.Combine(Root, ".wolfmark", "tags.json")));

        var result = await CreateSync().SyncAsync(Ct);
        Assert.True(result.NotesCreated >= 10);
        var claude = NoteFiles().Where(f => f.Contains("/ClaudeCode_", StringComparison.Ordinal)).ToList();
        var texts = await Task.WhenAll(claude.Select(f => File.ReadAllTextAsync(Path.Combine(Root, f), Ct)));
        Assert.Contains(texts, t => t.Contains("# WolfMark", StringComparison.Ordinal));
        Assert.Contains(texts, t => t.Contains("# billing-api", StringComparison.Ordinal));
        Assert.Contains(texts, t => t.Contains("# infra-terraform", StringComparison.Ordinal));
        Assert.DoesNotContain(texts, t => t.Contains("sk-ant-api03-DEMO", StringComparison.Ordinal) || t.Contains("Caveat:", StringComparison.Ordinal));
        Assert.Contains(claude, f => f.StartsWith("2026/10/16/", StringComparison.Ordinal));
        Assert.Contains(texts, t => t.Contains("/compact\n\n> context compacted (by hand)\n>\n> 1. Primary Request and Intent:", StringComparison.Ordinal) && !t.Contains("Continue the conversation", StringComparison.Ordinal));
        Assert.All(texts, t => Assert.Matches(@"\n> \d\d:\d\d – \d\d:\d\d · \d+ (s|min) · files 1 · commands 1 · tests 1\n", t)); // every demo turn is finished
    }

    [Fact]
    public async Task Creates_one_note_per_session_and_day()
    {
        await File.WriteAllLinesAsync(Transcript, Samples.MixedTranscript, Ct);
        var result = await CreateSync().SyncAsync(Ct);

        Assert.Equal(1, result.NotesCreated);
        Assert.Equal(["2026/10/15/ClaudeCode_1203.md"], NoteFiles());
        var content = await File.ReadAllTextAsync(Path.Combine(Root, "2026", "10", "15", "ClaudeCode_1203.md"), Ct);
        Assert.Contains("session: " + Samples.Session, content);
        Assert.Contains("# WolfMark", content);
        Assert.Contains("### 12:03\n\nRefaktoruj indexer", content);
        Assert.Contains("### 12:20\n\n/review PR 42", content);
        Assert.DoesNotContain("tool_result", content);
    }

    [Fact]
    public async Task Repeated_sync_is_idempotent_and_appends_new_prompts()
    {
        await File.WriteAllLinesAsync(Transcript, Samples.MixedTranscript, Ct);
        var sync = CreateSync();
        await sync.SyncAsync(Ct);

        var second = await sync.SyncAsync(Ct);
        Assert.Equal(0, second.FilesParsed);

        await File.AppendAllLinesAsync(Transcript, [Samples.User("n1", "2026-10-15T13:00:00Z", Samples.Text("Nový prompt"))], Ct);
        var third = await sync.SyncAsync(Ct);
        Assert.Equal((0, 1), (third.NotesCreated, third.NotesUpdated));
        Assert.Single(NoteFiles());
        Assert.Contains("Nový prompt", await File.ReadAllTextAsync(Path.Combine(Root, NoteFiles()[0]), Ct));
    }

    [Fact]
    public async Task Lost_index_does_not_duplicate_notes()
    {
        await File.WriteAllLinesAsync(Transcript, Samples.MixedTranscript, Ct);
        await CreateSync().SyncAsync(Ct);

        // Index is a cache – wipe it completely.
        await _db.ResetAsync(Ct);
        var again = await CreateSync().SyncAsync(Ct);

        Assert.Equal(1, again.FilesParsed);
        Assert.Equal(0, again.NotesCreated);
        Assert.Single(NoteFiles());
    }

    [Fact]
    public async Task Session_over_midnight_is_split_into_days()
    {
        await File.WriteAllLinesAsync(Transcript,
        [
            Samples.User("a", "2026-10-15T23:50:00Z", Samples.Text("pred polnocou")),
            Samples.User("b", "2026-10-16T00:10:00Z", Samples.Text("po polnoci")),
        ], Ct);

        await CreateSync().SyncAsync(Ct);
        Assert.Equal(["2026/10/15/ClaudeCode_2350.md", "2026/10/16/ClaudeCode_0010.md"], NoteFiles());
    }

    private static readonly string[] WorkedTranscript =
    [
        Samples.User("a", "2026-10-15T14:03:00Z", Samples.Text("Oprav testy")),
        Samples.Assistant("a1", "2026-10-15T14:03:05Z"),
        Samples.ToolResult("r1", "2026-10-15T14:40:00Z"),
        Samples.Assistant("a2", "2026-10-15T14:41:00Z", "end_turn"),
        Samples.TurnDuration("2026-10-15T14:41:00Z", 125_000),
        Samples.User("b", "2026-10-15T23:50:00Z", Samples.Text("Ešte benchmark")),
        Samples.Assistant("b1", "2026-10-15T23:50:10Z"),
        Samples.ToolResult("r2", "2026-10-16T00:19:00Z"),
        Samples.Assistant("b2", "2026-10-16T00:20:00Z", "end_turn"),
        Samples.User("c", "2026-10-16T08:00:00Z", Samples.Text("Commitni to")),
        Samples.Assistant("c1", "2026-10-16T08:00:05Z"),
        Samples.ToolResult("r3", "2026-10-16T08:00:30Z"),
        Samples.Interruption("i", "2026-10-16T08:00:31Z"),
        Samples.User("d", "2026-10-16T08:05:00Z", Samples.Text("Skús znova")),
        Samples.Assistant("d1", "2026-10-16T08:05:05Z"),
    ];

    [Fact]
    public async Task Time_of_the_work_is_written_under_each_prompt_and_a_repeated_import_changes_nothing()
    {
        await File.WriteAllLinesAsync(Transcript, WorkedTranscript, Ct);
        await CreateSync().SyncAsync(Ct);

        // A turn over midnight stays with its prompt, in the note of the day it was typed.
        Assert.Equal(["2026/10/15/ClaudeCode_1403.md", "2026/10/16/ClaudeCode_0800.md"], NoteFiles());
        var first = await File.ReadAllTextAsync(Path.Combine(Root, NoteFiles()[0]), Ct);
        Assert.EndsWith(
            "### 14:03\n\nOprav testy\n\n> 14:03 – 14:41 · 2 min · commands 1 · tests 1\n> - commands: Run tests\n>\n> Hotovo.\n\n### 23:50\n\nEšte benchmark\n\n> 23:50 – 00:20 · 30 min · commands 1 · tests 1\n> - commands: Run tests\n>\n> Hotovo.\n",
            first);
        var second = await File.ReadAllTextAsync(Path.Combine(Root, NoteFiles()[1]), Ct);
        Assert.EndsWith(
            "### 08:00\n\nCommitni to\n\n> 08:00 – 08:00 · 31 s · interrupted · commands 1 · tests 1\n> - commands: Run tests\n\n### 08:05\n\nSkús znova\n\n> 08:05 – … · unfinished\n",
            second);

        // The same transcript read again – with the state of the import lost – gives the same notes.
        await _db.ResetAsync(Ct);
        var again = await CreateSync().SyncAsync(Ct);
        Assert.Equal((1, 0, 0), (again.FilesParsed, again.NotesCreated, again.NotesUpdated));
        Assert.Equal(first, await File.ReadAllTextAsync(Path.Combine(Root, NoteFiles()[0]), Ct));

        // The open turn goes on: its line stays, so the note is not rewritten until the turn ends.
        var sync = CreateSync();
        await File.AppendAllLinesAsync(Transcript, [Samples.ToolResult("r4", "2026-10-16T08:06:00Z"), Samples.Assistant("d2", "2026-10-16T08:06:05Z")], Ct);
        var during = await sync.SyncAsync(Ct);
        Assert.Equal((1, 0, 0), (during.FilesParsed, during.NotesCreated, during.NotesUpdated));

        await File.AppendAllLinesAsync(Transcript, [Samples.Assistant("d3", "2026-10-16T08:09:00Z", "end_turn")], Ct);
        var after = await sync.SyncAsync(Ct);
        Assert.Equal(1, after.NotesUpdated);
        Assert.EndsWith("> 08:05 – 08:09 · 4 min · commands 1 · tests 1\n> - commands: Run tests\n>\n> Hotovo.\n", await File.ReadAllTextAsync(Path.Combine(Root, NoteFiles()[1]), Ct));
    }

    [Fact]
    public async Task Notes_of_an_older_version_get_the_time_once_but_a_removed_note_is_not_brought_back()
    {
        await File.WriteAllLinesAsync(Transcript, WorkedTranscript, Ct);
        var sync = CreateSync();
        await sync.SyncAsync(Ct);
        var kept = Path.Combine(Root, "2026/10/15/ClaudeCode_1403.md");
        var current = await File.ReadAllTextAsync(kept, Ct);

        // As an older version left it: notes of prompts only, the transcript known and unchanged, no stamp of the form.
        await File.WriteAllTextAsync(kept, current.Replace("\n> 14:03 – 14:41 · 2 min · commands 1 · tests 1\n> - commands: Run tests\n>\n> Hotovo.\n", string.Empty, StringComparison.Ordinal), Ct);
        File.Delete(Path.Combine(Root, "2026/10/16/ClaudeCode_0800.md")); // the user removed this one
        await _db.WriteAsync(c => c.Execute("DELETE FROM meta WHERE key = 'claude_sync_render';"), Ct);

        var upgraded = await sync.SyncAsync(Ct);
        Assert.Equal((1, 0, 1), (upgraded.FilesParsed, upgraded.NotesCreated, upgraded.NotesUpdated));
        Assert.Equal(current, await File.ReadAllTextAsync(kept, Ct));
        Assert.Equal(["2026/10/15/ClaudeCode_1403.md"], NoteFiles());

        Assert.Equal(0, (await sync.SyncAsync(Ct)).FilesParsed);

        // Without the answers (Settings → Claude Code): the notes are written again, the answer gone.
        var plain = await new ClaudeCodeSync(_engine, _db, new ClaudeCodeSyncOptions { ClaudeDirectory = Claude, ImportAnswers = false }, new UtcTimeProvider(), NullLogger<ClaudeCodeSync>.Instance).SyncAsync(Ct);
        Assert.Equal((1, 1), (plain.FilesParsed, plain.NotesUpdated));
        Assert.DoesNotContain("Hotovo.", await File.ReadAllTextAsync(kept, Ct));
        Assert.Contains("> - commands: Run tests", await File.ReadAllTextAsync(kept, Ct));

        // Another language of the app: the words in the notes follow it.
        var slovak = await CreateSync(new TurnLabels("prerušené", "nedokončené")).SyncAsync(Ct);
        Assert.Equal(1, slovak.FilesParsed);
        Assert.Equal(["2026/10/15/ClaudeCode_1403.md"], NoteFiles());
    }

    [Fact]
    public async Task A_transcript_that_is_not_understood_says_so_in_its_note()
    {
        // A later Claude Code renamed stop_reason: prompts are still found, the end of the turns is not.
        await File.WriteAllLinesAsync(Transcript, Enumerable.Range(0, 4).SelectMany(i => new[]
        {
            Samples.User("u" + i, $"2026-10-15T1{i}:00:00Z", Samples.Text("Prompt " + i)).Replace("\"version\":\"2.1.0\"", "\"version\":\"2.4.0\"", StringComparison.Ordinal),
            Samples.Assistant("a" + i, $"2026-10-15T1{i}:00:05Z"),
            Samples.Assistant("e" + i, $"2026-10-15T1{i}:01:00Z", "end_turn").Replace("\"stop_reason\"", "\"stopReason\"", StringComparison.Ordinal),
        }), Ct);

        var result = await CreateSync().SyncAsync(Ct);

        Assert.Equal((1, "2.4.0"), (result.NotUnderstood, result.NotUnderstoodVersion));
        var note = await File.ReadAllTextAsync(Path.Combine(Root, Assert.Single(NoteFiles())), Ct);
        Assert.Contains("\n> ⚠ The import does not understand this transcript (Claude Code 2.4.0): no end of a turn found.", note);
        Assert.Contains("### 10:00\n\nPrompt 0\n", note); // what was understood is still imported
    }

    [Fact]
    public async Task Transcripts_not_understood_are_counted_until_they_are_gone_even_without_a_note()
    {
        // A later Claude Code writes prompts as another record type: no prompt is found, so no note can say so.
        string[] Unknown(string version) =>
        [
            .. Enumerable.Range(0, 4).SelectMany(i => new[]
            {
                Samples.User("u" + i, $"2026-10-15T1{i}:00:00Z", Samples.Text("Prompt " + i)).Replace("\"type\":\"user\"", "\"type\":\"human\"", StringComparison.Ordinal).Replace("\"version\":\"2.1.0\"", $"\"version\":\"{version}\"", StringComparison.Ordinal),
                Samples.Assistant("e" + i, $"2026-10-15T1{i}:01:00Z", "end_turn"),
            }),
        ];
        await File.WriteAllLinesAsync(Transcript, Unknown("2.4.0"), Ct);
        var other = Path.Combine(ProjectDir, "other.jsonl");
        await File.WriteAllLinesAsync(other, Unknown("2.10.1"), Ct);
        var sync = CreateSync();

        var first = await sync.SyncAsync(Ct);
        Assert.Empty(NoteFiles());
        Assert.Equal((2, "2.10.1"), (first.NotUnderstood, first.NotUnderstoodVersion)); // the newest version, not the last in the alphabet

        // Nothing changed and nothing is read again – the app still has to say it.
        var second = await sync.SyncAsync(Ct);
        Assert.Equal((0, 2, "2.10.1"), (second.FilesParsed, second.NotUnderstood, second.NotUnderstoodVersion));

        // One transcript is understood again (here: rewritten), the other was removed by Claude Code.
        await File.WriteAllLinesAsync(Transcript, WorkedTranscript, Ct);
        File.Delete(other);
        var third = await sync.SyncAsync(Ct);
        Assert.Equal((0, null), (third.NotUnderstood, third.NotUnderstoodVersion));
        Assert.NotEmpty(NoteFiles());
    }

    [Fact]
    public async Task A_compaction_summary_is_imported_once_and_follows_its_switch()
    {
        await File.WriteAllLinesAsync(Transcript,
        [
            Samples.User("a", "2026-10-15T23:50:00Z", Samples.Text("Dlhá úloha")),
            Samples.Assistant("a1", "2026-10-15T23:55:00Z", "end_turn"),
            Samples.User("b", "2026-10-15T23:58:00Z", Samples.Text("/compact")),
            Samples.CompactBoundary("2026-10-16T00:01:00Z"), // written after midnight: stays with its prompt
            Samples.CompactSummary("2026-10-16T00:01:00Z", "1. Primary Request and Intent:\n   - The task."),
            Samples.Command("b2", "2026-10-15T23:58:00Z", "compact"),
        ], Ct);

        await CreateSync().SyncAsync(Ct);
        var file = Path.Combine(Root, Assert.Single(NoteFiles()));
        var note = await File.ReadAllTextAsync(file, Ct);
        Assert.EndsWith("### 23:58\n\n/compact\n\n> context compacted (by hand)\n>\n> 1. Primary Request and Intent:\n>    - The task.\n", note);
        Assert.Equal(1, note.Split("/compact").Length - 1);

        // Read again from nothing: the same note.
        await _db.ResetAsync(Ct);
        var again = await CreateSync().SyncAsync(Ct);
        Assert.Equal((0, 0), (again.NotesCreated, again.NotesUpdated));

        // Without the summaries: written once more, the summary gone.
        var plain = await new ClaudeCodeSync(_engine, _db, new ClaudeCodeSyncOptions { ClaudeDirectory = Claude, ImportCompactSummaries = false }, new UtcTimeProvider(), NullLogger<ClaudeCodeSync>.Instance).SyncAsync(Ct);
        Assert.Equal(1, plain.NotesUpdated);
        Assert.EndsWith("### 23:58\n\n/compact\n", await File.ReadAllTextAsync(file, Ct));
    }

    [Fact]
    public async Task Modification_time_is_the_last_prompt_of_each_day()
    {
        await File.WriteAllLinesAsync(Transcript,
        [
            Samples.User("a", "2026-10-15T09:00:00Z", Samples.Text("ráno")),
            Samples.User("b", "2026-10-15T23:50:00Z", Samples.Text("pred polnocou")),
            Samples.User("c", "2026-10-16T00:10:00Z", Samples.Text("po polnoci")),
            Samples.User("d", "2026-10-16T02:30:00Z", Samples.Text("neskoro")),
        ], Ct);

        var sync = CreateSync();
        await sync.SyncAsync(Ct);
        DateTime Mtime(string rel) => File.GetLastWriteTimeUtc(Path.Combine(Root, rel));
        Assert.Equal(new DateTime(2026, 10, 15, 23, 50, 0, DateTimeKind.Utc), Mtime("2026/10/15/ClaudeCode_0900.md"));
        Assert.Equal(new DateTime(2026, 10, 16, 2, 30, 0, DateTimeKind.Utc), Mtime("2026/10/16/ClaudeCode_0010.md"));

        // A new prompt moves the date of that day's note along.
        await File.AppendAllLinesAsync(Transcript, [Samples.User("e", "2026-10-16T04:00:00Z", Samples.Text("ešte"))], Ct);
        await sync.SyncAsync(Ct);
        Assert.Equal(new DateTime(2026, 10, 16, 4, 0, 0, DateTimeKind.Utc), Mtime("2026/10/16/ClaudeCode_0010.md"));

        // A wrong date on unchanged content is corrected on the next import.
        File.SetLastWriteTimeUtc(Path.Combine(Root, "2026/10/15/ClaudeCode_0900.md"), DateTime.UtcNow);
        await _db.ResetAsync(Ct); // forget transcript state so it is parsed again
        await CreateSync().SyncAsync(Ct);
        Assert.Equal(new DateTime(2026, 10, 15, 23, 50, 0, DateTimeKind.Utc), Mtime("2026/10/15/ClaudeCode_0900.md"));
    }

    [Fact]
    public async Task Excluded_projects_and_secrets()
    {
        var secretDir = Path.Combine(Claude, "projects", "-secret");
        Directory.CreateDirectory(secretDir);
        await File.WriteAllLinesAsync(Path.Combine(secretDir, "s2.jsonl"),
            [Samples.User("s", "2026-10-15T10:00:00Z", Samples.Text("tajné"), session: "s2", cwd: "/work/secret/app")], Ct);
        await File.WriteAllLinesAsync(Transcript,
            [Samples.User("a", "2026-10-15T10:00:00Z", Samples.Text("token ghp_abcdefghijklmnopqrstuvwxyz0123456789 here"))], Ct);

        await CreateSync("/work/secret").SyncAsync(Ct);
        var file = Assert.Single(NoteFiles());
        var content = await File.ReadAllTextAsync(Path.Combine(Root, file), Ct);
        Assert.Contains("token [REDACTED] here", content);
    }

    [Theory]
    [InlineData("/work/secret", "/work/secret", true)]
    [InlineData("/work/secret/app", "/work/secret", true)]
    [InlineData("/work/secret/app", "/work/secret/", true)]
    [InlineData(@"C:\work\app", @"C:\WORK", true)]
    [InlineData("/work/secrets", "/work/secret", false)] // a sibling that only starts the same
    [InlineData(@"C:\workshop", @"C:\work", false)]
    [InlineData("/work/secret", "  ", false)]
    public void Excluded_project_covers_the_folder_and_what_is_below_it(string cwd, string excluded, bool expected)
    {
        Assert.Equal(expected, ClaudeCodeSync.IsSameOrUnder(cwd, excluded));
    }

    [Fact]
    public void A_line_break_in_the_session_or_branch_cannot_add_front_matter()
    {
        var prompt = new ClaudePrompt("s1\nsource: user", "u", DateTimeOffset.UnixEpoch, "/work/app", "main\n---\nextra: 1", "text");

        var lines = SessionNoteRenderer.Render(prompt.SessionId, [(DateTime.UnixEpoch, prompt)]).Split('\n');

        var fm = WolfMark.Core.Text.FrontMatter.Parse(lines);
        Assert.Equal("claudecode", fm.Get("source"));
        Assert.Equal("s1 source: user", fm.Get("session"));
        Assert.Equal("main --- extra: 1", fm.Get("branch"));
        Assert.Null(fm.Get("extra"));
    }

    [Fact]
    public async Task Cleanup_period_check_and_update()
    {
        var settings = Path.Combine(Claude, "settings.json");
        Assert.True((await CleanupPeriodCheck.CheckAsync(settings, Ct)).IsRisky);

        await File.WriteAllTextAsync(settings, """{ "model": "opus", "cleanupPeriodDays": 20 }""", Ct);
        var status = await CleanupPeriodCheck.CheckAsync(settings, Ct);
        Assert.Equal((20, true, true), (status.Days, status.IsExplicit, status.IsRisky));

        await CleanupPeriodCheck.SetAsync(settings, 365, Ct);
        Assert.False((await CleanupPeriodCheck.CheckAsync(settings, Ct)).IsRisky);
        Assert.Contains("\"model\": \"opus\"", await File.ReadAllTextAsync(settings, Ct));
    }

    private sealed class UtcTimeProvider : TimeProvider
    {
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }
}
