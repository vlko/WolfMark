using WolfMark.Storage;

namespace WolfMark.App.Infrastructure;

/// <summary>
/// Follows one file – the open note – until OneDrive has it (M8-07): asked when the note is opened and after each
/// save, then a few more times while the answer is "pending", and no longer. Nothing runs while nothing changes.
/// </summary>
internal sealed class CloudSyncTracker(ICloudSyncProbe? probe, TimeProvider time) : IDisposable
{
    /// <summary>When to ask again while the file is still pending. A small note is uploaded within seconds.</summary>
    public static readonly IReadOnlyList<TimeSpan> Retries =
    [
        TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(30),
    ];

    private readonly Lock _gate = new();
    private CancellationTokenSource? _current;
    private int _generation;

    /// <summary>
    /// The state of the file given to the latest <see cref="Track"/>, with that call's number. Raised on a background
    /// thread; an answer for a file tracked before never arrives after a newer call.
    /// </summary>
    public event Action<int, CloudSyncState>? Changed;

    /// <summary>False where there is nothing to ask (not Windows, notes not in OneDrive): the state stays unknown.</summary>
    public bool IsAvailable => probe is not null;

    /// <summary>The number of the latest <see cref="Track"/> call.</summary>
    public int Generation => Volatile.Read(ref _generation);

    /// <param name="fullPath">The file to follow from now on; null for none (a note not saved yet).</param>
    public void Track(string? fullPath)
    {
        CancellationTokenSource? previous;
        CancellationTokenSource? next = null;
        int generation;
        lock (_gate)
        {
            previous = _current;
            generation = ++_generation;
            _current = probe is not null && fullPath is not null ? next = new CancellationTokenSource() : null;
        }

        previous?.Cancel();
        previous?.Dispose();
        if (next is null || probe is null || fullPath is null)
        {
            return;
        }

        var token = next.Token;
        _ = Task.Run(() => FollowAsync(probe, fullPath, generation, token), CancellationToken.None);
    }

    public void Dispose() => Track(null);

    private async Task FollowAsync(ICloudSyncProbe source, string fullPath, int generation, CancellationToken ct)
    {
        try
        {
            for (var attempt = 0; ; attempt++)
            {
                var state = source.Get(fullPath);
                lock (_gate)
                {
                    if (ct.IsCancellationRequested || generation != _generation)
                    {
                        return;
                    }
                }

                Changed?.Invoke(generation, state);
                if (state != CloudSyncState.Pending || attempt >= Retries.Count)
                {
                    return;
                }

                await Task.Delay(Retries[attempt], time, ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // Another file is tracked now.
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The folder is away; the state simply stays as it was.
        }
    }
}
