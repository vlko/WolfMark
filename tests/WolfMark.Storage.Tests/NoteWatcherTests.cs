using Microsoft.Extensions.Logging.Abstractions;
using WolfMark.Core.Events;
using WolfMark.Storage.Watching;

namespace WolfMark.Storage.Tests;

public sealed class NoteWatcherTests
{
    private static readonly DateTime At = new(2026, 10, 15, 14, 3, 0);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<List<NoteEvent>> CollectAsync(EngineFixture f, TimeSpan quiet)
    {
        var events = new List<NoteEvent>();
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        cts.CancelAfter(quiet);
        try
        {
            while (await f.Events.WaitToReadAsync(cts.Token))
            {
                while (f.Events.TryRead(out var e))
                {
                    events.Add(e);
                }
            }
        }
        catch (OperationCanceledException) when (!Ct.IsCancellationRequested)
        {
        }

        return events;
    }

    [Fact]
    public async Task External_edit_raises_exactly_one_change()
    {
        using var f = new EngineFixture();
        var path = await f.Engine.CreateAsync(At, "praca", "v1", Ct);
        f.DrainEvents();

        // The production debounce: with 150 ms a stalled CI runner can split the three writes below.
        await using var watcher = new NoteWatcher(f.Engine, f.Hub, TimeProvider.System, NullLogger<NoteWatcher>.Instance, TimeSpan.FromMilliseconds(300));
        watcher.Start();

        // An editor typically writes several times in quick succession.
        var full = f.Engine.GetFullPath(path);
        await File.WriteAllTextAsync(full, "v2", Ct);
        await File.AppendAllTextAsync(full, " more", Ct);
        await File.AppendAllTextAsync(full, " and more", Ct);

        var events = await CollectAsync(f, TimeSpan.FromSeconds(1.5));
        var change = Assert.IsType<NoteChanged>(Assert.Single(events));
        Assert.Equal(ChangeOrigin.External, change.Origin);
        Assert.Equal(path, change.Path);
    }

    [Fact]
    public async Task Late_notification_of_reported_content_raises_nothing()
    {
        // Windows can deliver another Changed for the same write after the debounce (seen on the CI runner).
        using var f = new EngineFixture();
        var path = await f.Engine.CreateAsync(At, "praca", "v1", Ct);
        f.DrainEvents();
        await using var watcher = new NoteWatcher(f.Engine, f.Hub, TimeProvider.System, NullLogger<NoteWatcher>.Instance, TimeSpan.FromMilliseconds(150));
        watcher.Start();
        var full = f.Engine.GetFullPath(path);

        await File.WriteAllTextAsync(full, "v2", Ct);
        Assert.IsType<NoteChanged>(Assert.Single(await CollectAsync(f, TimeSpan.FromSeconds(1))));

        await File.WriteAllTextAsync(full, "v2", Ct); // same content again
        Assert.Empty(await CollectAsync(f, TimeSpan.FromSeconds(1)));

        await File.WriteAllTextAsync(full, "v3", Ct);
        Assert.IsType<NoteChanged>(Assert.Single(await CollectAsync(f, TimeSpan.FromSeconds(1))));
    }

    [Fact]
    public async Task Reported_content_after_own_save_is_a_change_again()
    {
        using var f = new EngineFixture();
        var path = await f.Engine.CreateAsync(At, "praca", "v1", Ct);
        f.DrainEvents();
        await using var watcher = new NoteWatcher(f.Engine, f.Hub, TimeProvider.System, NullLogger<NoteWatcher>.Instance, TimeSpan.FromMilliseconds(150));
        watcher.Start();
        var full = f.Engine.GetFullPath(path);

        await File.WriteAllTextAsync(full, "external", Ct);
        Assert.IsType<NoteChanged>(Assert.Single(await CollectAsync(f, TimeSpan.FromSeconds(1))));

        await f.Engine.SaveAsync(path, "mine", Ct);
        Assert.All(await CollectAsync(f, TimeSpan.FromSeconds(1)), e => Assert.Equal(ChangeOrigin.Local, e.Origin));

        // The other machine's version comes back over our save: the editor must hear about it.
        await File.WriteAllTextAsync(full, "external", Ct);
        var change = Assert.IsType<NoteChanged>(Assert.Single(await CollectAsync(f, TimeSpan.FromSeconds(1))));
        Assert.Equal(ChangeOrigin.External, change.Origin);
    }

    [Fact]
    public async Task Recreated_note_with_the_same_content_is_reported()
    {
        using var f = new EngineFixture();
        await using var watcher = new NoteWatcher(f.Engine, f.Hub, TimeProvider.System, NullLogger<NoteWatcher>.Instance, TimeSpan.FromMilliseconds(150));
        Directory.CreateDirectory(f.Engine.GetDayDirectory(new DateOnly(2026, 10, 15)));
        watcher.Start();
        var full = Path.Combine(f.Root, "2026", "10", "15", "0800.md");

        await File.WriteAllTextAsync(full, "hello", Ct);
        Assert.IsType<NoteCreated>(Assert.Single(await CollectAsync(f, TimeSpan.FromSeconds(1))));
        File.Delete(full);
        Assert.IsType<NoteDeleted>(Assert.Single(await CollectAsync(f, TimeSpan.FromSeconds(1))));
        await File.WriteAllTextAsync(full, "hello", Ct);
        Assert.IsType<NoteCreated>(Assert.Single(await CollectAsync(f, TimeSpan.FromSeconds(1))));
    }

    [Fact]
    public async Task A_note_moved_into_a_hidden_folder_is_reported_as_deleted()
    {
        using var f = new EngineFixture();
        var path = await f.Engine.CreateAsync(At, "praca", "v1", Ct);
        Directory.CreateDirectory(Path.Combine(f.Root, ".archive"));
        f.DrainEvents();
        await using var watcher = new NoteWatcher(f.Engine, f.Hub, TimeProvider.System, NullLogger<NoteWatcher>.Instance, TimeSpan.FromMilliseconds(150));
        watcher.Start();

        File.Move(f.Engine.GetFullPath(path), Path.Combine(f.Root, ".archive", "praca_1403.md"));

        var deleted = Assert.IsType<NoteDeleted>(Assert.Single(await CollectAsync(f, TimeSpan.FromSeconds(1))));
        Assert.Equal(path, deleted.Path);
    }

    [Fact]
    public async Task Two_renames_in_a_row_are_one_rename_from_the_first_name()
    {
        using var f = new EngineFixture();
        var path = await f.Engine.CreateAsync(At, "praca", "v1", Ct);
        f.DrainEvents();
        await using var watcher = new NoteWatcher(f.Engine, f.Hub, TimeProvider.System, NullLogger<NoteWatcher>.Instance, TimeSpan.FromMilliseconds(300));
        watcher.Start();
        var day = Path.GetDirectoryName(f.Engine.GetFullPath(path))!;

        File.Move(Path.Combine(day, "praca_1403.md"), Path.Combine(day, "robota_1403.md"));
        File.Move(Path.Combine(day, "robota_1403.md"), Path.Combine(day, "doma_1403.md"));

        var renamed = Assert.IsType<NoteRenamed>(Assert.Single(await CollectAsync(f, TimeSpan.FromSeconds(1.5))));
        Assert.Equal("2026/10/15/praca_1403.md", renamed.OldPath.RelativePath);
        Assert.Equal("2026/10/15/doma_1403.md", renamed.NewPath.RelativePath);
    }

    [Fact]
    public async Task A_file_set_back_to_what_the_app_saved_earlier_is_a_change()
    {
        using var f = new EngineFixture();
        var path = await f.Engine.CreateAsync(At, "praca", "mine", Ct);
        f.DrainEvents();
        await using var watcher = new NoteWatcher(f.Engine, f.Hub, TimeProvider.System, NullLogger<NoteWatcher>.Instance, TimeSpan.FromMilliseconds(150));
        watcher.Start();
        var full = f.Engine.GetFullPath(path);

        await File.WriteAllTextAsync(full, "theirs", Ct);
        Assert.IsType<NoteChanged>(Assert.Single(await CollectAsync(f, TimeSpan.FromSeconds(1))));

        // The other machine goes back to the text this app wrote: the editor shows "theirs" and must hear about it.
        await File.WriteAllTextAsync(full, "mine", Ct);
        var change = Assert.IsType<NoteChanged>(Assert.Single(await CollectAsync(f, TimeSpan.FromSeconds(1))));
        Assert.Equal(ChangeOrigin.External, change.Origin);
    }

    [Fact]
    public async Task A_deleted_folder_with_a_dot_in_its_name_is_rescanned()
    {
        using var f = new EngineFixture();
        var folder = Path.Combine(f.Root, "old.notes");
        Directory.CreateDirectory(folder);
        await using var watcher = new NoteWatcher(f.Engine, f.Hub, TimeProvider.System, NullLogger<NoteWatcher>.Instance, TimeSpan.FromMilliseconds(150));
        watcher.Start();

        Directory.Delete(folder);

        var rescan = Assert.IsType<RescanRequested>(Assert.Single(await CollectAsync(f, TimeSpan.FromSeconds(1))));
        Assert.Equal("old.notes", rescan.RelativeDirectory);
    }

    [Fact]
    public async Task After_a_watcher_error_the_folder_is_rescanned_and_watched_again()
    {
        using var f = new EngineFixture();
        Directory.CreateDirectory(f.Engine.GetDayDirectory(new DateOnly(2026, 10, 15)));
        await using var watcher = new NoteWatcher(f.Engine, f.Hub, TimeProvider.System, NullLogger<NoteWatcher>.Instance, TimeSpan.FromMilliseconds(150))
        {
            RearmDelay = TimeSpan.FromMilliseconds(50),
        };
        watcher.Start();

        watcher.OnWatcherError(new IOException("network name no longer available"));
        var rescans = await CollectAsync(f, TimeSpan.FromSeconds(1.5));
        Assert.NotEmpty(rescans);
        Assert.All(rescans, e => Assert.Null(Assert.IsType<RescanRequested>(e).RelativeDirectory));

        await File.WriteAllTextAsync(Path.Combine(f.Root, "2026", "10", "15", "0800.md"), "hello", Ct);
        Assert.IsType<NoteCreated>(Assert.Single(await CollectAsync(f, TimeSpan.FromSeconds(1))));
    }

    [Fact]
    public async Task Own_save_raises_no_external_event()
    {
        using var f = new EngineFixture();
        var path = await f.Engine.CreateAsync(At, null, "v1", Ct);

        await using var watcher = new NoteWatcher(f.Engine, f.Hub, TimeProvider.System, NullLogger<NoteWatcher>.Instance, TimeSpan.FromMilliseconds(150));
        watcher.Start();
        f.DrainEvents();

        await f.Engine.SaveAsync(path, "v2", Ct);
        await f.Engine.SaveAsync(path, "v3", Ct);
        var renamed = await f.Engine.ChangeTagAsync(path, "praca", Ct);
        await f.Engine.DeleteAsync(renamed, Ct);

        var events = await CollectAsync(f, TimeSpan.FromSeconds(1.5));
        Assert.All(events, e => Assert.Equal(ChangeOrigin.Local, e.Origin));
        Assert.Equal(4, events.Count);
    }

    [Fact]
    public async Task A_note_replaced_by_another_file_is_reported_for_that_note()
    {
        // How a sync client brings a new version: the download lands beside the note and is moved over it.
        using var f = new EngineFixture();
        var path = await f.Engine.CreateAsync(At, "praca", "v1", Ct);
        f.DrainEvents();
        await using var watcher = new NoteWatcher(f.Engine, f.Hub, TimeProvider.System, NullLogger<NoteWatcher>.Instance, TimeSpan.FromMilliseconds(300));
        watcher.Start();
        var full = f.Engine.GetFullPath(path);
        var download = full + "~RF1a2b3c.TMP";

        await File.WriteAllTextAsync(download, "from the phone", Ct);
        File.Move(download, full, overwrite: true);

        // "Created" or "changed" depends on what the system tells of the move; the open editor reloads on either.
        var e = Assert.Single(await CollectAsync(f, TimeSpan.FromSeconds(2)));
        Assert.Equal(path.RelativePath, (e as NoteChanged)?.Path.RelativePath ?? Assert.IsType<NoteCreated>(e).Path.RelativePath);
        Assert.Equal(ChangeOrigin.External, e.Origin);
    }

    [Fact]
    public async Task A_note_deleted_and_written_again_at_once_is_a_change_not_a_new_note()
    {
        using var f = new EngineFixture();
        var path = await f.Engine.CreateAsync(At, "praca", "v1", Ct);
        f.DrainEvents();
        await using var watcher = new NoteWatcher(f.Engine, f.Hub, TimeProvider.System, NullLogger<NoteWatcher>.Instance, TimeSpan.FromMilliseconds(300));
        watcher.Start();
        var full = f.Engine.GetFullPath(path);

        File.Delete(full);
        await File.WriteAllTextAsync(full, "v2", Ct);

        var changed = Assert.IsType<NoteChanged>(Assert.Single(await CollectAsync(f, TimeSpan.FromSeconds(2))));
        Assert.Equal(path.RelativePath, changed.Path.RelativePath);
    }

    [Fact]
    public async Task A_note_gone_and_back_under_another_tag_is_one_rename()
    {
        // M11-17: a tag change from another device, delivered as a delete and a create instead of a rename.
        using var f = new EngineFixture();
        var path = await f.Engine.CreateAsync(At, "praca", "v1", Ct);
        f.DrainEvents();
        await using var watcher = new NoteWatcher(f.Engine, f.Hub, TimeProvider.System, NullLogger<NoteWatcher>.Instance, TimeSpan.FromMilliseconds(300));
        watcher.Start();
        var renamed = WolfMark.Core.Notes.NotePath.Create(path.Date!.Value, path.Name!.WithTag("doma"));

        File.Delete(f.Engine.GetFullPath(path));
        await File.WriteAllTextAsync(f.Engine.GetFullPath(renamed), "v1", Ct);

        var e = Assert.IsType<NoteRenamed>(Assert.Single(await CollectAsync(f, TimeSpan.FromSeconds(2))));
        Assert.Equal((path.RelativePath, renamed.RelativePath), (e.OldPath.RelativePath, e.NewPath.RelativePath));
        Assert.Equal(ChangeOrigin.External, e.Origin);
    }

    [Fact]
    public async Task A_deleted_note_and_a_new_one_of_another_moment_stay_two_changes()
    {
        using var f = new EngineFixture();
        var path = await f.Engine.CreateAsync(At, "praca", "v1", Ct);
        f.DrainEvents();
        await using var watcher = new NoteWatcher(f.Engine, f.Hub, TimeProvider.System, NullLogger<NoteWatcher>.Instance, TimeSpan.FromMilliseconds(300));
        watcher.Start();

        File.Delete(f.Engine.GetFullPath(path));
        await File.WriteAllTextAsync(Path.Combine(Path.GetDirectoryName(f.Engine.GetFullPath(path))!, "doma_1404.md"), "iná", Ct);

        var events = await CollectAsync(f, TimeSpan.FromSeconds(2));
        Assert.Equal(2, events.Count);
        Assert.Contains(events, e => e is NoteDeleted d && d.Path.RelativePath == path.RelativePath);
        Assert.Contains(events, e => e is NoteCreated c && c.Path.FileName == "doma_1404.md");
    }

    [Fact]
    public async Task External_create_and_delete()
    {
        using var f = new EngineFixture();
        await using var watcher = new NoteWatcher(f.Engine, f.Hub, TimeProvider.System, NullLogger<NoteWatcher>.Instance, TimeSpan.FromMilliseconds(150));
        Directory.CreateDirectory(f.Engine.GetDayDirectory(new DateOnly(2026, 10, 15)));
        watcher.Start();

        var full = Path.Combine(f.Root, "2026", "10", "15", "0800.md");
        await File.WriteAllTextAsync(full, "hello", Ct);
        var created = await CollectAsync(f, TimeSpan.FromSeconds(1));
        Assert.IsType<NoteCreated>(Assert.Single(created));

        File.Delete(full);
        var deleted = await CollectAsync(f, TimeSpan.FromSeconds(1));
        Assert.IsType<NoteDeleted>(Assert.Single(deleted));
    }

    [Fact]
    public async Task Tags_file_change_is_reported()
    {
        using var f = new EngineFixture();
        Directory.CreateDirectory(Path.Combine(f.Root, ".wolfmark"));
        await using var watcher = new NoteWatcher(f.Engine, f.Hub, TimeProvider.System, NullLogger<NoteWatcher>.Instance, TimeSpan.FromMilliseconds(150));
        watcher.Start();

        await File.WriteAllTextAsync(Path.Combine(f.Root, ".wolfmark", "tags.json"), "{}", Ct);
        var events = await CollectAsync(f, TimeSpan.FromSeconds(1));
        Assert.IsType<TagsChanged>(Assert.Single(events));
    }
}
