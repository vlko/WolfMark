namespace WolfMark.App.Infrastructure;

/// <summary>
/// The watcher's safety net (M11-16): when the window comes back or the computer wakes, the folders of the last days
/// are compared with the index. Notes live in <c>YYYY/MM/DD</c>, so what other devices bring – OneDrive, a share
/// from the phone – lands in the newest folders; walking only those costs next to nothing.
/// </summary>
internal sealed class RecentScan(TimeProvider time)
{
    /// <summary>How far back the scan looks.</summary>
    public const int Days = 7;

    /// <summary>The scan runs at most this often, however many times the window is activated.</summary>
    public static readonly TimeSpan MinInterval = TimeSpan.FromMinutes(5);

    /// <summary>A minute timer that stayed silent this long means the computer slept.</summary>
    public static readonly TimeSpan SleepGap = TimeSpan.FromMinutes(3);

    private readonly Lock _gate = new();
    private bool _running;
    private long _lastStarted;
    private bool _everStarted;

    /// <summary>When the last scan finished; null before the first one.</summary>
    public DateTimeOffset? LastCompleted { get; private set; }

    /// <summary>The months that hold the last <paramref name="days"/> days, oldest first: one, or two around the 1st.</summary>
    public static IReadOnlyList<(int Year, int Month)> Months(DateOnly today, int days)
    {
        var first = today.AddDays(-(Math.Max(days, 1) - 1));
        var months = new List<(int Year, int Month)>(2);
        for (var m = new DateOnly(first.Year, first.Month, 1); m <= today; m = m.AddMonths(1))
        {
            months.Add((m.Year, m.Month));
        }

        return months;
    }

    /// <summary>True when a scan may start now; the caller must then call <see cref="End"/>.</summary>
    public bool TryBegin(bool force = false)
    {
        lock (_gate)
        {
            if (_running)
            {
                return false;
            }

            if (!force && _everStarted && time.GetElapsedTime(_lastStarted) < MinInterval)
            {
                return false;
            }

            _running = true;
            _everStarted = true;
            _lastStarted = time.GetTimestamp();
            return true;
        }
    }

    /// <summary>
    /// The whole folder was just scanned (at start, or asked for in Settings): the last days were checked with it,
    /// and the next check of them waits for the interval.
    /// </summary>
    public void Covered()
    {
        lock (_gate)
        {
            _everStarted = true;
            _lastStarted = time.GetTimestamp();
            LastCompleted = time.GetUtcNow();
        }
    }

    public void End(bool completed)
    {
        lock (_gate)
        {
            _running = false;
            if (completed)
            {
                LastCompleted = time.GetUtcNow();
            }
        }
    }
}
