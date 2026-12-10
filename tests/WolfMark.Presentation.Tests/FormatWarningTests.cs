using WolfMark.App;
using WolfMark.App.ViewModels;

namespace WolfMark.Presentation.Tests;

/// <summary>
/// M13-07: the import does not understand some Claude Code transcripts – the app says so (a transcript without a
/// single prompt leaves no note that could). Closed, the notice stays away until the number of them changes.
/// </summary>
public sealed class FormatWarningTests : IAsyncLifetime
{
    private readonly string _demo = Directory.CreateTempSubdirectory("wolfmark-format-").FullName;
    private AppHost _host = null!;
    private MainViewModel _vm = null!;

    public async ValueTask InitializeAsync()
    {
        _host = await AppHost.CreateAsync(_demo);
        _vm = new MainViewModel(_host);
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
    public void The_notice_follows_the_import_and_a_closed_one_stays_away_until_the_number_changes()
    {
        Assert.Null(_vm.FormatWarning);

        _vm.ShowFormatWarning(2, "2.4.0");
        Assert.Equal(new ClaudeFormatWarning(2, "2.4.0"), _vm.FormatWarning);

        // Every later import reports the same transcripts: a closed notice does not come back for them.
        _vm.CloseFormatWarning();
        _vm.ShowFormatWarning(2, "2.4.0");
        Assert.Null(_vm.FormatWarning);

        // One more of them is news.
        _vm.ShowFormatWarning(3, null);
        Assert.Equal(new ClaudeFormatWarning(3, "?"), _vm.FormatWarning);

        // All understood again (a new version of the app read them anew): gone, and the next time it shows again.
        _vm.ShowFormatWarning(0, null);
        Assert.Null(_vm.FormatWarning);
        _vm.ShowFormatWarning(3, "2.5.0");
        Assert.NotNull(_vm.FormatWarning);
    }

    [Fact]
    public void A_status_notice_takes_the_place_of_the_note_count_for_a_moment()
    {
        Assert.Null(_vm.StatusNotice);

        _vm.ShowStatusNotice("Načítaná novšia verzia");

        Assert.Equal("Načítaná novšia verzia", _vm.StatusNotice);
    }
}
