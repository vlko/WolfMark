using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using WolfMark.App.Infrastructure;
using WolfMark.App.ViewModels;
using WolfMark.Core.Settings;
using WolfMark.Core.Tags;
using WolfMark.Desktop.Editor;
using WolfMark.Desktop.Theming;

namespace WolfMark.Desktop.Views;

/// <summary>
/// The day page (M9-02, ADR 0022), as src/WolfMark.App/Views/DayPageView.cs: the selected day as one read-only
/// page in an editor of its own – the note being written stays as it is behind it. The timeline is drawn by the
/// editor's margin; a click on the header of an event, or a double click in it, opens the note it came from.
/// </summary>
internal sealed class DayPageView : UserControl
{
    private readonly MainViewModel _vm;
    private readonly TextBlock _emptyHint = Typo.Body(string.Empty, 14, Palette.InkSecondary);
    private readonly StackPanel _empty;
    private readonly DayStripView _strip;

    public DayPageView(MainViewModel vm)
    {
        _vm = vm;
        var host = vm.Host;
        Editor.Mode = EditorMode.Formatted;
        Editor.PreviewCacheDirectory = host.Paths.PreviewCacheDirectory;
        Editor.OpenImageTip = Strings.Get(R.Editor_OpenImage);
        Editor.FoldMoreText = Strings.Get(R.Editor_FoldMore);
        Editor.FoldLessText = Strings.Get(R.Editor_FoldLess);
        Editor.TimelineOpenText = Strings.Get(R.Day_OpenNote);
        Editor.LineActivated += (_, line) => _ = vm.OpenDayPageLineAsync(line);
        Editor.NoteLinkRequested += (_, link) => _ = vm.OpenWikiLinkAsync(link);

        var title = Typo.Caps(Strings.Get(R.Day_Empty).ToUpper(CultureInfo.CurrentCulture), 26, Palette.InkSecondary);
        title.FontFamily = Typo.Lead;
        title.HorizontalAlignment = HorizontalAlignment.Center;
        _emptyHint.HorizontalAlignment = HorizontalAlignment.Center;
        _empty = Ui.VStack(8, title, _emptyHint);
        _empty.Margin = new Thickness(0, 80, 0, 0);
        _empty.IsVisible = false;

        var grid = new Grid();
        grid.Children.Add(Editor);
        grid.Children.Add(_empty);
        // The day at a glance, fixed above the page; a click on it scrolls the page, the page tells it what is in view.
        _strip = new DayStripView(vm);
        _strip.SectionPicked += (_, section) =>
        {
            if (section < vm.Day.Page.Sections.Count)
            {
                Editor.ScrollToLine(vm.Day.Page.Sections[section].FirstLine);
            }
        };
        Editor.VisibleLinesChanged += (_, lines) => _strip.SetVisible(WolfMark.Core.Notes.DayStrip.VisibleSpan(vm.Day.Page, lines.First, lines.Last));
        var rows = new Grid { RowDefinitions = new RowDefinitions("Auto,*") };
        Grid.SetRow(grid, 1);
        rows.Children.Add(_strip);
        rows.Children.Add(grid);
        Content = new Border
        {
            Child = rows,
            BorderBrush = Palette.Ink,
            BorderThickness = new Thickness(0, 2, 0, 0),
            Padding = new Thickness(0, 10, 0, 0),
        };

        vm.Day.PageChanged += (_, same) => Show(same);
        ApplyTheme();
    }

    public MarkdownTextEditor Editor { get; } = new();

    /// <summary>Colours and fonts of the note editor; the timeline takes the place of its line numbers.</summary>
    public void ApplyTheme()
    {
        MainWindow.ApplyEditorTheme(Editor, _vm.Host);
        Editor.MaxLineLength = 0; // the page spans the window: the rules run from edge to edge
        Editor.TimelineLaneColor = Palette.ToColor(_vm.Host.Tags.GetColor(TagName.ClaudeCode));
        Editor.TimelineUntaggedColor = Palette.ToColor(TagPalette.Untagged);
        Editor.TimelineBackground = Palette.WindowTint.Color;
        _vm.Day.RefreshOffHours(); // the working hours may have been changed in the settings
        _strip.Rebuild();
    }

    /// <summary>The keyboard goes to the page once it shows its day – not to the note hidden behind it.</summary>
    public void FocusPage()
    {
        if (_vm.IsDayPage)
        {
            Editor.FocusEditor();
        }
    }

    private void Show(bool sameDay)
    {
        var day = _vm.Day;
        var page = day.Page;
        _empty.IsVisible = page.IsEmpty;
        _emptyHint.Text = day.EmptyHint;
        Editor.IsVisible = !page.IsEmpty;
        // Image links of the day's notes resolve against the day's folder (its assets/).
        Editor.NotesRoot = _vm.Host.Engine.Root;
        Editor.NoteDirectory = _vm.Host.Engine.GetDayDirectory(day.Day);
        Editor.Timeline = page;
        if (!sameDay || page.IsEmpty)
        {
            // Another day starts at its top; the same day read again stays where it is and the editor says so.
            _strip.SetVisible(page.IsEmpty ? null : WolfMark.Core.Notes.DayStrip.VisibleSpan(page, 0, 0));
        }

        _strip.Rebuild();
        Editor.Load(page.Text, caretToEnd: false, readOnly: true, keepView: sameDay);
        if (!sameDay)
        {
            FocusPage();
        }
    }
}
