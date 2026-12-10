using System.Threading.Channels;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace WolfMark.Sync.ClaudeCode.Tests;

/// <summary>M7-05: sync at start, every interval, on "Sync now" and (coalesced) on transcript writes.</summary>
public sealed class SyncSchedulerTests : IDisposable
{
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan Quiet = TimeSpan.FromMilliseconds(300);
    private static readonly SyncResult Empty = new(0, 0, 0, 0);

    private readonly string _projects = Directory.CreateTempSubdirectory("wolfmark-sched-").FullName;
    private readonly Clock _clock = new();
    private readonly Channel<int> _runs = Channel.CreateUnbounded<int>();
    private readonly CancellationTokenSource _stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
    private int _runCount;
    private Func<int, Exception?> _failOn = _ => null;

    private ClaudeCodeSyncScheduler Start(bool watch, out Task loop, Action<ClaudeCodeSyncScheduler>? subscribe = null)
    {
        var scheduler = new ClaudeCodeSyncScheduler(
            _ =>
            {
                var n = Interlocked.Increment(ref _runCount);
                _runs.Writer.TryWrite(n);
                return _failOn(n) is { } ex ? Task.FromException<SyncResult>(ex) : Task.FromResult(Empty);
            },
            _projects,
            Interval,
            watch,
            _clock,
            NullLogger.Instance);
        subscribe?.Invoke(scheduler); // the first run happens synchronously inside RunAsync
        loop = scheduler.RunAsync(_stop.Token);
        return scheduler;
    }

    private readonly Channel<string> _kinds = Channel.CreateUnbounded<string>();
    private readonly List<string> _touched = [];

    /// <summary>A scheduler that also has the look between two whole passes (M13-12); each run reports "whole" or "live".</summary>
    private ClaudeCodeSyncScheduler StartWithLive(bool watch, TimeSpan? interval = null, int liveFinds = 0)
    {
        Task<SyncResult> Run(string kind, SyncResult result)
        {
            _kinds.Writer.TryWrite(kind);
            return Task.FromResult(result);
        }

        var scheduler = new ClaudeCodeSyncScheduler(
            _ => Run("whole", Empty),
            _projects,
            interval ?? Interval,
            watch,
            _clock,
            NullLogger.Instance,
            _ => Run("live", new SyncResult(liveFinds, 0, liveFinds, 0) { Live = true }),
            path =>
            {
                lock (_touched)
                {
                    _touched.Add(path);
                }
            });
        _ = scheduler.RunAsync(_stop.Token);
        return scheduler;
    }

    private async Task<string> NextKindAsync() =>
        await _kinds.Reader.ReadAsync(_stop.Token).AsTask().WaitAsync(TimeSpan.FromSeconds(10), _stop.Token);

    [Fact]
    public async Task Between_two_whole_passes_the_live_sessions_are_looked_at_every_minute()
    {
        await using var scheduler = StartWithLive(watch: false);
        Assert.Equal("whole", await NextKindAsync());

        for (var minute = 1; minute < 10; minute++)
        {
            await WaitForTimersAsync(minute);
            _clock.Advance(ClaudeCodeSyncScheduler.LiveInterval);
            Assert.Equal("live", await NextKindAsync());
        }

        await WaitForTimersAsync(10);
        _clock.Advance(ClaudeCodeSyncScheduler.LiveInterval);
        Assert.Equal("whole", await NextKindAsync()); // the interval from Settings is up

        await WaitForTimersAsync(11);
        _clock.Advance(ClaudeCodeSyncScheduler.LiveInterval);
        Assert.Equal("live", await NextKindAsync());
    }

    [Fact]
    public async Task An_interval_as_short_as_the_look_keeps_whole_passes_only()
    {
        await using var scheduler = StartWithLive(watch: false, ClaudeCodeSyncScheduler.LiveInterval);
        Assert.Equal("whole", await NextKindAsync());

        await WaitForTimersAsync(1);
        _clock.Advance(ClaudeCodeSyncScheduler.LiveInterval);
        Assert.Equal("whole", await NextKindAsync());
    }

    [Fact]
    public async Task A_transcript_write_wakes_the_look_and_names_the_file_and_sync_now_is_a_whole_pass()
    {
        await using var scheduler = StartWithLive(watch: true);
        Assert.Equal("whole", await NextKindAsync());
        await WaitForTimersAsync(1);

        var transcript = Path.Combine(_projects, "session.jsonl");
        await File.WriteAllTextAsync(transcript, "{}\n", _stop.Token);
        await WaitForTimersAsync(2); // the coalescing delay started
        _clock.Advance(ClaudeCodeSyncScheduler.CoalesceDelay);

        Assert.Equal("live", await NextKindAsync());
        lock (_touched)
        {
            Assert.Contains(transcript, _touched);
        }

        await WaitForTimersAsync(3);
        scheduler.Trigger();
        Assert.Equal("whole", await NextKindAsync());
    }

    [Fact]
    public async Task A_look_that_found_nothing_is_not_reported_and_one_that_did_is()
    {
        var reported = Channel.CreateUnbounded<SyncResult>();
        await using var quiet = StartWithLive(watch: false);
        quiet.Synced += (_, r) => reported.Writer.TryWrite(r);
        Assert.Equal("whole", await NextKindAsync());
        await WaitForTimersAsync(1);
        _clock.Advance(ClaudeCodeSyncScheduler.LiveInterval);
        Assert.Equal("live", await NextKindAsync());
        await WaitForTimersAsync(2);
        Assert.False(reported.Reader.TryRead(out _)); // subscribed after the first whole pass; the quiet look said nothing
    }

    [Fact]
    public async Task A_look_that_imported_something_is_reported()
    {
        var reported = Channel.CreateUnbounded<SyncResult>();
        await using var busy = StartWithLive(watch: false, liveFinds: 1);
        busy.Synced += (_, r) => reported.Writer.TryWrite(r);
        Assert.Equal("whole", await NextKindAsync());
        await WaitForTimersAsync(1);
        _clock.Advance(ClaudeCodeSyncScheduler.LiveInterval);
        Assert.Equal("live", await NextKindAsync());

        var result = await reported.Reader.ReadAsync(_stop.Token).AsTask().WaitAsync(TimeSpan.FromSeconds(10), _stop.Token);
        Assert.True(result.Live);
    }

    private async Task<int> NextRunAsync() =>
        await _runs.Reader.ReadAsync(_stop.Token).AsTask().WaitAsync(TimeSpan.FromSeconds(10), _stop.Token);

    private async Task AssertNoRunAsync()
    {
        await Task.Delay(Quiet, _stop.Token);
        Assert.False(_runs.Reader.TryRead(out var n), $"unexpected run {n}");
    }

    /// <summary>Waits (in real time) until the loop has started its <paramref name="count"/>-th timer.</summary>
    private async Task WaitForTimersAsync(int count)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (_clock.Timers < count)
        {
            Assert.True(DateTime.UtcNow < deadline, $"timer {count} not started (have {_clock.Timers})");
            await Task.Delay(10, _stop.Token);
        }
    }

    [Fact]
    public async Task Runs_at_start_and_after_each_interval()
    {
        await using var scheduler = Start(watch: false, out _);
        Assert.Equal(1, await NextRunAsync());

        await WaitForTimersAsync(1);
        _clock.Advance(Interval - TimeSpan.FromSeconds(1));
        await AssertNoRunAsync();
        _clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(2, await NextRunAsync());

        await WaitForTimersAsync(2);
        _clock.Advance(Interval);
        Assert.Equal(3, await NextRunAsync());
    }

    [Fact]
    public async Task Sync_now_runs_immediately_even_when_watching()
    {
        await using var scheduler = Start(watch: true, out _);
        Assert.Equal(1, await NextRunAsync());
        await WaitForTimersAsync(1);

        scheduler.Trigger();
        Assert.Equal(2, await NextRunAsync()); // no time advanced: no coalescing delay
    }

    [Fact]
    public async Task Burst_of_transcript_writes_is_one_run_after_the_window()
    {
        await using var scheduler = Start(watch: true, out _);
        Assert.Equal(1, await NextRunAsync());
        Assert.True(scheduler.IsWatching);
        await WaitForTimersAsync(1);

        var transcript = Path.Combine(_projects, "session.jsonl");
        await File.WriteAllTextAsync(transcript, "{}\n", _stop.Token);
        await WaitForTimersAsync(2); // the coalescing delay started
        await AssertNoRunAsync();

        // Claude Code keeps writing during the window.
        await File.AppendAllTextAsync(transcript, "{}\n", _stop.Token);
        await File.AppendAllTextAsync(transcript, "{}\n", _stop.Token);
        await Task.Delay(Quiet, _stop.Token); // let the watcher deliver them

        _clock.Advance(ClaudeCodeSyncScheduler.CoalesceDelay);
        Assert.Equal(2, await NextRunAsync());

        // The writes in the window were covered: back to waiting for the interval, no second coalescing round.
        await WaitForTimersAsync(3);
        await AssertNoRunAsync();
        Assert.Equal(3, _clock.Timers);
    }

    [Fact]
    public async Task Without_watching_transcript_writes_wait_for_the_interval()
    {
        await using var scheduler = Start(watch: false, out _);
        Assert.Equal(1, await NextRunAsync());
        Assert.False(scheduler.IsWatching);
        await WaitForTimersAsync(1);

        await File.WriteAllTextAsync(Path.Combine(_projects, "session.jsonl"), "{}\n", _stop.Token);
        await AssertNoRunAsync();
        _clock.Advance(Interval);
        Assert.Equal(2, await NextRunAsync());
    }

    [Fact]
    public async Task Failed_run_is_reported_and_the_schedule_goes_on()
    {
        _failOn = n => n == 1 ? new IOException("transcript locked") : null;
        var failed = new TaskCompletionSource<Exception>(TaskCreationOptions.RunContinuationsAsynchronously);
        var synced = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var scheduler = Start(watch: false, out var loop, s =>
        {
            s.Failed += (_, ex) => failed.TrySetResult(ex);
            s.Synced += (_, _) => synced.TrySetResult();
        });

        Assert.Equal(1, await NextRunAsync());
        Assert.IsType<IOException>(await failed.Task.WaitAsync(TimeSpan.FromSeconds(10), _stop.Token));
        Assert.False(loop.IsCompleted);

        await WaitForTimersAsync(1);
        _clock.Advance(Interval);
        Assert.Equal(2, await NextRunAsync());
        await synced.Task.WaitAsync(TimeSpan.FromSeconds(10), _stop.Token);
    }

    [Fact]
    public async Task Cancellation_ends_the_loop()
    {
        await using var scheduler = Start(watch: true, out var loop);
        Assert.Equal(1, await NextRunAsync());
        await WaitForTimersAsync(1);

        await _stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => loop.WaitAsync(TimeSpan.FromSeconds(10)));
    }

    /// <summary>Moving the notes (portable mode, new folder) relies on it: no note is written once the dispose returned.</summary>
    [Fact]
    public async Task Dispose_waits_for_the_running_sync_and_ends_the_loop()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource<SyncResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var scheduler = new ClaudeCodeSyncScheduler(
            _ =>
            {
                entered.TrySetResult();
                return release.Task;
            },
            _projects,
            Interval,
            watch: false,
            _clock,
            NullLogger.Instance);
        var loop = scheduler.RunAsync(_stop.Token);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(10), _stop.Token);

        var disposing = scheduler.DisposeAsync().AsTask();
        await Task.Delay(Quiet, _stop.Token);
        Assert.False(disposing.IsCompleted);

        release.SetResult(Empty);
        await disposing.WaitAsync(TimeSpan.FromSeconds(10), _stop.Token);
        await loop.WaitAsync(TimeSpan.FromSeconds(10), _stop.Token); // ended, not cancelled
    }

    [Fact]
    public async Task Dispose_before_the_loop_started_does_not_wait()
    {
        var scheduler = new ClaudeCodeSyncScheduler(_ => Task.FromResult(Empty), _projects, Interval, watch: false, _clock, NullLogger.Instance);

        await scheduler.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10), _stop.Token);

        await scheduler.RunAsync(_stop.Token).WaitAsync(TimeSpan.FromSeconds(10), _stop.Token);
    }

    public void Dispose()
    {
        _stop.Cancel();
        _stop.Dispose();
        try
        {
            Directory.Delete(_projects, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    /// <summary>Fake time that also tells how many timers (interval / coalescing delays) the loop started.</summary>
    private sealed class Clock : FakeTimeProvider
    {
        private int _timers;

        public int Timers => Volatile.Read(ref _timers);

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            Interlocked.Increment(ref _timers);
            return base.CreateTimer(callback, state, dueTime, period);
        }
    }
}
