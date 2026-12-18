using WolfMark.App;
using WolfMark.App.ViewModels;
using WolfMark.Core.Notes;

namespace WolfMark.Presentation.Tests;

/// <summary>Settings → Tags → Templates (M9-05): names, saving with a rename, the trash, the variables offered.</summary>
public sealed class TagTemplatesModelTests : IAsyncLifetime
{
    private readonly string _demo = Directory.CreateTempSubdirectory("wolfmark-tagtemplates-").FullName;
    private AppHost _host = null!;
    private TagTemplatesModel _model = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _host = await AppHost.CreateAsync(_demo);
        _model = new TagTemplatesModel(_host);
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
    public async Task A_new_template_is_saved_under_its_cleaned_name()
    {
        Assert.Null(await _model.SaveAsync("tmpl-m", null, "  Weekly sync  ", "# Sync\r\ntext"));

        Assert.Equal(["Weekly sync"], await _model.ListAsync("tmpl-m"));
        Assert.Equal("# Sync\ntext", await _model.ReadAsync("tmpl-m", "Weekly sync"));
        Assert.Equal(1, (await _model.CountsAsync())["tmpl-m"]);
        Assert.Equal(string.Empty, await _model.ReadAsync("tmpl-m", null));
    }

    [Fact]
    public async Task Saving_under_another_name_renames_the_template()
    {
        await _model.SaveAsync("tmpl-m", null, "Plan", "one");

        Assert.Null(await _model.SaveAsync("tmpl-m", "Plan", "Daily plan", "two"));

        Assert.Equal(["Daily plan"], await _model.ListAsync("tmpl-m"));
        Assert.Equal("two", await _model.ReadAsync("tmpl-m", "Daily plan"));
    }

    [Fact]
    public async Task A_name_another_template_has_or_no_file_could_have_is_refused()
    {
        await _model.SaveAsync("tmpl-m", null, "Plan", "one");
        await _model.SaveAsync("tmpl-m", null, "Retro", "two");

        Assert.NotNull(await _model.SaveAsync("tmpl-m", null, "plan", "x"));
        Assert.NotNull(await _model.SaveAsync("tmpl-m", "Retro", "PLAN", "x"));
        Assert.NotNull(await _model.SaveAsync("tmpl-m", null, "  ", "x"));
        Assert.NotNull(await _model.SaveAsync("tmpl-m", null, "..", "x"));
        Assert.Null(await _model.SaveAsync("tmpl-m", "Plan", "plan", "changed")); // its own name in another case

        Assert.Equal("changed", await _model.ReadAsync("tmpl-m", "plan"));
        Assert.Equal("two", await _model.ReadAsync("tmpl-m", "Retro"));
        Assert.Equal(2, (await _model.ListAsync("tmpl-m")).Count);
    }

    [Fact]
    public void A_new_template_gets_a_free_name()
    {
        var first = TagTemplatesModel.SuggestName([]);
        var second = TagTemplatesModel.SuggestName([first.ToUpperInvariant()]);
        Assert.Equal(first + " 2", second);
        Assert.Equal(first + " 3", TagTemplatesModel.SuggestName([first, second]));
    }

    [Fact]
    public async Task A_deleted_template_is_in_the_trash()
    {
        await _model.SaveAsync("tmpl-m", null, "Plan", "kept");

        await _model.DeleteAsync("tmpl-m", "Plan");

        Assert.Empty(await _model.ListAsync("tmpl-m"));
        Assert.Contains(Directory.EnumerateFiles(_host.Trash.TrashDirectory, "*.md", SearchOption.AllDirectories), f => File.ReadAllText(f) == "kept");
    }

    [Fact]
    public void Every_variable_is_offered_once_with_a_sample()
    {
        var groups = _model.Chips("tmpl-m");

        var chips = groups.SelectMany(g => g.Chips).ToList();
        Assert.Equal(NoteTemplate.Variables.Count, chips.Count);
        Assert.Equal(4, groups.Count);
        Assert.All(groups, g => Assert.False(string.IsNullOrEmpty(g.Title) || g.Title.StartsWith("Template_", StringComparison.Ordinal)));
        Assert.All(chips, c => Assert.True(c.Insert.StartsWith("{{", StringComparison.Ordinal) && c.Sample.Length > 0 && !c.Sample.Contains("{{", StringComparison.Ordinal), c.Insert));
        Assert.Contains(chips, c => c.Insert == "{{tag}}" && c.Sample == "tmpl-m");
    }
}
