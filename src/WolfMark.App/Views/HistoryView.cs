using System.Diagnostics;
using System.Globalization;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.ApplicationModel.DataTransfer;
using WolfMark.App.Infrastructure;
using WolfMark.App.Theming;
using WolfMark.App.Ui;
using WolfMark.App.ViewModels;
using WolfMark.Core.Notes;

namespace WolfMark.App.Views;

/// <summary>History under the editor (M5-01, M5-02, M5-04): virtualised, infinite scroll, filters, context menu.</summary>
internal sealed partial class HistoryView : UserControl
{
    private readonly MainViewModel _vm;
    private readonly TagBrushes _brushes;
    private readonly ScrollViewer _scroller;

    public HistoryView(MainViewModel vm, TagBrushes brushes)
    {
        _vm = vm;
        _brushes = brushes;
        var history = vm.History;

        var rowFactory = new ElementFactory<HistoryRowViewModel, HistoryRowView>(() => new HistoryRowView(this));
        var externalFactory = new ElementFactory<HistoryExternalRowViewModel, HistoryRowView>(() => new HistoryRowView(this));
        var headerFactory = new ElementFactory<HistoryHeaderViewModel, HistoryHeaderView>(() => new HistoryHeaderView());
        var taskFactory = new ElementFactory<HistoryTaskViewModel, HistoryTaskView>(() => new HistoryTaskView(vm));
        var repeater = new ItemsRepeater
        {
            ItemsSource = history.Items,
            ItemTemplate = new SelectingElementFactory(item => item switch
            {
                HistoryHeaderViewModel => headerFactory,
                HistoryExternalRowViewModel => externalFactory,
                HistoryTaskViewModel => taskFactory,
                _ => rowFactory,
            }),
            Layout = new StackLayout { Spacing = 0 },
        };

        _scroller = new ScrollViewer
        {
            Content = repeater,
            Padding = new Thickness(0, 0, 8, 12),
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        };
        _scroller.ViewChanged += async (_, _) =>
        {
            if (_scroller.VerticalOffset > _scroller.ScrollableHeight - 400)
            {
                await history.LoadMoreAsync();
            }
        };

        var title = Typo.SectionHeader(Strings.Get(R.History_Title), out _, 19);
        var filterChip = new Button
        {
            Padding = new Thickness(10, 2, 8, 2),
            CornerRadius = Radius.Control,
        };
        var filterText = Typo.Caps(string.Empty, 12.5, Palette.Ink);
        filterChip.Content = Ui.Ui.HStack(6, filterText, Typo.Icon(Glyphs.Close, 9));
        filterChip.StyleButton(Palette.SubtleFill, Palette.Ink);
        ToolTipService.SetToolTip(filterChip, Strings.Get(R.History_ClearFilter));
        filterChip.Click += async (_, _) =>
        {
            if (vm.ActiveTag is not null)
            {
                await vm.SetActiveTagAsync(null);
            }

            await history.ClearFiltersAsync();
        };
        filterChip.Bind(history, [nameof(HistoryViewModel.TagFilter), nameof(HistoryViewModel.DayFilter), nameof(HistoryViewModel.OpenTasksOnly)], () =>
        {
            filterChip.Visibility = history.HasFilter ? Visibility.Visible : Visibility.Collapsed;
            filterText.Text = history.FilterLabel.ToUpper(System.Globalization.CultureInfo.CurrentCulture);
        });

        var openTasksLabel = Typo.Body(history.OpenTasksLabel, 12, Palette.InkSecondary);
        openTasksLabel.Bind(history, nameof(HistoryViewModel.OpenTasksLabel), () => openTasksLabel.Text = history.OpenTasksLabel);
        var openTasks = new Button
        {
            Content = Ui.Ui.HStack(6, Typo.Icon(Glyphs.Checkbox, 12), openTasksLabel),
            Padding = new Thickness(8, 2, 8, 2),
            CornerRadius = Radius.Control,
        };
        openTasks.StyleButton(Palette.Transparent, Palette.InkSecondary);
        openTasks.Click += async (_, _) => await history.ToggleOpenTasksAsync();


        // Title + hairline take the free space; the controls are anchored to the right edge.
        // Index state and conflicts are in the status bar at the bottom.
        var header = Ui.Ui.Columns(
            (Ui.Ui.Star, title),
            (Ui.Ui.Auto, filterChip),
            (Ui.Ui.Auto, openTasks));
        header.ColumnSpacing = 10;
        header.Margin = new Thickness(0, 10, 8, 4);

        var empty = Typo.Body(Strings.Get(R.History_Empty), 13, Palette.InkTertiary);
        empty.HorizontalAlignment = HorizontalAlignment.Center;
        empty.Margin = new Thickness(0, 24, 0, 0);
        empty.Bind(history, [nameof(HistoryViewModel.IsEmpty), nameof(HistoryViewModel.EmptyText)], () =>
        {
            empty.Visibility = history.IsEmpty ? Visibility.Visible : Visibility.Collapsed;
            empty.Text = history.EmptyText;
        });

        var body = new Grid();
        body.Children.Add(_scroller);
        body.Children.Add(empty);
        Content = Ui.Ui.Rows((Ui.Ui.Auto, header), (Ui.Ui.Star, body));
    }

    internal MainViewModel ViewModel => _vm;

    internal TagBrushes Brushes => _brushes;

    internal MenuFlyout CreateContextMenu(HistoryRowViewModel row)
    {
        var note = row.Note;
        var host = _vm.Host;
        var menu = new MenuFlyout();

        var open = new MenuFlyoutItem { Text = Strings.Get(R.Menu_OpenInExplorer), Icon = new FontIcon { Glyph = Glyphs.Folder } };
        open.Click += (_, _) =>
        {
            var full = host.Engine.GetFullPath(note.RelativePath);
            _ = Task.Run(() => Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{full}\"") { UseShellExecute = false }));
        };

        var copy = new MenuFlyoutItem { Text = Strings.Get(R.Menu_CopyLink), Icon = new FontIcon { Glyph = Glyphs.Link } };
        copy.Click += (_, _) =>
        {
            var data = new DataPackage();
            data.SetText(MainViewModel.NoteLink(note.RelativePath));
            Clipboard.SetContent(data);
        };

        var copyAppLink = new MenuFlyoutItem { Text = Strings.Get(R.Menu_CopyAppLink), Icon = new FontIcon { Glyph = Glyphs.Link } };
        copyAppLink.Click += (_, _) =>
        {
            if (WolfMark.Core.Notes.NotePath.TryParse(note.RelativePath, out var path))
            {
                var data = new DataPackage();
                data.SetText(WolfMark.Core.Links.AppLink.ForNote(path).ToString());
                Clipboard.SetContent(data);
            }
        };

        var tagMenu = new MenuFlyoutSubItem { Text = Strings.Get(R.Menu_ChangeTag), Icon = new FontIcon { Glyph = Glyphs.Tag } };
        tagMenu.IsEnabled = note.IsStandard && !note.IsClaudeCode;
        tagMenu.Items.Add(TagItem(null));
        menu.Opening += async (_, _) =>
        {
            while (tagMenu.Items.Count > 1)
            {
                tagMenu.Items.RemoveAt(1);
            }

            foreach (var t in (await host.GetTagListAsync(host.ShutdownToken)).Take(15))
            {
                tagMenu.Items.Add(TagItem(t.Tag));
            }
        };

        // The note as a PDF (M9-06); a file that is only in the cloud would have to be downloaded first.
        var export = new MenuFlyoutItem { Text = Strings.Get(R.Menu_ExportPdf), Icon = PathIcons.Create(IconPaths.Export), IsEnabled = !note.IsPlaceholder };
        export.Click += async (_, _) =>
        {
            if (await ExportDialog.PickPdfAsync(XamlRoot, WolfMark.App.Export.PdfExport.SuggestName(note.RelativePath)) is { } target)
            {
                await _vm.ExportNoteAsync(note.RelativePath, target);
            }
        };

        var delete = new MenuFlyoutItem { Text = Strings.Get(R.Menu_Delete), Icon = new FontIcon { Glyph = Glyphs.Delete } };
        delete.Click += async (_, _) =>
        {
            var dialog = new ContentDialog
            {
                XamlRoot = XamlRoot,
                RequestedTheme = Palette.CurrentTheme, // a dialog follows the system theme otherwise, not the app's
                Title = Strings.Get(R.Delete_ConfirmTitle),
                Content = row.Title,
                PrimaryButtonText = Strings.Get(R.Menu_Delete),
                CloseButtonText = Strings.Get(R.Common_Cancel),
                DefaultButton = ContentDialogButton.Close,
            };
            if (await dialog.ShowAsync() == ContentDialogResult.Primary)
            {
                await _vm.DeleteNoteAsync(note.RelativePath);
            }
        };

        menu.Items.Add(tagMenu);
        menu.Items.Add(open);
        menu.Items.Add(copy);
        menu.Items.Add(copyAppLink);
        menu.Items.Add(export);
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(delete);
        return menu;

        MenuFlyoutItem TagItem(string? tag)
        {
            var item = new MenuFlyoutItem { Text = tag ?? Strings.Get(R.Tag_None) };
            item.Click += async (_, _) => await _vm.ChangeNoteTagAsync(note.RelativePath, tag);
            return item;
        }
    }
}

/// <summary>External file row: open it, show its folder, or drop it from the history (the file stays).</summary>
internal static class ExternalRowMenu
{
    public static MenuFlyout Create(MainViewModel vm, HistoryExternalRowViewModel row)
    {
        var menu = new MenuFlyout();
        var open = new MenuFlyoutItem { Text = Strings.Get(R.Menu_Open), Icon = new FontIcon { Glyph = Glyphs.Document } };
        open.Click += (_, _) => _ = vm.OpenFileAsync(row.FullPath);
        open.IsEnabled = !row.IsMissing;

        var folder = new MenuFlyoutItem { Text = Strings.Get(R.Menu_OpenInExplorer), Icon = new FontIcon { Glyph = Glyphs.Folder } };
        folder.Click += (_, _) =>
        {
            var full = row.FullPath;
            var missing = row.IsMissing;
            _ = Task.Run(() => Process.Start(new ProcessStartInfo("explorer.exe", missing ? $"\"{System.IO.Path.GetDirectoryName(full)}\"" : $"/select,\"{full}\"") { UseShellExecute = false }));
        };

        var remove = new MenuFlyoutItem { Text = Strings.Get(R.Menu_RemoveFromHistory), Icon = new FontIcon { Glyph = Glyphs.Close } };
        remove.Click += (_, _) => vm.RemoveExternalFile(row.FullPath);

        menu.Items.Add(open);
        menu.Items.Add(folder);
        menu.Items.Add(new MenuFlyoutSeparator());
        menu.Items.Add(remove);
        return menu;
    }
}

internal sealed partial class HistoryHeaderView : UserControl, IItemView<HistoryHeaderViewModel>
{
    private readonly TextBlock _label;

    public HistoryHeaderView()
    {
        Content = Typo.SectionHeader(string.Empty, out _label, 15);
        _label.Foreground = Palette.InkTertiary;
        Padding = new Thickness(Metrics.TimeGutter + 13, 14, 0, 4);
    }

    public void Bind(HistoryHeaderViewModel item) => _label.Text = item.Label.ToUpper(System.Globalization.CultureInfo.CurrentCulture);
}

/// <summary>
/// An open task under its note in "Open tasks" (M9-01): the box ticks it off (not in a read-only Claude Code note),
/// the text opens the note at the task.
/// </summary>
internal sealed partial class HistoryTaskView : UserControl, IItemView<HistoryTaskViewModel>
{
    private readonly MainViewModel _vm;
    private readonly FontIcon _glyph = Typo.Icon(Glyphs.CheckboxEmpty, 14, Palette.InkSecondary);
    private readonly TextBlock _text = Typo.Body(string.Empty, 13.5);
    private readonly Button _box;
    private readonly Button _open;
    private HistoryTaskViewModel? _item;

    public HistoryTaskView(MainViewModel vm)
    {
        _vm = vm;
        _box = new Button { Content = _glyph, Padding = new Thickness(4), CornerRadius = Radius.Control, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
        _box.StyleButton(Palette.Transparent, Palette.InkSecondary);
        ToolTipService.SetToolTip(_box, Strings.Get(R.Task_Complete));
        _box.Click += async (_, _) =>
        {
            if (_item is { } item)
            {
                await _vm.CompleteTaskAsync(item);
            }
        };

        _text.TextTrimming = TextTrimming.CharacterEllipsis;
        _text.TextWrapping = TextWrapping.NoWrap;
        _open = new Button
        {
            Content = _text,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Left,
            Padding = new Thickness(6, 3, 10, 3),
            CornerRadius = Radius.None,
        };
        _open.StyleButton(Palette.Transparent, Palette.Ink);
        _open.Click += async (_, _) =>
        {
            if (_item is { } item)
            {
                await _vm.OpenNoteAsync(item.Note.RelativePath, item.Line);
            }
        };

        var grid = Ui.Ui.Columns(
            (Ui.Ui.Px(Metrics.TimeGutter), null),
            (Ui.Ui.Px(1), Ui.Ui.DottedLine()),
            (Ui.Ui.Auto, _box),
            (Ui.Ui.Star, _open));
        grid.ColumnSpacing = 0;
        Content = grid;
    }

    public void Bind(HistoryTaskViewModel item)
    {
        if (_item is not null)
        {
            _item.PropertyChanged -= OnItemChanged;
        }

        _item = item;
        item.PropertyChanged += OnItemChanged;
        _text.Text = item.Text;
        _box.IsEnabled = item.CanComplete;
        AutomationProperties.SetName(_box, Strings.Get(R.Task_Complete) + ": " + item.Text);
        UpdateDone();
    }

    private void OnItemChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e) => UpdateDone();

    /// <summary>A ticked task is struck through until the list reloads without it; a failed tick comes back.</summary>
    private void UpdateDone()
    {
        var done = _item?.IsDone == true;
        _glyph.Glyph = done ? Glyphs.Checkbox : Glyphs.CheckboxEmpty;
        _text.Opacity = done ? 0.5 : 1;
        _text.TextDecorations = done ? Windows.UI.Text.TextDecorations.Strikethrough : Windows.UI.Text.TextDecorations.None;
    }
}

/// <summary>A note row, or an external file row (no tag: the file name instead, "external" instead of the creation).</summary>
internal sealed partial class HistoryRowView : UserControl, IItemView<HistoryRowViewModel>, IItemView<HistoryExternalRowViewModel>
{
    private readonly HistoryView _owner;
    private readonly Button _button;
    private readonly SolidColorBrush _rowFill = new(Microsoft.UI.Colors.Transparent);
    private readonly Rectangle _bar = new() { Width = 3, Margin = new Thickness(0, 4, 0, 4) };
    private const double BarWidth = 3;

    private readonly StackPanel _time;
    private readonly Action<DateTime?> _setTime;
    private readonly TextBlock _created = Typo.Caps(string.Empty, 10.5, Palette.InkTertiary);
    private readonly TextBlock _title = Typo.Body(string.Empty, 14);
    private readonly TextBlock _preview = Typo.Body(string.Empty, 12.5, Palette.InkSecondary);
    private readonly TextBlock _tag = Typo.Body(string.Empty, 11.5, Palette.InkTertiary);
    private readonly TextBlock _tasks = Typo.Body(string.Empty, 11.5, Palette.InkTertiary);
    private readonly FontIcon _badge = Typo.Icon(string.Empty, 12, Palette.InkTertiary);
    private HistoryRowViewModel? _item;
    private HistoryExternalRowViewModel? _external;

    public HistoryRowView(HistoryView owner)
    {
        _owner = owner;
        // Last edit as the lead time (history is ordered by it), creation in small caps below.
        _time = Typo.LeadTime(out _setTime, 24, Palette.InkSecondary);
        _created.CharacterSpacing = 10;
        _created.HorizontalAlignment = HorizontalAlignment.Right;
        _created.Margin = new Thickness(0, 1, 0, 0);
        var times = Ui.Ui.VStack(0, _time, _created);
        times.HorizontalAlignment = HorizontalAlignment.Right;
        times.VerticalAlignment = VerticalAlignment.Center;

        var text = Ui.Ui.VStack(1, _title, _preview);
        var right = Ui.Ui.VStack(2, _tag, _tasks);
        right.HorizontalAlignment = HorizontalAlignment.Right;
        _tag.HorizontalAlignment = HorizontalAlignment.Right;
        _tasks.HorizontalAlignment = HorizontalAlignment.Right;

        text.Margin = new Thickness(12, 0, 0, 0);
        text.VerticalAlignment = VerticalAlignment.Center;
        var grid = Ui.Ui.Columns(
            (Ui.Ui.Px(BarWidth), _bar),
            (Ui.Ui.Px(Metrics.TimeGutter - BarWidth - Metrics.TimeGutterGap), times),
            (Ui.Ui.Px(Metrics.TimeGutterGap), null),
            (Ui.Ui.Px(1), Ui.Ui.DottedLine()),
            (Ui.Ui.Star, text),
            (Ui.Ui.Auto, _badge),
            (Ui.Ui.Auto, right));
        grid.ColumnSpacing = 0;
        _badge.Margin = new Thickness(8, 0, 8, 0);

        _button = new Button
        {
            Content = grid,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(0, 4, 10, 4),
            CornerRadius = Radius.None,
        };
        // Own brush: the "current note" fill changes, hover must keep following it.
        _button.StyleButton(_rowFill, Palette.Ink);
        // The "current note" fill is a copied colour, not the shared palette brush – refresh it on theme change.
        owner.Brushes.Changed += (_, _) => UpdateCurrent();
        _button.Click += async (_, _) =>
        {
            if (_item is not null)
            {
                await _owner.ViewModel.OpenNoteAsync(_item.Note.RelativePath);
            }
            else if (_external is not null)
            {
                await _owner.ViewModel.OpenFileAsync(_external.FullPath);
            }
        };
        _button.ContextRequested += (_, e) =>
        {
            var menu = _item is not null ? _owner.CreateContextMenu(_item)
                : _external is not null ? ExternalRowMenu.Create(_owner.ViewModel, _external)
                : null;
            if (menu is not null)
            {
                menu.ShowAt(_button);
                e.Handled = true;
            }
        };
        Content = _button;
    }

    public void Bind(HistoryRowViewModel item)
    {
        if (_item is not null)
        {
            _item.PropertyChanged -= OnItemChanged;
        }

        _item = item;
        _external = null;
        item.PropertyChanged += OnItemChanged;
        _button.Opacity = 1;
        ToolTipService.SetToolTip(_button, null);
        var note = item.Note;
        _bar.Fill = _owner.Brushes.BrushOf(note.PrimaryTag);
        _setTime(note.ModifiedAt);
        _created.Text = item.CreatedText;
        _title.Text = item.Title;
        _preview.Text = note.Preview;
        _preview.Visibility = note.Preview.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        _tag.Text = (note.PrimaryTag ?? string.Empty).ToUpper(System.Globalization.CultureInfo.CurrentCulture);
        _tag.FontFamily = Typo.CondensedMedium;
        _tasks.Text = item.TaskText;
        _badge.Glyph = note.IsConflict ? Glyphs.Warning : note.IsClaudeCode ? Glyphs.Lock : note.IsPlaceholder ? Glyphs.Cloud : string.Empty;
        AutomationProperties.SetName(_button, $"{item.TimeText} {item.Title} {note.PrimaryTag}");
        UpdateCurrent();
    }

    public void Bind(HistoryExternalRowViewModel item)
    {
        if (_item is not null)
        {
            _item.PropertyChanged -= OnItemChanged;
            _item = null;
        }

        _external = item;
        _bar.Fill = Palette.Divider;
        _setTime(item.TouchedAt);
        _created.Text = item.ExternalText;
        _title.Text = item.Title;
        _preview.Text = item.Preview;
        _preview.Visibility = item.Preview.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        _tag.Text = item.FileName;
        _tag.FontFamily = Typo.Text;
        _tasks.Text = string.Empty;
        _badge.Glyph = item.IsMissing ? Glyphs.Warning : Glyphs.Document;
        _button.Opacity = item.IsMissing ? 0.5 : 1;
        ToolTipService.SetToolTip(_button, item.FullPath);
        AutomationProperties.SetName(_button, $"{item.ExternalText} {item.Title} {item.FullPath}");
        UpdateCurrent();
    }

    private void OnItemChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e) => UpdateCurrent();

    private void UpdateCurrent() => _rowFill.Color = _item?.IsCurrent == true ? Palette.SubtleFill.Color : Microsoft.UI.Colors.Transparent;
}
