using System.Globalization;
using WolfMark.App;
using WolfMark.App.Infrastructure;
using WolfMark.Index.Queries;
using WolfMark.Storage.Settings;

namespace WolfMark.Presentation.Tests;

/// <summary>Settings → OneDrive: what the section says, and the check of the whole folder behind its button.</summary>
public sealed class OneDriveInfoTests : IAsyncLifetime
{
    private readonly string _demo = Directory.CreateTempSubdirectory("wolfmark-onedrive-").FullName;
    private AppHost _host = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _host = await AppHost.CreateAsync(_demo);
        _host.StartBackground();
        await _host.DatabaseReady.WaitAsync(TimeSpan.FromSeconds(30), Ct);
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

    [Fact]
    public async Task Notes_outside_onedrive_have_nothing_to_show()
    {
        Assert.Null(_host.OneDrive);
        Assert.Null(await _host.LoadOneDriveInfoAsync(Ct));
    }

    [Fact]
    public async Task The_check_finds_what_is_on_disk_and_the_section_counts_it()
    {
        // The demo's Claude Code import starts after the start-up scan and writes notes of its own; counted before
        // it has finished, they would look like notes the check found.
        await _host.FirstClaudeSync.WaitAsync(TimeSpan.FromSeconds(30), Ct);
        await _host.CheckFolderAsync(); // what the import wrote is in the index now, whatever the watcher has said
        var before = (await _host.History.GetStatsAsync(Ct)).Notes;
        await _host.StopWatcherAsync();
        var old = DateTime.Today.AddYears(-1);
        var full = _host.Engine.GetFullPath($"{old:yyyy}/{old:MM}/{old:dd}/praca_0900.md");
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, "# Priniesol OneDrive");
        var phases = new List<string>();
        _host.IndexProgressChanged += (_, p) =>
        {
            lock (phases)
            {
                phases.Add(p.Phase);
            }
        };

        await _host.CheckFolderAsync();

        var info = await _host.LoadOneDriveInfoAsync(new OneDriveLocation("/od", OneDriveAccount.Business), Ct);
        Assert.Equal(before + 1, info.Index.Notes);
        Assert.Equal(0, info.Index.OnlineOnly);
        Assert.NotNull(info.Index.LastFullScan);
        Assert.Equal("done", phases[^1]);
        Assert.Contains("scan", phases);
    }

    [Fact]
    public void The_section_lists_what_is_known_and_leaves_out_what_is_not()
    {
        var checkedAt = new DateTimeOffset(2026, 11, 19, 8, 30, 0, TimeSpan.Zero);
        var info = new OneDriveInfo(
            new OneDriveLocation("/od", OneDriveAccount.Personal),
            new IndexStats(Notes: 120, OnlineOnly: 7, Conflicts: 0, LastFullScan: checkedAt),
            KeptOnDevice: null,
            LastRecentScan: null);

        var lines = info.Describe().Split(Environment.NewLine);

        Assert.Equal(
            [
                Strings.Format(R.Settings_OneDrivePersonal, "/od"),
                Strings.Format(R.Settings_OneDriveNotes, 120, 7),
                Strings.Format(R.Settings_OneDriveFullScan, checkedAt.ToLocalTime().ToString("g", CultureInfo.CurrentCulture)),
                Strings.Format(R.Settings_OneDriveRecentScan, Strings.Get(R.Settings_OneDriveNever)),
            ],
            lines);

        var work = info with
        {
            Location = new OneDriveLocation("/work", OneDriveAccount.Business),
            Index = info.Index with { Conflicts = 2 },
            KeptOnDevice = true,
        };
        var workLines = work.Describe().Split(Environment.NewLine);
        Assert.Equal(Strings.Format(R.Settings_OneDriveBusiness, "/work"), workLines[0]);
        Assert.Contains(Strings.Format(R.Settings_OneDriveConflicts, 2), workLines);
        Assert.Contains(Strings.Get(R.Settings_OneDriveKept), workLines);
        Assert.Contains(Strings.Get(R.Settings_OneDriveOnDemand), (work with { KeptOnDevice = false }).Describe().Split(Environment.NewLine));
    }
}
