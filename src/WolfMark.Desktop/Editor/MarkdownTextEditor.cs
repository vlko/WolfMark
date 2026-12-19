using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using AvaloniaEdit;
using AvaloniaEdit.Document;
using AvaloniaEdit.Rendering;
using WolfMark.App.Infrastructure;
using WolfMark.Core.Markdown;
using WolfMark.Core.Settings;

namespace WolfMark.Desktop.Editor;

/// <summary>
/// Markdown editor on AvaloniaEdit (the macOS/Linux twin of src/WolfMark.Editor/MarkdownEditor.cs). One plain-text
/// document (ADR 0001); tokens come from the shared lexer off the UI thread; formatted mode hides delimiters and
/// shows image links as pictures. Editing shortcuts are the shared <see cref="MarkdownEditing"/> functions.
/// </summary>
internal enum FormatCommand
{
    Bold,
    Italic,
    Strikethrough,
    Code,
    Link,
    Task,
    Heading1,
    Heading2,
    Heading3,
    Quote,
    Bullet,
    Numbered,
    Paragraph,
}

internal sealed class MarkdownTextEditor : UserControl
{
    private const int PreviewRows = 5;
    private const double PadLeft = 18, PadRight = 24;

    /// <summary>Running text whose average character width turns <see cref="MaxLineLength"/> into a width.</summary>
    private const string LineLengthSample = "the quick brown fox jumps over the lazy dog. The Quick Brown Fox, 1234567890";

    private readonly TextEditor _editor = new();
    private readonly TextBlock _placeholder = new() { IsHitTestVisible = false, IsVisible = false, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top, Opacity = 0.45 };
    private readonly MarkdownHighlighter _highlighter = new();
    private readonly Dictionary<int, List<MarkupSegment>> _segments = [];
    private readonly Dictionary<string, ImagePreview?> _previews = new(StringComparer.Ordinal);
    private readonly HashSet<string> _previewLoading = new(StringComparer.Ordinal);
    private readonly DispatcherTimer _reveal = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private LineTokens[] _lines = [];
    private EditorTheme _theme = EditorTheme.Light(_ => Colors.Gray);
    private EditorMode _mode = EditorMode.Formatted;
    private string _text = string.Empty;
    private double _zoomWheel; // Ctrl+wheel delta not yet turned into a font size step
    private int _applying;
    private bool _ownLinePending;
    private string? _menuLink; // web link under the last right click, offered by the context menu
    private string? _menuNote; // wiki link under the last right click
    private readonly LineNumberMargin _lineNumbers;
    private readonly QuoteBarMargin _quoteBar; // the quotes' bar when the line numbers, which draw it otherwise, are off
    private readonly TimelineMargin _timeline;
    private readonly MarkerChips _chips;
    private int _caretLine;
    private int _maxLineLength;
    private double _centring; // added to both sides of the padding to centre a MaxLineLength column
    private List<MarkdownTable> _tables = [];
    private int _activeTable = -1; // first line (0-based) of the table holding the caret
    private readonly Dictionary<int, CollapsedLineSection> _tableFolds = []; // by table's first line: lines under shown grids
    private List<QuoteFold> _quotes = []; // long block quotes, from the newest tokens
    private readonly HashSet<int> _openQuotes = []; // first lines (0-based) of the quotes that were opened

    /// <summary>First lines (0-based) of the folds the reader opened: the export of the day page folds what is folded here (M9-06).</summary>
    public IReadOnlyCollection<int> OpenFolds => _openQuotes;
    private readonly Dictionary<int, CollapsedLineSection> _quoteFolds = []; // by quote's first line: lines under its row
    private IReadOnlySet<FormatCommand> _activeFormats = new HashSet<FormatCommand>();

    public MarkdownTextEditor()
    {
        _editor.WordWrap = true;
        _editor.Background = Brushes.Transparent;
        _editor.Padding = new Thickness(PadLeft, 0, PadRight, 24);
        _editor.Options.EnableHyperlinks = false;
        _editor.Options.EnableEmailHyperlinks = false;
        _editor.Options.HighlightCurrentLine = false;
        _editor.Options.ConvertTabsToSpaces = false;
        _editor.Options.AllowScrollBelowDocument = false; // no empty page after the last line
        _lineNumbers = new LineNumberMargin(this);
        _editor.TextArea.LeftMargins.Insert(0, _lineNumbers);
        _timeline = new TimelineMargin(this) { IsVisible = false };
        _editor.TextArea.LeftMargins.Insert(1, _timeline);
        _quoteBar = new QuoteBarMargin(this) { IsVisible = false };
        _editor.TextArea.LeftMargins.Add(_quoteBar);
        _editor.TextArea.TextView.BackgroundRenderers.Add(new TimelineRules(this));
        _editor.TextArea.AddHandler(PointerMovedEvent, OnTimelinePointerMoved, RoutingStrategies.Tunnel);
        _chips = new MarkerChips(this, _editor.TextArea.TextView);
        _editor.TextArea.Caret.PositionChanged += (_, _) => OnCaretMoved();
        _editor.ContextMenu = BuildContextMenu();
        _editor.TextArea.TextView.ScrollOffsetChanged += (_, _) => UpdateOverflow();
        _editor.TextArea.TextView.VisualLinesChanged += (_, _) => UpdateOverflow();
        _editor.TextArea.TextView.SizeChanged += (_, _) => UpdateTextColumn();
        _editor.TextArea.TextView.LineTransformers.Add(new MarkdownColorizer(this));
        _editor.TextArea.TextView.ElementGenerators.Add(new TableElementGenerator(this)); // before the markup: a grid hides it all
        _editor.TextArea.TextView.ElementGenerators.Add(new QuoteFoldGenerator(this)); // before the markup too: the row stands for whole lines
        _editor.TextArea.TextView.ElementGenerators.Add(new MarkupElementGenerator(this));
        _editor.Document.Changing += (_, e) => ShiftOpenQuotes(e);
        _editor.Document.Changed += (_, _) => _segments.Clear();
        _editor.TextChanged += (_, _) => OnTextChanged();
        _editor.LostFocus += (_, _) => EditorLostFocus?.Invoke(this, EventArgs.Empty);
        _editor.TextArea.AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
        _editor.AddHandler(PointerWheelChangedEvent, OnZoomWheel, RoutingStrategies.Tunnel);
        _editor.TextArea.AddHandler(PointerPressedEvent, OnPointerPressed, RoutingStrategies.Tunnel);
        DragDrop.SetAllowDrop(_editor, true);
        DragDrop.AddDragOverHandler(_editor, OnDragOver);
        DragDrop.AddDropHandler(_editor, OnDrop);
        _highlighter.Updated += OnTokens;
        _reveal.Tick += (_, _) => Reveal();
        var host = new Grid();
        host.Children.Add(_editor);
        host.Children.Add(_chips);
        host.Children.Add(_placeholder);
        Content = host;
        _editor.TextChanged += (_, _) => UpdatePlaceholder();
        _editor.PropertyChanged += (_, e) =>
        {
            if (e.Property == TextEditor.IsReadOnlyProperty)
            {
                UpdatePlaceholder();
            }
        };
        _editor.TextArea.TextView.LayoutUpdated += (_, _) => PlacePlaceholder();
    }

    /// <summary>Shown in an empty, editable note ("Start writing…"), where the first character will be.</summary>
    /// <summary>
    /// Name and id of the text area for assistive technology and UI tests – the same as on Windows (M4-12,
    /// <c>AutomationIds</c>). What a screen reader can read inside is up to AvaloniaEdit.
    /// </summary>
    public void SetAutomation(string id, string name)
    {
        Avalonia.Automation.AutomationProperties.SetAutomationId(_editor.TextArea, id);
        Avalonia.Automation.AutomationProperties.SetName(_editor.TextArea, name);
    }

    public string PlaceholderText
    {
        get => _placeholder.Text ?? string.Empty;
        set
        {
            _placeholder.Text = value;
            UpdatePlaceholder();
        }
    }

    private void UpdatePlaceholder()
    {
        _placeholder.IsVisible = !string.IsNullOrEmpty(_placeholder.Text) && !_editor.IsReadOnly && _editor.Document.TextLength == 0;
        PlacePlaceholder();
    }

    /// <summary>At the text's origin: right of the line numbers and of a centred column's margin, in the editor's font.</summary>
    private void PlacePlaceholder()
    {
        if (!_placeholder.IsVisible || Content is not Visual host
            || _editor.TextArea.TextView.TranslatePoint(default, host) is not { } origin)
        {
            return;
        }

        _placeholder.FontFamily = _editor.FontFamily;
        _placeholder.FontSize = _editor.FontSize;
        _placeholder.Foreground = _editor.Foreground;
        var margin = new Thickness(origin.X, origin.Y, 0, 0);
        if (_placeholder.Margin != margin)
        {
            _placeholder.Margin = margin;
        }
    }

    /// <summary>Raised after every user edit with the full new text.</summary>
    public event EventHandler<string>? TextEdited;

    public event EventHandler? EditorLostFocus;

    /// <summary>Ctrl + / Ctrl − / Ctrl+wheel: +1 or −1 step of the font size; 0 for Ctrl 0 (the default size).</summary>
    public event EventHandler<int>? FontZoomRequested;

    /// <summary>Ctrl+E – the view model owns the mode.</summary>
    public event EventHandler? ModeToggleRequested;

    /// <summary>Stores pasted or dropped image bytes (extension like ".png") in the note's assets; returns the link target.</summary>
    public Func<ReadOnlyMemory<byte>, string, Task<string?>>? ImagePasteHandler { get; set; }

    /// <summary>Folder of the open note – relative image links resolve against it; null shows no pictures.</summary>
    public string? NoteDirectory { get; set; }

    public string? NotesRoot { get; set; }

    public string? PreviewCacheDirectory { get; set; }

    public string OpenImageTip { get; set; } = "Double-click to open";

    public string Text => _text;

    public bool IsReadOnly => _editor.IsReadOnly;

    /// <summary>The selection in the text: its start and length (0 = just the caret).</summary>
    public (int Start, int Length) SelectedRange => (_editor.SelectionStart, _editor.SelectionLength);

    public string SelectedText => _editor.SelectedText;

    /// <summary>Selects a range and scrolls it into view without taking the keyboard focus (find in the note).</summary>
    public void Select(int start, int length)
    {
        var total = _editor.Document.TextLength;
        start = Math.Clamp(start, 0, total);
        length = Math.Clamp(length, 0, total - start);
        _editor.Select(start, length);
        _editor.TextArea.Caret.Offset = start + length;
        _editor.TextArea.Caret.BringCaretToView();
    }

    /// <summary>An edit from outside the editor (replace); ignored in a read-only note.</summary>
    public void ApplyEdit(TextEdit edit)
    {
        if (!_editor.IsReadOnly)
        {
            Apply(edit);
        }
    }

    public EditorTheme MarkdownTheme
    {
        get => _theme;
        set
        {
            _theme = value;
            _editor.FontFamily = value.Font;
            _editor.FontSize = value.FontSize;
            _editor.Foreground = new SolidColorBrush(value.Text);
            _editor.LineNumbersForeground = new SolidColorBrush(value.Muted);
            _previews.Clear(); // the preview height follows the font size
            Redraw();
            UpdateTextColumn(); // the width of MaxLineLength characters follows the font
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
            _maxLineLength = Math.Max(0, value);
            UpdateTextColumn();
        }
    }

    /// <summary>
    /// The spare room beside a <see cref="MaxLineLength"/> column goes into the padding, half left (the line numbers
    /// move with the text) and half right; the scroll bar stays at the edge.
    /// </summary>
    private void UpdateTextColumn()
    {
        var view = _editor.TextArea.TextView;
        if (view.Bounds.Width <= 0)
        {
            return; // not laid out yet: SizeChanged comes back
        }

        var centring = 0.0;
        if (_maxLineLength > 0)
        {
            var sample = new FormattedText(LineLengthSample, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(_theme.Font), _theme.FontSize, null);
            var column = Math.Ceiling(_maxLineLength * sample.WidthIncludingTrailingWhitespace / LineLengthSample.Length);
            var natural = view.Bounds.Width + (2 * _centring); // the text width without the present centring
            centring = Math.Max(0, Math.Floor((natural - column) / 2));
        }

        if (Math.Abs(centring - _centring) > 0.5)
        {
            _centring = centring;
            _editor.Padding = new Thickness(PadLeft + centring, 0, PadRight + centring, 24);
        }
    }

    public EditorMode Mode
    {
        get => _mode;
        set
        {
            if (_mode != value)
            {
                _mode = value;
                UpdateTableFolds();
                UpdateQuoteFolds();
                Redraw();
            }
        }
    }

    public bool ShowLineNumbers
    {
        get => _lineNumbers.IsVisible;
        set
        {
            // The day page has its timeline where the numbers would be.
            _lineNumbers.IsVisible = value && _timelinePage is null;
            _quoteBar.IsVisible = !_lineNumbers.IsVisible;
        }
    }

    /// <summary>
    /// The day page shown by this editor (M9-02), set before its text is loaded: the timeline's margin takes the
    /// place of the line numbers, the header of each event is drawn as one and a rule parts the events. Null for a note.
    /// </summary>
    public WolfMark.Core.Notes.DayPage? Timeline
    {
        get => _timelinePage;
        set
        {
            _timelinePage = value;
            _visibleLines = (-1, -1); // another page: its lines in view are reported anew
            _timeline.IsVisible = value is not null;
            if (value is not null)
            {
                _lineNumbers.IsVisible = false;
                _quoteBar.IsVisible = true;
            }

            _timeline.InvalidateMeasure();
            _timeline.InvalidateVisual();
        }
    }

    private WolfMark.Core.Notes.DayPage? _timelinePage;
    private WolfMark.Core.Notes.DayPage? _pageFolds; // the page whose folds are in _quotes
    private long _foldToggled; // when a fold was last opened or closed (a second click right after picks no line)

    /// <summary>The words drawn at the right end of an event's header: a click on the header opens the note it came from.</summary>
    public string TimelineOpenText { get; set; } = "Open";

    /// <summary>A fold of a long note of the day page, not a quote's: its toggle is under the event's time.</summary>
    internal bool IsPageFold(QuoteFold fold) => _pageFolds is { } page && ReferenceEquals(page.FoldStartingAt(fold.FirstLine), fold);

    /// <summary>The fold of the long note whose text starts at a line (1-based), and whether it is opened.</summary>
    internal (QuoteFold Fold, bool Open)? PageFoldStartingAt(int lineNumber) =>
        _mode == EditorMode.Formatted && _pageFolds?.FoldStartingAt(lineNumber - 1) is { } fold ? (fold, _openQuotes.Contains(fold.FirstLine)) : null;

    /// <summary>The toggle under an event's time: opens a folded note, or folds an opened one. The header stays where it is.</summary>
    internal void TogglePageFold(QuoteFold fold)
    {
        if (!_openQuotes.Contains(fold.FirstLine))
        {
            OpenQuote(fold.FirstLine);
            return;
        }

        _foldToggled = Environment.TickCount64;
        _openQuotes.Remove(fold.FirstLine);
        var doc = _editor.Document;
        if (fold.LastLine < doc.LineCount)
        {
            var hiddenFrom = doc.GetLineByNumber(fold.FirstHidden + 1).Offset;
            var hiddenTo = doc.GetLineByNumber(fold.LastLine + 1).EndOffset;
            if ((_editor.CaretOffset >= hiddenFrom && _editor.CaretOffset <= hiddenTo)
                || (_editor.SelectionLength > 0 && _editor.SelectionStart <= hiddenTo && _editor.SelectionStart + _editor.SelectionLength >= hiddenFrom))
            {
                // A caret left in the lines that go would open the fold at once.
                _editor.SelectionLength = 0;
                _editor.CaretOffset = doc.GetLineByNumber(fold.FirstHidden).EndOffset;
            }
        }

        UpdateTableFolds();
        UpdateQuoteFolds();
        Redraw();
    }

    /// <summary>The colour of the lanes of the day page (the tag of Claude Code).</summary>
    public Color TimelineLaneColor { get; set; } = Colors.Gray;

    /// <summary>The colour by the header of a note without a tag.</summary>
    public Color TimelineUntaggedColor { get; set; } = Colors.Gray;

    /// <summary>What is behind the page: the ring that ends a lane is filled with it.</summary>
    public Color TimelineBackground { get; set; } = Colors.White;

    /// <summary>
    /// A line of the day page was picked (0-based): a click on the header of an event, a double click anywhere in it.
    /// </summary>
    public event EventHandler<int>? LineActivated;

    /// <summary>The hand over the header of an event: a click on it opens the note.</summary>
    private void OnTimelinePointerMoved(object? sender, PointerEventArgs e)
    {
        if (_timelinePage is not { } page)
        {
            return;
        }

        var over = _editor.GetPositionFromPoint(e.GetPosition(_editor)) is { } at && page.HeaderAt(at.Line - 1) is not null;
        if (over != _overTimelineHeader)
        {
            _overTimelineHeader = over;
            _editor.TextArea.TextView.Cursor = new Cursor(over ? StandardCursorType.Hand : StandardCursorType.Ibeam);
        }
    }

    private bool _overTimelineHeader;

    /// <summary>The header of an event of the day page at a line (1-based), or null.</summary>
    internal WolfMark.Core.Notes.DaySection? TimelineHeaderAt(int lineNumber) => _timelinePage?.HeaderAt(lineNumber - 1);

    /// <summary>1-based line of the caret (the line-number margin draws it darker, the chips sit on it).</summary>
    internal int CaretLine => _caretLine;

    /// <summary>Formats at the caret (toolbar buttons show them as pressed).</summary>
    public event EventHandler<IReadOnlySet<FormatCommand>>? ActiveFormatsChanged;

    /// <summary>
    /// A wiki link <c>[[…]]</c> was followed (Ctrl+click, or "Open linked note" in the menu): the text between the
    /// brackets. The app decides where it leads.
    /// </summary>
    public event EventHandler<string>? NoteLinkRequested;

    public IReadOnlySet<FormatCommand> ActiveFormats => _activeFormats;

    /// <summary>True when text continues below the visible area ("continues ⌄" in the gutter).</summary>
    public bool HasMoreBelow { get; private set; }

    public event EventHandler<bool>? OverflowChanged;

    public void ScrollToEnd() => _editor.ScrollToEnd();

    public void ScrollToStart() => _editor.ScrollToHome();

    /// <summary>
    /// The lines in view changed (0-based, first and last): the strip above the day page shows where in the day
    /// the reader is. Raised only for another range than the last one.
    /// </summary>
    public event EventHandler<(int First, int Last)>? VisibleLinesChanged;

    private (int First, int Last) _visibleLines = (-1, -1);

    private void ReportVisibleLines()
    {
        var view = _editor.TextArea.TextView;
        if (VisibleLinesChanged is null || !view.VisualLinesValid || view.VisualLines.Count == 0)
        {
            return;
        }

        var range = (view.VisualLines[0].FirstDocumentLine.LineNumber - 1, view.VisualLines[^1].LastDocumentLine.LineNumber - 1);
        if (range != _visibleLines)
        {
            _visibleLines = range;
            VisibleLinesChanged(this, range);
        }
    }

    /// <summary>Scrolls a line (0-based) to the top of the view – an event of the day page picked on the strip.</summary>
    public void ScrollToLine(int line)
    {
        var doc = _editor.Document;
        if (doc.LineCount == 0)
        {
            return;
        }

        var top = _editor.TextArea.TextView.GetVisualTopByDocumentLine(Math.Clamp(line + 1, 1, doc.LineCount));
        _editor.ScrollToVerticalOffset(Math.Max(0, top - 6));
    }

    private void UpdateOverflow()
    {
        ReportVisibleLines();
        var view = _editor.TextArea.TextView;
        var more = view.VerticalOffset + view.Bounds.Height < view.DocumentHeight - 1;
        if (more != HasMoreBelow)
        {
            HasMoreBelow = more;
            OverflowChanged?.Invoke(this, more);
        }
    }

    /// <param name="keepView">
    /// The same note in another version (reloaded from disk): the view stays on the line it shows, the caret where
    /// it was and opened quotes open – a note that is rewritten while it is read must not jump.
    /// </param>
    public void Load(string text, bool caretToEnd, bool readOnly, bool keepView = false)
    {
        text = text.Replace("\r\n", "\n");
        var caret = _editor.CaretOffset;
        _keptView = keepView ? ViewAnchor() : null;
        _applying++;
        try
        {
            _lines = [];
            _tables = [];
            UpdateTableFolds();
            _quotes = [];
            if (!keepView)
            {
                _openQuotes.Clear(); // another note
            }

            UpdateQuoteFolds();
            _segments.Clear();
            var open = _openQuotes.ToArray();
            _editor.Document.Text = text;
            _openQuotes.Clear();
            _openQuotes.UnionWith(open); // replacing the text is no edit: the quotes did not move with it
            _editor.Document.UndoStack.ClearAll();
            _editor.IsReadOnly = readOnly;
            _editor.CaretOffset = keepView ? Math.Min(caret, text.Length) : caretToEnd ? text.Length : 0;
            _text = text;
        }
        finally
        {
            _applying--;
        }

        // Plain text until the first tokens arrive – kept invisible so a note does not flash raw Markdown.
        _editor.Opacity = 0;
        _reveal.Start();
        _highlighter.Request(text);
        if (!keepView)
        {
            Dispatcher.UIThread.Post(() => _editor.TextArea.Caret.BringCaretToView(), DispatcherPriority.Background);
        }
    }

    /// <summary>The view of a note being loaded again, taken before its text was replaced: put back once the new text is lexed and folded.</summary>
    private (int Line, double Delta)? _keptView;

    /// <summary>The first line in view (1-based) and how far above the view's top it starts.</summary>
    private (int Line, double Delta)? ViewAnchor()
    {
        var view = _editor.TextArea.TextView;
        if (view.VerticalOffset <= 0 || !view.VisualLinesValid || view.VisualLines.Count == 0)
        {
            return null;
        }

        var first = view.VisualLines[0];
        return (first.FirstDocumentLine.LineNumber, first.VisualTop - view.VerticalOffset);
    }

    private void RestoreKeptView()
    {
        if (_keptView is not { } kept)
        {
            return;
        }

        _keptView = null;
        void Scroll()
        {
            if (kept.Line <= _editor.Document.LineCount)
            {
                _editor.ScrollToVerticalOffset(Math.Max(0, _editor.TextArea.TextView.GetVisualTopByDocumentLine(kept.Line) - kept.Delta));
            }
        }

        Scroll();
        Dispatcher.UIThread.Post(Scroll, DispatcherPriority.Background); // again once the folded text is laid out
    }

    public void FocusEditor() => _editor.Focus();

    /// <summary>Toolbar formatting: the shared text functions on the selection or the caret's line.</summary>
    public void Execute(FormatCommand command)
    {
        if (_editor.IsReadOnly)
        {
            return;
        }

        var (start, length, caret) = (_editor.SelectionStart, _editor.SelectionLength, _editor.CaretOffset);
        Apply(command switch
        {
            FormatCommand.Bold => MarkdownEditing.ToggleWrap(_text, start, length, "**"),
            FormatCommand.Italic => MarkdownEditing.ToggleWrap(_text, start, length, "*"),
            FormatCommand.Strikethrough => MarkdownEditing.ToggleWrap(_text, start, length, "~~"),
            FormatCommand.Code => MarkdownEditing.ToggleCode(_text, start, length),
            FormatCommand.Link => MarkdownEditing.InsertLink(_text, start, length),
            FormatCommand.Task => MarkdownEditing.SpansLines(_text, start, length)
                ? MarkdownEditing.ToggleBlock(_text, start, length, BlockKind.Task)
                : MarkdownEditing.ToggleTask(_text, caret),
            FormatCommand.Heading1 => MarkdownEditing.ToggleHeading(_text, caret, 1),
            FormatCommand.Heading2 => MarkdownEditing.ToggleHeading(_text, caret, 2),
            FormatCommand.Heading3 => MarkdownEditing.ToggleHeading(_text, caret, 3),
            FormatCommand.Quote => MarkdownEditing.ToggleBlock(_text, start, length, BlockKind.Quote),
            FormatCommand.Bullet => MarkdownEditing.ToggleBlock(_text, start, length, BlockKind.Bullet),
            FormatCommand.Numbered => MarkdownEditing.ToggleBlock(_text, start, length, BlockKind.Numbered),
            _ => MarkdownEditing.ToggleBlock(_text, start, length, BlockKind.Paragraph),
        });
        _editor.Focus();
    }

    /// <summary>Copy as plain text or HTML (the shared converter), for the toolbar menu.</summary>
    public string SelectionOrAll() => _editor.SelectionLength > 0 ? _editor.SelectedText : _text;

    // ------------------------------------------------------------------ for the colorizer and the generator

    internal MarkdownToken[]? TokensOf(DocumentLine line)
    {
        var index = line.LineNumber - 1;
        if (index >= _lines.Length)
        {
            return null;
        }

        var cached = _lines[index];
        if (cached.Text.Length != line.Length || cached.Text != _editor.Document.GetText(line))
        {
            return null;
        }

        // The header of an event of the day page is a label, not Markdown: a project named "my_project_" is no emphasis.
        return _timelinePage?.HeaderAt(index) is null ? cached.Tokens : [];
    }

    internal List<MarkupSegment> SegmentsOf(DocumentLine line)
    {
        if (_mode != EditorMode.Formatted || ShownTableAt(line.LineNumber) is not null
            || (ClosedQuoteAt(line.LineNumber) is { } quote && quote.Hides(line.LineNumber - 1)))
        {
            return [];
        }

        if (!_segments.TryGetValue(line.LineNumber, out var segments))
        {
            segments = TokensOf(line) is { } tokens
                ? MarkupSegments.Build(_editor.Document.GetText(line), tokens, ResolveImage)
                : [];
            _segments[line.LineNumber] = segments;
        }

        return segments;
    }

    /// <summary>The table holding a line (0-based), from the newest tokens.</summary>
    internal MarkdownTable? TableAt(int index) => _tables.FirstOrDefault(t => t.Contains(index));

    /// <summary>The table shown as a grid over a line (1-based): <see cref="GridTableAt"/> with its lines collapsed.</summary>
    internal MarkdownTable? ShownTableAt(int lineNumber) =>
        GridTableAt(lineNumber) is { } table && _tableFolds.TryGetValue(table.FirstLine, out var fold) && fold.IsCollapsed
        && fold.Start?.LineNumber == table.FirstLine + 2 && fold.End?.LineNumber == table.LastLine + 1 ? table : null; // the fold may have moved with an edit

    /// <summary>The table to show as a grid over a line (1-based): formatted mode, caret elsewhere, tokens current.</summary>
    private MarkdownTable? GridTableAt(int lineNumber)
    {
        if (_mode != EditorMode.Formatted || TableAt(lineNumber - 1) is not { } table || table.Contains(_editor.TextArea.Caret.Line - 1))
        {
            return null;
        }

        if (QuoteFold.At(_quotes, table.LastLine) is { } quote && quote.Hides(table.LastLine) && !_openQuotes.Contains(quote.FirstLine))
        {
            return null; // a folded quote hides the table's end: its shown lines stay text until the quote is opened
        }

        var doc = _editor.Document;
        for (var i = table.FirstLine; i <= table.LastLine; i++)
        {
            if (i >= doc.LineCount || TokensOf(doc.GetLineByNumber(i + 1)) is null)
            {
                return null; // typed since the last lexing: the table may have changed
            }
        }

        return table;
    }

    private readonly Dictionary<int, Grid> _shownGrids = []; // by table's first line: the grid last built for it

    /// <summary>The generator built a table's grid (the line numbers place the last number by its last row).</summary>
    internal void RememberGrid(int firstLine, Grid grid) => _shownGrids[firstLine] = grid;

    /// <summary>The grid shown for the table starting at a line (0-based), if it is shown.</summary>
    internal Grid? GridOf(int firstLine) =>
        ShownTableAt(firstLine + 1) is { } t && t.FirstLine == firstLine && _shownGrids.TryGetValue(firstLine, out var grid) ? grid : null;

    /// <summary>A click on a grid cell: the caret into the table's source there.</summary>
    internal void PlaceCaret(int offset)
    {
        _editor.CaretOffset = Math.Clamp(offset, 0, _editor.Document.TextLength);
        _editor.Focus();
    }

    /// <summary>The preview of an image file, or null while it loads (the link shows as text meanwhile).</summary>
    internal ImagePreview? PreviewOf(string path)
    {
        if (_previews.TryGetValue(path, out var preview))
        {
            return preview;
        }

        if (_previewLoading.Add(path))
        {
            var pixels = (int)Math.Ceiling(PreviewRows * RowHeight * Scale);
            var cache = PreviewCacheDirectory;
            _ = Task.Run(() =>
            {
                try
                {
                    return ImagePreviews.Load(path, pixels, cache);
                }
                catch (Exception)
                {
                    return null; // missing, not an image – the link stays a link
                }
            }).ContinueWith(t => Dispatcher.UIThread.Post(() =>
            {
                _previewLoading.Remove(path);
                _previews[path] = t.Result;
                Redraw();
            }), TaskScheduler.Default);
        }

        return null;
    }

    /// <summary><see cref="PreviewRows"/> text rows high (smaller pictures keep their size), never wider than the text.</summary>
    internal Size PreviewSize(ImagePreview preview)
    {
        var height = Math.Min(PreviewRows * RowHeight, preview.Pixels.Height / Scale);
        var width = height * preview.Pixels.Width / preview.Pixels.Height;
        var column = Math.Max(80, _editor.TextArea.TextView.Bounds.Width - 40);
        if (width > column)
        {
            width = column;
            height = width * preview.Pixels.Height / preview.Pixels.Width;
        }

        return new Size(Math.Round(width), Math.Round(height));
    }

    internal void OpenFile(string path)
    {
        if (TopLevel.GetTopLevel(this)?.Launcher is { } launcher)
        {
            _ = launcher.LaunchFileInfoAsync(new FileInfo(path));
        }
    }

    private double RowHeight => _theme.FontSize * 1.4;

    private double Scale => TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;

    private string? ResolveImage(string url) =>
        NoteDirectory is { } dir && NotesRoot is { } root && MarkdownImageLink.TryResolveLocal(dir, root, url, out var full) ? full : null;

    // ------------------------------------------------------------------ text model

    private void OnTokens(LineTokens[] lines, int first, int last)
    {
        _lines = lines;
        _tables = MarkdownTable.Find(lines.Length, i => lines[i].Text, i => lines[i].Tokens.Any(t =>
            t.Kind is MarkdownTokenKind.CodeFence or MarkdownTokenKind.CodeBlock or MarkdownTokenKind.FrontMatter));
        _activeTable = ActiveTable();
        _quotes = QuoteFold.Find(lines.Length, i => QuoteFold.IsQuoteLine(lines[i].Tokens), i => lines[i].Text);
        // The day page: its long notes fold too – while the text lexed is that page's.
        _pageFolds = _timelinePage is { Folds.Count: > 0 } page && page.LineCount == lines.Length ? page : null;
        if (_pageFolds is not null)
        {
            _quotes = QuoteFold.Merge(_pageFolds.Folds, _quotes);
        }
        OpenQuoteAtCaret();
        UpdateTableFolds(); // after the quotes: a table a folded quote cuts is no grid
        UpdateQuoteFolds();
        Redraw();
        RestoreKeptView();
        Reveal();
        OnCaretMoved();
    }

    private void OnCaretMoved()
    {
        var line = _editor.TextArea.Caret.Line;
        if (line != _caretLine)
        {
            _caretLine = line;
            _lineNumbers.InvalidateVisual();
        }

        _chips.InvalidateVisual();
        UpdateActiveFormats();
        if (ActiveTable() is var active && active != _activeTable)
        {
            _activeTable = active; // into or out of a table: grid ↔ source
            UpdateTableFolds();
            Redraw();
        }

        if (OpenQuoteAtCaret())
        {
            UpdateTableFolds();
            UpdateQuoteFolds();
            Redraw();
        }
    }

    // ------------------------------------------------------------------ folded quotes (M13-08)

    /// <summary>The text of the row that opens a folded quote; {0} = the number of hidden lines.</summary>
    public string FoldMoreText { get; set; } = "Show all (+{0})";

    /// <summary>The folded quote over a line (1-based), shown and hidden lines alike: <see cref="FoldedQuoteAt"/> with its lines collapsed.</summary>
    internal QuoteFold? ClosedQuoteAt(int lineNumber) =>
        FoldedQuoteAt(lineNumber) is { } fold && _quoteFolds.TryGetValue(fold.FirstLine, out var section) && section.IsCollapsed
        && section.Start?.LineNumber == fold.FirstHidden + 2 && section.End?.LineNumber == fold.LastLine + 1 ? fold : null; // the section may have moved with an edit

    /// <summary>The quote to show folded over a line (1-based): formatted mode, not opened, tokens current.</summary>
    private QuoteFold? FoldedQuoteAt(int lineNumber)
    {
        if (_mode != EditorMode.Formatted || QuoteFold.At(_quotes, lineNumber - 1) is not { } fold || _openQuotes.Contains(fold.FirstLine))
        {
            return null;
        }

        var doc = _editor.Document;
        for (var i = fold.FirstLine; i <= fold.LastLine; i++)
        {
            if (i >= doc.LineCount || TokensOf(doc.GetLineByNumber(i + 1)) is null)
            {
                return null; // typed since the last lexing: the quote may have changed
            }
        }

        return fold;
    }

    /// <summary>
    /// The row element spans the hidden lines; AvaloniaEdit requires the lines it skips (all but the first hidden one)
    /// to be collapsed. Re-made whenever the quotes, the opened ones or the mode change.
    /// </summary>
    private void UpdateQuoteFolds()
    {
        foreach (var section in _quoteFolds.Values)
        {
            section.Uncollapse();
        }

        _quoteFolds.Clear();
        var doc = _editor.Document;
        foreach (var fold in _quotes)
        {
            if (fold.LastLine < doc.LineCount && FoldedQuoteAt(fold.FirstLine + 1) is not null)
            {
                _quoteFolds[fold.FirstLine] = _editor.TextArea.TextView.CollapseLines(doc.GetLineByNumber(fold.FirstHidden + 2), doc.GetLineByNumber(fold.LastLine + 1));
            }
        }
    }

    /// <summary>A line (1-based) of a block quote in formatted mode – the margin draws its bar.</summary>
    internal bool IsQuoteLine(int lineNumber) =>
        _mode == EditorMode.Formatted && lineNumber >= 1 && lineNumber <= _editor.Document.LineCount
        && TokensOf(_editor.Document.GetLineByNumber(lineNumber)) is { } tokens && QuoteFold.IsQuoteLine(tokens);

    /// <summary>The text of the row under an opened quote that folds it again.</summary>
    public string FoldLessText { get; set; } = "Show less";

    /// <summary>The opened quote that ends with a line (1-based), tokens current: the row that folds it again stands after it.</summary>
    internal QuoteFold? OpenQuoteEndingAt(int lineNumber) =>
        _mode == EditorMode.Formatted && _openQuotes.Count > 0 && QuoteFold.At(_quotes, lineNumber - 1) is { } fold
        && fold.LastLine == lineNumber - 1 && _openQuotes.Contains(fold.FirstLine) && fold.LastLine < _editor.Document.LineCount
        && !IsPageFold(fold) // a note of the day page is folded again by the toggle under its time
        && TokensOf(_editor.Document.GetLineByNumber(lineNumber)) is not null ? fold : null;

    /// <summary>
    /// A click on the row under an opened quote: folded again. A caret in the lines that go moves to the end of the
    /// last shown one (inside, it would open the quote at once). The view moves so that the row that opens the quote
    /// again comes under the pointer, where the closing row just was (<paramref name="pointerY"/>, in the text view):
    /// after a long quote the text would otherwise jump to something far below it.
    /// </summary>
    internal void CloseQuote(int firstLine, double pointerY)
    {
        _foldToggled = Environment.TickCount64;
        if (!_openQuotes.Remove(firstLine) || QuoteFold.At(_quotes, firstLine) is not { } fold || fold.LastLine >= _editor.Document.LineCount)
        {
            return;
        }

        var doc = _editor.Document;
        var hiddenFrom = doc.GetLineByNumber(fold.FirstHidden + 1).Offset;
        var hiddenTo = doc.GetLineByNumber(fold.LastLine + 1).EndOffset;
        if ((_editor.CaretOffset >= hiddenFrom && _editor.CaretOffset <= hiddenTo)
            || (_editor.SelectionLength > 0 && _editor.SelectionStart <= hiddenTo && _editor.SelectionStart + _editor.SelectionLength >= hiddenFrom))
        {
            _editor.SelectionLength = 0;
            _editor.CaretOffset = doc.GetLineByNumber(fold.FirstHidden).EndOffset;
        }

        UpdateTableFolds();
        UpdateQuoteFolds();
        Redraw();
        var view = _editor.TextArea.TextView;
        void Scroll()
        {
            if (fold.FirstHidden < doc.LineCount)
            {
                var row = view.GetVisualTopByDocumentLine(fold.FirstHidden + 1);
                _editor.ScrollToVerticalOffset(Math.Max(0, row + (view.DefaultLineHeight / 2) - pointerY));
            }
        }

        Scroll();
        Dispatcher.UIThread.Post(Scroll, DispatcherPriority.Background); // again once the shorter text is laid out
    }

    /// <summary>A click on the row of a folded quote.</summary>
    internal void OpenQuote(int firstLine)
    {
        _foldToggled = Environment.TickCount64;
        if (_openQuotes.Add(firstLine))
        {
            UpdateTableFolds(); // its tables can be grids now
            UpdateQuoteFolds();
            Redraw();
        }
    }

    /// <summary>
    /// The caret or the other end of the selection inside the hidden lines (find, typing) opens the quote. Just
    /// before or after the row is not inside: there the caret stands when the arrows step over it.
    /// </summary>
    private bool OpenQuoteAtCaret()
    {
        var opened = false;
        var doc = _editor.Document;
        foreach (var offset in (int[])[_editor.CaretOffset, _editor.SelectionStart, _editor.SelectionStart + _editor.SelectionLength])
        {
            if (offset < 0 || offset > doc.TextLength || FoldedQuoteAt(doc.GetLineByOffset(offset).LineNumber) is not { } fold || fold.LastLine >= doc.LineCount)
            {
                continue;
            }

            if (offset > doc.GetLineByNumber(fold.FirstHidden + 1).Offset && offset < doc.GetLineByNumber(fold.LastLine + 1).EndOffset)
            {
                opened |= _openQuotes.Add(fold.FirstLine);
            }
        }

        return opened;
    }

    /// <summary>Opened quotes keep their place over an edit: those below it move with the lines.</summary>
    private void ShiftOpenQuotes(DocumentChangeEventArgs e)
    {
        if (_openQuotes.Count == 0)
        {
            return;
        }

        var delta = e.InsertedText.Text.AsSpan().Count('\n') - e.RemovedText.Text.AsSpan().Count('\n');
        if (delta == 0)
        {
            return;
        }

        var line = _editor.Document.GetLineByOffset(e.Offset).LineNumber - 1;
        var moved = _openQuotes.Select(first => first > line ? Math.Max(line + 1, first + delta) : first).ToList();
        _openQuotes.Clear();
        _openQuotes.UnionWith(moved);
    }

    /// <summary>
    /// A grid element spans its table's lines; AvaloniaEdit requires the lines it skips (all but the first) to be
    /// collapsed, as a fold does. Re-made whenever the tables, the caret's table or the mode change.
    /// </summary>
    private void UpdateTableFolds()
    {
        foreach (var fold in _tableFolds.Values)
        {
            fold.Uncollapse();
        }

        _tableFolds.Clear();
        var doc = _editor.Document;
        foreach (var table in _tables)
        {
            if (table.LastLine < doc.LineCount && GridTableAt(table.FirstLine + 1) is not null)
            {
                _tableFolds[table.FirstLine] = _editor.TextArea.TextView.CollapseLines(doc.GetLineByNumber(table.FirstLine + 2), doc.GetLineByNumber(table.LastLine + 1));
            }
        }
    }

    private int ActiveTable() => _mode == EditorMode.Formatted && TableAt(_editor.TextArea.Caret.Line - 1) is { } t ? t.FirstLine : -1;

    /// <summary>Heading level, task and the inline formats around the caret, from the line's tokens.</summary>
    private void UpdateActiveFormats()
    {
        var active = new HashSet<FormatCommand>();
        var doc = _editor.Document;
        if (_caretLine >= 1 && _caretLine <= doc.LineCount && TokensOf(doc.GetLineByNumber(_caretLine)) is { } tokens)
        {
            var column = _editor.TextArea.Caret.Column - 1;
            foreach (var t in tokens)
            {
                FormatCommand? line = t.Kind switch
                {
                    MarkdownTokenKind.Heading1 => FormatCommand.Heading1,
                    MarkdownTokenKind.Heading2 => FormatCommand.Heading2,
                    MarkdownTokenKind.Heading3 => FormatCommand.Heading3,
                    MarkdownTokenKind.TaskOpen or MarkdownTokenKind.TaskDone => FormatCommand.Task,
                    _ => null,
                };
                if (line is { } l)
                {
                    active.Add(l);
                }

                FormatCommand? inline = t.Kind switch
                {
                    MarkdownTokenKind.Strong => FormatCommand.Bold,
                    MarkdownTokenKind.Emphasis => FormatCommand.Italic,
                    MarkdownTokenKind.Strikethrough => FormatCommand.Strikethrough,
                    MarkdownTokenKind.InlineCode => FormatCommand.Code,
                    MarkdownTokenKind.LinkText or MarkdownTokenKind.WikiLink => FormatCommand.Link,
                    _ => null,
                };
                if (inline is { } i && t.Start <= column && column <= t.End)
                {
                    active.Add(i);
                }
            }
        }

        if (!active.SetEquals(_activeFormats))
        {
            _activeFormats = active;
            ActiveFormatsChanged?.Invoke(this, active);
        }
    }

    // ------------------------------------------------------------------ context menu

    /// <summary>Clipboard, the line's block type and inline formats, copy as plain text or HTML.</summary>
    private ContextMenu BuildContextMenu()
    {
        MenuItem Item(string key, Action action, string? gesture = null)
        {
            var item = new MenuItem { Header = Strings.Get(key) };
            if (gesture is not null)
            {
                item.InputGesture = KeyGesture.Parse(gesture);
            }

            item.Click += (_, _) => action();
            return item;
        }

        MenuItem Format(string key, FormatCommand command) => Item(key, () => Execute(command));
        // Links are not clickable (a click places the caret); a web link opens from here.
        var openLink = Item(R.Menu_OpenLink, () =>
        {
            if (_menuLink is { } url && TopLevel.GetTopLevel(this)?.Launcher is { } launcher)
            {
                _ = launcher.LaunchUriAsync(new Uri(url));
            }
        });
        var linkSeparator = new Separator();
        var openNote = Item(R.Menu_OpenNoteLink, () =>
        {
            if (_menuNote is { } note)
            {
                NoteLinkRequested?.Invoke(this, note);
            }
        });
        var menu = new ContextMenu
        {
            Items =
            {
                openLink,
                openNote,
                linkSeparator,
                Item(R.Menu_Cut, () => _ = CopySelectionAsync(cut: true), "Ctrl+X"),
                Item(R.Menu_Copy, () => _ = CopySelectionAsync(cut: false), "Ctrl+C"),
                Item(R.Menu_Paste, () => _ = PasteAsync(), "Ctrl+V"),
                Item(R.Menu_SelectAll, () => _editor.SelectAll(), "Ctrl+A"),
                new Separator(),
                Format(R.Format_Paragraph, FormatCommand.Paragraph),
                Item(R.Format_H1, () => Execute(FormatCommand.Heading1)),
                Item(R.Format_H2, () => Execute(FormatCommand.Heading2)),
                Item(R.Format_H3, () => Execute(FormatCommand.Heading3)),
                Format(R.Format_Quote, FormatCommand.Quote),
                Format(R.Format_Bullet, FormatCommand.Bullet),
                Format(R.Format_Numbered, FormatCommand.Numbered),
                Format(R.Format_Task, FormatCommand.Task),
                new Separator(),
                Format(R.Format_Bold, FormatCommand.Bold),
                Format(R.Format_Italic, FormatCommand.Italic),
                Format(R.Format_Strike, FormatCommand.Strikethrough),
                Format(R.Format_Code, FormatCommand.Code),
                Format(R.Format_Link, FormatCommand.Link),
                new Separator(),
                Item(R.Copy_Plain, () => _ = CopyAsync(MarkdownConvert.ToPlainText(SelectionOrAll()))),
                Item(R.Copy_Html, () => _ = CopyAsync(MarkdownConvert.ToHtml(SelectionOrAll()))),
            },
        };
        menu.Opening += (_, _) =>
        {
            openLink.IsVisible = _menuLink is not null;
            openNote.IsVisible = _menuNote is not null;
            linkSeparator.IsVisible = _menuLink is not null || _menuNote is not null;
            // Editing entries only for editable notes; copying always.
            foreach (var item in menu.Items.OfType<MenuItem>())
            {
                var header = item.Header as string;
                item.IsEnabled = !_editor.IsReadOnly
                    || header == Strings.Get(R.Menu_OpenLink)
                    || header == Strings.Get(R.Menu_OpenNoteLink)
                    || header == Strings.Get(R.Menu_Copy)
                    || header == Strings.Get(R.Menu_SelectAll)
                    || header == Strings.Get(R.Copy_Plain)
                    || header == Strings.Get(R.Copy_Html);
            }
        };
        menu.Closed += (_, _) => _menuLink = _menuNote = null; // a menu from the keyboard has no link under a pointer
        return menu;
    }

    /// <summary>
    /// Copy and cut give the Markdown, widened to the markup around the selection – "**bold**" and not just "bold",
    /// whose asterisks formatted mode hides (as the Windows editor does).
    /// </summary>
    private async Task CopySelectionAsync(bool cut)
    {
        var start = _editor.SelectionStart;
        var length = _editor.SelectionLength;
        var text = _text;
        if (length <= 0 || start < 0 || start + length > text.Length)
        {
            return;
        }

        var (from, to) = MarkdownEditing.ExpandToMarkup(text, start, start + length);
        await CopyAsync(text[from..to]);
        if (cut && !_editor.IsReadOnly && ReferenceEquals(text, _text))
        {
            Apply(new TextEdit(from, to - from, string.Empty, from, 0));
        }
    }

    private async Task CopyAsync(string text)
    {
        if (TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
        {
            await clipboard.SetTextAsync(text);
        }
    }

    private void Redraw()
    {
        _segments.Clear();
        _editor.TextArea.TextView.Redraw();
        _chips.InvalidateVisual();
    }

    private void Reveal()
    {
        _reveal.Stop();
        _editor.Opacity = 1;
    }

    private void OnTextChanged()
    {
        if (_applying > 0)
        {
            return;
        }

        var old = _text;
        _text = _editor.Document.Text;
        _highlighter.Request(_text);
        TextEdited?.Invoke(this, _text);
        if (_mode == EditorMode.Formatted && !_ownLinePending
            && MarkdownImageBlock.KeepOnOwnLine(old, _text, IsImageBlock) is not null)
        {
            // Typed beside a picture: the text gets a line of its own – after AvaloniaEdit finished this change.
            _ownLinePending = true;
            Dispatcher.UIThread.Post(() =>
            {
                _ownLinePending = false;
                if (MarkdownImageBlock.KeepOnOwnLine(old, _text, IsImageBlock) is { } edit)
                {
                    Apply(edit);
                }
            });
        }
    }

    /// <summary>An image-only line shown as a picture (formatted mode treats it as a block).</summary>
    private bool IsImageBlock(string line)
    {
        if (!MarkdownImageBlock.IsImageLine(line))
        {
            return false;
        }

        var open = line.IndexOf("](", StringComparison.Ordinal);
        var url = open < 0 ? null : line[(open + 2)..].TrimEnd().TrimEnd(')');
        return url is not null && ResolveImage(url) is { } path && _previews.TryGetValue(path, out var p) && p is not null;
    }

    /// <summary>One undo step: replace a range, then place the selection.</summary>
    private void Apply(TextEdit edit)
    {
        var doc = _editor.Document;
        if (edit.Start < 0 || edit.Start + edit.Length > doc.TextLength)
        {
            return;
        }

        using (doc.RunUpdate())
        {
            doc.Replace(edit.Start, edit.Length, edit.Insert);
        }

        var start = Math.Clamp(edit.SelectionStart, 0, doc.TextLength);
        _editor.Select(start, Math.Clamp(edit.SelectionLength, 0, doc.TextLength - start));
        _editor.TextArea.Caret.BringCaretToView();
    }

    // ------------------------------------------------------------------ keys and pointer

    /// <summary>The font size step of a Ctrl shortcut, by the character on the layout: "+" (or "=") +1, "-" −1, "0" 0.</summary>
    private static int? ZoomStep(KeyEventArgs e) => e.Key switch
    {
        Key.Add => 1,
        Key.Subtract => -1,
        Key.D0 or Key.NumPad0 => 0,
        _ => e.KeySymbol switch
        {
            "+" or "=" => 1,
            "-" => -1,
            null => e.Key switch { Key.OemPlus => 1, Key.OemMinus => -1, _ => null },
            _ => null,
        },
    };

    private void OnZoomWheel(object? sender, PointerWheelEventArgs e)
    {
        if (!e.KeyModifiers.HasFlag(KeyModifiers.Control) && !e.KeyModifiers.HasFlag(KeyModifiers.Meta))
        {
            return;
        }

        // Ctrl+wheel zooms instead of scrolling; a touchpad sends fractions of a notch.
        e.Handled = true;
        _zoomWheel += e.Delta.Y;
        while (Math.Abs(_zoomWheel) >= 1)
        {
            var step = Math.Sign(_zoomWheel);
            _zoomWheel -= step;
            FontZoomRequested?.Invoke(this, step);
        }
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        var ctrl = e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Meta);
        var shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        if (ctrl && !e.KeyModifiers.HasFlag(KeyModifiers.Alt) && ZoomStep(e) is { } zoom)
        {
            e.Handled = true;
            FontZoomRequested?.Invoke(this, zoom);
            return;
        }

        var start = _editor.SelectionStart;
        var length = _editor.SelectionLength;
        var text = _text;
        if (ctrl && !shift && length > 0 && (e.Key is Key.C or Key.X) && !e.KeyModifiers.HasFlag(KeyModifiers.Alt))
        {
            // With a selection: the editor's own copy would leave the hidden markup behind.
            e.Handled = true;
            _ = CopySelectionAsync(cut: e.Key == Key.X);
            return;
        }

        if (ctrl && e.Key == Key.E && !shift)
        {
            e.Handled = true;
            ModeToggleRequested?.Invoke(this, EventArgs.Empty);
            return;
        }

        if (_editor.IsReadOnly)
        {
            return;
        }

        TextEdit? edit = e.Key switch
        {
            Key.B when ctrl && !shift => MarkdownEditing.ToggleWrap(text, start, length, "**"),
            Key.I when ctrl && !shift => MarkdownEditing.ToggleWrap(text, start, length, "*"),
            Key.K when ctrl && !shift && length > 0 => MarkdownEditing.InsertLink(text, start, length),
            Key.L when ctrl && shift => MarkdownEditing.SpansLines(text, start, length)
                ? MarkdownEditing.ToggleBlock(text, start, length, BlockKind.Task)
                : MarkdownEditing.ToggleTask(text, start),
            Key.Enter when !ctrl && !shift && length == 0 => MarkdownEditing.ContinueList(text, start),
            Key.Tab when !ctrl => MarkdownEditing.Indent(text, start, length, outdent: shift),
            Key.Back when !ctrl && length == 0 && _mode == EditorMode.Formatted => MarkdownImageBlock.Backspace(text, start, IsImageBlock),
            Key.Delete when !ctrl && length == 0 && _mode == EditorMode.Formatted => MarkdownImageBlock.Delete(text, start, IsImageBlock),
            _ => null,
        };

        if (edit is { } change)
        {
            e.Handled = true;
            Apply(change);
            return;
        }

        if (ctrl && !shift && e.Key == Key.V)
        {
            e.Handled = true;
            _ = PasteAsync();
        }
    }

    /// <summary>
    /// A right click remembers the web link under the pointer for the context menu; a click on a task checkbox
    /// toggles it (formatted mode, or with Ctrl in raw mode; editable notes).
    /// </summary>
    private void OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(_editor).Properties.IsRightButtonPressed)
        {
            _menuLink = _editor.GetPositionFromPoint(e.GetPosition(_editor)) is { } at
                && _editor.Document.GetLineByNumber(at.Line) is var atLine
                && TokensOf(atLine) is { } atTokens
                ? MarkdownLinks.WebUrlAt(_editor.Document.GetText(atLine), atTokens, at.Column - 1)
                : null;
            _menuNote = _menuLink is null ? WikiLinkAt(e.GetPosition(_editor)) : null;
            return;
        }

        if (_timelinePage is { } page && e.KeyModifiers == KeyModifiers.None
            && e.GetCurrentPoint(_editor).Properties.IsLeftButtonPressed
            && _editor.GetPositionFromPoint(e.GetPosition(_editor)) is { } picked
            && (e.ClickCount == 2 || (e.ClickCount == 1 && page.HeaderAt(picked.Line - 1) is not null)))
        {
            if (e.ClickCount == 2 && Environment.TickCount64 - _foldToggled < 600)
            {
                return; // the second click of two on a fold's row: no line was picked
            }

            e.Handled = true;
            LineActivated?.Invoke(this, picked.Line - 1);
            return;
        }

        if (e.KeyModifiers is KeyModifiers.Control or KeyModifiers.Meta
            && e.GetCurrentPoint(_editor).Properties.IsLeftButtonPressed
            && WikiLinkAt(e.GetPosition(_editor)) is { } linked)
        {
            // Ctrl+click (⌘ on macOS) follows a wiki link; a plain click places the caret in it, so it can be edited.
            e.Handled = true;
            NoteLinkRequested?.Invoke(this, linked);
            return;
        }

        // Raw mode shows "[ ]" as text to edit: there the box is toggled only with Ctrl (⌘ on macOS).
        var modifiersFit = _mode == EditorMode.Formatted
            ? e.KeyModifiers == KeyModifiers.None
            : e.KeyModifiers is KeyModifiers.Control or KeyModifiers.Meta;
        if (!modifiersFit || _editor.IsReadOnly
            || !e.GetCurrentPoint(_editor).Properties.IsLeftButtonPressed
            || _editor.GetPositionFromPoint(e.GetPosition(_editor)) is not { } position)
        {
            return;
        }

        var line = _editor.Document.GetLineByNumber(position.Line);
        var column = position.Column - 1;
        if (TokensOf(line) is { } tokens
            && tokens.Any(t => t.Kind is MarkdownTokenKind.TaskOpen or MarkdownTokenKind.TaskDone && t.Start <= column && column <= t.End))
        {
            e.Handled = true;
            Apply(MarkdownEditing.ToggleTask(_text, line.Offset + column));
        }
    }

    /// <summary>The text of the wiki link <c>[[…]]</c> under a point of the editor, or null.</summary>
    private string? WikiLinkAt(Point point) =>
        _editor.GetPositionFromPoint(point) is { } at
        && _editor.Document.GetLineByNumber(at.Line) is var line
        && TokensOf(line) is { } tokens
            ? WikiLinks.TargetAt(_editor.Document.GetText(line), tokens, at.Column - 1)
            : null;

    // ------------------------------------------------------------------ paste and drop

    private async Task PasteAsync()
    {
        if (TopLevel.GetTopLevel(this)?.Clipboard is not { } clipboard)
        {
            return;
        }

        try
        {
            if (await clipboard.TryGetFilesAsync() is { } files && await InsertImageFilesAsync(files, null))
            {
                return;
            }

            if (ImagePasteHandler is { } handler && await clipboard.TryGetBitmapAsync() is { } bitmap)
            {
                using var png = new MemoryStream();
                bitmap.Save(png, PngBitmapEncoderOptions.Default);
                if (await handler(png.ToArray(), ".png") is { } link)
                {
                    InsertImageLinks($"![]({link})", null);
                }

                return;
            }

            if (await clipboard.TryGetTextAsync() is { } text)
            {
                text = text.Replace("\r\n", "\n").Replace('\r', '\n');
                Apply(new TextEdit(_editor.SelectionStart, _editor.SelectionLength, text, _editor.SelectionStart + text.Length, 0));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            // clipboard owned by another app – this paste is skipped
        }
    }

    private void OnDragOver(object? sender, DragEventArgs e)
    {
        if (!_editor.IsReadOnly && ImagePasteHandler is not null && e.DataTransfer.TryGetFiles() is { } files
            && files.Any(f => IsImageFile(f.TryGetLocalPath())))
        {
            e.DragEffects = DragDropEffects.Copy;
            e.Handled = true;
        }
    }

    private async void OnDrop(object? sender, DragEventArgs e)
    {
        if (_editor.IsReadOnly || e.DataTransfer.TryGetFiles() is not { } files)
        {
            return;
        }

        int? at = _editor.GetPositionFromPoint(e.GetPosition(_editor)) is { } position
            ? _editor.Document.GetOffset(position.Location)
            : null;
        e.Handled = true;
        try
        {
            await InsertImageFilesAsync(files, at);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // the source went away mid-drop – as in the Windows editor, nothing is inserted
        }
    }

    /// <summary>Copies image files into the note's assets and links them on lines of their own.</summary>
    private async Task<bool> InsertImageFilesAsync(IEnumerable<IStorageItem> items, int? at)
    {
        var paths = items.Select(i => i.TryGetLocalPath()).Where(IsImageFile).Select(p => p!).ToList();
        if (paths.Count == 0 || ImagePasteHandler is not { } handler)
        {
            return false;
        }

        var links = new List<string>();
        foreach (var path in paths)
        {
            var bytes = await Task.Run(() => File.ReadAllBytesAsync(path));
            if (await handler(bytes, Path.GetExtension(path).ToLowerInvariant()) is { } link)
            {
                var alt = Path.GetFileNameWithoutExtension(path).Replace("[", "(").Replace("]", ")");
                links.Add($"![{alt}]({link})");
            }
        }

        if (links.Count > 0)
        {
            InsertImageLinks(string.Join("\n", links), at);
        }

        return true;
    }

    private void InsertImageLinks(string links, int? at) =>
        Apply(MarkdownImageBlock.InsertOnOwnLine(_text, at ?? _editor.SelectionStart, links));

    private static bool IsImageFile(string? path) =>
        !string.IsNullOrEmpty(path) && MarkdownImageLink.Extensions.Contains(Path.GetExtension(path));
}
