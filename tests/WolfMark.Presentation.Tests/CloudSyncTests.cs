using Microsoft.Extensions.Time.Testing;
using WolfMark.App.Infrastructure;
using WolfMark.App.ViewModels;
using WolfMark.Storage;

namespace WolfMark.Presentation.Tests;

/// <summary>M8-07: whether OneDrive has the open note – asked after opening and saving, then a few times, then left.</summary>
public sealed class CloudSyncTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_pending_file_is_asked_again_until_onedrive_has_it()
    {
        var time = new FakeTimeProvider();
        var probe = new FakeProbe(CloudSyncState.Pending, CloudSyncState.Pending, CloudSyncState.Synced);
        using var tracker = new CloudSyncTracker(probe, time);
        var seen = new Seen(tracker);

        tracker.Track("/notes/a.md");

        await seen.WaitAsync(time, 3);
        Assert.Equal([CloudSyncState.Pending, CloudSyncState.Pending, CloudSyncState.Synced], seen.States);
        time.Advance(TimeSpan.FromMinutes(5));
        await Task.Delay(50, Ct);
        Assert.Equal(3, probe.Asked); // in sync: nothing asks any more
    }

    [Fact]
    public async Task A_file_that_stays_pending_is_left_alone_after_the_last_retry()
    {
        var time = new FakeTimeProvider();
        var probe = new FakeProbe(CloudSyncState.Pending);
        using var tracker = new CloudSyncTracker(probe, time);
        var seen = new Seen(tracker);

        tracker.Track("/notes/a.md");

        var all = 1 + CloudSyncTracker.Retries.Count;
        await seen.WaitAsync(time, all);
        time.Advance(TimeSpan.FromMinutes(5));
        await Task.Delay(50, Ct);
        Assert.Equal(all, probe.Asked);
        Assert.All(seen.States, s => Assert.Equal(CloudSyncState.Pending, s));
    }

    [Fact]
    public async Task Another_note_ends_the_questions_about_the_one_before()
    {
        var time = new FakeTimeProvider();
        var probe = new FakeProbe(CloudSyncState.Pending);
        using var tracker = new CloudSyncTracker(probe, time);
        var seen = new Seen(tracker);
        tracker.Track("/notes/a.md");
        await seen.WaitAsync(time, 1);

        tracker.Track(null); // a new note, not saved yet
        var asked = probe.Asked;
        time.Advance(TimeSpan.FromMinutes(5));
        await Task.Delay(50, Ct);

        Assert.Equal(asked, probe.Asked);
        Assert.All(seen.Generations, g => Assert.Equal(1, g));
        Assert.Equal(2, tracker.Generation);
    }

    [Fact]
    public async Task Without_a_probe_nothing_is_asked_or_told()
    {
        using var tracker = new CloudSyncTracker(null, new FakeTimeProvider());
        var seen = new Seen(tracker);

        tracker.Track("/notes/a.md");
        await Task.Delay(50, Ct);

        Assert.False(tracker.IsAvailable);
        Assert.Empty(seen.States);
    }

    [Fact]
    public void Only_a_saved_note_tells_about_onedrive()
    {
        Assert.Equal(NoteTexts.SaveState(SaveState.Saved), NoteTexts.SaveState(SaveState.Saved, CloudSyncState.Unknown));
        Assert.Equal(Strings.Get(R.Save_CloudPending).ToUpperInvariant(), NoteTexts.SaveState(SaveState.Saved, CloudSyncState.Pending).ToUpperInvariant());
        Assert.Equal(Strings.Get(R.Save_CloudSynced).ToUpperInvariant(), NoteTexts.SaveState(SaveState.Saved, CloudSyncState.Synced).ToUpperInvariant());
        foreach (var state in new[] { SaveState.New, SaveState.Pending, SaveState.Saving, SaveState.Error, SaveState.ReadOnly })
        {
            Assert.Equal(NoteTexts.SaveState(state), NoteTexts.SaveState(state, CloudSyncState.Pending));
            Assert.Equal(NoteTexts.SaveState(state), NoteTexts.SaveState(state, CloudSyncState.Synced));
        }
    }

    /// <summary>Answers in the given order, the last one for ever.</summary>
    private sealed class FakeProbe(params CloudSyncState[] answers) : ICloudSyncProbe
    {
        private int _asked;

        public int Asked => Volatile.Read(ref _asked);

        public CloudSyncState Get(string fullPath) => answers[Math.Min(Interlocked.Increment(ref _asked), answers.Length) - 1];
    }

    private sealed class Seen
    {
        private readonly List<(int Generation, CloudSyncState State)> _items = [];

        public Seen(CloudSyncTracker tracker) => tracker.Changed += (generation, state) =>
        {
            lock (_items)
            {
                _items.Add((generation, state));
            }
        };

        public IReadOnlyList<CloudSyncState> States
        {
            get
            {
                lock (_items)
                {
                    return [.. _items.Select(i => i.State)];
                }
            }
        }

        public IReadOnlyList<int> Generations
        {
            get
            {
                lock (_items)
                {
                    return [.. _items.Select(i => i.Generation)];
                }
            }
        }

        /// <summary>Lets the fake clock run until <paramref name="count"/> answers arrived.</summary>
        public async Task WaitAsync(FakeTimeProvider time, int count)
        {
            for (var i = 0; i < 2000 && States.Count < count; i++)
            {
                await Task.Delay(5, Ct);
                time.Advance(TimeSpan.FromSeconds(1));
            }

            Assert.Equal(count, States.Count);
        }
    }
}
