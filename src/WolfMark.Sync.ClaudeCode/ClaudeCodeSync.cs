using System.Globalization;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using WolfMark.Core.Notes;
using WolfMark.Core.Tags;
using WolfMark.Core.Text;
using WolfMark.Index.Database;
using WolfMark.Storage;

namespace WolfMark.Sync.ClaudeCode;

public sealed class ClaudeCodeSyncOptions
{
    /// <summary>The <c>.claude</c> directory.</summary>
    public required string ClaudeDirectory { get; init; }

    public IReadOnlyList<string> ExcludedProjects { get; init; } = [];

    public bool RedactSecrets { get; init; } = true;

    /// <summary>Claude's final answer under each finished turn (M13-03).</summary>
    public bool ImportAnswers { get; init; } = true;

    /// <summary>The summary of a compaction under the prompt it happened at (M13-04).</summary>
    public bool ImportCompactSummaries { get; init; } = true;

    /// <summary>The words written into the notes (interrupted, unfinished) – in the app's language.</summary>
    public TurnLabels Labels { get; init; } = TurnLabels.Default;
}

/// <param name="NotUnderstood">
/// Transcripts the parser does not understand (M13-07) – all of them that are still there, not only those read in
/// this run: an unchanged transcript is not read again, and the app must go on saying so.
/// </param>
/// <param name="NotUnderstoodVersion">The Claude Code version that wrote the newest of them.</param>
public sealed record SyncResult(int FilesParsed, int NotesCreated, int NotesUpdated, int PromptsSeen, int NotUnderstood = 0, string? NotUnderstoodVersion = null)
{
    /// <summary>A look at the sessions being worked in (<see cref="ClaudeCodeSync.SyncLiveAsync"/>), not a pass over every transcript.</summary>
    public bool Live { get; init; }
}

/// <summary>
/// Imports human prompts from Claude Code transcripts as <c>ClaudeCode_HHmm.md</c> notes – one per
/// session and day (SPEC §4.7). Idempotent: unchanged transcripts are skipped by (size, mtime); notes
/// are regenerated deterministically and only written when their content differs. If the index is
/// lost, existing notes are found again via the <c>session:</c> front matter in the day directory.
/// When the notes' form changes (<see cref="RenderVersion"/>, the labels), unchanged transcripts are read once more
/// and their notes rewritten – only those that still exist: a note the user removed is not brought back.
/// <para>
/// A prompt is imported once (M13-13). When Claude Code carries a session on in a new transcript, the new file
/// takes the whole history along under a new session id; each transcript is a session here, so the history would be
/// imported again. What tells is the notes themselves, not the index: a prompt that another session's note of that
/// day already has – the same minute, the same text – is left out, unless this transcript knows more of its turn
/// (the older one often stops in the middle of a turn the newer one finished); then it is kept here and the other
/// session's note is made again without it. A note left without a single prompt goes to the trash.
/// </para>
/// </summary>
public sealed partial class ClaudeCodeSync
{
    /// <summary>Raised whenever the same transcript should give a different note than before (2: the turn's line, M13-01;
    /// 3: prompts sent during the work, M13-09, and the warning of a transcript not understood, M13-07;
    /// 4: the trace of the tool calls, M13-02, and the final answer, M13-03;
    /// 5: the counts in the turn's first line, trace and answer in one quote;
    /// 6: the summary of a compaction, M13-04, and a slash command written twice imported once;
    /// 7: a prompt that another session's note of the day already has is not imported again, M13-13).</summary>
    private const string RenderVersion = "7";

    private const string RenderStampKey = "claude_sync_render";

    private readonly DirectoryEngine _engine;
    private readonly IndexDatabase _db;
    private readonly ClaudeCodeSyncOptions _options;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private bool _tablesReady;

    // What the look between two whole passes goes by (M13-12); kept in memory, read and written under the gate.
    private Dictionary<string, long>? _folderTimes; // null: no whole pass yet
    private List<string> _live = [];
    private HashSet<string> _present = new(StringComparer.OrdinalIgnoreCase);
    private readonly System.Collections.Concurrent.ConcurrentQueue<string> _touched = new();

    /// <summary>How many of the transcripts changed lately are looked at between two whole passes.</summary>
    internal const int LiveFiles = 5;

    /// <summary>A transcript not written to for this long is no longer looked at between two whole passes.</summary>
    internal static readonly TimeSpan LiveWindow = TimeSpan.FromMinutes(30);

    public ClaudeCodeSync(DirectoryEngine engine, IndexDatabase db, ClaudeCodeSyncOptions options, TimeProvider time, ILogger<ClaudeCodeSync> logger)
    {
        _engine = engine;
        _db = db;
        _options = options;
        _time = time;
        _logger = logger;
        _db.Reset += (_, _) =>
        {
            _tablesReady = false;
            _folderTimes = null; // the file states are gone with the index: a whole pass first
        };
    }

    public string ProjectsDirectory => Path.Combine(_options.ClaudeDirectory, "projects");

    public string SettingsPath => Path.Combine(_options.ClaudeDirectory, "settings.json");

    public async Task<SyncResult> SyncAsync(CancellationToken ct)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            return await SyncCoreAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<SyncResult> SyncCoreAsync(CancellationToken ct)
    {
        if (!Directory.Exists(ProjectsDirectory))
        {
            _folderTimes = null;
            return new SyncResult(0, 0, 0, 0);
        }

        await EnsureTablesAsync(ct).ConfigureAwait(false);
        var known = await _db.ReadAsync(LoadFileState, ct).ConfigureAwait(false);
        var stamp = RenderVersion + (_options.ImportAnswers ? "|answers" : "|no answers") + (_options.ImportCompactSummaries ? "|summaries|" : "|no summaries|") + _options.Labels.Stamp;
        var rerender = await _db.ReadAsync(LoadRenderStamp, ct).ConfigureAwait(false) != stamp;

        // The folders' times are taken before their files are listed: a session that appears meanwhile changes its
        // folder's time after this, and the next look between two passes sees it.
        var folderTimes = FolderTimes();

        // Newest first: after an update that rewrites every note, or on the first import, the session being worked
        // in is done before last year's.
        var transcripts = Directory.EnumerateFiles(ProjectsDirectory, "*.jsonl", new EnumerationOptions { RecurseSubdirectories = false, IgnoreInaccessible = true })
            .Concat(Directory.EnumerateDirectories(ProjectsDirectory).SelectMany(d => Directory.EnumerateFiles(d, "*.jsonl")))
            .Select(p => new FileInfo(p))
            .OrderByDescending(f => f.LastWriteTimeUtc)
            .ToList();

        var counts = new Counts();
        foreach (var file in transcripts)
        {
            ct.ThrowIfCancellationRequested();
            await ImportAsync(file, known, rerender, counts, ct).ConfigureAwait(false);
        }

        if (rerender)
        {
            await _db.WriteAsync(c => SaveRenderStamp(c, stamp), ct).ConfigureAwait(false);
        }

        _present = transcripts.Select(f => f.FullName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        _folderTimes = folderTimes;
        KeepLive(transcripts);
        var notUnderstood = await _db.WriteAsync(c => ProblemsOf(c, _present), ct).ConfigureAwait(false);
        LogSynced(counts.Parsed, counts.Created, counts.Updated);
        return new SyncResult(counts.Parsed, counts.Created, counts.Updated, counts.Prompts, notUnderstood.Count, notUnderstood.Version);
    }

    /// <summary>
    /// A look at the sessions being worked in, between two whole passes (M13-12): only the transcripts that changed
    /// lately (<see cref="LiveFiles"/> of them, within <see cref="LiveWindow"/>), those a watcher named
    /// (<see cref="Touch"/>), and the folders in which a file appeared – a new session. Nothing else is listed or
    /// read; what this misses (an old session taken up again without a watcher), the next whole pass finds.
    /// </summary>
    public async Task<SyncResult> SyncLiveAsync(CancellationToken ct)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_folderTimes is not { } folderTimes || !Directory.Exists(ProjectsDirectory))
            {
                return await SyncCoreAsync(ct).ConfigureAwait(false); // no whole pass yet: nothing to go by
            }

            var candidates = new HashSet<string>(_live, StringComparer.OrdinalIgnoreCase);
            while (_touched.TryDequeue(out var touched))
            {
                candidates.Add(touched);
            }

            foreach (var (folder, time) in FolderTimes())
            {
                if (!folderTimes.TryGetValue(folder, out var before) || before != time)
                {
                    folderTimes[folder] = time;
                    candidates.UnionWith(Directory.EnumerateFiles(folder, "*.jsonl"));
                }
            }

            var files = candidates.Select(p => new FileInfo(p)).Where(f => f.Exists).OrderByDescending(f => f.LastWriteTimeUtc).ToList();
            var known = files.Count == 0 ? [] : await _db.ReadAsync(LoadFileState, ct).ConfigureAwait(false);
            var counts = new Counts();
            foreach (var file in files)
            {
                ct.ThrowIfCancellationRequested();
                await ImportAsync(file, known, rerender: false, counts, ct).ConfigureAwait(false);
                _present.Add(file.FullName);
            }

            KeepLive(files);
            if (counts.Parsed == 0)
            {
                return new SyncResult(0, 0, 0, 0) { Live = true };
            }

            var notUnderstood = await _db.WriteAsync(c => ProblemsOf(c, _present), ct).ConfigureAwait(false);
            LogSynced(counts.Parsed, counts.Created, counts.Updated);
            return new SyncResult(counts.Parsed, counts.Created, counts.Updated, counts.Prompts, notUnderstood.Count, notUnderstood.Version) { Live = true };
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>A transcript somebody saw change (the folder watcher): the next <see cref="SyncLiveAsync"/> looks at it.</summary>
    public void Touch(string transcriptPath)
    {
        if (_touched.Count < 256) // nobody is looking: the whole pass will
        {
            _touched.Enqueue(transcriptPath);
        }
    }

    /// <summary>The transcripts looked at between two whole passes: the newest of those changed lately.</summary>
    private void KeepLive(IEnumerable<FileInfo> newestFirst)
    {
        var since = _time.GetUtcNow().UtcDateTime - LiveWindow;
        _live = [.. newestFirst.Where(f => f.LastWriteTimeUtc >= since).Take(LiveFiles).Select(f => f.FullName)];
    }

    /// <summary>
    /// When each folder of transcripts last got or lost a file. A session is a file of its own, so a new one shows
    /// here without listing a single transcript; writing into an existing file does not change its folder's time.
    /// </summary>
    private Dictionary<string, long> FolderTimes()
    {
        var times = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        try
        {
            times[ProjectsDirectory] = Directory.GetLastWriteTimeUtc(ProjectsDirectory).Ticks;
            foreach (var folder in Directory.EnumerateDirectories(ProjectsDirectory))
            {
                times[folder] = Directory.GetLastWriteTimeUtc(folder).Ticks;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Away for the moment: the next look, or the whole pass, tells.
        }

        return times;
    }

    private sealed class Counts
    {
        public int Parsed { get; set; }

        public int Created { get; set; }

        public int Updated { get; set; }

        public int Prompts { get; set; }
    }

    /// <summary>One transcript: read when it changed (or when every note is being rewritten), its notes written.</summary>
    /// <param name="again">
    /// Sessions whose notes hold a prompt this transcript knows more of: their transcripts are read once more, so that
    /// their notes lose it. Null while that is being done – it goes no further.
    /// </param>
    private async Task ImportAsync(FileInfo file, Dictionary<string, (long Size, long Mtime)> known, bool rerender, Counts counts, CancellationToken ct, HashSet<string>? again = null, bool cascade = true)
    {
        again ??= new HashSet<string>(StringComparer.Ordinal);
        var key = file.FullName;
        var unchanged = known.TryGetValue(key, out var state) && state.Size == file.Length && state.Mtime == file.LastWriteTimeUtc.Ticks;
        if (unchanged && !rerender)
        {
            return;
        }

        var sessionPrompts = new List<ClaudePrompt>();
        var health = new TranscriptHealth();
        try
        {
            await using var stream = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            await foreach (var prompt in TranscriptParser.ReadAsync(stream, health, ct).ConfigureAwait(false))
            {
                if (!IsExcluded(prompt.Cwd))
                {
                    sessionPrompts.Add(_options.RedactSecrets ? SecretRedactor.Redact(prompt) : prompt);
                }
            }
        }
        catch (IOException ex)
        {
            LogReadFailed(ex, file.FullName);
            return;
        }

        counts.Parsed++;
        counts.Prompts += sessionPrompts.Count;
        var problems = health.Problems;
        if (problems.Count > 0)
        {
            LogNotUnderstood(file.FullName, health.Version ?? "?", string.Join(", ", problems));
        }

        // Remembered with the transcript: it is not read again until it changes, and a transcript without a single
        // prompt leaves no note that could carry the warning.
        var problemVersion = problems.Count > 0 ? health.Version ?? string.Empty : null;
        await _db.WriteAsync(c => SaveProblem(c, key, problemVersion), ct).ConfigureAwait(false);

        var tz = _time.LocalTimeZone;
        var groups = sessionPrompts
            .DistinctBy(p => p.Uuid.Length > 0 ? p.Uuid : p.Timestamp.ToString("O", CultureInfo.InvariantCulture) + p.Text)
            .OrderBy(p => p.Timestamp)
            .Select(p => (Local: TimeZoneInfo.ConvertTime(p.Timestamp, tz).DateTime, Prompt: p))
            .GroupBy(p => (p.Prompt.SessionId, Day: DateOnly.FromDateTime(p.Local)));

        var behind = new HashSet<string>(StringComparer.Ordinal);
        foreach (var group in groups)
        {
            var items = await WithoutPromptsOfOtherNotesAsync(group.Key.SessionId, group.Key.Day, group.ToList(), behind, ct).ConfigureAwait(false);
            if (items.Count == 0)
            {
                // Every prompt of that day is in another session's note: this one would say nothing of its own.
                if (await RemoveSessionNoteAsync(group.Key.SessionId, group.Key.Day, ct).ConfigureAwait(false))
                {
                    counts.Updated++;
                }

                continue;
            }

            var content = SessionNoteRenderer.Render(group.Key.SessionId, items, tz, _options.Labels, problems, health.Version, _options.ImportAnswers, _options.ImportCompactSummaries);
            // The note's modification time is its last prompt, not the time the sync ran.
            var lastPromptUtc = items[^1].Prompt.Timestamp.UtcDateTime;
            var result = await WriteSessionNoteAsync(group.Key.SessionId, group.Key.Day, items[0].Local, lastPromptUtc, content, createMissing: !unchanged, ct).ConfigureAwait(false);
            if (result == WriteResult.Created)
            {
                counts.Created++;
            }
            else if (result == WriteResult.Updated)
            {
                counts.Updated++;
            }
        }

        await _db.WriteAsync(c => SaveFileState(c, key, file.Length, file.LastWriteTimeUtc.Ticks), ct).ConfigureAwait(false);

        // Notes of other sessions that hold a prompt of which this transcript knows more: made again without it.
        // (Only where the session's transcript is still there – a transcript is named by its session.)
        if (cascade)
        {
            foreach (var session in behind)
            {
                if (again.Add(session) && FindTranscript(session) is { } other && !string.Equals(other.FullName, file.FullName, StringComparison.OrdinalIgnoreCase))
                {
                    await ImportAsync(other, known, rerender: true, counts, ct, again, cascade: false).ConfigureAwait(false);
                }
            }
        }
    }

    private FileInfo? FindTranscript(string sessionId)
    {
        try
        {
            var name = sessionId + ".jsonl";
            return Directory.EnumerateDirectories(ProjectsDirectory)
                .Select(d => new FileInfo(Path.Combine(d, name)))
                .Append(new FileInfo(Path.Combine(ProjectsDirectory, name)))
                .FirstOrDefault(f => f.Exists);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>
    /// The prompts of a session's day that are this session's to tell: without those another session's note of the
    /// day already has (the same minute, the same text) knowing as much of the turn or more.
    /// <paramref name="behind"/> gets the sessions whose note has such a prompt but knows less of it.
    /// </summary>
    private async Task<List<(DateTime Local, ClaudePrompt Prompt)>> WithoutPromptsOfOtherNotesAsync(string sessionId, DateOnly day, List<(DateTime Local, ClaudePrompt Prompt)> items, HashSet<string> behind, CancellationToken ct)
    {
        var others = await OtherSessionNotesAsync(day, sessionId, ct).ConfigureAwait(false);
        if (others.Count == 0)
        {
            return items;
        }

        var kept = new List<(DateTime Local, ClaudePrompt Prompt)>(items.Count);
        foreach (var item in items)
        {
            var key = PromptKey((item.Local.Hour * 60) + item.Local.Minute, item.Prompt.Text);
            var mine = item.Prompt.Turn?.Outcome switch
            {
                null => 0,
                TurnOutcome.Open => 1,
                TurnOutcome.Unfinished => 2,
                _ => 3,
            };
            var told = false;
            foreach (var (session, prompts) in others)
            {
                if (!prompts.TryGetValue(key, out var theirs))
                {
                    continue;
                }

                if (theirs >= mine)
                {
                    told = true;
                }
                else
                {
                    behind.Add(session);
                }
            }

            if (!told)
            {
                kept.Add(item);
            }
        }

        return kept;
    }

    /// <summary>What a prompt is known by across notes: the minute it was written at and its text as a note holds it.</summary>
    private static string PromptKey(int minute, string text) =>
        minute.ToString(CultureInfo.InvariantCulture) + "\n" + text.Replace("\r\n", "\n", StringComparison.Ordinal).Trim();

    /// <summary>
    /// The prompts in the other sessions' notes of a day, read from the notes themselves (the files are the truth:
    /// this works after the index is lost, and for notes whose transcript Claude Code has removed): for each note
    /// its session and, by <see cref="PromptKey"/>, how much it knows of each turn.
    /// </summary>
    private async Task<List<(string Session, Dictionary<string, int> Prompts)>> OtherSessionNotesAsync(DateOnly day, string sessionId, CancellationToken ct)
    {
        var result = new List<(string, Dictionary<string, int>)>();
        await foreach (var file in _engine.EnumerateDirectoryAsync(NotePath.FormatDirectory(day), recursive: false, ct).ConfigureAwait(false))
        {
            if (file.Path.Tag is not { } tag || !TagName.Comparer.Equals(tag, TagName.ClaudeCode) || file.IsCloudPlaceholder)
            {
                continue;
            }

            string text;
            try
            {
                text = await _engine.ReadAsync(file.Path, ct).ConfigureAwait(false);
            }
            catch (IOException)
            {
                continue; // gone or locked meanwhile: nothing to go by
            }

            var lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
            var session = FrontMatter.Parse(lines).Get("session");
            if (string.IsNullOrEmpty(session) || string.Equals(session, sessionId, StringComparison.Ordinal))
            {
                continue;
            }

            var prompts = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var turn in SessionNoteTurns.Parse(lines).Turns)
            {
                var count = turn.PromptCount;
                if (turn.QuoteLine < 0)
                {
                    // A prompt nothing followed has no turn's line to end it: what the note has under it – the quote
                    // of a compaction (/compact) – reads as part of it. The prompt ends before that quote.
                    for (var i = 1; i < turn.PromptCount; i++)
                    {
                        if (lines[turn.PromptLine + i].StartsWith('>') && string.IsNullOrWhiteSpace(lines[turn.PromptLine + i - 1]))
                        {
                            count = i - 1;
                            break;
                        }
                    }
                }

                var key = PromptKey(turn.Start, string.Join('\n', lines.Skip(turn.PromptLine).Take(count)));
                prompts[key] = Math.Max(turn.Completeness, prompts.GetValueOrDefault(key));
            }

            if (prompts.Count > 0)
            {
                result.Add((session, prompts));
            }
        }

        return result;
    }

    /// <summary>
    /// The session's note of a day has nothing of its own left to say: to the trash (never deleted – it can be
    /// brought back from Settings → Trash). False when there was no such note.
    /// </summary>
    private async Task<bool> RemoveSessionNoteAsync(string sessionId, DateOnly day, CancellationToken ct)
    {
        var dayText = day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var mapped = await _db.ReadAsync(c => LoadNoteMapping(c, sessionId, dayText), ct).ConfigureAwait(false);
        NotePath? existing = null;
        if (mapped is not null && NotePath.TryParse(mapped, out var mappedPath) && File.Exists(_engine.GetFullPath(mappedPath)))
        {
            existing = mappedPath;
        }

        existing ??= await FindBySessionAsync(day, sessionId, ct).ConfigureAwait(false);
        if (existing is null)
        {
            return false;
        }

        await _engine.DeleteAsync(existing, ct).ConfigureAwait(false);
        LogDuplicateRemoved(existing.RelativePath);
        return true;
    }

    private bool IsExcluded(string? cwd) => cwd is not null && _options.ExcludedProjects.Any(p => IsSameOrUnder(cwd, p));

    /// <summary>The folder itself or anything below it – not a sibling that merely starts the same (work, workshop).</summary>
    internal static bool IsSameOrUnder(string path, string folder)
    {
        folder = folder.Trim().TrimEnd('/', '\\');
        return folder.Length > 0
            && path.StartsWith(folder, StringComparison.OrdinalIgnoreCase)
            && (path.Length == folder.Length || path[folder.Length] is '/' or '\\');
    }

    private async Task<WriteResult> WriteSessionNoteAsync(string sessionId, DateOnly day, DateTime firstLocal, DateTime lastPromptUtc, string content, bool createMissing, CancellationToken ct)
    {
        var dayText = day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var mapped = await _db.ReadAsync(c => LoadNoteMapping(c, sessionId, dayText), ct).ConfigureAwait(false);
        NotePath? existing = null;
        if (mapped is not null && NotePath.TryParse(mapped, out var mappedPath) && File.Exists(_engine.GetFullPath(mappedPath)))
        {
            existing = mappedPath;
        }

        existing ??= await FindBySessionAsync(day, sessionId, ct).ConfigureAwait(false);

        if (existing is not null)
        {
            var current = await _engine.ReadAsync(existing, ct).ConfigureAwait(false);
            if (existing.RelativePath != mapped)
            {
                await _db.WriteAsync(c => SaveNoteMapping(c, sessionId, dayText, existing.RelativePath), ct).ConfigureAwait(false);
            }

            if (string.Equals(current, content, StringComparison.Ordinal))
            {
                // Same text, but the date may be off (e.g. written by an older version or touched by hand).
                var mtime = File.GetLastWriteTimeUtc(_engine.GetFullPath(existing));
                if ((mtime - lastPromptUtc).Duration() > TimeSpan.FromSeconds(1))
                {
                    await _engine.SetLastWriteTimeAsync(existing, content, lastPromptUtc, ct).ConfigureAwait(false);
                }

                return WriteResult.Unchanged;
            }

            await _engine.SaveAsync(existing, content, lastPromptUtc, ct).ConfigureAwait(false);
            return WriteResult.Updated;
        }

        if (!createMissing)
        {
            return WriteResult.Unchanged; // the transcript brought nothing new and its note is gone: the user removed it
        }

        var path = await _engine.CreateAsync(firstLocal, TagName.ClaudeCode, content, lastPromptUtc, ct).ConfigureAwait(false);
        await _db.WriteAsync(c => SaveNoteMapping(c, sessionId, dayText, path.RelativePath), ct).ConfigureAwait(false);
        return WriteResult.Created;
    }

    /// <summary>Source of truth fallback: scan the day directory for a note with this session in its front matter.</summary>
    private async Task<NotePath?> FindBySessionAsync(DateOnly day, string sessionId, CancellationToken ct)
    {
        await foreach (var file in _engine.EnumerateDirectoryAsync(NotePath.FormatDirectory(day), recursive: false, ct).ConfigureAwait(false))
        {
            if (file.Path.Tag is not { } tag || !TagName.Comparer.Equals(tag, TagName.ClaudeCode) || file.IsCloudPlaceholder)
            {
                continue;
            }

            var text = await _engine.ReadAsync(file.Path, ct).ConfigureAwait(false);
            var lines = text.Split('\n', 12);
            if (string.Equals(FrontMatter.Parse(lines).Get("session"), sessionId, StringComparison.Ordinal))
            {
                return file.Path;
            }
        }

        return null;
    }

    private async Task EnsureTablesAsync(CancellationToken ct)
    {
        if (_tablesReady)
        {
            return;
        }

        await _db.WriteAsync(
            c => c.Execute(
                """
                CREATE TABLE IF NOT EXISTS claude_sync_files (path TEXT PRIMARY KEY, size INTEGER NOT NULL, mtime INTEGER NOT NULL) WITHOUT ROWID;
                CREATE TABLE IF NOT EXISTS claude_sync_problems (path TEXT PRIMARY KEY, version TEXT NOT NULL) WITHOUT ROWID;
                CREATE TABLE IF NOT EXISTS claude_sync_notes (session_id TEXT NOT NULL, day TEXT NOT NULL, rel_path TEXT NOT NULL, PRIMARY KEY (session_id, day)) WITHOUT ROWID;
                """),
            ct).ConfigureAwait(false);
        _tablesReady = true;
    }

    private static Dictionary<string, (long Size, long Mtime)> LoadFileState(SqliteConnection c)
    {
        var result = new Dictionary<string, (long, long)>(StringComparer.OrdinalIgnoreCase);
        using var cmd = c.Command("SELECT path, size, mtime FROM claude_sync_files;");
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            result[r.GetString(0)] = (r.GetInt64(1), r.GetInt64(2));
        }

        return result;
    }

    private static object? SaveFileState(SqliteConnection c, string path, long size, long mtime)
    {
        using var cmd = c.Command("INSERT INTO claude_sync_files (path, size, mtime) VALUES ($p, $s, $m) ON CONFLICT(path) DO UPDATE SET size = excluded.size, mtime = excluded.mtime;")
            .With("$p", path).With("$s", size).With("$m", mtime);
        cmd.ExecuteNonQuery();
        return null;
    }

    /// <summary>A transcript that is not understood (<paramref name="version"/>: its Claude Code version), or one that is again (null).</summary>
    private static object? SaveProblem(SqliteConnection c, string path, string? version)
    {
        using var cmd = version is null
            ? c.Command("DELETE FROM claude_sync_problems WHERE path = $p;").With("$p", path)
            : c.Command("INSERT INTO claude_sync_problems (path, version) VALUES ($p, $v) ON CONFLICT(path) DO UPDATE SET version = excluded.version;").With("$p", path).With("$v", version);
        cmd.ExecuteNonQuery();
        return null;
    }

    /// <summary>The transcripts not understood that are still there (those Claude Code has removed are forgotten), and the newest version among them.</summary>
    private static (int Count, string? Version) ProblemsOf(SqliteConnection c, HashSet<string> present)
    {
        var gone = new List<string>();
        var versions = new List<string>();
        using (var cmd = c.Command("SELECT path, version FROM claude_sync_problems;"))
        using (var r = cmd.ExecuteReader())
        {
            while (r.Read())
            {
                if (present.Contains(r.GetString(0)))
                {
                    versions.Add(r.GetString(1));
                }
                else
                {
                    gone.Add(r.GetString(0));
                }
            }
        }

        foreach (var path in gone)
        {
            SaveProblem(c, path, null);
        }

        var newest = versions.Where(v => v.Length > 0).OrderBy(v => Version.TryParse(v, out var parsed) ? parsed : new Version(0, 0)).LastOrDefault();
        return (versions.Count, newest);
    }

    private static string? LoadRenderStamp(SqliteConnection c)
    {
        using var cmd = c.Command("SELECT value FROM meta WHERE key = $k;").With("$k", RenderStampKey);
        return cmd.ExecuteScalar() as string;
    }

    private static object? SaveRenderStamp(SqliteConnection c, string stamp)
    {
        using var cmd = c.Command("INSERT INTO meta (key, value) VALUES ($k, $v) ON CONFLICT(key) DO UPDATE SET value = excluded.value;")
            .With("$k", RenderStampKey).With("$v", stamp);
        cmd.ExecuteNonQuery();
        return null;
    }

    private static string? LoadNoteMapping(SqliteConnection c, string sessionId, string day)
    {
        using var cmd = c.Command("SELECT rel_path FROM claude_sync_notes WHERE session_id = $s AND day = $d;").With("$s", sessionId).With("$d", day);
        return cmd.ExecuteScalar() as string;
    }

    private static object? SaveNoteMapping(SqliteConnection c, string sessionId, string day, string relPath)
    {
        using var cmd = c.Command("INSERT INTO claude_sync_notes (session_id, day, rel_path) VALUES ($s, $d, $p) ON CONFLICT(session_id, day) DO UPDATE SET rel_path = excluded.rel_path;")
            .With("$s", sessionId).With("$d", day).With("$p", relPath);
        cmd.ExecuteNonQuery();
        return null;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Claude Code sync: {Parsed} transcripts parsed, {Created} notes created, {Updated} updated")]
    private partial void LogSynced(int parsed, int created, int updated);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Transcript {Path} (Claude Code {Version}) is not understood: {Problems}")]
    private partial void LogNotUnderstood(string path, string version, string problems);

    [LoggerMessage(Level = LogLevel.Information, Message = "Session note {Path} moved to the trash: every prompt in it is in another session's note of that day")]
    private partial void LogDuplicateRemoved(string path);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not read transcript {Path}")]
    private partial void LogReadFailed(Exception ex, string path);

    private enum WriteResult
    {
        Unchanged,
        Created,
        Updated,
    }
}
