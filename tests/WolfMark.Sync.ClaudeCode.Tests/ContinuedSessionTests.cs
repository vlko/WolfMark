using Microsoft.Extensions.Logging.Abstractions;
using WolfMark.Core.Notes;
using WolfMark.Index.Database;
using WolfMark.Storage;
using WolfMark.Storage.Trash;

namespace WolfMark.Sync.ClaudeCode.Tests;

/// <summary>
/// M13-13: when Claude Code carries a session on in a new transcript, the new file takes the whole history along
/// under a new session id. Each transcript is a session to the import – the history must not be imported again.
/// </summary>
public sealed class ContinuedSessionTests : IAsyncLifetime
{
    private const string Older = "aaaaaaaa-0000-4000-8000-000000000001";
    private const string Newer = "bbbbbbbb-0000-4000-8000-000000000002";

    private readonly string _base = Path.Combine(Path.GetTempPath(), "wolfmark-continued-tests", Guid.NewGuid().ToString("N"));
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

    private ClaudeCodeSync Sync(string unfinished = "unfinished") => new(
        _engine, _db, new ClaudeCodeSyncOptions { ClaudeDirectory = Claude, Labels = new TurnLabels("interrupted", unfinished) }, new UtcTimeProvider(), NullLogger<ClaudeCodeSync>.Instance);

    /// <summary>A finished turn: the prompt, Claude's answer, the turn's end.</summary>
    private static string[] Turn(string session, string uuid, string time, string text) =>
    [
        Samples.User(uuid, $"2026-11-22T{time}:00.000Z", Samples.Text(text), session: session),
        Samples.Assistant("a-" + uuid, $"2026-11-22T{time}:30.000Z", "end_turn", session: session),
        Samples.TurnDuration($"2026-11-22T{time}:31.000Z", 31_000, session),
    ];

    /// <summary>A turn the transcript stops in: the prompt and work, no end.</summary>
    private static string[] OpenTurn(string session, string uuid, string time, string text) =>
    [
        Samples.User(uuid, $"2026-11-22T{time}:00.000Z", Samples.Text(text), session: session),
        Samples.Assistant("a-" + uuid, $"2026-11-22T{time}:20.000Z", "tool_use", session: session),
    ];

    private void Write(string session, DateTime lastWrite, params string[][] turns)
    {
        var path = Path.Combine(ProjectDir, session + ".jsonl");
        File.WriteAllLines(path, turns.SelectMany(t => t));
        File.SetLastWriteTimeUtc(path, lastWrite);
    }

    /// <summary>The notes' times are UTC here, whatever the machine's zone.</summary>
    private sealed class UtcTimeProvider : TimeProvider
    {
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }

    private static readonly DateTime Evening = new(2026, 11, 22, 21, 0, 0, DateTimeKind.Utc);

    /// <summary>Every session note of the day: its session and the prompts in it (time and first line).</summary>
    private async Task<Dictionary<string, string[]>> NotesAsync()
    {
        var notes = new Dictionary<string, string[]>();
        await foreach (var file in _engine.EnumerateDirectoryAsync("2026/11/22", recursive: false, Ct))
        {
            var lines = (await _engine.ReadAsync(file.Path, Ct)).Split('\n');
            var session = WolfMark.Core.Text.FrontMatter.Parse(lines).Get("session")!;
            notes[session] = [.. SessionNoteTurns.Parse(lines).Turns.Select(t => $"{t.Start / 60:00}:{t.Start % 60:00} {lines[t.PromptLine]} [{t.Completeness}]")];
        }

        return notes;
    }

    private string[] Trashed() =>
        Directory.Exists(Path.Combine(Root, ".wolfmark", "trash"))
            ? [.. Directory.EnumerateFiles(Path.Combine(Root, ".wolfmark", "trash"), "*.md", SearchOption.AllDirectories).Select(Path.GetFileName)!]
            : [];

    [Fact]
    public async Task A_session_carried_on_in_a_new_transcript_adds_only_what_is_new()
    {
        Write(Older, Evening, Turn(Older, "u1", "20:00", "Prvý."), Turn(Older, "u2", "20:10", "Druhý."));
        await Sync().SyncAsync(Ct);

        // Claude Code carries on in a new file: the history under the new session id, then a new prompt.
        Write(Newer, Evening.AddHours(1), Turn(Newer, "u1", "20:00", "Prvý."), Turn(Newer, "u2", "20:10", "Druhý."), Turn(Newer, "u3", "21:30", "Tretí."));
        var result = await Sync().SyncAsync(Ct);

        var notes = await NotesAsync();
        Assert.Equal(["20:00 Prvý. [3]", "20:10 Druhý. [3]"], notes[Older]);
        Assert.Equal(["21:30 Tretí. [3]"], notes[Newer]);
        Assert.Equal((1, 0), (result.NotesCreated, result.NotesUpdated));
        Assert.Empty(Trashed());

        // Again, and after the index is lost: nothing changes – the notes themselves tell what is imported.
        var again = await Sync().SyncAsync(Ct);
        Assert.Equal((0, 0), (again.NotesCreated, again.NotesUpdated));
        await _db.DisposeAsync();
        File.Delete(Path.Combine(_base, "index.db"));
        await OpenDbAsync();
        var rebuilt = await Sync().SyncAsync(Ct);
        Assert.Equal((0, 0), (rebuilt.NotesCreated, rebuilt.NotesUpdated));
        Assert.Equal(notes.Keys.Order(), (await NotesAsync()).Keys.Order());
    }

    [Fact]
    public async Task Both_transcripts_there_from_the_start_give_each_prompt_once()
    {
        Write(Older, Evening, Turn(Older, "u1", "20:00", "Prvý."), Turn(Older, "u2", "20:10", "Druhý."));
        Write(Newer, Evening.AddHours(1), Turn(Newer, "u1", "20:00", "Prvý."), Turn(Newer, "u2", "20:10", "Druhý."), Turn(Newer, "u3", "21:30", "Tretí."));

        await Sync().SyncAsync(Ct);

        var all = (await NotesAsync()).Values.SelectMany(p => p).Order().ToArray();
        Assert.Equal(["20:00 Prvý. [3]", "20:10 Druhý. [3]", "21:30 Tretí. [3]"], all);
    }

    [Fact]
    public async Task The_turn_the_older_transcript_stops_in_moves_to_the_one_that_finished_it()
    {
        Write(Older, Evening, Turn(Older, "u1", "20:00", "Prvý."), OpenTurn(Older, "u2", "20:10", "Druhý."));
        await Sync().SyncAsync(Ct);
        Assert.Equal(["20:00 Prvý. [3]", "20:10 Druhý. [1]"], (await NotesAsync())[Older]); // stopped in: a turn with no end

        Write(Newer, Evening.AddHours(1), Turn(Newer, "u1", "20:00", "Prvý."), Turn(Newer, "u2", "20:10", "Druhý."));
        await Sync().SyncAsync(Ct);

        var notes = await NotesAsync();
        Assert.Equal(["20:00 Prvý. [3]"], notes[Older]);       // made again without the turn it knew less of
        Assert.Equal(["20:10 Druhý. [3]"], notes[Newer]);      // told by the transcript that finished it
    }

    [Fact]
    public async Task Notes_that_already_hold_everything_twice_are_put_right_and_the_empty_one_goes_to_the_trash()
    {
        // As an earlier version left it: each transcript's note with the whole history.
        Write(Older, Evening, Turn(Older, "u1", "20:00", "Prvý."), Turn(Older, "u2", "20:10", "Druhý."));
        Write(Newer, Evening.AddHours(1), Turn(Newer, "u1", "20:00", "Prvý."), Turn(Newer, "u2", "20:10", "Druhý."));
        await Sync().SyncAsync(Ct);
        var only = Assert.Single(await NotesAsync()); // (this version imports each prompt once …)
        var copy = await _engine.CreateAsync(new DateTime(2026, 11, 22, 20, 0, 5), "ClaudeCode",
            (await File.ReadAllTextAsync(Directory.GetFiles(Path.Combine(Root, "2026", "11", "22"), "*.md").Single(), Ct)).Replace(only.Key, only.Key == Older ? Newer : Older),
            Evening, Ct); // (… so the second note is written by hand.)
        Assert.Equal(2, (await NotesAsync()).Count);

        // The notes' form changed (other labels): every transcript is read again.
        var result = await Sync(unfinished: "nedokončené").SyncAsync(Ct);

        var notes = await NotesAsync();
        Assert.Equal(["20:00 Prvý. [3]", "20:10 Druhý. [3]"], Assert.Single(notes).Value);
        Assert.Single(Trashed()); // not deleted: it can be brought back
        Assert.True(result.NotesUpdated >= 1);
        Assert.NotNull(copy);
    }

    [Fact]
    public async Task A_compaction_carried_along_is_imported_once_too()
    {
        // /compact has no turn of its own; the note holds the summary as a quote under it.
        string[] Compact(string session) =>
        [
            Samples.Command("c1", "2026-11-22T20:00:00.000Z", "compact").Replace(Samples.Session, session),
            Samples.CompactBoundary("2026-11-22T20:00:40.000Z").Replace(Samples.Session, session),
            Samples.CompactSummary("2026-11-22T20:00:41.000Z", "1. Primary Request:\n   - Build it.").Replace(Samples.Session, session),
        ];
        Write(Older, Evening, Compact(Older));
        await Sync().SyncAsync(Ct);
        Write(Newer, Evening.AddHours(1), Compact(Newer), Turn(Newer, "u2", "21:30", "Ďalej."));

        await Sync().SyncAsync(Ct);

        var notes = await NotesAsync();
        Assert.Equal(2, notes.Count);
        Assert.Single(notes.Values, prompts => prompts.Any(p => p.StartsWith("20:00 /compact", StringComparison.Ordinal)));
        Assert.Contains(notes.Values, prompts => prompts.SequenceEqual(["21:30 Ďalej. [3]"]));
    }

    [Fact]
    public async Task The_same_words_at_another_minute_or_in_a_session_of_its_own_are_another_prompt()
    {
        Write(Older, Evening, Turn(Older, "u1", "20:00", "Pokračuj."));
        Write(Newer, Evening.AddHours(1), Turn(Newer, "x1", "20:05", "Pokračuj."));

        await Sync().SyncAsync(Ct);

        var notes = await NotesAsync();
        Assert.Equal(["20:00 Pokračuj. [3]"], notes[Older]);
        Assert.Equal(["20:05 Pokračuj. [3]"], notes[Newer]);
    }
}
