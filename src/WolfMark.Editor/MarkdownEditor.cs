using Microsoft.Graphics.Canvas;
using Microsoft.Graphics.Canvas.UI.Xaml;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using WolfMark.Core.Diagnostics;
using WolfMark.Core.Markdown;

namespace WolfMark.Editor;

/// <summary>
/// Markdown editor drawn with Win2D (SPEC §4.4, docs/adr/0007-canvas-editor.md): one
/// <see cref="MarkdownDocumentModel"/> is both the text and its tokens, every line has its own DirectWrite layout,
/// and only the lines in view are drawn – nothing scales with the note: an edit retokenizes and re-lays out the
/// lines it touched. Screen readers and UI tests read it through UI Automation (MarkdownEditor.Automation.cs, ADR 0023).
/// </summary>
public sealed partial class MarkdownEditor : UserControl
{
    private readonly CanvasVirtualControl _canvas;
    private readonly Control _surface; // holds the keyboard focus and is what UI Automation sees (MarkdownEditor.Automation.cs)
    private readonly ScrollViewer _scroll;
    private readonly DispatcherQueue _dispatcher;
    private readonly UndoHistory _undo = new();
    private readonly HashSet<EditorCommand> _activeFormats = [];

    private MarkdownDocumentModel _doc = new();
    private bool _layoutDeferred;
    private MarkdownTheme _theme = MarkdownTheme.Light(_ => default);
    private MarkdownEditorMode _mode = MarkdownEditorMode.Formatted;
    private bool _readOnly;
    private bool _hasFocus;
    private bool _moreBelow;
    private bool _followCaret; // after ScrollToCaret, until the user scrolls, clicks or types

    // Selection in source offsets: the caret moves, the anchor stays (equal when nothing is selected).
    private int _caret;
    private int _anchor;
    private double _preferredX = -1; // x kept while moving up and down

    public MarkdownEditor()
    {
        _dispatcher = DispatcherQueue.GetForCurrentThread();
        _canvas = new CanvasVirtualControl
        {
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            ClearColor = Microsoft.UI.Colors.Transparent,
            UseSharedDevice = true, // the layouts come from the shared device too
            IsTabStop = false, // the surface around it has the focus
        };
        _canvas.RegionsInvalidated += OnRegionsInvalidated;
        _canvas.CreateResources += (_, _) =>
        {
            ClearLayouts(); // a new device: layouts made on the old one cannot be drawn
            ClearNumberLayouts();
            ClearPictures();
            _canvas.Invalidate();
        };

        if (AutomationExperiment.Is("no-editor-surface"))
        {
            // A/B for the startup cost of M4-12 (ADR 0023): the wiring before it – the canvas has the focus, no peer.
            _canvas.IsTabStop = true;
            _canvas.UseSystemFocusVisuals = false;
            _surface = _canvas;
        }
        else
        {
            _surface = new EditorSurface(this, _canvas);
        }

        StartupTimeline.Mark("editor: focus surface");
        _scroll = new ScrollViewer
        {
            Content = _surface,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            ZoomMode = ZoomMode.Disabled,
            IsTabStop = false,
        };
        _scroll.SizeChanged += (_, _) => OnViewportResized();
        _scroll.ViewChanged += (_, _) => UpdateOverflow();
        _canvas.SizeChanged += (_, _) =>
        {
            if (_followCaret)
            {
                EnsureCaretVisible();
            }
        };
        _canvas.AddHandler(PointerWheelChangedEvent, new Microsoft.UI.Xaml.Input.PointerEventHandler((_, _) => _followCaret = false), handledEventsToo: true);
        _canvas.PointerWheelChanged += OnZoomWheel;
        Content = _scroll;
        IsTabStop = false;
        StartupTimeline.Mark("editor: canvas, scroll viewer");
        ProtectedCursor = InputSystemCursor.Create(InputSystemCursorShape.IBeam);

        InitInput();
        InitImageDrop();
        StartupTimeline.Mark("editor: cursor, input, image drop");
        InitIme();
        StartupTimeline.Mark("editor: IME edit context");
        InitCaretBlink();

        // No text layout before the first Load (every host loads a document right after creating the editor). The
        // editor used to lay out an empty document here – the process's first Direct3D use, ~120 ms on the way to the
        // first frame; now WinUI initialises Direct3D first and Win2D's device costs ~35 ms (M4-09, A/B −30 ms).
        _layoutDeferred = true;
        ResetLines();
        StartupTimeline.Mark("editor: caret, empty document");
    }

    public event EventHandler<string>? TextEdited;

    public event EventHandler? EditorLostFocus;

    public event EventHandler<MarkdownEditorMode>? ModeChanged;

    public event EventHandler<bool>? OverflowChanged;

    /// <summary>Ctrl + / Ctrl − / Ctrl+wheel (steps summed per dispatch), Ctrl 0 (reset to the default size).</summary>
    public event EventHandler<FontZoom>? FontZoomRequested;

    /// <summary>Drawing failed (a bug); the editor carries on, the host logs it.</summary>
    public event EventHandler<Exception>? DrawFailed;

    public event EventHandler<IReadOnlySet<EditorCommand>>? ActiveFormatsChanged;

    /// <summary>
    /// A wiki link <c>[[…]]</c> was followed (Ctrl+click, or "Open linked note" in the menu): the text between the
    /// brackets. The app decides where it leads.
    /// </summary>
    public event EventHandler<string>? NoteLinkRequested;

    public string Text => _doc.GetText();

    public bool IsReadOnly => _readOnly;

    /// <summary>The selection in the text: its start and length (0 = just the caret).</summary>
    public (int Start, int Length) SelectedRange => (Selection.Start, Selection.End - Selection.Start);

    public string SelectedText => HasSelection ? _doc.GetText()[Selection.Start..Selection.End] : string.Empty;

    /// <summary>Selects a range and scrolls it into view without taking the keyboard focus (find in the note).</summary>
    public void Select(int start, int length)
    {
        start = Math.Clamp(start, 0, _doc.Length);
        _anchor = start;
        SetCaret(start + Math.Clamp(length, 0, _doc.Length - start), extend: true);
    }

    /// <summary>An edit from outside the editor (replace) as one undo step; ignored in a read-only note.</summary>
    public void ApplyEdit(TextEdit edit)
    {
        if (_readOnly || edit.Start < 0 || edit.Start + edit.Length > _doc.Length)
        {
            return;
        }

        _undo.Seal();
        Edit(edit);
        _undo.Seal();
    }

    public MarkdownEditorMode Mode
    {
        get => _mode;
        set
        {
            if (_mode == value)
            {
                return;
            }

            _mode = value;
            SyncFolds(); // the caret may stand in lines a fold hides in this mode
            RelayoutAll();
            ModeChanged?.Invoke(this, value);
        }
    }

    public MarkdownTheme Theme
    {
        get => _theme;
        set
        {
            _theme = value;
            _numberFormat?.Dispose();
            _numberFormat = null; // size follows the theme; the number layouts go with it
            RecreateFormat();
            _layoutWidth = TextWidth(); // the font size moves the gutter and a MaxLineLength width
            RelayoutAll();
        }
    }

    /// <summary>
    /// Lines wrap at about this many characters of running text (it follows the font and its size); a wider view
    /// centres the text. 0 = the lines span the whole width.
    /// </summary>
    public int MaxLineLength
    {
        get => _maxLineLength;
        set
        {
            value = Math.Max(0, value);
            if (_maxLineLength != value)
            {
                _maxLineLength = value;
                OnViewportResized();
                _canvas.Invalidate();
            }
        }
    }

    public bool AlignLeft { get; set; }

    public string PlaceholderText { get; set; } = string.Empty;

    public IReadOnlySet<EditorCommand> ActiveFormats => _activeFormats;

    public Func<EditorCommand, string>? CommandText { get; set; }

    public Func<EditorCommand, IconElement?>? CommandIcon { get; set; }

    public Func<ReadOnlyMemory<byte>, string, Task<string?>>? ImagePasteHandler { get; set; }

    public string DropImageCaption { get; set; } = "Insert image";

    public string OpenImageTip { get; set; } = "Double-click to open";

    public string? PreviewCacheDirectory { get; set; }

    public string? NotesRoot { get; set; }

    public string? NoteDirectory { get; set; }

    private bool HasSelection => _caret != _anchor;

    private (int Start, int End) Selection => (Math.Min(_caret, _anchor), Math.Max(_caret, _anchor));

    /// <summary>Replaces the whole document (opening a note). Clears undo history.</summary>
    /// <param name="keepView">
    /// The same note in another version (reloaded from disk): the view stays on the line it shows, the caret where
    /// it was and opened quotes open – a note that is rewritten while it is read must not jump.
    /// </param>
    public void Load(string text, bool caretToEnd, bool readOnly, bool keepView = false)
    {
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        keepView &= !_layoutDeferred;
        var view = keepView ? ViewAnchor() : null;
        var caret = _caret;
        _layoutDeferred = false;
        _readOnly = readOnly;
        _doc = new MarkdownDocumentModel();
        _doc.Update(text.Replace("\r\n", "\n", StringComparison.Ordinal));
        _undo.Clear();
        _caret = _anchor = keepView ? Math.Min(caret, _doc.Length) : caretToEnd ? _doc.Length : 0;
        _preferredX = -1;
        if (keepView)
        {
            _followCaret = false;
        }
        else
        {
            _openFolds.Clear();
        }

        ResetLines();
        if (readOnly && FoldEdgeOffset(_doc.GetLineAtOffset(_caret)) is { } edge)
        {
            _caret = _anchor = edge; // opened at its end, which a fold hides: a note only read stays folded
        }
        else
        {
            SyncFolds(); // to be typed at: the end must be there
        }

        _numberDigits = Math.Max(MinNumberDigits, _doc.LineCount.ToString(System.Globalization.CultureInfo.InvariantCulture).Length);
        _layoutWidth = TextWidth(); // the gutter may have grown: one layout pass, not two
        RelayoutAll(keepView: false, view);
        EditorTrace.Current?.RecordSince(EditorPhase.Load, started, _doc.LineCount, () => $"canvas, {_doc.Length} chars, {_doc.LineCount} lines, {_mode}");
        EditorTrace.Current?.Mark($"editor: canvas loaded ({_doc.Length} chars)");
        RefreshActiveFormats();
        NotifyAutomation(textChanged: true);
    }

    public void FocusEditor() => _surface.Focus(FocusState.Programmatic);

    public void ScrollToStart()
    {
        SetCaret(0, extend: false);
        _scroll.ChangeView(null, 0, null, disableAnimation: true);
    }

    public void ScrollToEnd() => _scroll.ChangeView(null, _scroll.ScrollableHeight, null);

    /// <summary>
    /// Brings the caret into view – right after opening a note, again when the canvas has its new height and when
    /// the background measure delivers the real line heights (until then only the lines around the caret are exact),
    /// until the user scrolls, clicks or types.
    /// </summary>
    public void ScrollToCaret()
    {
        _followCaret = true;
        _dispatcher.TryEnqueue(DispatcherQueuePriority.Low, EnsureCaretVisible);
    }

    /// <summary>Applies an editing command at the current selection (toolbar buttons call this).</summary>
    public void Execute(EditorCommand command)
    {
        _keyDownStamp = 0; // toolbar or menu: no key's latency (shortcuts go to RunCommand and keep it)
        RunCommand(command);
    }

    private void RunCommand(EditorCommand command)
    {
        if (command is EditorCommand.CopyPlainText or EditorCommand.CopyHtml)
        {
            _ = CopyAsync(command == EditorCommand.CopyHtml ? CopyKind.Html : CopyKind.PlainText, cut: false);
            return;
        }

        if (_readOnly)
        {
            return;
        }

        var text = _doc.GetText();
        var (start, end) = Selection;
        var length = end - start;
        var unwrap = length == 0 && _activeFormats.Contains(command) ? UnwrapAtCaret(command) : null;
        var edit = unwrap ?? command switch
        {
            EditorCommand.Bold => MarkdownEditing.ToggleWrap(text, start, length, "**"),
            EditorCommand.Italic => MarkdownEditing.ToggleWrap(text, start, length, "*"),
            EditorCommand.Code => MarkdownEditing.ToggleCode(text, start, length),
            EditorCommand.Strikethrough => MarkdownEditing.ToggleWrap(text, start, length, "~~"),
            EditorCommand.Link => MarkdownEditing.InsertLink(text, start, length),
            EditorCommand.Task => MarkdownEditing.ToggleBlock(text, start, length, BlockKind.Task),
            EditorCommand.Heading1 => MarkdownEditing.ToggleHeading(text, start, 1),
            EditorCommand.Heading2 => MarkdownEditing.ToggleHeading(text, start, 2),
            EditorCommand.Heading3 => MarkdownEditing.ToggleHeading(text, start, 3),
            EditorCommand.Paragraph => MarkdownEditing.ToggleBlock(text, start, length, BlockKind.Paragraph),
            EditorCommand.Quote => MarkdownEditing.ToggleBlock(text, start, length, BlockKind.Quote),
            EditorCommand.BulletList => MarkdownEditing.ToggleBlock(text, start, length, BlockKind.Bullet),
            EditorCommand.NumberedList => MarkdownEditing.ToggleBlock(text, start, length, BlockKind.Numbered),
            EditorCommand.Indent => MarkdownEditing.Indent(text, start, length, outdent: false),
            EditorCommand.Outdent => MarkdownEditing.Indent(text, start, length, outdent: true),
            _ => (TextEdit?)null,
        };

        if (edit is { } e)
        {
            _undo.Seal();
            ApplyEdit(e, recordUndo: true);
            _undo.Seal();
        }

        FocusEditor();
    }

    private static readonly Dictionary<MarkdownTokenKind, EditorCommand> InlineCommands = new()
    {
        [MarkdownTokenKind.Strong] = EditorCommand.Bold,
        [MarkdownTokenKind.Emphasis] = EditorCommand.Italic,
        [MarkdownTokenKind.Strikethrough] = EditorCommand.Strikethrough,
        [MarkdownTokenKind.InlineCode] = EditorCommand.Code,
        [MarkdownTokenKind.LinkText] = EditorCommand.Link,
        [MarkdownTokenKind.WikiLink] = EditorCommand.Link,
    };

    /// <summary>An active inline format at the caret, pressed again: its markers go (the text stays).</summary>
    private TextEdit? UnwrapAtCaret(EditorCommand command)
    {
        var line = _doc.GetLineAtOffset(_caret);
        var lineStart = _doc.GetLineStart(line);
        var text = _doc.GetLineText(line);
        var column = _caret - lineStart;
        var tokens = _doc.GetTokens(line);
        foreach (var content in tokens)
        {
            if (!InlineCommands.TryGetValue(content.Kind, out var c) || c != command || column < content.Start || column > content.End)
            {
                continue;
            }

            var open = tokens.FirstOrDefault(t => t.Kind == MarkdownTokenKind.Syntax && t.End == content.Start && t.Length > 0);
            var close = tokens.FirstOrDefault(t => t.Kind == MarkdownTokenKind.Syntax && t.Start == content.End && t.Length > 0);
            if (open.Length == 0 || close.Length == 0)
            {
                continue;
            }

            if (content.Kind == MarkdownTokenKind.LinkText)
            {
                // "[text](url)": the closing part is "](" + url + ")".
                var urlEnd = tokens.FirstOrDefault(t => t.Kind == MarkdownTokenKind.Syntax && t.Start > content.End && t.Start < text.Length && text[t.Start] == ')');
                if (urlEnd.Length > 0)
                {
                    close = new MarkdownToken(close.Start, urlEnd.End - close.Start, MarkdownTokenKind.Syntax);
                }
            }

            return MarkdownEditing.Unwrap(_doc.GetText(), lineStart + open.Start, open.Length, lineStart + close.Start, close.Length, _caret);
        }

        return null;
    }

    public void Undo()
    {
        if (!_readOnly && _undo.Undo() is { } edit)
        {
            ApplyEdit(edit, recordUndo: false);
        }
    }

    public void Redo()
    {
        if (!_readOnly && _undo.Redo() is { } edit)
        {
            ApplyEdit(edit, recordUndo: false);
        }
    }

    /// <summary>
    /// The one way text changes: the model replaces the range (retokenizing only what the edit reaches), the
    /// changed lines are laid out again, the selection lands where <paramref name="edit"/> puts it.
    /// </summary>
    private void ApplyEdit(TextEdit edit, bool recordUndo)
    {
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        var before = _caret;
        var removed = Slice(edit.Start, edit.Length);
        var update = _doc.Replace(edit.Start, edit.Length, edit.Insert);
        if (recordUndo)
        {
            _undo.RecordEdit(edit.Start, removed, edit.Insert, before, edit.SelectionStart + edit.SelectionLength);
        }

        SpliceLines(update);
        _anchor = Math.Clamp(edit.SelectionStart, 0, _doc.Length);
        _caret = Math.Clamp(edit.SelectionStart + edit.SelectionLength, 0, _doc.Length);
        _preferredX = -1;
        _automationTextChanged = true;
        AfterChange();
        EditorTrace.Current?.RecordSince(EditorPhase.Edit, started, update.LineCount);
        TraceArmFrame();
        TextEdited?.Invoke(this, _doc.GetText());
    }

    /// <summary>Source text of [start, start + length): from the line itself when it does not cross a line break.</summary>
    private string Slice(int start, int length)
    {
        if (length <= 0)
        {
            return string.Empty;
        }

        var line = _doc.GetLineAtOffset(start);
        var lineStart = _doc.GetLineStart(line);
        var text = _doc.GetLineText(line);
        return start - lineStart + length <= text.Length
            ? text.Substring(start - lineStart, length)
            : _doc.GetText().Substring(start, Math.Min(length, _doc.Length - start));
    }

    /// <summary>Caret moved or text changed: redraw, keep the caret in view, update the toolbar state.</summary>
    private void AfterChange()
    {
        SyncActiveTable();
        SyncFolds();
        RestartBlink();
        UpdateNumberDigits();
        UpdateCanvasSize();
        _canvas.Invalidate();
        EnsureCaretVisible();
        RefreshActiveFormats();
        SyncIme();
        NotifyAutomation(textChanged: false);
    }

    private void SetCaret(int offset, bool extend)
    {
        _typingWord = false; // the caret left the word: its squiggle may show
        _preferredX = -1; // any move but up/down (SetCaretKeepX) starts a new column
        _caret = SnapOutOfBlock(Math.Clamp(offset, 0, _doc.Length));
        if (!extend)
        {
            _anchor = _caret;
        }

        _undo.Seal();
        AfterChange();
    }

    private void UpdateOverflow()
    {
        ReportVisibleLines();
        var more = _scroll.VerticalOffset < _scroll.ScrollableHeight - 1;
        if (more != _moreBelow)
        {
            _moreBelow = more;
            OverflowChanged?.Invoke(this, more);
        }
    }

    /// <summary>Formats at the caret for the toolbar.</summary>
    private void RefreshActiveFormats()
    {
        var line = _doc.GetLineAtOffset(_caret);
        var column = _caret - _doc.GetLineStart(line);
        var text = _doc.GetLineText(line);
        var active = new HashSet<EditorCommand>();
        foreach (var t in _doc.GetTokens(line))
        {
            switch (t.Kind)
            {
                case MarkdownTokenKind.Heading1:
                    active.Add(EditorCommand.Heading1);
                    break;
                case MarkdownTokenKind.Heading2:
                    active.Add(EditorCommand.Heading2);
                    break;
                case MarkdownTokenKind.Heading3:
                    active.Add(EditorCommand.Heading3);
                    break;
                case MarkdownTokenKind.Quote:
                    active.Add(EditorCommand.Quote);
                    break;
                case MarkdownTokenKind.TaskOpen or MarkdownTokenKind.TaskDone:
                    active.Add(EditorCommand.Task);
                    break;
                case MarkdownTokenKind.ListMarker when t.Start < text.Length:
                    active.Add(char.IsAsciiDigit(text[t.Start]) ? EditorCommand.NumberedList : EditorCommand.BulletList);
                    break;
                case MarkdownTokenKind.Strong when column >= t.Start && column <= t.End:
                    active.Add(EditorCommand.Bold);
                    break;
                case MarkdownTokenKind.Emphasis when column >= t.Start && column <= t.End:
                    active.Add(EditorCommand.Italic);
                    break;
                case MarkdownTokenKind.InlineCode when column >= t.Start && column <= t.End:
                    active.Add(EditorCommand.Code);
                    break;
                case MarkdownTokenKind.Strikethrough when column >= t.Start && column <= t.End:
                    active.Add(EditorCommand.Strikethrough);
                    break;
                case MarkdownTokenKind.LinkText when column >= t.Start && column <= t.End:
                    active.Add(EditorCommand.Link);
                    break;
            }
        }

        if (active.Contains(EditorCommand.Task))
        {
            active.Remove(EditorCommand.BulletList);
            active.Remove(EditorCommand.NumberedList);
        }

        if (!active.SetEquals(_activeFormats))
        {
            _activeFormats.Clear();
            _activeFormats.UnionWith(active);
            ActiveFormatsChanged?.Invoke(this, _activeFormats);
        }
    }
}
