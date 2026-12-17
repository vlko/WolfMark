using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using WolfMark.App.Infrastructure;
using WolfMark.App.Theming;
using WolfMark.App.ViewModels;
using WolfMark.Core.Tags;
using WolfMark.Editor;

namespace WolfMark.App.Views;

/// <summary>
/// The day page (M9-02, ADR 0022): the selected day as one read-only page in an editor of its own – the note being
/// written stays as it is behind it. The timeline is drawn by the editor (MarkdownEditor.Timeline.cs); a click on
/// the header of an event, or a double click in it, opens the note it came from. Created when the page is first
/// opened: the start of the app does not pay for it (ADR 0011).
/// </summary>
internal sealed class DayPageView
{
    private readonly MainViewModel _vm;
    private readonly MarkdownEditor _editor = new();
    private readonly TextBlock _emptyHint = Typo.Body(string.Empty, 14, Palette.InkSecondary);
    private readonly StackPanel _empty;
    private readonly DayStripView _strip;

    public DayPageView(MainViewModel vm, Action<FontZoom> zoom)
    {
        _vm = vm;
        var host = vm.Host;
        EditorSetup.ConfigureTexts(_editor, AutomationIds.DayPageEditor);
        _editor.PlaceholderText = string.Empty;
        _editor.AlignLeft = true;
        _editor.Mode = MarkdownEditorMode.Formatted;
        _editor.PreviewCacheDirectory = host.Paths.PreviewCacheDirectory;
        _editor.TimelineOpenText = Strings.Get(R.Day_OpenNote);
        _editor.LineActivated += (_, line) => _ = vm.OpenDayPageLineAsync(line);
        _editor.NoteLinkRequested += (_, link) => _ = vm.OpenWikiLinkAsync(link);
        _editor.FontZoomRequested += (_, z) => zoom(z);

        var title = Typo.Caps(Strings.Get(R.Day_Empty).ToUpper(CultureInfo.CurrentCulture), 26, Palette.InkSecondary);
        title.FontFamily = Typo.Lead;
        title.HorizontalAlignment = HorizontalAlignment.Center;
        _emptyHint.HorizontalAlignment = HorizontalAlignment.Center;
        _empty = Ui.Ui.VStack(8, title, _emptyHint);
        _empty.Margin = new Thickness(0, 80, 0, 0);
        _empty.Visibility = Visibility.Collapsed;

        var grid = new Grid();
        grid.Children.Add(_editor);
        grid.Children.Add(_empty);
        // The day at a glance, fixed above the page; a click on it scrolls the page, the page tells it what is in view.
        _strip = new DayStripView(vm);
        _strip.SectionPicked += (_, section) =>
        {
            if (section < vm.Day.Page.Sections.Count)
            {
                _editor.ScrollToLine(vm.Day.Page.Sections[section].FirstLine);
            }
        };
        _editor.VisibleLinesChanged += (_, lines) => _strip.SetVisible(WolfMark.Core.Notes.DayStrip.VisibleSpan(vm.Day.Page, lines.First, lines.Last));
        var rows = new Grid();
        rows.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        rows.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        Grid.SetRow(grid, 1);
        rows.Children.Add(_strip);
        rows.Children.Add(grid);
        Element = new Border
        {
            Child = rows,
            BorderBrush = Palette.Ink,
            BorderThickness = new Thickness(0, 2, 0, 0),
            Padding = new Thickness(0, 10, 0, 0),
        };

        vm.Day.PageChanged += (_, same) => Show(same);
        ApplyTheme();
        // An editor is a document from the start: until the day is read it is an empty one. Without it the model has
        // no line, and whatever asks for the caret's line (the input method on focus) fails.
        _editor.Load(string.Empty, caretToEnd: false, readOnly: true);
    }

    public Border Element { get; }

    public MarkdownEditor Editor => _editor;

    /// <summary>Colours and fonts of the note editor; the timeline takes the place of its line numbers.</summary>
    public void ApplyTheme()
    {
        EditorSetup.ApplyTheme(_editor, _vm.Host);
        _editor.MaxLineLength = 0; // the page spans the window: the rules run from edge to edge
        _editor.TimelineLaneColor = Palette.ToColor(_vm.Host.Tags.GetColor(TagName.ClaudeCode));
        _editor.TimelineUntaggedColor = Palette.ToColor(TagPalette.Untagged);
        var paper = Palette.WindowTint.Color;
        _editor.TimelineBackground = Windows.UI.Color.FromArgb(255, paper.R, paper.G, paper.B);
        _vm.Day.RefreshOffHours(); // the working hours may have been changed in the settings
        _strip.Rebuild();
    }

    /// <summary>The keyboard goes to the page once it shows its day – not to the note hidden behind it.</summary>
    public void FocusPage()
    {
        if (_vm.IsDayPage)
        {
            _editor.FocusEditor();
        }
    }

    private void Show(bool sameDay)
    {
        var day = _vm.Day;
        var page = day.Page;
        _empty.Visibility = page.IsEmpty ? Visibility.Visible : Visibility.Collapsed;
        _emptyHint.Text = day.EmptyHint;
        _editor.Visibility = page.IsEmpty ? Visibility.Collapsed : Visibility.Visible;
        // Image links of the day's notes resolve against the day's folder (its assets/).
        _editor.NotesRoot = _vm.Host.Engine.Root;
        _editor.NoteDirectory = _vm.Host.Engine.GetDayDirectory(day.Day);
        _editor.Timeline = page;
        if (!sameDay || page.IsEmpty)
        {
            // Another day starts at its top; the same day read again stays where it is and the editor says so.
            _strip.SetVisible(page.IsEmpty ? null : WolfMark.Core.Notes.DayStrip.VisibleSpan(page, 0, 0));
        }

        _strip.Rebuild();
        _editor.Load(page.Text, caretToEnd: false, readOnly: true, keepView: sameDay);
        if (!sameDay)
        {
            FocusPage();
        }
    }
}
