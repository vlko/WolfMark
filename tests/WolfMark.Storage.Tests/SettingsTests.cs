using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using WolfMark.Core.Settings;
using WolfMark.Storage.Diagnostics;
using WolfMark.Storage.Settings;

namespace WolfMark.Storage.Tests;

public sealed class SettingsTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void Default_root_prefers_onedrive()
    {
        var env = new Dictionary<string, string?> { ["OneDriveCommercial"] = "/od-business", ["OneDrive"] = "/od" };
        var root = RootDirectoryResolver.ResolveDefault(k => env.GetValueOrDefault(k), _ => true, "/docs");
        Assert.Equal(Path.Combine("/od", "WolfMark"), root);
    }

    [Fact]
    public void Default_root_falls_back_to_documents()
    {
        var env = new Dictionary<string, string?> { ["OneDrive"] = "/missing" };
        var root = RootDirectoryResolver.ResolveDefault(k => env.GetValueOrDefault(k), _ => false, "/docs");
        Assert.Equal(Path.Combine("/docs", "WolfMark"), root);
    }

    [Theory]
    [InlineData("/od/WolfMark", "/od", OneDriveAccount.Personal)]
    [InlineData("/od", "/od", OneDriveAccount.Personal)]
    [InlineData("/od-business/Notes/WolfMark", "/od-business", OneDriveAccount.Business)]
    [InlineData("/home/me/Library/CloudStorage/OneDrive-Personal/WolfMark", "/home/me/Library/CloudStorage/OneDrive-Personal", OneDriveAccount.Personal)]
    [InlineData("/home/me/Library/CloudStorage/OneDrive-Contoso/WolfMark", "/home/me/Library/CloudStorage/OneDrive-Contoso", OneDriveAccount.Business)]
    public void Notes_in_onedrive_know_their_onedrive(string notes, string root, OneDriveAccount account)
    {
        var env = new Dictionary<string, string?> { ["OneDrive"] = "/od", ["OneDriveConsumer"] = "/od", ["OneDriveCommercial"] = "/od-business" };

        var found = RootDirectoryResolver.FindOneDrive(notes, k => env.GetValueOrDefault(k), "/home/me");

        Assert.Equal(new OneDriveLocation(Path.GetFullPath(root), account), found);
    }

    [Theory]
    [InlineData("/docs/WolfMark")]
    [InlineData("/od-old/WolfMark")] // a folder that only starts like the OneDrive one
    [InlineData("/home/me/Library/CloudStorage/Dropbox/WolfMark")]
    [InlineData("/home/me/Library/CloudStorage")]
    public void Notes_elsewhere_are_not_in_onedrive(string notes)
    {
        var env = new Dictionary<string, string?> { ["OneDrive"] = "/od", ["OneDriveCommercial"] = " " };

        Assert.Null(RootDirectoryResolver.FindOneDrive(notes, k => env.GetValueOrDefault(k), "/home/me"));
        Assert.Null(RootDirectoryResolver.FindOneDrive(notes, _ => null, macHome: null));
    }

    [Fact]
    public void Onedrive_named_only_by_the_common_variable_is_the_work_one_when_it_says_so()
    {
        // Windows with a work account alone: "OneDrive" and "OneDriveCommercial" are the same folder.
        var env = new Dictionary<string, string?> { ["OneDrive"] = "/od-business", ["OneDriveCommercial"] = "/od-business" };

        var found = RootDirectoryResolver.FindOneDrive("/od-business/WolfMark", k => env.GetValueOrDefault(k), macHome: null);

        Assert.Equal(OneDriveAccount.Business, found?.Account);
    }

    [Theory]
    [InlineData(15, 1, 16)]
    [InlineData(15, -1, 14)]
    [InlineData(14.5, 1, 15)] // a size typed in Settings rounds to a whole step
    [InlineData(28, 1, 28)]
    [InlineData(10, -1, 10)]
    [InlineData(12, 5, 17)] // a fast wheel spin: steps summed
    [InlineData(26, 5, 28)]
    public void Zoom_steps_whole_sizes_within_limits(double size, int steps, double expected)
    {
        Assert.Equal(expected, LocalSettings.ZoomFontSize(size, steps));
    }

    [Fact]
    public async Task A_damaged_settings_file_is_kept_as_a_copy_and_reported()
    {
        using var dir = new TempDirectory();
        var paths = new LocalPaths(dir.Path);
        await File.WriteAllTextAsync(paths.SettingsFile, "{ \"rootDirectory\": \"D:/Notes\", <<<", Ct);
        var store = new LocalSettingsStore(paths, NullLogger<LocalSettingsStore>.Instance);

        await store.LoadAsync(Ct);
        await store.SaveAsync(Ct); // the save at exit replaces the damaged file

        Assert.NotNull(store.InvalidFileCopy);
        Assert.Contains("D:/Notes", await File.ReadAllTextAsync(store.InvalidFileCopy, Ct));
        Assert.NotEqual(paths.SettingsFile, store.InvalidFileCopy);
    }

    [Fact]
    public async Task Valid_settings_report_nothing()
    {
        using var dir = new TempDirectory();
        var store = new LocalSettingsStore(new LocalPaths(dir.Path), NullLogger<LocalSettingsStore>.Instance);
        await store.SaveAsync(Ct);

        await store.LoadAsync(Ct);

        Assert.Null(store.InvalidFileCopy);
    }

    [Fact]
    public void Settings_from_an_older_version_with_removed_keys_still_load()
    {
        // 0.5.0 wrote "windowRendering" (a resize-flicker diagnostic, removed in 0.6.0): unknown keys are skipped.
        var json = """{ "theme": "Dark", "windowRendering": "ClassBackground", "editorFontSize": 17 }""";
        var settings = System.Text.Json.JsonSerializer.Deserialize(json, WolfMarkJsonContext.Default.LocalSettings);
        Assert.NotNull(settings);
        Assert.Equal(AppTheme.Dark, settings.Theme);
        Assert.Equal(17, settings.EditorFontSize);
    }

    [Fact]
    public void Text_width_is_the_whole_window_unless_set()
    {
        var older = System.Text.Json.JsonSerializer.Deserialize("""{ "theme": "Dark" }""", WolfMarkJsonContext.Default.LocalSettings);
        Assert.Equal(0, older!.EditorMaxLineLength);
        var json = System.Text.Json.JsonSerializer.Serialize(new LocalSettings { EditorMaxLineLength = 80 }, WolfMarkJsonContext.Default.LocalSettings);
        Assert.Equal(80, System.Text.Json.JsonSerializer.Deserialize(json, WolfMarkJsonContext.Default.LocalSettings)!.EditorMaxLineLength);
        Assert.Contains(0, LocalSettings.EditorMaxLineLengthChoices);
    }

    [Fact]
    public async Task Settings_round_trip()
    {
        using var dir = new TempDirectory();
        var store = new LocalSettingsStore(new LocalPaths(dir.Path), NullLogger<LocalSettingsStore>.Instance);
        await store.LoadAsync(Ct);
        store.Current.LastNotePath = "2026/10/15/praca_1403.md";
        store.Current.Theme = AppTheme.Dark;
        store.Current.ClaudeCode.ExcludedProjects.Add("C:\\secret");
        ExternalFileHistory.Touch(store.Current.ExternalFiles, "/home/a/readme.md", new DateTime(2026, 11, 5, 9, 30, 0, DateTimeKind.Utc));
        await store.SaveAsync(Ct);

        var again = new LocalSettingsStore(new LocalPaths(dir.Path), NullLogger<LocalSettingsStore>.Instance);
        var loaded = await again.LoadAsync(Ct);
        Assert.Equal("2026/10/15/praca_1403.md", loaded.LastNotePath);
        Assert.Equal(AppTheme.Dark, loaded.Theme);
        Assert.Equal(["C:\\secret"], loaded.ClaudeCode.ExcludedProjects);
        var external = Assert.Single(loaded.ExternalFiles);
        Assert.Equal("/home/a/readme.md", external.Path);
        Assert.Equal(new DateTime(2026, 11, 5, 9, 30, 0, DateTimeKind.Utc), external.TouchedUtc.ToUniversalTime());
        Assert.Contains("\"theme\": \"Dark\"", await File.ReadAllTextAsync(Path.Combine(dir.Path, "settings.json"), Ct));
    }

    [Fact]
    public async Task Background_exception_is_logged_not_thrown()
    {
        var logger = new ListLogger<BackgroundRunner>();
        var runner = new BackgroundRunner(logger);
        await runner.Run("boom", _ => throw new InvalidOperationException("kaboom"), Ct);

        var entry = Assert.Single(logger.Entries);
        Assert.Equal(LogLevel.Error, entry.Level);
        Assert.IsType<InvalidOperationException>(entry.Exception);
    }

    [Fact]
    public async Task File_logger_writes_daily_file()
    {
        using var dir = new TempDirectory();
        var provider = new FileLoggerProvider(dir.Path);
        provider.CreateLogger("Test").LogWarning("hello {Name}", "svet");
        await provider.FlushAsync();

        var file = Assert.Single(Directory.GetFiles(dir.Path, "wolfmark-*.log"));
        Assert.Contains("[WRN] Test: hello svet", await File.ReadAllTextAsync(file, Ct));
    }
}
