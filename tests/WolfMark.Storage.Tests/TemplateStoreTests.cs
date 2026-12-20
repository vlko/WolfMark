using WolfMark.Storage.Tags;
using WolfMark.Storage.Trash;

namespace WolfMark.Storage.Tests;

/// <summary>Templates of notes on disk (M9-05): files under <c>.wolfmark/templates/&lt;tag&gt;</c>.</summary>
public sealed class TemplateStoreTests : IDisposable
{
    private readonly TempDirectory _dir = new();
    private readonly NoteTrash _trash;
    private readonly TemplateStore _store;
    private readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    public TemplateStoreTests()
    {
        _trash = new NoteTrash(_dir.Path, TimeProvider.System);
        _store = new TemplateStore(_dir.Path, _trash);
    }

    public void Dispose() => _dir.Dispose();

    private string FileOf(string tag, string name) => Path.Combine(_dir.Path, ".wolfmark", "templates", tag, name + ".md");

    [Fact]
    public async Task A_saved_template_is_a_file_named_after_it()
    {
        await _store.SaveAsync("meeting", "Weekly sync", "# Sync {{date}}\n", _ct);
        await _store.SaveAsync("meeting", "1 on 1", "# 1:1\r\ntext", _ct);

        Assert.Equal("# Sync {{date}}\n", await File.ReadAllTextAsync(FileOf("meeting", "Weekly sync"), _ct));
        Assert.Equal(["1 on 1", "Weekly sync"], await _store.ListAsync("meeting", _ct));
        Assert.Equal("# 1:1\ntext", await _store.ReadAsync("meeting", "1 on 1", _ct));
        Assert.Empty(await _store.ListAsync("other", _ct));
        Assert.Null(await _store.ReadAsync("meeting", "none", _ct));
        Assert.Empty(Directory.EnumerateFiles(Path.GetDirectoryName(FileOf("meeting", "x"))!, "*.tmp"));
    }

    [Fact]
    public async Task Saving_again_rewrites_the_same_file_whatever_the_case()
    {
        await _store.SaveAsync("Meeting", "Plan", "one", _ct);
        await _store.SaveAsync("meeting", "plan", "two", _ct);

        Assert.Equal(["Plan"], await _store.ListAsync("MEETING", _ct));
        Assert.Equal("two", await _store.ReadAsync("meeting", "PLAN", _ct));
        Assert.Single(Directory.EnumerateDirectories(_store.TemplatesDirectory));
    }

    [Fact]
    public async Task Tags_with_templates_are_counted()
    {
        Assert.Empty(await _store.CountsAsync(_ct));
        await _store.SaveAsync("meeting", "A", "a", _ct);
        await _store.SaveAsync("meeting", "B", "b", _ct);
        await _store.SaveAsync("plan", "Day", "d", _ct);
        Directory.CreateDirectory(Path.Combine(_store.TemplatesDirectory, "empty"));
        await File.WriteAllTextAsync(Path.Combine(_store.TemplatesDirectory, "meeting", "notes.txt"), "not a template", _ct);

        var counts = await _store.CountsAsync(_ct);
        Assert.Equal(2, counts.Count);
        Assert.Equal(2, counts["Meeting"]);
        Assert.Equal(1, counts["plan"]);
    }

    [Theory]
    [InlineData("Weekly sync", "Weekly sync")]
    [InlineData("  Plán dňa  ", "Plán dňa")]
    [InlineData("a/b\\c", "c")]
    [InlineData("what?*", "what")]
    [InlineData("..", null)]
    [InlineData("", null)]
    [InlineData("   ", null)]
    [InlineData(null, null)]
    [InlineData("CON", null)]
    public void A_template_name_is_a_safe_file_name(string? typed, string? expected) =>
        Assert.Equal(expected, TemplateStore.CleanName(typed));

    [Fact]
    public async Task A_name_that_is_not_clean_is_refused()
    {
        await Assert.ThrowsAsync<ArgumentException>(() => _store.SaveAsync("meeting", "../outside", "x", _ct));
        await Assert.ThrowsAsync<ArgumentException>(() => _store.SaveAsync("not a tag!", "Plan", "x", _ct));
        Assert.False(Directory.Exists(_store.TemplatesDirectory) && Directory.EnumerateFileSystemEntries(_store.TemplatesDirectory).Any());
    }

    [Fact]
    public async Task Renaming_keeps_the_text_and_never_takes_another_templates_name()
    {
        await _store.SaveAsync("meeting", "A", "a", _ct);
        await _store.SaveAsync("meeting", "B", "b", _ct);

        Assert.False(await _store.RenameAsync("meeting", "A", "b", _ct));
        Assert.False(await _store.RenameAsync("meeting", "missing", "C", _ct));
        Assert.True(await _store.RenameAsync("meeting", "A", "Agenda", _ct));
        Assert.True(await _store.RenameAsync("meeting", "B", "b", _ct)); // only the case

        Assert.Equal(["Agenda", "b"], await _store.ListAsync("meeting", _ct));
        Assert.Equal("a", await _store.ReadAsync("meeting", "Agenda", _ct));
    }

    [Fact]
    public async Task A_deleted_template_is_in_the_trash()
    {
        await _store.SaveAsync("meeting", "A", "kept in the trash", _ct);
        await _store.DeleteAsync("meeting", "A", _ct);
        await _store.DeleteAsync("meeting", "A", _ct); // gone already: nothing happens

        Assert.Empty(await _store.ListAsync("meeting", _ct));
        var trashed = Assert.Single(Directory.EnumerateFiles(_trash.TrashDirectory, "*.md", SearchOption.AllDirectories));
        Assert.Equal("kept in the trash", await File.ReadAllTextAsync(trashed, _ct));
    }

    [Fact]
    public async Task Templates_follow_a_renamed_tag()
    {
        await _store.SaveAsync("meeting", "A", "a", _ct);
        await _store.MoveTagAsync("meeting", "sync", _ct);
        await _store.MoveTagAsync("nothing", "else", _ct);

        Assert.Empty(await _store.ListAsync("meeting", _ct));
        Assert.Equal(["A"], await _store.ListAsync("sync", _ct));

        await _store.MoveTagAsync("sync", "Sync", _ct); // only the case of the tag
        Assert.Equal(["A"], await _store.ListAsync("sync", _ct));
        Assert.Equal("Sync", Path.GetFileName(Assert.Single(Directory.EnumerateDirectories(_store.TemplatesDirectory))));
        Assert.Equal("a", await _store.ReadAsync("Sync", "A", _ct));

        await _store.MoveTagAsync("Sync", "Sync", _ct); // the same name: nothing to do
        Assert.Equal(["A"], await _store.ListAsync("Sync", _ct));
    }

    [Fact]
    public async Task Merged_tags_keep_both_templates_of_one_name()
    {
        await _store.SaveAsync("meeting", "Plan", "from meeting", _ct);
        await _store.SaveAsync("meeting", "Agenda", "agenda", _ct);
        await _store.SaveAsync("sync", "Plan", "from sync", _ct);

        await _store.MoveTagAsync("meeting", "sync", _ct);

        Assert.Equal(["Agenda", "Plan", "Plan (meeting)"], await _store.ListAsync("sync", _ct));
        Assert.Equal("from sync", await _store.ReadAsync("sync", "Plan", _ct));
        Assert.Equal("from meeting", await _store.ReadAsync("sync", "Plan (meeting)", _ct));
        Assert.Single(Directory.EnumerateDirectories(_store.TemplatesDirectory));
    }

    [Fact]
    public async Task The_templates_of_a_removed_tag_go_to_the_trash()
    {
        await _store.SaveAsync("meeting", "A", "a", _ct);
        await _store.MoveTagAsync("meeting", null, _ct);

        Assert.Empty(await _store.CountsAsync(_ct));
        Assert.Single(Directory.EnumerateFiles(_trash.TrashDirectory, "A.md", SearchOption.AllDirectories));
    }
}
