using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.Logging;
using WolfMark.App.Infrastructure;
using WolfMark.Core.Events;
using WolfMark.Core.Markdown;
using WolfMark.Core.Notes;
using WolfMark.Core.Settings;
using WolfMark.Core.Tags;
using WolfMark.Core.Text;

namespace WolfMark.App.ViewModels;

public enum SaveState
{
    New,
    Saved,
    Pending,
    Saving,
    Error,
    ReadOnly,

    /// <summary>A new note that holds only its template (M9-05): like <see cref="New"/>, not written until something is typed.</summary>
    Template,
}

/// <summary>
/// The open note (M4-05, M4-08, M4-09): autosave with 800 ms debounce, flush on focus loss / switch /
/// close, lazy file creation on the first character, tag change = rename, external change handling.
/// </summary>
internal sealed partial class NoteEditorViewModel : ObservableObject
{
    private static readonly TimeSpan AutosaveDelay = TimeSpan.FromMilliseconds(800);

    private readonly AppHost _host;
    private readonly ILogger _logger;
    private readonly Debouncer _autosave = new(AutosaveDelay);
    private readonly Debouncer _settingsSave = new(TimeSpan.FromSeconds(2));
    private readonly SemaphoreSlim _saveLock = new(1, 1);
    private readonly CloudSyncTracker _cloud;
    private bool _dirty;
    private bool _useCrLf;

    /// <summary>Hash of the file as this editor last read or wrote it; a save is refused when the disk has something else.</summary>
    private string? _diskHash;

    public NoteEditorViewModel(AppHost host)
    {
        _host = host;
        _logger = host.Loggers.CreateLogger<NoteEditorViewModel>();
        _cloud = new CloudSyncTracker(host.CloudSync, host.Time);
        _cloud.Changed += (generation, state) => UiThread.Post(() =>
        {
            if (generation == _cloud.Generation)
            {
                CloudState = state;
            }
        });
        Mode = host.Settings.Current.DefaultEditorMode;
    }

    /// <summary>Raised when the editor must show new content (open, reload).</summary>
    public event EventHandler<LoadRequest>? LoadRequested;

    /// <summary>
    /// The open note was changed somewhere else and, with nothing unsaved in it, loaded again without a question –
    /// the window says so for a moment.
    /// </summary>
    public event EventHandler? ReloadedFromDisk;

    /// <summary>Raised after the note got a (new) path – history highlights it.</summary>
    public event EventHandler? PathChanged;

    /// <summary>
    /// An edit of the open text asked for from outside the editor (a task ticked off in the list): the view applies
    /// it in the editor control, so it is one undo step and the caret stays where it was.
    /// </summary>
    public event EventHandler<TextEdit>? EditRequested;

    /// <summary>
    /// A template chosen for a note that already has text (M9-05): the view puts it in at the caret, as one undo
    /// step. Without a view (tests) it is added at the end.
    /// </summary>
    public event EventHandler<TemplateInsert>? InsertRequested;

    /// <summary>
    /// The templates the note's tag offers right now – the strip above the editor lists them (M9-05). Empty when
    /// there is nothing to choose: no templates, one that went in at once, a choice made, or the first typed character.
    /// </summary>
    [ObservableProperty]
    public partial IReadOnlyList<string> TemplateChoices { get; private set; } = [];

    private string? _templateText; // the template the note started with, while nothing else was typed

    [ObservableProperty]
    public partial NotePath? Path { get; private set; }

    [ObservableProperty]
    public partial bool IsPersisted { get; private set; }

    [ObservableProperty]
    public partial string? Tag { get; private set; }

    [ObservableProperty]
    public partial DateTime CreatedAt { get; private set; }

    /// <summary>Last modification (file mtime, or the last save); null for a note not yet created.</summary>
    [ObservableProperty]
    public partial DateTime? ModifiedAt { get; private set; }

    [ObservableProperty]
    public partial SaveState SaveState { get; private set; } = SaveState.New;

    /// <summary>
    /// Whether OneDrive has the note's file as it is on disk (M8-07). Unknown where nothing can tell: notes outside
    /// OneDrive, not on Windows, a note not saved yet.
    /// </summary>
    [ObservableProperty]
    public partial WolfMark.Storage.CloudSyncState CloudState { get; private set; }

    [ObservableProperty]
    public partial bool IsReadOnly { get; private set; }

    [ObservableProperty]
    public partial bool IsClaudeCode { get; private set; }

    [ObservableProperty]
    public partial bool IsNonStandard { get; private set; }

    [ObservableProperty]
    public partial NotePath? ConflictOriginal { get; private set; }

    [ObservableProperty]
    public partial bool ExternalChangePending { get; private set; }

    [ObservableProperty]
    public partial bool IsDeletedExternally { get; private set; }

    /// <summary>
    /// Both versions of a conflict are in the text, the differences between markers (ADR 0020): the note is not
    /// written until the markers are gone.
    /// </summary>
    [ObservableProperty]
    public partial bool IsMerging { get; private set; }

    private EditorMode? _modeBeforeMerge;

    /// <summary>
    /// The markers are shown as they are written: in formatted mode the closing one (<c>&gt;&gt;&gt;&gt;&gt;&gt;&gt;</c>)
    /// would look like a quote. The mode the user had comes back with the last marker gone.
    /// </summary>
    partial void OnIsMergingChanged(bool value)
    {
        if (value)
        {
            _modeBeforeMerge = Mode;
            Mode = EditorMode.Raw;
        }
        else if (_modeBeforeMerge is { } before)
        {
            _modeBeforeMerge = null;
            if (Mode == EditorMode.Raw)
            {
                Mode = before;
            }
        }
    }

    [ObservableProperty]
    public partial EditorMode Mode { get; set; }

    public string Text { get; private set; } = string.Empty;

    public DateOnly Day => Path?.Date ?? DateOnly.FromDateTime(CreatedAt);

    /// <param name="line">Line to put the caret on (0-based) instead of the start or the end – a task from the list.</param>
    /// <param name="keepView">The same note again (reloaded from disk): the view stays where it is.</param>
    public async Task OpenAsync(NotePath path, bool caretToEnd = true, int? line = null, bool keepView = false)
    {
        await FlushAsync(leaving: true);
        if (!keepView)
        {
            ClearTemplates(); // another note: the question about a template went with the one before
        }

        string text;
        string hash;
        try
        {
            (text, hash) = await Task.Run(() => _host.Engine.ReadSnapshotAsync(path, _host.ShutdownToken));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LogOpenFailed(ex, path.RelativePath);
            return;
        }

        var file = await Task.Run(() => _host.Engine.GetFile(path));
        var created = path.CreatedAt ?? file?.CreatedAtLocal ?? DateTime.Now;
        ModifiedAt = file?.LastWriteTimeUtc.ToLocalTime().DateTime;

        _useCrLf = text.Contains("\r\n", StringComparison.Ordinal);
        Text = text.Replace("\r\n", "\n");
        _diskHash = hash;
        _dirty = false;
        Path = path;
        IsPersisted = true;
        Tag = path.Tag;
        CreatedAt = created;
        IsNonStandard = !path.IsStandard;
        ConflictOriginal = path.ConflictOriginal;
        IsClaudeCode = IsClaudeCodeNote(path, Text);
        IsReadOnly = IsClaudeCode;
        ExternalChangePending = false;
        IsDeletedExternally = false;
        IsMerging = false;
        SaveState = IsReadOnly ? SaveState.ReadOnly : SaveState.Saved;
        LoadRequested?.Invoke(this, new LoadRequest(Text, caretToEnd && line is null, line is { } l ? TaskLines.LineStart(Text, l) : null, keepView));
        PathChanged?.Invoke(this, EventArgs.Empty);
        RememberLastNote();
        TrackCloud();
    }

    /// <summary>Asks anew whether OneDrive has the note's file: another note is open, or this one was just written.</summary>
    /// <summary>
    /// The window is back: OneDrive may have finished long after the last question (it was paused, the computer was
    /// offline), so the open note is asked about once more.
    /// </summary>
    public void RefreshCloudState() => TrackCloud(sameFile: true);

    /// <param name="sameFile">
    /// The same file was written again: what is shown stays until the answer comes, so the text next to the tag does
    /// not blink with every autosave.
    /// </param>
    private void TrackCloud(bool sameFile = false)
    {
        if (!_cloud.IsAvailable)
        {
            return;
        }

        if (!sameFile)
        {
            CloudState = WolfMark.Storage.CloudSyncState.Unknown;
        }

        _cloud.Track(IsPersisted && Path is { } path ? _host.Engine.GetFullPath(path) : null);
    }

    /// <summary>New note in today's folder; the file is created on the first typed character (M4-09).</summary>
    public async Task NewAsync(string? tag, string initialText = "")
    {
        await FlushAsync(leaving: true);
        var now = DateTime.Now;
        _useCrLf = false;
        _diskHash = null;
        Path = _host.Engine.ProposeNewPath(now, tag);
        IsPersisted = false;
        Tag = tag;
        CreatedAt = now;
        ModifiedAt = null;
        IsNonStandard = false;
        ConflictOriginal = null;
        IsClaudeCode = false;
        IsReadOnly = false;
        ExternalChangePending = false;
        IsDeletedExternally = false;
        IsMerging = false;
        Text = initialText;
        _dirty = initialText.Length > 0;
        SaveState = SaveState.New;
        TrackCloud();
        ClearTemplates();
        LoadRequested?.Invoke(this, new LoadRequest(initialText, true));
        PathChanged?.Invoke(this, EventArgs.Empty);
        if (_dirty)
        {
            await SaveAsync(CancellationToken.None);
        }
        else
        {
            await OfferTemplatesAsync();
        }
    }

    // ------------------------------------------------------------------ templates (M9-05, ADR 0024)

    /// <summary>Nothing of the user's own in the note yet: no text, or only the template it started with.</summary>
    private bool IsBlank => Text.Length == 0 || (!IsPersisted && _templateText is not null && Text == _templateText);

    private void ClearTemplates()
    {
        _templateText = null;
        TemplateChoices = [];
    }

    /// <summary>
    /// After a new note or a change of the tag: a blank note takes the tag's only template at once, otherwise the
    /// templates are offered. A written note is never changed without a choice.
    /// </summary>
    private async Task OfferTemplatesAsync()
    {
        var (path, tag) = (Path, Tag);
        TemplateChoices = [];
        if (IsReadOnly || IsMerging || path is null)
        {
            return;
        }

        IReadOnlyList<string> names = [];
        if (tag is not null)
        {
            try
            {
                names = await _host.Templates.ListAsync(tag, _host.ShutdownToken);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException)
            {
                names = [];
            }
        }

        if (!Equals(Path, path) || Tag != tag)
        {
            return; // another note by now
        }

        if (names.Count == 1 && IsBlank)
        {
            await ApplyTemplateAsync(names[0]);
        }
        else if (names.Count > 0)
        {
            TemplateChoices = names;
        }
        else if (_templateText is not null && IsBlank)
        {
            // The template of the tag the note had before, untouched: the new tag has none, the note is empty again.
            _templateText = null;
            Text = string.Empty;
            SaveState = SaveState.New;
            LoadRequested?.Invoke(this, new LoadRequest(string.Empty, true));
        }
    }

    /// <summary>Fills the template in and puts it into the note: as its text when the note is blank, at the caret otherwise.</summary>
    public async Task ApplyTemplateAsync(string name)
    {
        var (path, tag) = (Path, Tag);
        TemplateChoices = [];
        if (tag is null || path is null || IsReadOnly)
        {
            return;
        }

        ExpandedTemplate? filled;
        try
        {
            filled = await TemplateFiller.FillAsync(_host, tag, name, CreatedAt, _host.ShutdownToken);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            filled = null;
        }

        if (filled is not { } template || !Equals(Path, path) || Tag != tag)
        {
            return; // the template is gone, or the editor shows another note by now
        }

        if (IsBlank && !IsPersisted)
        {
            // Not an edit: a note that is only its template is not written – the file comes with the first typed character.
            Text = template.Text;
            _templateText = template.Text;
            SaveState = SaveState.Template; // there is text, but none of the user's: say why nothing is saved
            LoadRequested?.Invoke(this, new LoadRequest(template.Text, CaretToEnd: false, template.Caret));
        }
        else if (InsertRequested is { } insert)
        {
            insert(this, new TemplateInsert(template.Text, template.Caret));
        }
        else
        {
            OnTextEdited(Text + template.Text);
        }
    }

    /// <summary>"No template", Esc.</summary>
    public void DismissTemplates() => TemplateChoices = [];

    public void OnTextEdited(string text)
    {
        if (IsReadOnly)
        {
            return;
        }

        Text = text;
        _dirty = true;
        SaveState = SaveState.Pending;
        if (TemplateChoices.Count > 0)
        {
            TemplateChoices = []; // typing answers the question
        }

        _autosave.Schedule(SaveAsync);
    }

    /// <summary>
    /// Ticks the open task on <paramref name="line"/> off in the open note (M9-01) – as an edit of the editor, saved
    /// like typing. False when the note is read-only or has no such open task any more.
    /// </summary>
    public bool CompleteTask(int line, string text)
    {
        if (IsReadOnly || TaskLines.FindBox(Text, line, text) is not { } box)
        {
            return false;
        }

        if (EditRequested is { } apply)
        {
            // The selection is the view's to fill in: this edit has the same length, the caret need not move.
            apply(this, new TextEdit(box + 1, 1, "x", box + 3, 0));
        }
        else
        {
            OnTextEdited(string.Concat(Text.AsSpan(0, box + 1), "x", Text.AsSpan(box + 2)));
        }

        return true;
    }

    /// <summary>Saves pending changes now (focus loss, note switch, window close).</summary>
    /// <param name="leaving">
    /// The editor is about to drop this text (another note, exit). With an unanswered external change the text is then
    /// saved as a note of its own – neither version is lost; otherwise it waits for the answer.
    /// </param>
    public async Task FlushAsync(bool leaving = false)
    {
        _autosave.Cancel();
        if (!_dirty)
        {
            return;
        }

        if (leaving && (ExternalChangePending || (IsMerging && LineDiff.HasMarkers(Text))))
        {
            // Neither an unanswered change nor a half-merged text goes into the note: it becomes one of its own.
            await SaveAsCopyAsync();
        }
        else
        {
            await SaveAsync(CancellationToken.None);
        }
    }

    /// <remarks>A started save always completes; the token only exists to fit the debouncer signature.</remarks>
    private Task SaveAsync(CancellationToken ct) => SaveAsync(overwrite: false);

    /// <param name="overwrite">"Keep mine": write even though the file changed on disk.</param>
    private async Task SaveAsync(bool overwrite)
    {
        await _saveLock.WaitAsync(CancellationToken.None);
        try
        {
            if (!_dirty || IsReadOnly || Path is null)
            {
                return;
            }

            if (ExternalChangePending && !overwrite)
            {
                return; // the user decides which version stays (M4-08)
            }

            var text = Text;
            if (IsMerging)
            {
                if (LineDiff.HasMarkers(text))
                {
                    SaveState = SaveState.Pending;
                    return; // both versions are still in the text (ADR 0020)
                }

                IsMerging = false;
            }

            WolfMark.Core.Diagnostics.EditorTrace.Current?.Mark("autosave");
            var content = _useCrLf ? text.Replace("\n", "\r\n", StringComparison.Ordinal) : text;
            if (!IsPersisted)
            {
                if (string.IsNullOrWhiteSpace(text))
                {
                    _dirty = false;
                    SaveState = SaveState.New;
                    return; // empty notes never become files
                }

                SaveState = SaveState.Saving;
                var createdAt = CreatedAt;
                var tag = Tag;
                Path = await Task.Run(() => _host.Engine.CreateAsync(createdAt, tag, content, CancellationToken.None), CancellationToken.None);
                _diskHash = ContentHash.Compute(content);
                IsPersisted = true;
                PathChanged?.Invoke(this, EventArgs.Empty);
                RememberLastNote();
            }
            else if (overwrite || _diskHash is not { } expected)
            {
                SaveState = SaveState.Saving;
                var path = Path;
                await Task.Run(() => _host.Engine.SaveAsync(path, content, CancellationToken.None), CancellationToken.None);
                _diskHash = ContentHash.Compute(content);
            }
            else
            {
                SaveState = SaveState.Saving;
                var path = Path;
                var written = await Task.Run(() => _host.Engine.TrySaveAsync(path, content, expected, CancellationToken.None), CancellationToken.None);
                if (written is null)
                {
                    // Changed on disk since it was read, and the watcher has not reported it yet.
                    ExternalChangePending = true;
                    SaveState = SaveState.Pending;
                    return;
                }

                _diskHash = written;
            }

            if (overwrite)
            {
                ExternalChangePending = false;
            }

            ModifiedAt = DateTime.Now;
            _dirty = !ReferenceEquals(text, Text) && !string.Equals(text, Text, StringComparison.Ordinal);
            IsDeletedExternally = false;
            SaveState = _dirty ? SaveState.Pending : SaveState.Saved;
            TrackCloud(sameFile: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LogSaveFailed(ex, Path?.RelativePath ?? "?");
            SaveState = SaveState.Error;
            _autosave.Schedule(async t =>
            {
                await Task.Delay(TimeSpan.FromSeconds(5), t);
                await SaveAsync(overwrite);
            });
        }
        finally
        {
            _saveLock.Release();
        }
    }

    /// <summary>
    /// The file changed on disk, the user has not chosen a version and the editor moves on: the editor's text becomes
    /// a new note next to the original (same day and tag), the file on disk stays as it is.
    /// </summary>
    private async Task SaveAsCopyAsync()
    {
        await _saveLock.WaitAsync(CancellationToken.None);
        try
        {
            if (!_dirty || IsReadOnly || Path is null || string.IsNullOrWhiteSpace(Text))
            {
                return;
            }

            var content = _useCrLf ? Text.Replace("\n", "\r\n", StringComparison.Ordinal) : Text;
            var createdAt = CreatedAt;
            var tag = Tag;
            var original = Path.RelativePath;
            var copy = await Task.Run(() => _host.Engine.CreateAsync(createdAt, tag, content, CancellationToken.None), CancellationToken.None);
            LogSavedAsCopy(original, copy.RelativePath);
            _dirty = false;
            ExternalChangePending = false;
            IsMerging = false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            LogSaveFailed(ex, Path?.RelativePath ?? "?");
            SaveState = SaveState.Error;
        }
        finally
        {
            _saveLock.Release();
        }
    }

    public async Task ChangeTagAsync(string? tag)
    {
        if (IsReadOnly || IsNonStandard || Path is null)
        {
            return;
        }

        if (tag is not null && !TagName.TryNormalize(tag, out tag))
        {
            return;
        }

        var changed = !TagName.Comparer.Equals(Tag ?? string.Empty, tag ?? string.Empty);
        if (!IsPersisted)
        {
            Tag = tag;
            Path = _host.Engine.ProposeNewPath(CreatedAt, tag);
            if (changed)
            {
                await OfferTemplatesAsync();
            }

            return;
        }

        await FlushAsync();
        // Typing goes on while the file is renamed: an autosave must wait and then use the new name, not write
        // the old file again next to the renamed one.
        await _saveLock.WaitAsync(CancellationToken.None);
        try
        {
            var path = Path;
            Path = await Task.Run(() => _host.Engine.ChangeTagAsync(path, tag, CancellationToken.None));
            Tag = Path.Tag;
            PathChanged?.Invoke(this, EventArgs.Empty);
            RememberLastNote();
            TrackCloud(); // the file has another name now
        }
        catch (IOException ex)
        {
            LogSaveFailed(ex, Path.RelativePath);
            changed = false;
        }
        finally
        {
            _saveLock.Release();
        }

        if (changed)
        {
            await OfferTemplatesAsync();
        }
    }

    /// <summary>A tag rename or removal (M8-05) and the note not created yet: it gets the new tag (or none) when it is.</summary>
    public void OnTagRenamed(string oldTag, string? newTag)
    {
        if (!IsPersisted && Tag is { } tag && TagName.Comparer.Equals(tag, oldTag))
        {
            Tag = newTag;
            Path = _host.Engine.ProposeNewPath(CreatedAt, newTag);
        }
    }

    public async Task DeleteAsync()
    {
        if (Path is null)
        {
            return;
        }

        _autosave.Cancel();
        _dirty = false;
        if (IsPersisted)
        {
            var path = Path;
            await Task.Run(() => _host.Engine.DeleteAsync(path, CancellationToken.None));
        }

        await NewAsync(null);
    }

    /// <summary>Claude Code notes are read-only; this copies the content into a normal note.</summary>
    public Task CopyToOwnNoteAsync()
    {
        var lines = Text.Split('\n');
        var fm = FrontMatter.Parse(lines);
        var body = string.Join('\n', lines.Skip(fm.LineCount)).TrimStart('\n');
        return NewAsync(null, body);
    }

    /// <summary>Handles changes made outside the app to the open note (M4-08).</summary>
    public async Task OnNoteEventAsync(NoteEvent e)
    {
        if (Path is null)
        {
            return;
        }

        if (e is NoteRenamed { Origin: ChangeOrigin.Local } local && IsSame(local.OldPath))
        {
            // Renamed by the app but not by this editor – a tag rename in Settings (M8-05). The editor's own tag
            // change has set the new path already, so it never matches here.
            Path = local.NewPath;
            Tag = local.NewPath.Tag;
            PathChanged?.Invoke(this, EventArgs.Empty);
            RememberLastNote();
            TrackCloud(); // the file has another name now
            return;
        }

        if (e.Origin != ChangeOrigin.External)
        {
            // Written by the app, but not necessarily by this editor: an import that rewrites the open note (Claude
            // Code), another window. The editor's own save leaves the file as the editor knows it – nothing happens.
            var written = e switch
            {
                NoteChanged c => c.Path,
                NoteCreated c => c.Path,
                _ => null,
            };
            if (written is not null && IsPersisted && IsSame(written))
            {
                await CheckDiskAsync();
            }

            return;
        }

        switch (e)
        {
            case NoteChanged c when IsSame(c.Path):
                await OnChangedOnDiskAsync(c.Path);
                break;
            // A file moved over the open note arrives as "created": OneDrive brings a version from another device
            // (the phone) by swapping the file, not by writing into it. For the note that is open it is a change.
            case NoteCreated c when IsSame(c.Path) && IsPersisted:
                await OnChangedOnDiskAsync(c.Path);
                break;
            case NoteRenamed r when IsSame(r.OldPath):
                await FollowRenameAsync(r.NewPath);
                break;
            // The open note looked deleted, and here it is under another tag: the tag was changed elsewhere (the
            // phone), and the rename reached this computer as two separate changes.
            case NoteCreated c when IsDeletedExternally && IsPersisted && Path.IsRetagOf(c.Path):
                await FollowRenameAsync(c.Path);
                break;
            case NoteDeleted d when IsSame(d.Path) && IsPersisted:
                IsDeletedExternally = true;
                break;
        }
    }

    /// <summary>
    /// The open note has another name now (its tag was changed outside the editor): the editor goes with it – what
    /// is being typed stays and is saved under the new name. A rename can come together with new text (the phone
    /// changed both), so the file is compared too.
    /// </summary>
    private async Task FollowRenameAsync(NotePath newPath)
    {
        Path = newPath;
        Tag = newPath.Tag;
        IsNonStandard = !newPath.IsStandard;
        ConflictOriginal = newPath.ConflictOriginal;
        IsDeletedExternally = false;
        PathChanged?.Invoke(this, EventArgs.Empty);
        RememberLastNote();
        TrackCloud(); // the file has another name now
        await CheckDiskAsync();
    }

    private async Task OnChangedOnDiskAsync(NotePath path)
    {
        if (_dirty)
        {
            ExternalChangePending = true;
            LogChangedOnDiskPending(path.RelativePath);
        }
        else
        {
            await ReloadFromDiskAsync();
            LogChangedOnDiskReloaded(path.RelativePath);
            ReloadedFromDisk?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>
    /// The window is back in front: is the file still what the editor last read or wrote? The watcher normally tells,
    /// but it can miss a change (sleep, a paused OneDrive) – and a stale note that looks current is worse than a
    /// reload. Without unsaved edits the note is reloaded, with them the user is asked, as for a reported change.
    /// A file that is only in the cloud is not downloaded for this.
    /// </summary>
    public async Task CheckDiskAsync()
    {
        if (Path is not { } path || !IsPersisted || ExternalChangePending || _diskHash is not { } known)
        {
            return;
        }

        // Gone under its name, and exactly one note of the same moment under another tag is there: renamed.
        var renamed = await Task.Run(async () =>
        {
            try
            {
                if (!path.IsStandard || _host.Engine.GetFile(path) is not null)
                {
                    return null;
                }

                NotePath? found = null;
                await foreach (var file in _host.Engine.EnumerateDirectoryAsync(path.Directory, recursive: false, _host.ShutdownToken))
                {
                    if (path.IsRetagOf(file.Path))
                    {
                        if (found is not null)
                        {
                            return null; // two candidates: no telling which
                        }

                        found = file.Path;
                    }
                }

                return found;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException)
            {
                return null;
            }
        });
        if (renamed is not null && IsSame(path))
        {
            await FollowRenameAsync(renamed);
            return;
        }

        if (IsDeletedExternally)
        {
            return;
        }

        bool changed;
        await _saveLock.WaitAsync(); // not in the middle of our own save: the hash is updated after the write
        try
        {
            if (!IsSame(path) || _diskHash != known)
            {
                return;
            }

            var hash = await Task.Run(async () =>
            {
                try
                {
                    if (_host.Engine.GetFile(path) is not { IsCloudPlaceholder: false })
                    {
                        return null;
                    }

                    return (await _host.Engine.ReadSnapshotAsync(path, _host.ShutdownToken)).Hash;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException)
                {
                    return null; // away for the moment; the next look will tell
                }
            });
            changed = hash is not null && hash != known;
        }
        finally
        {
            _saveLock.Release();
        }

        if (changed && IsSame(path))
        {
            await OnChangedOnDiskAsync(path);
        }
    }

    public async Task ReloadFromDiskAsync()
    {
        if (Path is { } path)
        {
            _dirty = false;
            _autosave.Cancel();
            await OpenAsync(path, caretToEnd: false, keepView: true);
        }
    }

    /// <summary>
    /// Overwrites the external version with the editor content. With <paramref name="seen"/> – the conflict the user
    /// looked at – only that version is overwritten: a file changed once more stays, and the question comes back.
    /// </summary>
    public async Task KeepMineAsync(NoteConflict? seen = null)
    {
        _dirty = true;
        if (seen is null)
        {
            await SaveAsync(overwrite: true); // clears the pending change once written
            return;
        }

        _diskHash = seen.TheirsHash;
        ExternalChangePending = false;
        await SaveAsync(overwrite: false);
    }

    /// <summary>
    /// The open note against the file on disk, for the question which one stays (ADR 0020). Null when there is
    /// nothing to decide: the file cannot be read, or it says the same as the editor – then the change is settled.
    /// </summary>
    public async Task<NoteConflict?> LoadConflictAsync()
    {
        if (Path is not { } path || !IsPersisted)
        {
            return null;
        }

        string theirs;
        string hash;
        try
        {
            (theirs, hash) = await Task.Run(() => _host.Engine.ReadSnapshotAsync(path, _host.ShutdownToken));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            return null;
        }

        if (!IsSame(path))
        {
            return null;
        }

        theirs = theirs.Replace("\r\n", "\n", StringComparison.Ordinal);
        var mine = Text;
        if (string.Equals(mine, theirs, StringComparison.Ordinal))
        {
            _diskHash = hash;
            ExternalChangePending = false;
            return null;
        }

        var lines = await Task.Run(() => LineDiff.Compact(LineDiff.Diff(mine, theirs)));
        return new NoteConflict(mine, theirs, hash, lines);
    }

    /// <summary>What the user chose over a conflict they were shown.</summary>
    public async Task ResolveAsync(NoteConflict seen, ConflictChoice choice)
    {
        switch (choice)
        {
            case ConflictChoice.KeepMine:
                await KeepMineAsync(seen);
                break;
            case ConflictChoice.TakeTheirs:
                await ReloadFromDiskAsync();
                break;
            case ConflictChoice.SaveMineAsNew:
                await SaveMineAsNewAsync();
                break;
            case ConflictChoice.MergeByHand:
                MergeByHand(seen);
                break;
        }
    }

    /// <summary>The editor's text becomes a note of its own (same day and tag); this one shows what is on disk.</summary>
    public async Task SaveMineAsNewAsync()
    {
        if (_dirty && !string.IsNullOrWhiteSpace(Text))
        {
            await SaveAsCopyAsync();
            if (_dirty)
            {
                return; // not written: the text stays in the editor
            }
        }

        await ReloadFromDiskAsync();
    }

    /// <summary>
    /// Both versions in the editor, the differences between markers, to be put right by hand. What is then saved
    /// replaces the version that was shown – and only that one.
    /// </summary>
    public void MergeByHand(NoteConflict seen)
    {
        if (IsReadOnly || Path is null)
        {
            return;
        }

        var merged = LineDiff.Merged(Text, seen.Theirs, Strings.Get(R.Diff_MineLabel), Strings.Get(R.Diff_TheirsLabel));
        Text = merged;
        _diskHash = seen.TheirsHash;
        _dirty = true;
        ExternalChangePending = false;
        IsMerging = LineDiff.HasMarkers(merged);
        SaveState = SaveState.Pending;
        var first = merged.IndexOf(LineDiff.MarkMine, StringComparison.Ordinal);
        LoadRequested?.Invoke(this, new LoadRequest(merged, CaretToEnd: false, first < 0 ? null : first));
        _autosave.Schedule(SaveAsync);
    }

    private bool IsSame(NotePath other) => string.Equals(Path?.RelativePath, other.RelativePath, StringComparison.OrdinalIgnoreCase);

    private static bool IsClaudeCodeNote(NotePath path, string text) =>
        (path.Tag is { } tag && TagName.Comparer.Equals(tag, TagName.ClaudeCode))
        || (text.StartsWith("---", StringComparison.Ordinal)
            && string.Equals(FrontMatter.Parse(text.Split('\n', 12)).Get("source"), "claudecode", StringComparison.OrdinalIgnoreCase));

    private void RememberLastNote()
    {
        if (!IsPersisted || Path is null)
        {
            return;
        }

        _host.Settings.Current.LastNotePath = Path.RelativePath;
        _settingsSave.Schedule(_ => _host.SaveSettingsAsync());
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Opening {Path} failed")]
    private partial void LogOpenFailed(Exception ex, string path);

    [LoggerMessage(Level = LogLevel.Warning, Message = "{Path} changed on disk with unsaved edits – the edits were saved as {Copy}")]
    private partial void LogSavedAsCopy(string path, string copy);

    // Both are read by the smoke tests (tools/smoke-*: "external").
    [LoggerMessage(Level = LogLevel.Information, Message = "Changed on disk: {Path} reloaded")]
    private partial void LogChangedOnDiskReloaded(string path);

    [LoggerMessage(Level = LogLevel.Information, Message = "Changed on disk: {Path} has unsaved edits – waiting for the user")]
    private partial void LogChangedOnDiskPending(string path);

    [LoggerMessage(Level = LogLevel.Error, Message = "Saving {Path} failed – will retry")]
    private partial void LogSaveFailed(Exception ex, string path);
}

/// <param name="CaretOffset">Where to put the caret (and scroll to) when the note opens at a given line.</param>
/// <param name="KeepView">The same note with another text (reloaded from disk): scroll position and opened folds stay.</param>
internal sealed record LoadRequest(string Text, bool CaretToEnd, int? CaretOffset = null, bool KeepView = false);

/// <summary>A filled-in template for the caret of a note that has text: the text and where in it the caret goes.</summary>
internal sealed record TemplateInsert(string Text, int Caret);

/// <summary>The answers to a conflict of the open note (ADR 0020) – the same four the phone offers (ADR 0018).</summary>
internal enum ConflictChoice
{
    /// <summary>Closed without an answer: the notice stays, nothing is written.</summary>
    Later,
    KeepMine,
    TakeTheirs,
    SaveMineAsNew,
    MergeByHand,
}

/// <summary>
/// The open note in two versions: the editor's and the file's, with the hash the file had when it was read – a
/// decision made over this conflict writes only over that version.
/// </summary>
/// <param name="Lines">The difference with long unchanged stretches folded (<see cref="LineDiff.Compact"/>).</param>
internal sealed record NoteConflict(string Mine, string Theirs, string TheirsHash, IReadOnlyList<DiffLine> Lines);
