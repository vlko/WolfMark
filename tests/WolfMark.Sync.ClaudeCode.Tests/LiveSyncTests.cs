using Microsoft.Extensions.Logging.Abstractions;
using WolfMark.Index.Database;
using WolfMark.Storage;
using WolfMark.Storage.Trash;

namespace WolfMark.Sync.ClaudeCode.Tests;

/// <summary>
/// M13-12: the newest transcripts are imported first, and between two passes over every transcript only the
/// sessions being worked in are looked at – the few changed lately, those a watcher named, and new ones (found by
/// their folder's time, without listing the rest).
/// </summary>
public sealed class LiveSyncTests : IAsyncLifetime
{
    private readonly string _base = Path.Combine(Path.GetTempPath(), "wolfmark-live-tests", Guid.NewGuid().ToString("N"));
    private IndexDatabase _db = null!;
    private DirectoryEngine _engine = null!;
    private ClaudeCodeSync _sync = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private string Root => Path.Combine(_base, "notes");

    private string Projects => Path.Combine(_base, ".claude", "projects");

    private string ProjectDir => Path.Combine(Projects, "-work-WolfMark");

    public async ValueTask InitializeAsync()
    {
        Directory.CreateDirectory(ProjectDir);
        _engine = new DirectoryEngine(Root, new FolderRecycleBin(Root), new NoteEventHub(), new SelfWriteRegistry(), NullLogger<DirectoryEngine>.Instance);
        _db = new IndexDatabase(Path.Combine(_base, "index.db"), NullLogger<IndexDatabase>.Instance);
        await _db.OpenAsync(Ct);
        _sync = new ClaudeCodeSync(
            _engine,
            _db,
            new ClaudeCodeSyncOptions { ClaudeDirectory = Path.Combine(_base, ".claude") },
            new UtcTime(),
            NullLogger<ClaudeCodeSync>.Instance);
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

    private static string Session(int n) => $"00000000-0000-4000-8000-{n:000000000000}";

    private string TranscriptOf(int n, string? folder = null) => Path.Combine(folder ?? ProjectDir, Session(n) + ".jsonl");

    private static string Prompt(int session, int minute, string text) =>
        Samples.User($"u{session}-{minute}", $"2026-10-15T12:{minute:00}:00.000Z", Samples.Text(text), session: Session(session));

    /// <summary>Writes a transcript last changed <paramref name="ago"/> before now.</summary>
    private async Task<string> WriteAsync(int session, TimeSpan ago, string? folder = null, int minute = 3)
    {
        var path = TranscriptOf(session, folder);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllLinesAsync(path, [Prompt(session, minute, $"prvý prompt sedenia {session}")], Ct);
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow - ago);
        return path;
    }

    private Task AppendAsync(string path, int session, string text) => File.AppendAllLinesAsync(path, [Prompt(session, 40, text)], Ct);

    private string AllNotes() =>
        string.Join("\n", Directory.GetFiles(Root, "*.md", SearchOption.AllDirectories).Order().Select(File.ReadAllText));

    private string[] NoteFiles() =>
        [.. Directory.GetFiles(Root, "*.md", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(Root, f).Replace('\\', '/')).Order()];

    [Fact]
    public async Task The_whole_pass_takes_the_newest_transcript_first()
    {
        // Two sessions started in the same minute want the same note name: the one imported first gets it.
        await WriteAsync(1, TimeSpan.FromDays(40));
        await WriteAsync(2, TimeSpan.FromMinutes(1));

        var first = await _sync.SyncAsync(Ct);

        Assert.Equal(2, first.NotesCreated);
        Assert.False(first.Live);
        Assert.Contains("session: " + Session(2), await File.ReadAllTextAsync(Path.Combine(Root, "2026", "10", "15", "ClaudeCode_1203.md"), Ct));

        // The same again, also from another instance that knows nothing: nothing moves.
        var files = NoteFiles();
        var again = await _sync.SyncAsync(Ct);
        Assert.Equal((0, 0, 0), (again.FilesParsed, again.NotesCreated, again.NotesUpdated));
        Assert.Equal(files, NoteFiles());
    }

    [Fact]
    public async Task A_session_being_worked_in_is_followed_between_two_passes()
    {
        var path = await WriteAsync(1, TimeSpan.FromMinutes(2));
        await _sync.SyncAsync(Ct);

        var quiet = await _sync.SyncLiveAsync(Ct);
        Assert.Equal(0, quiet.FilesParsed);
        Assert.True(quiet.Live);

        await AppendAsync(path, 1, "druhý prompt");
        var live = await _sync.SyncLiveAsync(Ct);

        Assert.Equal((1, 0, 1), (live.FilesParsed, live.NotesCreated, live.NotesUpdated));
        Assert.True(live.Live);
        Assert.Contains("druhý prompt", AllNotes());
    }

    [Fact]
    public async Task An_old_session_taken_up_again_waits_for_the_whole_pass_or_for_a_watcher()
    {
        var path = await WriteAsync(1, TimeSpan.FromDays(3));
        var other = await WriteAsync(2, TimeSpan.FromDays(4));
        await _sync.SyncAsync(Ct);

        // Writing into an existing file does not change its folder: nobody looks at it between two passes…
        await AppendAsync(path, 1, "pokračovanie po troch dňoch");
        await AppendAsync(other, 2, "aj tu");
        Assert.Equal(0, (await _sync.SyncLiveAsync(Ct)).FilesParsed);

        // …unless a watcher saw the write…
        _sync.Touch(path);
        Assert.Equal(1, (await _sync.SyncLiveAsync(Ct)).FilesParsed);
        Assert.Contains("pokračovanie po troch dňoch", AllNotes());
        Assert.DoesNotContain("aj tu", AllNotes());

        // …and from then on it is one of the sessions being worked in.
        await AppendAsync(path, 1, "a ešte raz");
        Assert.Equal(1, (await _sync.SyncLiveAsync(Ct)).FilesParsed);

        // The whole pass finds the other one.
        Assert.Equal(1, (await _sync.SyncAsync(Ct)).FilesParsed);
        Assert.Contains("aj tu", AllNotes());
    }

    [Fact]
    public async Task A_new_session_is_found_by_its_folder_also_in_a_new_project()
    {
        await WriteAsync(1, TimeSpan.FromDays(3));
        await _sync.SyncAsync(Ct);

        await WriteAsync(2, TimeSpan.Zero, minute: 10);
        var known = await _sync.SyncLiveAsync(Ct);
        Assert.Equal((1, 1), (known.FilesParsed, known.NotesCreated));

        await WriteAsync(3, TimeSpan.Zero, Path.Combine(Projects, "-work-billing"), minute: 20);
        var fresh = await _sync.SyncLiveAsync(Ct);
        Assert.Equal((1, 1), (fresh.FilesParsed, fresh.NotesCreated));
        Assert.Contains("prvý prompt sedenia 3", AllNotes());

        Assert.Equal(0, (await _sync.SyncLiveAsync(Ct)).FilesParsed); // the folders are as they were seen
    }

    [Fact]
    public async Task Only_the_few_newest_of_the_sessions_changed_lately_are_followed()
    {
        var paths = new List<string>();
        for (var n = 1; n <= ClaudeCodeSync.LiveFiles + 2; n++)
        {
            paths.Add(await WriteAsync(n, TimeSpan.FromMinutes(n), minute: n));
        }

        await _sync.SyncAsync(Ct);
        for (var n = 1; n <= paths.Count; n++)
        {
            await AppendAsync(paths[n - 1], n, $"ďalší prompt {n}");
        }

        Assert.Equal(ClaudeCodeSync.LiveFiles, (await _sync.SyncLiveAsync(Ct)).FilesParsed);
        var notes = AllNotes();
        Assert.Contains("ďalší prompt 1", notes);
        Assert.DoesNotContain($"ďalší prompt {paths.Count}", notes); // the oldest of them: the whole pass
        Assert.Equal(2, (await _sync.SyncAsync(Ct)).FilesParsed);
    }

    [Fact]
    public async Task A_session_quiet_for_long_is_no_longer_followed()
    {
        var path = await WriteAsync(1, ClaudeCodeSync.LiveWindow + TimeSpan.FromMinutes(5));
        await _sync.SyncAsync(Ct);

        await AppendAsync(path, 1, "po dlhej prestávke");

        Assert.Equal(0, (await _sync.SyncLiveAsync(Ct)).FilesParsed);
    }

    [Fact]
    public async Task Without_a_whole_pass_before_it_the_look_is_a_whole_pass()
    {
        await WriteAsync(1, TimeSpan.FromDays(40));

        var result = await _sync.SyncLiveAsync(Ct);

        Assert.Equal(1, result.NotesCreated);
        Assert.False(result.Live);
    }

    private sealed class UtcTime : TimeProvider
    {
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }
}
