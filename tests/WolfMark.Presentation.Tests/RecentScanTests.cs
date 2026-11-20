using Microsoft.Extensions.Time.Testing;
using WolfMark.App;
using WolfMark.App.Infrastructure;
using WolfMark.Core.Notes;

namespace WolfMark.Presentation.Tests;

/// <summary>M11-16: the watcher's safety net – the folders of the last days are compared with the index.</summary>
public sealed class RecentScanTests : IAsyncLifetime
{
    private readonly string _demo = Directory.CreateTempSubdirectory("wolfmark-recent-").FullName;
    private AppHost _host = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _host = await AppHost.CreateAsync(_demo);
    }

    public async ValueTask DisposeAsync()
    {
        await _host.DisposeAsync();
        try
        {
            Directory.Delete(_demo, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    [Theory]
    [InlineData("2026-11-19", "2026-11")]
    [InlineData("2026-11-07", "2026-11")]
    [InlineData("2026-11-03", "2026-10,2026-11")]
    [InlineData("2027-01-02", "2026-12,2027-01")]
    [InlineData("2026-03-01", "2026-02,2026-03")]
    public void The_last_seven_days_are_one_month_or_two(string today, string expected)
    {
        var months = RecentScan.Months(DateOnly.Parse(today, System.Globalization.CultureInfo.InvariantCulture), RecentScan.Days);

        Assert.Equal(expected, string.Join(',', months.Select(m => $"{m.Year:D4}-{m.Month:D2}")));
    }

    [Fact]
    public void It_runs_once_per_interval_and_never_twice_at_once()
    {
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 11, 19, 9, 0, 0, TimeSpan.FromHours(1)));
        var scan = new RecentScan(time);

        Assert.True(scan.TryBegin());
        Assert.False(scan.TryBegin(force: true)); // still running
        scan.End(completed: true);
        Assert.Equal(time.GetUtcNow(), scan.LastCompleted);

        time.Advance(RecentScan.MinInterval - TimeSpan.FromSeconds(1));
        Assert.False(scan.TryBegin());
        Assert.True(scan.TryBegin(force: true));
        scan.End(completed: false);
        Assert.NotEqual(time.GetUtcNow(), scan.LastCompleted);

        time.Advance(RecentScan.MinInterval);
        Assert.True(scan.TryBegin());
        scan.End(completed: true);

        // A scan of the whole folder counts as a check of the last days.
        time.Advance(RecentScan.MinInterval);
        scan.Covered();
        Assert.Equal(time.GetUtcNow(), scan.LastCompleted);
        Assert.False(scan.TryBegin());
    }

    [Fact]
    public async Task Nothing_is_scanned_before_the_start_up_scan()
    {
        Assert.False(await _host.RefreshRecentAsync(force: true));
        Assert.Null(_host.LastRecentScan);
    }

    [Fact]
    public async Task What_the_watcher_missed_in_the_last_days_reaches_the_index()
    {
        // A day of last year first, so the start-up scan has something old to know.
        var old = DateTime.Today.AddYears(-1).AddHours(9);
        var today = DateTime.Today.AddHours(8);
        var gone = await _host.Engine.CreateAsync(today, "praca", "# Zmizne", Ct);
        await StartAsync(); // the start-up scan covered the last days: the next check within the interval is refused
        await _host.StopWatcherAsync();

        var arrived = Write(today, "Share_0915.md", "# Z telefónu");
        var outside = Write(old, "praca_0900.md", "# Starý deň");
        File.Delete(_host.Engine.GetFullPath(gone));
        var changes = 0;
        _host.Indexer.Changed += (_, _) => Interlocked.Increment(ref changes);

        Assert.False(await _host.RefreshRecentAsync());
        Assert.Empty(await IndexedAsync(arrived));

        Assert.True(await _host.RefreshRecentAsync(force: true));

        Assert.Equal("Z telefónu", Assert.Single(await IndexedAsync(arrived)));
        Assert.Empty(await IndexedAsync(gone.RelativePath));
        Assert.Empty(await IndexedAsync(outside)); // an older month waits for the watcher or the next start
        Assert.True(changes > 0);
        Assert.NotNull(_host.LastRecentScan);
    }

    private async Task StartAsync()
    {
        _host.StartBackground();
        await _host.DatabaseReady.WaitAsync(TimeSpan.FromSeconds(30), Ct);
        for (var i = 0; i < 300 && _host.LastRecentScan is null; i++)
        {
            await Task.Delay(50, Ct); // the start-up scan is still running
        }

        Assert.NotNull(_host.LastRecentScan);
    }

    private string Write(DateTime day, string name, string text)
    {
        var relative = NotePath.FormatDirectory(DateOnly.FromDateTime(day)) + "/" + name;
        var full = _host.Engine.GetFullPath(relative);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, text);
        return relative;
    }

    private Task<List<string>> IndexedAsync(string relativePath) => _host.Db.ReadAsync(
        c =>
        {
            using var cmd = c.CreateCommand();
            cmd.CommandText = "SELECT title FROM notes WHERE rel_path = $p;";
            cmd.Parameters.AddWithValue("$p", relativePath);
            var titles = new List<string>();
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                titles.Add(reader.GetString(0));
            }

            return titles;
        },
        Ct);
}
