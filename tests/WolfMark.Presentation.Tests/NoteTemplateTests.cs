using WolfMark.App;
using WolfMark.App.ViewModels;
using WolfMark.Core.Notes;

namespace WolfMark.Presentation.Tests;

/// <summary>
/// M9-05: a new note of a tag starts with the tag's template – at once when there is one, after a choice when there
/// are more; a note with text is changed only by a choice; a note that is only its template is not written.
/// </summary>
public sealed class NoteTemplateTests : IAsyncLifetime
{
    private readonly string _demo = Directory.CreateTempSubdirectory("wolfmark-templates-").FullName;
    private AppHost _host = null!;
    private NoteEditorViewModel _editor = null!;
    private readonly List<LoadRequest> _loads = [];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _host = await AppHost.CreateAsync(_demo);
        _host.StartBackground();
        await _host.DatabaseReady.WaitAsync(TimeSpan.FromSeconds(30), Ct);
        _editor = new NoteEditorViewModel(_host);
        _editor.LoadRequested += (_, load) => _loads.Add(load);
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

    private Task Template(string tag, string name, string text) => _host.Templates.SaveAsync(tag, name, text, Ct);

    private bool OnDisk => _editor.Path is { } path && File.Exists(_host.Engine.GetFullPath(path));

    [Fact]
    public async Task A_tag_without_templates_starts_an_empty_note()
    {
        await _editor.NewAsync("tmpl-none");

        Assert.Equal(string.Empty, _editor.Text);
        Assert.Empty(_editor.TemplateChoices);
    }

    [Fact]
    public async Task The_only_template_goes_in_at_once_with_the_caret_where_the_template_wants_it()
    {
        await Template("tmpl-one", "Plan", "# Plan {{tag}}\n\n{{cursor}}\n\n## Tasks\n");

        await _editor.NewAsync("tmpl-one");

        Assert.Equal("# Plan tmpl-one\n\n\n\n## Tasks\n", _editor.Text);
        Assert.Empty(_editor.TemplateChoices);
        Assert.Equal(new LoadRequest(_editor.Text, false, "# Plan tmpl-one\n\n".Length), _loads[^1]);
    }

    [Fact]
    public async Task A_note_that_is_only_its_template_is_not_written()
    {
        await Template("tmpl-one", "Plan", "# Plan\n");
        await _editor.NewAsync("tmpl-one");
        await _editor.FlushAsync(leaving: true);

        Assert.False(OnDisk);
        Assert.Equal(SaveState.Template, _editor.SaveState); // the header says why: only a template, saved with the first keystroke
        Assert.NotEqual(NoteTexts.SaveState(SaveState.New), NoteTexts.SaveState(_editor.SaveState));

        _editor.OnTextEdited(_editor.Text + "x");
        Assert.Equal(SaveState.Pending, _editor.SaveState);
        await _editor.FlushAsync();

        Assert.True(OnDisk);
        Assert.Equal(SaveState.Saved, _editor.SaveState);
        Assert.Equal("# Plan\nx", await File.ReadAllTextAsync(_host.Engine.GetFullPath(_editor.Path!), Ct));
    }

    [Fact]
    public async Task Several_templates_are_offered_and_the_chosen_one_goes_in()
    {
        await Template("tmpl-two", "Weekly", "# Weekly\n");
        await Template("tmpl-two", "Daily", "# Daily\n");

        await _editor.NewAsync("tmpl-two");
        Assert.Equal(string.Empty, _editor.Text);
        Assert.Equal(["Daily", "Weekly"], _editor.TemplateChoices);

        await _editor.ApplyTemplateAsync("Weekly");
        Assert.Equal("# Weekly\n", _editor.Text);
        Assert.Empty(_editor.TemplateChoices);
        Assert.False(OnDisk);
    }

    [Fact]
    public async Task No_template_and_typing_close_the_offer()
    {
        await Template("tmpl-two", "A", "a");
        await Template("tmpl-two", "B", "b");

        await _editor.NewAsync("tmpl-two");
        _editor.DismissTemplates();
        Assert.Empty(_editor.TemplateChoices);
        Assert.Equal(string.Empty, _editor.Text);

        await _editor.NewAsync("tmpl-two");
        _editor.OnTextEdited("x");
        Assert.Empty(_editor.TemplateChoices);
        Assert.Equal("x", _editor.Text);
    }

    [Fact]
    public async Task Changing_the_tag_of_a_blank_note_brings_the_new_tags_template()
    {
        await Template("tmpl-one", "Plan", "# Plan\n");
        await Template("tmpl-other", "Retro", "# Retro\n");

        await _editor.NewAsync(null);
        await _editor.ChangeTagAsync("tmpl-one");
        Assert.Equal("# Plan\n", _editor.Text);

        await _editor.ChangeTagAsync("tmpl-other"); // the first template was not touched: it is replaced
        Assert.Equal("# Retro\n", _editor.Text);

        Assert.Equal(SaveState.Template, _editor.SaveState);

        await _editor.ChangeTagAsync("tmpl-none"); // and taken away again by a tag that has none
        Assert.Equal(string.Empty, _editor.Text);
        Assert.Equal(SaveState.New, _editor.SaveState);

        await _editor.ChangeTagAsync(null);
        Assert.Equal(string.Empty, _editor.Text);
        Assert.Empty(_editor.TemplateChoices);
        Assert.False(OnDisk);
    }

    [Fact]
    public async Task A_written_note_is_only_offered_templates_and_the_chosen_one_is_an_edit()
    {
        await Template("tmpl-one", "Plan", "\n## Plan\n");
        await _editor.NewAsync(null);
        _editor.OnTextEdited("my own text");
        await _editor.FlushAsync();

        await _editor.ChangeTagAsync("tmpl-one");
        Assert.Equal("my own text", _editor.Text);
        Assert.Equal(["Plan"], _editor.TemplateChoices);

        TemplateInsert? asked = null;
        _editor.InsertRequested += (_, insert) => asked = insert;
        await _editor.ApplyTemplateAsync("Plan");
        Assert.Equal(new TemplateInsert("\n## Plan\n", "\n## Plan\n".Length), asked); // the view puts it at the caret
        Assert.Equal("my own text", _editor.Text);
        Assert.Empty(_editor.TemplateChoices);
    }

    [Fact]
    public async Task Without_a_view_a_chosen_template_is_added_at_the_end_and_saved()
    {
        await Template("tmpl-one", "Plan", "\n## Plan\n");
        await _editor.NewAsync(null);
        _editor.OnTextEdited("my own text");
        await _editor.FlushAsync();
        await _editor.ChangeTagAsync("tmpl-one");

        await _editor.ApplyTemplateAsync("Plan");
        await _editor.FlushAsync();

        Assert.Equal("my own text\n## Plan\n", await File.ReadAllTextAsync(_host.Engine.GetFullPath(_editor.Path!), Ct));
    }

    [Fact]
    public async Task The_same_tag_in_another_case_asks_nothing()
    {
        await Template("tmpl-one", "Plan", "# Plan\n");
        await _editor.NewAsync(null);
        _editor.OnTextEdited("text");
        await _editor.ChangeTagAsync("tmpl-one");
        _editor.DismissTemplates();

        await _editor.ChangeTagAsync("Tmpl-One");
        Assert.Empty(_editor.TemplateChoices);
    }

    [Fact]
    public async Task Opening_another_note_drops_the_offer()
    {
        await Template("tmpl-two", "A", "a");
        await Template("tmpl-two", "B", "b");
        var other = await _host.Engine.CreateAsync(new DateTime(2026, 11, 16, 14, 3, 0), "praca", "# Other", Ct);

        await _editor.NewAsync("tmpl-two");
        await _editor.OpenAsync(other);

        Assert.Empty(_editor.TemplateChoices);
        Assert.Equal("# Other", _editor.Text);
    }

    [Fact]
    public async Task A_template_deleted_meanwhile_leaves_the_note_as_it_is()
    {
        await Template("tmpl-two", "A", "a");
        await Template("tmpl-two", "B", "b");
        await _editor.NewAsync("tmpl-two");
        await _host.Templates.DeleteAsync("tmpl-two", "A", Ct);

        await _editor.ApplyTemplateAsync("A");

        Assert.Equal(string.Empty, _editor.Text);
        Assert.Empty(_editor.TemplateChoices);
    }

    [Fact]
    public async Task The_previous_note_of_the_tag_gives_its_link_number_and_open_tasks()
    {
        var yesterday = DateTime.Now.AddDays(-1);
        var before = await _host.Engine.CreateAsync(yesterday.AddHours(-1), "tmpl-plan", "# Plan 6\n- [ ] older task", Ct);
        var last = await _host.Engine.CreateAsync(yesterday, "tmpl-plan", "# Plan 7\n- [x] done\n- [ ] carry me over", Ct);
        await _host.Engine.CreateAsync(yesterday.AddMinutes(1), "tmpl-other", "# Plan 99\n- [ ] not mine", Ct);
        await _host.Indexer.ApplyAsync([before.RelativePath, last.RelativePath], [], Ct);
        await Template("tmpl-plan", "Plan", "# Plan {{number}}\nBefore: {{previous}}\n{{open.tasks}}\n");

        await _editor.NewAsync("tmpl-plan");

        var link = last.RelativePath[..^NoteName.Extension.Length];
        Assert.Equal($"# Plan 8\nBefore: [[{link}]]\n- [ ] carry me over\n", _editor.Text);
    }

    [Fact]
    public async Task Templates_follow_a_tag_renamed_in_settings()
    {
        await Template("tmpl-one", "Plan", "# Plan\n");
        var main = new MainViewModel(_host);

        await main.RenameTagAsync("tmpl-one", "tmpl-renamed", null);

        Assert.Empty(await _host.Templates.ListAsync("tmpl-one", Ct));
        Assert.Equal(["Plan"], await _host.Templates.ListAsync("tmpl-renamed", Ct));
    }
}
