using Microsoft.Extensions.Logging;

namespace WolfMark.Sync.ClaudeCode;

/// <summary>
/// Runs the sync at start, periodically and (optionally) on transcript changes (M7-05). Transcript writes come in
/// bursts while Claude Code works, so a watcher wake-up waits <see cref="CoalesceDelay"/> and covers every write
/// in that window with one run; a manual <see cref="Trigger"/> ("Sync now") runs right away.
/// </summary>
public sealed partial class ClaudeCodeSyncScheduler : IAsyncDisposable
{
    internal static readonly TimeSpan CoalesceDelay = TimeSpan.FromSeconds(5);

    /// <summary>
    /// How often the sessions being worked in are looked at between two whole passes (M13-12). The pass over every
    /// transcript keeps the interval from Settings; an interval this short needs no look in between.
    /// </summary>
    internal static readonly TimeSpan LiveInterval = TimeSpan.FromMinutes(1);

    private readonly Func<CancellationToken, Task<SyncResult>> _sync;
    private readonly Func<CancellationToken, Task<SyncResult>>? _live;
    private readonly Action<string>? _touch;
    private readonly string _projectsDirectory;
    private readonly TimeSpan _interval;
    private readonly bool _watch;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly SemaphoreSlim _wake = new(0, 1);
    private readonly CancellationTokenSource _stop = new();
    private readonly TaskCompletionSource _stopped = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _started;
    private int _manual;
    private FileSystemWatcher? _watcher;

    public ClaudeCodeSyncScheduler(ClaudeCodeSync sync, TimeSpan interval, bool watch, ILogger<ClaudeCodeSyncScheduler> logger)
        : this(sync.SyncAsync, sync.ProjectsDirectory, interval, watch, TimeProvider.System, logger, sync.SyncLiveAsync, sync.Touch)
    {
    }

    internal ClaudeCodeSyncScheduler(
        Func<CancellationToken, Task<SyncResult>> sync,
        string projectsDirectory,
        TimeSpan interval,
        bool watch,
        TimeProvider time,
        ILogger logger,
        Func<CancellationToken, Task<SyncResult>>? live = null,
        Action<string>? touch = null)
    {
        _live = interval > LiveInterval ? live : null;
        _touch = touch;
        _sync = sync;
        _projectsDirectory = projectsDirectory;
        _interval = interval;
        _watch = watch;
        _time = time;
        _logger = logger;
    }

    public event EventHandler<SyncResult>? Synced;

    /// <summary>Raised (on a background thread) when a sync run failed.</summary>
    public event EventHandler<Exception>? Failed;

    /// <summary>True while the transcript folder is being watched.</summary>
    internal bool IsWatching => _watcher is not null;

    /// <summary>Runs until <paramref name="ct"/> is cancelled (throws) or the scheduler is disposed (returns).</summary>
    public async Task RunAsync(CancellationToken ct)
    {
        Volatile.Write(ref _started, 1);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, _stop.Token);
        try
        {
            await RunLoopAsync(linked.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            // Disposed – a normal end.
        }
        finally
        {
            _stopped.TrySetResult();
        }
    }

    private async Task RunLoopAsync(CancellationToken ct)
    {
        if (_watch && Directory.Exists(_projectsDirectory))
        {
            _watcher = new FileSystemWatcher(_projectsDirectory, "*.jsonl")
            {
                IncludeSubdirectories = true,
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size,
            };
            _watcher.Changed += (_, e) => Seen(e.FullPath);
            _watcher.Created += (_, e) => Seen(e.FullPath);
            _watcher.EnableRaisingEvents = true;
        }

        // The first run, "Sync now" and every interval: all transcripts. In between – on a write the watcher saw, and
        // every LiveInterval – only the sessions being worked in.
        var whole = true;
        var wholeDue = _time.GetUtcNow();
        while (!ct.IsCancellationRequested)
        {
            try
            {
                if (whole)
                {
                    wholeDue = _time.GetUtcNow() + _interval;
                }

                var result = await (whole ? _sync : _live!)(ct).ConfigureAwait(false);
                if (whole || result.FilesParsed > 0)
                {
                    Synced?.Invoke(this, result); // a look that found nothing new is not news
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogFailed(ex);
                Failed?.Invoke(this, ex);
            }

            var left = wholeDue - _time.GetUtcNow();
            var wait = _live is null ? _interval : left < LiveInterval ? left : LiveInterval;
            var woken = wait > TimeSpan.Zero && await WaitForWakeAsync(wait, ct).ConfigureAwait(false);
            var manual = woken && Interlocked.Exchange(ref _manual, 0) == 1;
            if (woken && !manual)
            {
                await Task.Delay(CoalesceDelay, _time, ct).ConfigureAwait(false);
                // Writes during the window are covered by the run below; a manual trigger meanwhile is too.
                await _wake.WaitAsync(0, CancellationToken.None).ConfigureAwait(false);
                manual = Interlocked.Exchange(ref _manual, 0) == 1;
            }

            whole = _live is null || manual || _time.GetUtcNow() >= wholeDue;
        }
    }

    /// <summary>The watcher saw a transcript written: the next look takes it in, whatever its age.</summary>
    private void Seen(string path)
    {
        _touch?.Invoke(path);
        Wake();
    }

    /// <summary>Sync now (status bar, Settings) – no coalescing delay.</summary>
    public void Trigger()
    {
        Interlocked.Exchange(ref _manual, 1);
        Wake();
    }

    private void Wake()
    {
        try
        {
            _wake.Release();
        }
        catch (SemaphoreFullException)
        {
            // Already pending – one run covers both.
        }
    }

    /// <summary>True when woken by a trigger, false when the interval elapsed.</summary>
    private async Task<bool> WaitForWakeAsync(TimeSpan timeout, CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var wake = _wake.WaitAsync(cts.Token);
        var elapsed = Task.Delay(timeout, _time, cts.Token);
        await Task.WhenAny(wake, elapsed).ConfigureAwait(false);
        await cts.CancelAsync().ConfigureAwait(false); // the losing wait must not swallow a later wake-up
        try
        {
            await wake.ConfigureAwait(false);
            return true;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return false;
        }
    }

    /// <summary>Stops the loop and waits for a sync in progress to end: afterwards no note is written any more.</summary>
    public async ValueTask DisposeAsync()
    {
        // _wake and _stop stay undisposed: a late "Sync now" click during shutdown must not throw.
        _watcher?.Dispose();
        await _stop.CancelAsync().ConfigureAwait(false);
        if (Volatile.Read(ref _started) == 1)
        {
            await _stopped.Task.ConfigureAwait(false);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Claude Code sync failed")]
    private partial void LogFailed(Exception ex);
}
