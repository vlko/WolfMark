using System.Diagnostics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Automation.Text;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;
using WolfMark.Core.Diagnostics;
using WolfMark.Core.Markdown;

namespace WolfMark.Editor;

/// <summary>
/// UI Automation (M4-12, ADR 0023): the editor draws its text itself, so without this a screen reader – and a UI
/// test – sees an empty rectangle. The text offered is the text of the file (the document model), in both modes:
/// offsets are the model's, no layout is needed to read or to move by character, word and line.
/// <para>
/// Cost when nobody listens: the peer is created only when a client first asks for it; until then every caret move
/// and edit pays one null check (<see cref="NotifyAutomation"/>). With a peer, an event is raised only when a client
/// subscribed to it. Clients' questions run on the UI thread; they are answered from the model and from layouts of
/// lines in view – a question about the whole note never lays the whole note out. <c>--trace-editor</c> shows both
/// (<see cref="EditorPhase.AutomationEvent"/>, <see cref="EditorPhase.AutomationQuery"/>).
/// </para>
/// </summary>
public sealed partial class MarkdownEditor
{
    private EditorAutomationPeer? _peer; // null until a UI Automation client asks for the editor
    private bool _automationTextChanged;
    private int _automationCaret = -1;
    private int _automationAnchor = -1;

    /// <summary>What a screen reader calls the editor ("Note text").</summary>
    public string AutomationName
    {
        get => AutomationProperties.GetName(_surface);
        set
        {
            if (!AutomationExperiment.Is("no-automation-props"))
            {
                AutomationProperties.SetName(_surface, value);
            }
        }
    }

    /// <summary>Stable id UI tests find the editor by; the same in every language.</summary>
    public string AutomationId
    {
        get => AutomationProperties.GetAutomationId(_surface);
        set
        {
            if (!AutomationExperiment.Is("no-automation-props"))
            {
                AutomationProperties.SetAutomationId(_surface, value);
            }
        }
    }

    internal MarkdownDocumentModel AutomationDocument => _doc;

    internal (int Start, int End) AutomationSelection => Selection;

    internal AutomationPeer CreateAutomationPeer(EditorSurface surface) => _peer ??= new EditorAutomationPeer(surface, this);

    internal static EditorTrace.Scope? TraceQuery() => EditorTrace.Current?.Measure(EditorPhase.AutomationQuery);

    /// <summary>
    /// The text or the selection changed: clients that asked to hear about it are told. Called after every caret
    /// move and edit – it must cost nothing when no client is there.
    /// </summary>
    private void NotifyAutomation(bool textChanged)
    {
        textChanged |= _automationTextChanged;
        _automationTextChanged = false;
        if (_peer is not { } peer)
        {
            return;
        }

        var selectionChanged = _caret != _automationCaret || _anchor != _automationAnchor;
        if (!textChanged && !selectionChanged)
        {
            return;
        }

        _automationCaret = _caret;
        _automationAnchor = _anchor;
        var started = Stopwatch.GetTimestamp();
        var raised = 0;
        try
        {
            if (textChanged && AutomationPeer.ListenerExists(AutomationEvents.TextPatternOnTextChanged))
            {
                peer.RaiseAutomationEvent(AutomationEvents.TextPatternOnTextChanged);
                raised++;
            }

            if (AutomationPeer.ListenerExists(AutomationEvents.TextPatternOnTextSelectionChanged))
            {
                peer.RaiseAutomationEvent(AutomationEvents.TextPatternOnTextSelectionChanged);
                raised++;
            }
        }
        catch (Exception)
        {
            // A client that went away in the middle: typing goes on.
        }

        EditorTrace.Current?.RecordSince(EditorPhase.AutomationEvent, started, raised);
    }

    internal string AutomationText(int start, int end) => Slice(start, end - start);

    /// <summary>The part of the editor on screen, in the coordinates of the window's content (what peers report).</summary>
    internal Rect AutomationViewRect()
    {
        var view = new Rect(0, 0, Math.Max(0, _scroll.ViewportWidth), Math.Max(0, _scroll.ViewportHeight));
        return _scroll.TransformToVisual(null).TransformBounds(view);
    }

    /// <summary>
    /// Rectangles of a range (x, y, width, height one after another), only of what is in view: lines scrolled away
    /// are not laid out for it. A caret (empty range) is one thin rectangle.
    /// </summary>
    internal double[] AutomationBounds(int start, int end)
    {
        if (_lines.Count == 0 || _layoutDeferred || _scroll.ViewportHeight <= 0)
        {
            return [];
        }

        var view = new Rect(0, _scroll.VerticalOffset, Math.Max(0, _scroll.ViewportWidth), _scroll.ViewportHeight);
        var toWindow = _canvas.TransformToVisual(null);
        var result = new List<double>();
        var firstLine = _doc.GetLineAtOffset(start);
        if (start == end)
        {
            var top = LineTop(firstLine);
            if (top <= view.Bottom && top + LineHeight(firstLine) >= view.Top)
            {
                Add(CaretRect(start));
            }

            return [.. result];
        }

        var last = Math.Min(_doc.GetLineAtOffset(end), LineAtY(view.Bottom));
        for (var line = Math.Max(firstLine, LineAtY(view.Top)); line <= last; line++)
        {
            if (HidingFold(line) is not null)
            {
                continue;
            }

            var lineStart = _doc.GetLineStart(line);
            var from = Math.Max(start, lineStart) - lineStart;
            var to = Math.Min(end, lineStart + _doc.GetLineText(line).Length) - lineStart;
            if (to <= from)
            {
                continue;
            }

            var top = LineTop(line);
            if (IsBlock(line) || ShownTable(line) is not null)
            {
                // A picture, or a table drawn as a grid: the box of the line (the grid's other lines take no room).
                var height = LineHeight(line);
                if (height > 0)
                {
                    Add(new Rect(PadLeft, top, _layoutWidth, height));
                }

                continue;
            }

            var layout = EnsureLayout(line);
            var presentation = _lines[line].Presentation!;
            var shownFrom = presentation.ToShown(from);
            var shownTo = presentation.ToShown(to);
            if (shownTo <= shownFrom)
            {
                continue; // only hidden markers
            }

            foreach (var region in layout.GetCharacterRegions(shownFrom, shownTo - shownFrom))
            {
                var b = region.LayoutBounds;
                Add(new Rect(PadLeft + b.X, top + b.Y, b.Width, b.Height));
            }
        }

        return [.. result];

        void Add(Rect rect)
        {
            var left = Math.Max(rect.Left, view.Left);
            var top = Math.Max(rect.Top, view.Top);
            var right = Math.Min(rect.Right, view.Right);
            var bottom = Math.Min(rect.Bottom, view.Bottom);
            if (right < left || bottom <= top)
            {
                return;
            }

            var inWindow = toWindow.TransformBounds(new Rect(left, top, right - left, bottom - top));
            result.Add(inWindow.X);
            result.Add(inWindow.Y);
            result.Add(inWindow.Width);
            result.Add(inWindow.Height);
        }
    }

    /// <summary>The text of the lines in view (whole lines).</summary>
    internal (int Start, int End) AutomationVisibleRange()
    {
        if (_lines.Count == 0 || _layoutDeferred || _scroll.ViewportHeight <= 0)
        {
            return (0, 0);
        }

        var first = LineAtY(_scroll.VerticalOffset);
        var last = LineAtY(_scroll.VerticalOffset + _scroll.ViewportHeight);
        return (_doc.GetLineStart(first), _doc.GetLineStart(last) + _doc.GetLineText(last).Length);
    }

    /// <summary>The offset at a point given in the coordinates of the window's content.</summary>
    internal int AutomationOffsetAt(Point inWindow)
    {
        if (_lines.Count == 0 || _layoutDeferred)
        {
            return 0;
        }

        var point = _canvas.TransformToVisual(null).Inverse is { } toCanvas ? toCanvas.TransformPoint(inWindow) : inWindow;
        return OffsetAt(new Point(point.X, Math.Clamp(point.Y, _scroll.VerticalOffset, _scroll.VerticalOffset + Math.Max(0, _scroll.ViewportHeight))));
    }

    internal void AutomationScrollIntoView(int offset, bool alignToTop)
    {
        if (_lines.Count == 0 || _layoutDeferred || _scroll.ViewportHeight <= 0)
        {
            return;
        }

        _followCaret = false;
        var rect = CaretRect(Math.Clamp(offset, 0, _doc.Length));
        var y = alignToTop ? rect.Y - PadTop : rect.Bottom + PadTop - _scroll.ViewportHeight;
        _scroll.ChangeView(null, Math.Clamp(y, 0, _scroll.ScrollableHeight), null, disableAnimation: true);
    }

    /// <summary>
    /// The whole text replaced by a client (the Value pattern – what a UI test types with), as one undo step and
    /// with everything typing brings: <see cref="TextEdited"/>, autosave.
    /// </summary>
    internal void AutomationSetText(string value)
    {
        if (_readOnly)
        {
            throw new InvalidOperationException("The note is read-only.");
        }

        if (_layoutDeferred)
        {
            return; // nothing loaded yet
        }

        var text = value.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        _keyDownStamp = 0; // no key's latency
        ApplyEdit(new TextEdit(0, _doc.Length, text, text.Length, 0));
    }
}

/// <summary>
/// Temporary A/B switches for measuring what M4-12 costs at startup (<c>WOLFMARK_EXPERIMENT</c>, the same variable
/// as the app's StartupExperiment; tools/smoke-windows.ps1 <c>-StartupExperiment name</c>): "no-editor-surface",
/// "no-automation-props". To be removed with the measurement written down in ADR 0023.
/// </summary>
internal static class AutomationExperiment
{
    private static readonly string[] s_active =
        (Environment.GetEnvironmentVariable("WOLFMARK_EXPERIMENT") ?? string.Empty)
        .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    public static bool Is(string name) => s_active.Contains(name, StringComparer.OrdinalIgnoreCase);
}

/// <summary>
/// What has the keyboard focus in the editor: a plain control around the canvas (Win2D's canvas control is sealed
/// and cannot say what it is to UI Automation). The focused element is then the one with the text pattern – a screen
/// reader that follows the focus lands on the text.
/// </summary>
internal sealed partial class EditorSurface : UserControl
{
    private readonly MarkdownEditor _editor;

    public EditorSurface(MarkdownEditor editor, UIElement canvas)
    {
        _editor = editor;
        Content = canvas;
        IsTabStop = true;
        UseSystemFocusVisuals = false;
        HorizontalAlignment = HorizontalAlignment.Left;
        VerticalAlignment = VerticalAlignment.Top;
    }

    protected override AutomationPeer OnCreateAutomationPeer() => _editor.CreateAutomationPeer(this);
}

/// <summary>The editor for UI Automation: an edit field with the Text pattern (read, move, select) and the Value pattern (the whole text; a client may set it).</summary>
internal sealed partial class EditorAutomationPeer(EditorSurface owner, MarkdownEditor editor) : FrameworkElementAutomationPeer(owner), ITextProvider, IValueProvider
{
    public ITextRangeProvider DocumentRange => Range(0, editor.AutomationDocument.Length);

    public SupportedTextSelection SupportedTextSelection => SupportedTextSelection.Single;

    public bool IsReadOnly => editor.IsReadOnly;

    public string Value
    {
        get
        {
            using var trace = MarkdownEditor.TraceQuery();
            return editor.Text;
        }
    }

    internal IRawElementProviderSimple Provider => ProviderFromPeer(this);

    public ITextRangeProvider[] GetSelection()
    {
        var (start, end) = editor.AutomationSelection;
        return [Range(start, end)];
    }

    public ITextRangeProvider[] GetVisibleRanges()
    {
        using var trace = MarkdownEditor.TraceQuery();
        var (start, end) = editor.AutomationVisibleRange();
        return [Range(start, end)];
    }

    public ITextRangeProvider RangeFromChild(IRawElementProviderSimple childElement) => DocumentRange; // the editor has no child elements

    public ITextRangeProvider RangeFromPoint(Point screenLocation)
    {
        using var trace = MarkdownEditor.TraceQuery();
        var offset = editor.AutomationOffsetAt(screenLocation);
        return Range(offset, offset);
    }

    public void SetValue(string value)
    {
        using var trace = MarkdownEditor.TraceQuery();
        editor.AutomationSetText(value ?? string.Empty);
    }

    protected override object? GetPatternCore(PatternInterface patternInterface) =>
        patternInterface is PatternInterface.Text or PatternInterface.Value ? this : base.GetPatternCore(patternInterface);

    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Edit;

    protected override string GetClassNameCore() => nameof(MarkdownEditor);

    protected override bool IsControlElementCore() => true;

    protected override bool IsContentElementCore() => true;

    /// <summary>The surface is as tall as the note; what is on screen is the view.</summary>
    protected override Rect GetBoundingRectangleCore() => editor.AutomationViewRect();

    private EditorTextRange Range(int start, int end) => new(editor, this, start, end);
}

/// <summary>
/// A stretch of the editor's text for a UI Automation client: two offsets into the document. It is a snapshot –
/// after an edit the offsets are only kept inside the text.
/// </summary>
internal sealed partial class EditorTextRange(MarkdownEditor editor, EditorAutomationPeer peer, int start, int end) : ITextRangeProvider
{
    // UI Automation text attribute and style ids (UIAutomationClient.h).
    private const int IsReadOnlyAttribute = 40015;
    private const int StyleIdAttribute = 40034;
    private const int StyleHeading1 = 70001;
    private const int StyleNormal = 70012;
    private const int StyleQuote = 70014;
    private const int StyleBulletedList = 70015;
    private const int StyleNumberedList = 70016;

    private int _start = start;
    private int _end = end;

    private MarkdownDocumentModel Doc => editor.AutomationDocument;

    public ITextRangeProvider Clone() => new EditorTextRange(editor, peer, _start, _end);

    public bool Compare(ITextRangeProvider textRangeProvider) =>
        textRangeProvider is EditorTextRange other && ReferenceEquals(other.Doc, Doc) && other._start == _start && other._end == _end;

    public int CompareEndpoints(TextPatternRangeEndpoint endpoint, ITextRangeProvider textRangeProvider, TextPatternRangeEndpoint targetEndpoint) =>
        textRangeProvider is EditorTextRange other ? Endpoint(endpoint) - other.Endpoint(targetEndpoint) : 0;

    public void ExpandToEnclosingUnit(TextUnit unit)
    {
        using var trace = MarkdownEditor.TraceQuery();
        Clamp();
        (_start, _end) = TextUnits.Enclosing(Doc, _start, Kind(unit));
    }

    public ITextRangeProvider FindAttribute(int attributeId, object value, bool backward) => null!; // nothing to search by

    public ITextRangeProvider FindText(string text, bool backward, bool ignoreCase)
    {
        using var trace = MarkdownEditor.TraceQuery();
        Clamp();
        var found = TextUnits.Find(Doc.GetText(), _start, _end, text ?? string.Empty, backward, ignoreCase);
        return found < 0 ? null! : new EditorTextRange(editor, peer, found, found + text!.Length);
    }

    public object GetAttributeValue(int attributeId)
    {
        Clamp();
        switch (attributeId)
        {
            case IsReadOnlyAttribute:
                return editor.IsReadOnly;
            case StyleIdAttribute when Doc.LineCount > 0:
                var line = Doc.GetLineAtOffset(_start);
                return _end <= Doc.GetLineStart(line) + Doc.GetLineText(line).Length + 1 ? StyleOf(line) : null!; // several lines: mixed
            default:
                return null!; // not kept by the editor
        }
    }

    public void GetBoundingRectangles(out double[] returnValue)
    {
        using var trace = MarkdownEditor.TraceQuery();
        Clamp();
        returnValue = editor.AutomationBounds(_start, _end);
    }

    public IRawElementProviderSimple GetEnclosingElement() => peer.Provider;

    public string GetText(int maxLength)
    {
        using var trace = MarkdownEditor.TraceQuery();
        Clamp();
        var end = maxLength >= 0 ? Math.Min(_end, _start + maxLength) : _end;
        return editor.AutomationText(_start, end);
    }

    public int Move(TextUnit unit, int count)
    {
        using var trace = MarkdownEditor.TraceQuery();
        Clamp();
        (_start, _end, var moved) = TextUnits.MoveRange(Doc, _start, _end, Kind(unit), count);
        return moved;
    }

    public int MoveEndpointByUnit(TextPatternRangeEndpoint endpoint, TextUnit unit, int count)
    {
        using var trace = MarkdownEditor.TraceQuery();
        Clamp();
        (_start, _end, var moved) = TextUnits.MoveEndpoint(Doc, _start, _end, endpoint == TextPatternRangeEndpoint.End, Kind(unit), count);
        return moved;
    }

    public void MoveEndpointByRange(TextPatternRangeEndpoint endpoint, ITextRangeProvider textRangeProvider, TextPatternRangeEndpoint targetEndpoint)
    {
        if (textRangeProvider is not EditorTextRange other)
        {
            return;
        }

        var target = other.Endpoint(targetEndpoint);
        if (endpoint == TextPatternRangeEndpoint.Start)
        {
            _start = target;
            _end = Math.Max(_end, target);
        }
        else
        {
            _end = target;
            _start = Math.Min(_start, target);
        }

        Clamp();
    }

    public void Select()
    {
        using var trace = MarkdownEditor.TraceQuery();
        Clamp();
        editor.Select(_start, _end - _start);
    }

    public void AddToSelection() => throw new InvalidOperationException("The editor has one selection.");

    public void RemoveFromSelection() => throw new InvalidOperationException("The editor has one selection.");

    public void ScrollIntoView(bool alignToTop)
    {
        using var trace = MarkdownEditor.TraceQuery();
        Clamp();
        editor.AutomationScrollIntoView(alignToTop ? _start : _end, alignToTop);
    }

    public IRawElementProviderSimple[] GetChildren() => [];

    /// <summary>The units the editor tells apart; one it does not know is the next larger one (the UI Automation rule).</summary>
    private static TextUnitKind Kind(TextUnit unit) => unit switch
    {
        TextUnit.Character => TextUnitKind.Character,
        TextUnit.Format or TextUnit.Word => TextUnitKind.Word,
        TextUnit.Line or TextUnit.Paragraph => TextUnitKind.Line,
        _ => TextUnitKind.Document,
    };

    private int Endpoint(TextPatternRangeEndpoint endpoint) => endpoint == TextPatternRangeEndpoint.Start ? _start : _end;

    private void Clamp()
    {
        _start = Math.Clamp(_start, 0, Doc.Length);
        _end = Math.Clamp(_end, _start, Doc.Length);
    }

    /// <summary>Headings, quotes and lists as styles: a screen reader can say "heading level 2" and jump between headings.</summary>
    private object StyleOf(int line)
    {
        var text = Doc.GetLineText(line);
        foreach (var token in Doc.GetTokenArray(line))
        {
            switch (token.Kind)
            {
                case MarkdownTokenKind.Heading1:
                    return StyleHeading1;
                case MarkdownTokenKind.Heading2:
                    return StyleHeading1 + 1;
                case MarkdownTokenKind.Heading3:
                    return StyleHeading1 + 2;
                case MarkdownTokenKind.Quote:
                    return StyleQuote;
                case MarkdownTokenKind.ListMarker when token.Start < text.Length:
                    return char.IsAsciiDigit(text[token.Start]) ? StyleNumberedList : StyleBulletedList;
            }
        }

        return StyleNormal;
    }
}
