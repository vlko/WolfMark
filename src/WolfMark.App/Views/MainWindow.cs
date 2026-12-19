using Microsoft.UI;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;
using Windows.System;
using WolfMark.App.Infrastructure;
using WolfMark.Core.Diagnostics;
using WolfMark.App.Theming;
using WolfMark.App.Ui;
using WolfMark.App.ViewModels;
using WolfMark.Core.Links;
using WolfMark.Core.Settings;
using WolfMark.Editor;

namespace WolfMark.App.Views;

/// <summary>
/// Main window (SPEC §4.5, ADR 0004): flat paper surface with the title bar, day heading, calendar panel,
/// note toolbar, editor with its time gutter, history, and the tag rail on the right. Only the search
/// palette floats above.
/// </summary>
internal sealed partial class MainWindow : Window
{
    private readonly MainViewModel _vm;
    private readonly TagBrushes _brushes;
    private readonly AppHost _host;
    private readonly bool _startupFieldsBegin = StartupTimeline.MarkInline("window: before its fields");
    private readonly Grid _root = new();
    private readonly Grid _titleBar;
    private readonly List<FrameworkElement> _titleBarInteractive = [];
    private readonly MarkdownEditor _editor = new();
    private DayPageView? _dayPage;
    private readonly Grid _editorCell;
    private FindBar? _findBar; // built on the first Ctrl+F – not part of the start
    private readonly bool _startupEditorBuilt = StartupTimeline.MarkInline("window: editor control (Win2D)");
    private readonly CalendarPanel _calendar;
    private Grid _dateRow = null!;
    /// <summary>The editor's own left margin before the line numbers (MarkdownEditor: 18 with AlignLeft, less the band's 4).</summary>
    private const double FullViewEditorShift = 14;
    private SearchPalette? _search; // built on first open (M4-09: not on the way to the first frame)
    private readonly Action<DateTime?> _setCreated;
    private readonly TextBlock _modified = Typo.Caps(string.Empty, 12, Palette.InkTertiary);
    private readonly TextBlock _fullViewTimes = Typo.Caps(string.Empty, 12, Palette.InkTertiary);
    private readonly Border _fullViewBar;
    private readonly Button _continues;
    private readonly RowDefinition _historyRow;
    private readonly Dictionary<string, ExternalNoteWindow> _externalWindows = new(StringComparer.OrdinalIgnoreCase);
    private bool _closing;
    private bool _exitRequested;

    /// <summary>For <see cref="ScreenshotRunner"/>: the window content and its view model.</summary>
    internal Grid RootElement => _root;

    internal MainViewModel ViewModel => _vm;

    internal void ScrollEditorToStart() => _editor.ScrollToStart();
    private bool _settingsOpen;
    private TrayIcon? _tray;
    /// <summary>The tray icon exists only to carry a notification ("close to tray" is off) and goes with it.</summary>
    private bool _trayForNotification;
    private bool _isActive;
    private GlobalHotkey? _hotkey;
    private QuickNoteWindow? _quickNote;

    public MainWindow(MainViewModel vm, TagBrushes brushes)
    {
        StartupTimeline.Mark("window: Window base constructor, other fields");
        _vm = vm;
        _brushes = brushes;
        _host = vm.Host;
        Title = Strings.Get(R.AppTitle);

        ExtendsContentIntoTitleBar = true;
        StartupTimeline.Mark("window: ExtendsContentIntoTitleBar");
        AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Tall;
        StartupTimeline.Mark("window: AppWindow title bar height");
        ApplyIcon(_host.Settings.Current.AppIcon);
        StartupTimeline.Mark("window: icon");

        // Palette first, so every view is built with the right colours.
        Palette.Apply(InitialTheme());
        StartupTimeline.Mark("window: palette");

        _titleBar = BuildTitleBar();
        StartupTimeline.Mark("window: title bar");
        _calendar = new CalendarPanel(vm, brushes);
        _calendar.ExportRequested += (_, _) => _ = ExportDayPageAsync();
        StartupTimeline.Mark("window: calendar");

        _historyRow = new RowDefinition { Height = new GridLength(_host.Settings.Current.HistoryPaneHeight) };
        var header = new NoteHeaderView(vm, brushes, _editor);
        StartupTimeline.Mark("window: note header");
        var splitter = new SplitterHandle(
            () => _historyRow.Height.Value,
            h => _historyRow.Height = new GridLength(h),
            () =>
            {
                _host.Settings.Current.HistoryPaneHeight = _historyRow.Height.Value;
                _ = _host.SaveSettingsAsync();
            });
        var history = new HistoryView(vm, brushes);
        StartupTimeline.Mark("window: history");

        // Editor with time gutter: created time on top, last modification on the last visible line.
        var created = Typo.LeadTime(out _setCreated, 32, Palette.InkSecondary);
        created.Margin = new Thickness(0, 4, 0, 0);
        _modified.HorizontalAlignment = HorizontalAlignment.Right;
        _modified.TextAlignment = TextAlignment.Right;
        _modified.TextWrapping = TextWrapping.Wrap;
        _continues = new Button
        {
            Content = Ui.Ui.HStack(4, Typo.Caps(Strings.Get(R.Editor_Continues), 11.5, Palette.Accent), Typo.Icon(Glyphs.ChevronDown, 10, Palette.Accent)),
            Padding = new Thickness(4, 2, 0, 2),
            CornerRadius = Radius.Control,
            HorizontalAlignment = HorizontalAlignment.Right,
            Visibility = Visibility.Collapsed,
        };
        _continues.StyleButton(Palette.Transparent, Palette.Accent);
        _continues.Click += (_, _) => _editor.ScrollToEnd();
        _fullViewBar = BuildFullViewBar();
        // Notes that link to this one (M9-04): a small button under the time, its menu opens one of them.
        var backlinksText = Typo.Caps(string.Empty, 11.5, Palette.Accent);
        backlinksText.TextWrapping = TextWrapping.Wrap;
        backlinksText.TextAlignment = TextAlignment.Right;
        var backlinks = new Button
        {
            Content = backlinksText,
            Padding = new Thickness(4, 2, 0, 2),
            CornerRadius = Radius.Control,
            HorizontalAlignment = HorizontalAlignment.Right,
            Visibility = Visibility.Collapsed,
        };
        backlinks.StyleButton(Palette.Transparent, Palette.Accent);
        ToolTipService.SetToolTip(backlinks, Strings.Get(R.Backlinks_Tooltip));
        backlinks.Bind(vm, nameof(MainViewModel.Backlinks), () =>
        {
            var notes = vm.Backlinks;
            backlinks.Visibility = notes.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            backlinksText.Text = Strings.Format(R.Backlinks_Button, notes.Count).ToUpper(System.Globalization.CultureInfo.CurrentCulture);
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(backlinks, Strings.Get(R.Backlinks_Tooltip) + ": " + notes.Count.ToString(System.Globalization.CultureInfo.CurrentCulture));
            var menu = new MenuFlyout();
            foreach (var note in notes)
            {
                var item = new MenuFlyoutItem { Text = NoteTexts.Backlink(note) };
                var path = note.RelativePath;
                item.Click += async (_, _) => await vm.OpenNoteAsync(path);
                menu.Items.Add(item);
            }

            backlinks.Flyout = menu;
        });
        var gutter = Ui.Ui.Rows((Ui.Ui.Auto, Ui.Ui.VStack(4, created, backlinks)), (Ui.Ui.Star, null), (Ui.Ui.Auto, Ui.Ui.VStack(2, _continues, _modified)));
        gutter.Padding = new Thickness(0, 0, Metrics.TimeGutterGap, 26);
        _editor.AlignLeft = true;
        // Same gutter width as history rows: the two dotted lines form one line.
        var editorCell = new Grid();
        editorCell.Children.Add(_editor);
        editorCell.Children.Add(ClaudeBadge());
        _editorCell = editorCell;
        var editorPane = Ui.Ui.Columns((Ui.Ui.Px(Metrics.TimeGutter), gutter), (Ui.Ui.Px(1), Ui.Ui.DottedLine()), (Ui.Ui.Star, editorCell));

        var main = new Grid { Padding = new Thickness(24, 4, 8, 0) };
        main.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // day heading, calendar controls
        main.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // full view bar
        main.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // calendar panel
        main.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // note panel (tag, formatting)
        main.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star), MinHeight = 120 });
        main.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        main.RowDefinitions.Add(_historyRow);
        // date left, calendar navigation and title right – one row, as on Android (M6-07)
        _dateRow = Ui.Ui.Columns((Ui.Ui.Star, header.Heading), (Ui.Ui.Auto, _calendar.Header));
        _dateRow.ColumnSpacing = 12;
        _dateRow.Margin = new Thickness(0, 0, 0, 10);
        _calendar.Margin = new Thickness(0, 0, 0, 12);
        header.NotePanel.Margin = new Thickness(0, 0, 0, 10);
        _fullViewBar.Margin = new Thickness(0, 0, 0, 10);
        Add(main, _dateRow, 0);
        Add(main, _fullViewBar, 1);
        Add(main, _calendar, 2);
        Add(main, header.NotePanel, 3);
        Add(main, editorPane, 4);
        Add(main, splitter, 5);
        Add(main, history, 6);

        StartupTimeline.Mark("window: editor pane, layout");
        var rail = new TagRail(vm, brushes) { Margin = new Thickness(0, 8, 0, 0) };
        StartupTimeline.Mark("window: tag rail");
        var content = Ui.Ui.Columns((Ui.Ui.Star, main), (Ui.Ui.Auto, rail));
        WireLayout(main, editorPane, header.NotePanel, gutter, splitter, history, rail);

        _root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(48) });
        _root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        _root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // closable notices
        _root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // status bar
        _root.Background = Palette.WindowTint;
        Add(_root, _titleBar, 0);
        Add(_root, content, 1);
        header.InfoBars.Margin = new Thickness(24, 0, 24, 6);
        Add(_root, header.InfoBars, 2);
        Add(_root, new StatusBar(vm), 3);
        StartupTimeline.Mark("window: status bar, root");
        Content = _root;
        SetTitleBar(_titleBar);
        StartupTimeline.Mark("window: Content, SetTitleBar");

        WireEditor();
        WireOverlays();
        _vm.ExternalFileRequested += (_, path) => _ = OpenExternalAsync(path);
        WireAccelerators();
        WireLifecycle();
        StartupTimeline.Mark("window: wiring");
        ApplyTray();
        ApplyHotkey();
        ApplyAppearance();
        StartupTimeline.Mark("window: theme");
        RestorePlacement();
        StartupTimeline.Mark("window: placement");
    }

    /// <summary>Theme and editor settings (also re-applied after the settings dialog).</summary>
    public void ApplyAppearance()
    {
        var s = _host.Settings.Current;
        _root.RequestedTheme = s.Theme switch
        {
            AppTheme.Light => ElementTheme.Light,
            AppTheme.Dark => ElementTheme.Dark,
            _ => ElementTheme.Default,
        };
        OnThemeChanged();
    }

    /// <summary>Window/taskbar icon (Settings → Appearance → App icon); also used for the live preview.</summary>
    public void ApplyIcon(string? id)
    {
        var path = AppIcons.IcoPath(id);
        if (File.Exists(path))
        {
            AppWindow.SetIcon(path);
            _tray?.SetIcon(path);
        }
    }

    /// <summary>Notification-area icon exists while "close to tray" is on.</summary>
    public void ApplyTray()
    {
        if (!_host.Settings.Current.CloseToTray || LaunchOptions.Current.IsDemo)
        {
            _tray?.Dispose();
            _tray = null;
            _trayForNotification = false;
            return;
        }

        _trayForNotification = false;
        EnsureTray();
    }

    private TrayIcon EnsureTray()
    {
        if (_tray is not null)
        {
            return _tray;
        }

        _tray = new TrayIcon(Win32Interop.GetWindowFromWindowId(AppWindow.Id), AppIcons.IcoPath(_host.Settings.Current.AppIcon), Strings.Get(R.AppTitle))
        {
            MenuTexts = () => (Strings.Get(R.Tray_Show), Strings.Get(R.Tray_Settings), Strings.Get(R.Tray_Exit)),
        };
        _tray.ShowRequested += (_, _) => BringToFront();
        _tray.SettingsRequested += (_, _) =>
        {
            BringToFront();
            _ = OpenSettingsAsync();
        };
        _tray.ExitRequested += (_, _) => _ = ExitAsync();
        _tray.NotificationClicked += (_, _) =>
        {
            BringToFront();
            _ = _vm.OpenSharedNoteAsync();
        };
        _tray.NotificationClosed += (_, _) =>
        {
            if (_trayForNotification)
            {
                _trayForNotification = false;
                _tray?.Dispose();
                _tray = null;
            }
        };
        return _tray;
    }

    /// <summary>
    /// A share from the phone arrived (M12). The window shows it in a notice; when the window is hidden or another
    /// app is in front, Windows shows it too – a click brings WolfMark forward with the note open.
    /// </summary>
    private void OnShareArrived(ShareNoticeInfo notice)
    {
        if ((_isActive && AppWindow.IsVisible) || LaunchOptions.Current.IsDemo)
        {
            return;
        }

        if (_tray is null)
        {
            _trayForNotification = true;
        }

        EnsureTray().ShowNotification(Strings.Get(R.Share_NoticeTitle), notice.Message);
    }

    /// <summary>
    /// The quick note shortcut (M8-01) is registered while it is on in the settings (not in demo mode – the demo
    /// would take it from the real instance). A shortcut another app holds is reported in the error notice.
    /// </summary>
    public void ApplyHotkey()
    {
        var settings = _host.Settings.Current.QuickNote;
        if (!settings.HotkeyEnabled || LaunchOptions.Current.IsDemo)
        {
            _hotkey?.Dispose();
            _hotkey = null;
            return;
        }

        if (_hotkey is null)
        {
            _hotkey = new GlobalHotkey(Win32Interop.GetWindowFromWindowId(AppWindow.Id));
            _hotkey.Pressed += (_, _) => _ = ShowQuickNoteAsync();
        }

        var chord = settings.Chord;
        if (!_hotkey.Register(chord))
        {
            LogHotkeyTaken(_host.Loggers.CreateLogger(nameof(MainWindow)), chord.ToString());
            _vm.ErrorNotice = Strings.Format(R.Settings_QuickNoteTaken, chord.ToString());
        }
    }

    /// <summary>
    /// A <c>wolfmark://</c> link (M8-03) from the protocol, the jump list or another launch: the quick note window,
    /// or the main window on its day, note or search.
    /// </summary>
    public async Task OpenLinkAsync(AppLink link)
    {
        if (link.Kind == AppLinkKind.New)
        {
            await ShowQuickNoteAsync();
            return;
        }

        BringToFront();
        if (link.Kind == AppLinkKind.Search)
        {
            _vm.IsFullView = false;
            _vm.OpenSearch();
            if (link.Query is { } query)
            {
                EnsureSearch().SetText(query);
            }

            return;
        }

        await _vm.OpenLinkAsync(link);
    }

    /// <summary>The quick note window with a new note (global shortcut, <c>--quick-note</c>); built on first use.</summary>
    public async Task ShowQuickNoteAsync()
    {
        if (_closing)
        {
            return;
        }

        try
        {
            if (_quickNote is null)
            {
                _quickNote = new QuickNoteWindow(this, _vm, _brushes);
                _quickNote.ApplyTheme(_root.ActualTheme);
            }

            await _quickNote.ShowNewAsync();
            LogQuickNoteShown(_host.Loggers.CreateLogger(nameof(MainWindow))); // tools/smoke-*.ps1/sh check for it
        }
        catch (Exception ex)
        {
            LogQuickNoteFailed(_host.Loggers.CreateLogger(nameof(MainWindow)), ex);
            _vm.ErrorNotice = ex.Message;
        }
    }

    /// <summary>Ends the app (tray menu "Exit"), also when the window is hidden.</summary>
    public async Task ExitAsync()
    {
        if (_closing)
        {
            return;
        }

        if (!await CloseExternalWindowsAsync())
        {
            return;
        }

        _exitRequested = true;
        _closing = true;
        try
        {
            await ShutdownAsync();
        }
        finally
        {
            Close();
        }
    }

    private async Task ShutdownAsync()
    {
        _hotkey?.Dispose();
        _hotkey = null;
        if (_quickNote is not null)
        {
            // A hidden window would keep the app alive after the main one closes.
            await _quickNote.CloseForExitAsync();
            _quickNote = null;
        }

        await _vm.Editor.FlushAsync(leaving: true);
        SavePlacement();
        await _host.SaveSettingsAsync();
        _tray?.Dispose();
        _tray = null;
        await _host.DisposeAsync();
    }

    /// <summary>For <see cref="ScreenshotRunner"/>: the open window of an external file.</summary>
    internal ExternalNoteWindow? ExternalWindowOf(string fullPath) => _externalWindows.GetValueOrDefault(fullPath);

    /// <summary>A file from outside the notes tree in its own window (or the window it already has).</summary>
    private async Task OpenExternalAsync(string fullPath)
    {
        if (_externalWindows.TryGetValue(fullPath, out var open))
        {
            open.BringToFront();
            return;
        }

        BringToFront();
        var window = new ExternalNoteWindow(this, _vm, new ExternalDocumentViewModel(_host, fullPath, _vm.TouchExternalFile));
        window.ApplyTheme(_root.ActualTheme);
        _externalWindows[fullPath] = window;
        window.Closed += (_, _) => _externalWindows.Remove(fullPath);
        window.Activate();
        await window.LoadAsync();
    }

    /// <summary>Before the app ends: each external window closes, asking about unsaved changes. False = the user cancelled.</summary>
    private async Task<bool> CloseExternalWindowsAsync()
    {
        foreach (var window in _externalWindows.Values.ToList())
        {
            if (!await window.TryCloseAsync())
            {
                return false;
            }
        }

        return true;
    }

    public void BringToFront()
    {
        if (!AppWindow.IsVisible)
        {
            AppWindow.Show();
        }

        if (AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized } presenter)
        {
            presenter.Restore();
        }

        Activate();
        Windows.Win32.PInvoke.SetForegroundWindow(new Windows.Win32.Foundation.HWND(Win32Interop.GetWindowFromWindowId(AppWindow.Id)));
    }

    /// <param name="ready">The start note is in the editor and it has the focus; the panels are still loading.</param>
    public Task InitializeAsync(Action? ready = null) => _vm.InitializeAsync(() =>
    {
        StartupTimeline.Mark("start note opened");
        _editor.FocusEditor();
        ready?.Invoke();
    });

    private static void Add(Grid grid, FrameworkElement child, int row)
    {
        Grid.SetRow(child, row);
        grid.Children.Add(child);
    }

    // ---------------------------------------------------------------- title bar

    private Grid BuildTitleBar()
    {
        var appName = Typo.Caps(Strings.Get(R.AppTitle), 16, Palette.Ink);
        appName.FontFamily = Typo.CondensedBold;
        var searchBox = new Button
        {
            Content = Ui.Ui.Columns(
                (Ui.Ui.Auto, Typo.Icon(Glyphs.Search, 13, Palette.InkTertiary)),
                (Ui.Ui.Star, Typo.Body(Strings.Get(R.Search_Placeholder), 13, Palette.InkTertiary)),
                (Ui.Ui.Auto, Typo.Body("Ctrl+K", 11.5, Palette.InkTertiary))),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            MaxWidth = 520,
            Height = 32,
            Padding = new Thickness(12, 0, 12, 0),
            CornerRadius = new CornerRadius(16),
        };
        searchBox.StyleButton(Palette.Card, Palette.InkTertiary);
        searchBox.BorderBrush = Palette.CardStroke;
        searchBox.Resources["ButtonBorderBrush"] = Palette.CardStroke;
        ((Grid)searchBox.Content).ColumnSpacing = 10;
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(searchBox, Strings.Get(R.Toolbar_Search));
        searchBox.Click += (_, _) => _vm.OpenSearch();

        var settings = Ui.Ui.IconButton(Glyphs.Settings, Strings.Get(R.Toolbar_Settings), () => _ = OpenSettingsAsync());

        _titleBarInteractive.Add(searchBox);
        _titleBarInteractive.Add(settings);

        var grid = Ui.Ui.Columns(
            (Ui.Ui.Px(20), null),
            (Ui.Ui.Auto, Ui.Ui.HStack(10, Typo.Icon(Glyphs.Edit, 14, Palette.Accent), appName)),
            (Ui.Ui.Star, searchBox),
            (Ui.Ui.Auto, settings),
            (Ui.Ui.Px(150), null)); // caption buttons
        grid.ColumnSpacing = 16;
        grid.Background = Palette.Transparent;
        grid.SizeChanged += (_, _) => UpdateTitleBarRegions();
        grid.Loaded += (_, _) => UpdateTitleBarRegions();
        return grid;
    }

    /// <summary>Interactive elements inside the drag region need passthrough rectangles.</summary>
    private void UpdateTitleBarRegions()
    {
        if (_titleBar.XamlRoot is null)
        {
            return;
        }

        var scale = _titleBar.XamlRoot.RasterizationScale;
        var rects = new List<RectInt32>();
        foreach (var element in _titleBarInteractive)
        {
            if (element.ActualWidth <= 0)
            {
                continue;
            }

            var bounds = element.TransformToVisual(null).TransformBounds(new Windows.Foundation.Rect(0, 0, element.ActualWidth, element.ActualHeight));
            rects.Add(new RectInt32(
                (int)Math.Round(bounds.X * scale),
                (int)Math.Round(bounds.Y * scale),
                (int)Math.Round(bounds.Width * scale),
                (int)Math.Round(bounds.Height * scale)));
        }

        InputNonClientPointerSource.GetForWindowId(AppWindow.Id).SetRegionRects(NonClientRegionKind.Passthrough, [.. rects]);
    }

    private ElementTheme InitialTheme() => _host.Settings.Current.Theme switch
    {
        AppTheme.Light => ElementTheme.Light,
        AppTheme.Dark => ElementTheme.Dark,
        _ => Application.Current.RequestedTheme == ApplicationTheme.Dark ? ElementTheme.Dark : ElementTheme.Light,
    };

    private void OnThemeChanged()
    {
        var theme = _root.ActualTheme;
        Palette.Apply(theme);
        UpdateEditorTheme();
        foreach (var window in _externalWindows.Values)
        {
            window.ApplyTheme(theme);
        }

        _quickNote?.ApplyTheme(theme);

        _brushes.Refresh(); // views that compute colours re-render

        var tb = AppWindow.TitleBar;
        tb.ButtonBackgroundColor = Colors.Transparent;
        tb.ButtonInactiveBackgroundColor = Colors.Transparent;
        tb.ButtonForegroundColor = Palette.Ink.Color;
        tb.ButtonHoverBackgroundColor = Palette.SubtleFill.Color;
        tb.ButtonHoverForegroundColor = Palette.Ink.Color;
        tb.ButtonInactiveForegroundColor = Palette.InkTertiary.Color;
    }

    private void UpdateEditorTheme()
    {
        EditorSetup.ApplyTheme(_editor, _host);
        _dayPage?.ApplyTheme();
        foreach (var window in _externalWindows.Values)
        {
            window.ApplyEditorTheme();
        }

        _quickNote?.ApplyEditorTheme();
    }

    /// <summary>Ctrl + / Ctrl − / Ctrl 0 (null steps) in the editor: the font size setting, saved once the zooming stops.</summary>
    internal void ZoomEditor(int? steps)
    {
        if (_vm.ZoomEditor(steps))
        {
            UpdateEditorTheme();
        }
    }

    // ---------------------------------------------------------------- wiring

    private void WireEditor()
    {
        var editorVm = _vm.Editor;
        EditorSetup.ConfigureTexts(_editor, AutomationIds.NoteEditor);
        _editor.Mode = editorVm.Mode == EditorMode.Raw ? MarkdownEditorMode.Raw : MarkdownEditorMode.Formatted;
        _editor.TextEdited += (_, text) => editorVm.OnTextEdited(text);
        _editor.NoteLinkRequested += (_, link) => _ = _vm.OpenWikiLinkAsync(link);
        _editor.EditorLostFocus += (_, _) => _ = editorVm.FlushAsync();
        _editor.ModeChanged += (_, mode) => editorVm.Mode = mode == MarkdownEditorMode.Raw ? EditorMode.Raw : EditorMode.Formatted;
        _editor.ImagePasteHandler = async (data, extension) =>
        {
            var day = editorVm.Day;
            return await Task.Run(() => _host.Engine.SaveAssetAsync(day, DateTime.Now, extension, data, CancellationToken.None));
        };
        _editor.PreviewCacheDirectory = _host.Paths.PreviewCacheDirectory;

        editorVm.LoadRequested += (_, request) =>
        {
            // Image links resolve against the note's folder (assets/ of its day).
            _editor.NotesRoot = _host.Engine.Root;
            _editor.NoteDirectory = editorVm.Path is { } notePath
                ? System.IO.Path.GetDirectoryName(_host.Engine.GetFullPath(notePath))
                : _host.Engine.GetDayDirectory(editorVm.Day);
            // Read-only goes with the text: switching it on its own (before the load) re-proofed the old note,
            // which was then replaced while the spell checker ran – a WinUIEdit crash.
            _editor.Load(request.Text, request.CaretToEnd, editorVm.IsReadOnly, request.KeepView);
            if (request.KeepView)
            {
                return; // the same note in a newer version: neither the view nor the focus moves
            }

            _editor.FocusEditor();
            if (request.CaretOffset is { } offset)
            {
                _editor.Select(offset, 0);
            }

            _editor.ScrollToCaret();
        };
        // A task ticked off in the list: an edit like typing, the selection left where it is.
        editorVm.EditRequested += (_, edit) =>
        {
            var (start, length) = _editor.SelectedRange;
            _editor.ApplyEdit(edit with { SelectionStart = start, SelectionLength = length });
        };
        // A template chosen for a note with text (M9-05): at the caret, over the selection, one undo step.
        editorVm.InsertRequested += (_, insert) =>
        {
            var (start, length) = _editor.SelectedRange;
            _editor.ApplyEdit(new WolfMark.Core.Markdown.TextEdit(start, length, insert.Text, start + insert.Caret, 0));
            _editor.FocusEditor();
        };
        editorVm.PropertyChanged += (_, e) =>
        {
            switch (e.PropertyName)
            {
                case nameof(NoteEditorViewModel.Mode):
                    _editor.Mode = editorVm.Mode == EditorMode.Raw ? MarkdownEditorMode.Raw : MarkdownEditorMode.Formatted;
                    break;
                case nameof(NoteEditorViewModel.CreatedAt) or nameof(NoteEditorViewModel.ModifiedAt):
                    UpdateGutter();
                    break;
            }
        };
        _editor.DrawFailed += (_, ex) => LogDrawFailed(_host.Loggers.CreateLogger(nameof(MarkdownEditor)), ex);
        _editor.FontZoomRequested += (_, zoom) => ZoomEditor(zoom.Reset ? null : zoom.Steps);
        _editor.OverflowChanged += (_, more) => _continues.Visibility = more ? Visibility.Visible : Visibility.Collapsed;
        UpdateGutter();

        _brushes.Changed += (_, _) => UpdateEditorTheme();
        _host.Tags.Changed += (_, _) => UiThread.Post(_brushes.Refresh);
        _root.ActualThemeChanged += (_, _) => OnThemeChanged();
    }

    /// <summary>Created time on top of the gutter; "edited 14:20" on the last visible line.</summary>
    /// <summary>
    /// Bottom-right corner of an imported Claude Code note: where it came from, why it is read-only (tooltip)
    /// and a way to continue in an own note.
    /// </summary>
    private Border ClaudeBadge()
    {
        var editor = _vm.Editor;
        var copy = new Button
        {
            Content = Typo.Caps(Strings.Get(R.ReadOnly_CopyButton), 11, Palette.Accent),
            Padding = new Thickness(6, 2, 6, 2),
            CornerRadius = Radius.Control,
        };
        copy.StyleButton(Palette.Transparent, Palette.Accent);
        copy.Click += (_, _) => _ = editor.CopyToOwnNoteAsync();
        var label = Ui.Ui.HStack(6, Typo.Icon(Glyphs.Lock, 11, Palette.InkTertiary), Typo.Caps(Strings.Get(R.ReadOnly_ClaudeTitle), 11, Palette.InkTertiary));
        label.VerticalAlignment = VerticalAlignment.Center;
        ToolTipService.SetToolTip(label, Strings.Get(R.ReadOnly_ClaudeMessage));
        var badge = new Border
        {
            Child = Ui.Ui.HStack(8, label, copy),
            Background = Palette.Card,
            BorderBrush = Palette.CardStroke,
            BorderThickness = new Thickness(1),
            CornerRadius = Radius.Tag,
            Padding = new Thickness(10, 2, 2, 2),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, 8, 13),
        };
        return badge.Bind(editor, nameof(NoteEditorViewModel.IsClaudeCode),
            () => badge.Visibility = editor.IsClaudeCode ? Visibility.Visible : Visibility.Collapsed);
    }

    private void UpdateGutter()
    {
        var editor = _vm.Editor;
        _setCreated(editor.CreatedAt);
        (_modified.Text, _fullViewTimes.Text) = NoteTexts.Times(editor.CreatedAt, editor.ModifiedAt);
    }

    /// <summary>Under the day heading in full view: the note's times (the gutter is hidden) and the way back.</summary>
    private Border BuildFullViewBar()
    {
        var title = Ui.Ui.HStack(6, Typo.Icon(Glyphs.Expand, 11, Palette.InkSecondary), Typo.Caps(Strings.Get(R.FullView_Title), 12, Palette.InkSecondary));
        title.VerticalAlignment = VerticalAlignment.Center;
        _fullViewTimes.VerticalAlignment = VerticalAlignment.Center;
        _fullViewTimes.TextTrimming = TextTrimming.CharacterEllipsis;
        var close = Ui.Ui.IconButton(Glyphs.Close, Strings.Get(R.FullView_Exit), () => _vm.IsFullView = false, 11);
        var row = Ui.Ui.Columns((Ui.Ui.Auto, title), (Ui.Ui.Star, _fullViewTimes), (Ui.Ui.Auto, close));
        row.ColumnSpacing = 16;
        return new Border
        {
            Child = row,
            Background = Palette.SubtleFill,
            CornerRadius = Radius.Control,
            Padding = new Thickness(10, 0, 0, 0),
            Visibility = Visibility.Collapsed,
        };
    }

    /// <summary>
    /// What the window shows under the top bar: everything; the note alone (full view, F11 – the date row, tag
    /// rail, calendar, history and time gutter make room for it); or the month with the history and no note (the
    /// calendar expanded, M6-08, as on Android). Full view wins over the month.
    /// </summary>
    private void WireLayout(Grid main, Grid editorPane, FrameworkElement notePanel, FrameworkElement gutter, FrameworkElement splitter, FrameworkElement history, FrameworkElement rail)
    {
        var gutterWidth = editorPane.ColumnDefinitions[0].Width;
        var lineWidth = editorPane.ColumnDefinitions[1].Width;
        var editorRow = main.RowDefinitions[Grid.GetRow(editorPane)];
        var editorHeight = editorRow.Height;
        var editorMinHeight = editorRow.MinHeight;
        var historyHeight = _historyRow.Height;
        var padding = main.Padding;
        var (wasFull, wasMonth, wasDay) = (false, false, false);
        _vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is not (nameof(MainViewModel.IsFullView) or nameof(MainViewModel.IsCalendarExpanded) or nameof(MainViewModel.IsDayPage)))
            {
                return;
            }

            // The day page (M9-02) wins over both: the date row stays, everything under it makes room for the page.
            var day = _vm.IsDayPage;
            var full = _vm.IsFullView && !day;
            var month = _vm.IsCalendarExpanded && !full && !day;
            if (full == wasFull && month == wasMonth && day == wasDay)
            {
                return;
            }

            if (!wasFull && !wasMonth && !wasDay)
            {
                historyHeight = _historyRow.Height; // the splitter may have moved it
            }

            (wasFull, wasMonth, wasDay) = (full, month, day);
            static Visibility Shown(bool shown) => shown ? Visibility.Visible : Visibility.Collapsed;
            if (day || _dayPage is not null)
            {
                EnsureDayPage(main).Element.Visibility = Shown(day);
            }

            if (day)
            {
                _fullViewBar.Visibility = Visibility.Collapsed;
                foreach (var element in (ReadOnlySpan<FrameworkElement>)[_calendar, history, rail, splitter, notePanel, editorPane])
                {
                    element.Visibility = Visibility.Collapsed;
                }

                _dateRow.Visibility = Visibility.Visible;
                main.Padding = new Thickness(padding.Left, padding.Top, padding.Left, padding.Bottom);
                return; // the page takes the focus when it shows its day (DayPageView.Show)
            }

            _fullViewBar.Visibility = Shown(full);
            foreach (var element in (ReadOnlySpan<FrameworkElement>)[_dateRow, _calendar, gutter, history, rail])
            {
                element.Visibility = Shown(!full);
            }

            splitter.Visibility = Shown(!full && !month);
            notePanel.Visibility = Shown(!month);
            editorPane.Visibility = Shown(!month);
            editorRow.MinHeight = month ? 0 : editorMinHeight;
            editorRow.Height = month ? new GridLength(0) : editorHeight;
            _historyRow.Height = full ? new GridLength(0) : month ? new GridLength(1, GridUnitType.Star) : historyHeight;
            editorPane.ColumnDefinitions[0].Width = full ? new GridLength(0) : gutterWidth;
            editorPane.ColumnDefinitions[1].Width = full ? new GridLength(0) : lineWidth;
            // The editor keeps a gap to the dotted line of the time gutter; without the gutter that gap would be
            // an indent under the full view bar – the line numbers start where the bar does.
            _editorCell.Margin = new Thickness(full ? -FullViewEditorShift : 0, 0, 0, 0);
            // The left margin is wider than the right one because the tag rail stands on the right; without the
            // rail both sides get the same.
            main.Padding = full ? new Thickness(padding.Right, padding.Top, padding.Right, padding.Bottom) : padding;
            if (!month)
            {
                _editor.FocusEditor();
            }
            else
            {
                // After the month is drawn: otherwise the focus falls to whatever comes next, the first tag tab.
                DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, _calendar.TakeFocus);
            }
        };
    }

    /// <summary>The day page under the date row, over the rows of the calendar, the note and the history; made when first opened.</summary>
    private DayPageView EnsureDayPage(Grid main)
    {
        if (_dayPage is null)
        {
            _dayPage = new DayPageView(_vm, zoom => ZoomEditor(zoom.Reset ? null : zoom.Steps));
            _dayPage.Editor.DrawFailed += (_, ex) => LogDrawFailed(_host.Loggers.CreateLogger(nameof(MarkdownEditor)), ex);
            Grid.SetRow(_dayPage.Element, 1);
            Grid.SetRowSpan(_dayPage.Element, 6);
            main.Children.Add(_dayPage.Element);
        }

        return _dayPage;
    }

    /// <summary>The search palette over the whole window – added last, so it is on top.</summary>
    private SearchPalette EnsureSearch()
    {
        if (_search is null)
        {
            _search = new SearchPalette(_vm, _brushes) { Visibility = Visibility.Collapsed };
            Grid.SetRowSpan(_search, 4);
            _root.Children.Add(_search);
        }

        return _search;
    }

    private void WireOverlays()
    {
        _vm.PropertyChanged += (_, e) =>
        {
            switch (e.PropertyName)
            {
                case nameof(MainViewModel.IsSearchOpen):
                    if (_vm.IsSearchOpen)
                    {
                        var search = EnsureSearch();
                        search.Visibility = Visibility.Visible;
                        search.FocusInput();
                    }
                    else
                    {
                        if (_search is not null)
                        {
                            _search.Visibility = Visibility.Collapsed;
                        }

                        _editor.FocusEditor();
                    }

                    break;
            }
        };
    }

    private void WireAccelerators()
    {
        Accelerator(VirtualKey.N, VirtualKeyModifiers.Control, () => _ = _vm.NewNoteAsync());
        Accelerator(VirtualKey.K, VirtualKeyModifiers.Control, _vm.OpenSearch);
        Accelerator(VirtualKey.F, VirtualKeyModifiers.Control | VirtualKeyModifiers.Shift, _vm.OpenSearch);
        Accelerator(VirtualKey.C, VirtualKeyModifiers.Control | VirtualKeyModifiers.Shift, async () =>
        {
            await _vm.ToggleCalendarAsync();
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, _calendar.FocusSelectedDay);
        });
        Accelerator(VirtualKey.E, VirtualKeyModifiers.Control, () =>
            _vm.Editor.Mode = _vm.Editor.Mode == EditorMode.Raw ? EditorMode.Formatted : EditorMode.Raw);
        Accelerator((VirtualKey)188, VirtualKeyModifiers.Control, () => _ = OpenSettingsAsync()); // Ctrl+,
        Accelerator(VirtualKey.D, VirtualKeyModifiers.Control | VirtualKeyModifiers.Shift, () => _ = _vm.ToggleDayPageAsync());
        Accelerator(VirtualKey.E, VirtualKeyModifiers.Control | VirtualKeyModifiers.Shift, () => _ = ExportDayPageAsync());
        // Find and replace in the open note – the day page is read, not edited.
        Accelerator(VirtualKey.F, VirtualKeyModifiers.Control, () =>
        {
            if (!_vm.IsDayPage)
            {
                FindBar().Open(replace: false);
            }
        });
        Accelerator(VirtualKey.H, VirtualKeyModifiers.Control, () =>
        {
            if (!_vm.IsDayPage)
            {
                FindBar().Open(replace: true);
            }
        });
        Accelerator(VirtualKey.F3, VirtualKeyModifiers.None, () =>
        {
            if (_vm.Find.IsOpen)
            {
                _findBar?.Go(backwards: false);
            }
        });
        Accelerator(VirtualKey.F3, VirtualKeyModifiers.Shift, () =>
        {
            if (_vm.Find.IsOpen)
            {
                _findBar?.Go(backwards: true);
            }
        });

        FindBar FindBar()
        {
            if (_findBar is null)
            {
                _findBar = new FindBar(_vm.Find, _editor);
                _editorCell.Children.Add(_findBar.Element);
            }

            return _findBar;
        }
        Accelerator(VirtualKey.Escape, VirtualKeyModifiers.None, () =>
        {
            if (_vm.IsSearchOpen)
            {
                _vm.IsSearchOpen = false;
            }
            else if (_vm.IsDayPage)
            {
                _ = _vm.ToggleDayPageAsync();
            }
            else
            {
                _vm.IsFullView = false;
            }
        });
        Accelerator(VirtualKey.F11, VirtualKeyModifiers.None, () =>
        {
            if (!_vm.IsDayPage)
            {
                _vm.IsFullView = !_vm.IsFullView;
            }
        });
        Accelerator(VirtualKey.Left, VirtualKeyModifiers.Control | VirtualKeyModifiers.Menu, () => _ = _vm.MoveCalendarAsync(-1));
        Accelerator(VirtualKey.Right, VirtualKeyModifiers.Control | VirtualKeyModifiers.Menu, () => _ = _vm.MoveCalendarAsync(1));

        void Accelerator(VirtualKey key, VirtualKeyModifiers modifiers, Action action)
        {
            var accelerator = new KeyboardAccelerator { Key = key, Modifiers = modifiers };
            accelerator.Invoked += (_, e) =>
            {
                e.Handled = true;
                action();
            };
            _root.KeyboardAccelerators.Add(accelerator);
        }

        _root.KeyboardAcceleratorPlacementMode = KeyboardAcceleratorPlacementMode.Hidden;
    }

    private void WireLifecycle()
    {
        _vm.ShareArrived += (_, notice) => OnShareArrived(notice);
        Activated += (_, e) =>
        {
            _isActive = e.WindowActivationState != WindowActivationState.Deactivated;
            if (e.WindowActivationState == WindowActivationState.Deactivated)
            {
                _ = _vm.Editor.FlushAsync();
            }
            else
            {
                _vm.OnActivated();
            }

            if (_isActive && SystemBackdrop is null)
            {
                // Not a visible feature – the paper is opaque. Without a system backdrop, areas exposed
                // while resizing flash black. Set only once the window is shown: assigned in the
                // constructor (before activation) the resize flicker stayed.
                SystemBackdrop = new MicaBackdrop();
            }
        };

        var timer = DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromMinutes(1);
        timer.Tick += (_, _) => _ = _vm.TickAsync();
        timer.Start();

        AppWindow.Closing += async (_, e) =>
        {
            if (_closing)
            {
                return;
            }

            e.Cancel = true;
            if (_tray is not null && !_exitRequested)
            {
                // Close to the notification area: save like on exit, keep running hidden.
                await _vm.Editor.FlushAsync();
                SavePlacement();
                await _host.SaveSettingsAsync();
                AppWindow.Hide();
                return;
            }

            if (!await CloseExternalWindowsAsync())
            {
                return;
            }

            _closing = true;
            try
            {
                await ShutdownAsync();
            }
            finally
            {
                Close();
            }
        };
    }

    /// <summary>The day page as a PDF (M9-06): asks where to save it; folded as the page shows it now.</summary>
    private async Task ExportDayPageAsync()
    {
        if (!_vm.IsDayPage || _vm.Day.IsEmpty || _dayPage is null)
        {
            return;
        }

        if (await ExportDialog.PickPdfAsync(Content.XamlRoot, _vm.DayPagePdfName) is { } target)
        {
            await _vm.ExportDayPageAsync(target, _dayPage.Editor.OpenFolds);
        }
    }

    private async Task OpenSettingsAsync()
    {
        if (_settingsOpen)
        {
            return; // tray "Settings…" while the dialog is open – only one ContentDialog at a time
        }

        _settingsOpen = true;
        try
        {
            await SettingsDialog.ShowAsync(_root.XamlRoot, _vm, AppWindow.Id, ApplyAppearance, ApplyIcon, SuspendHotkey);
            ApplyTray();
        }
        catch (Exception ex)
        {
            // Fire-and-forget caller: without this the dialog just silently does not appear.
            LogSettingsFailed(_host.Loggers.CreateLogger(nameof(MainWindow)), ex);
            _vm.ErrorNotice = Strings.Format(R.Error_Settings, ex.Message);
        }
        finally
        {
            ApplyHotkey(); // also after a cancelled dialog: the box may have suspended it
            _settingsOpen = false;
        }
    }

    /// <summary>While the settings record a new shortcut, the current one must not fire (it is the likeliest key to press).</summary>
    private void SuspendHotkey() => _hotkey?.Unregister();

    [Microsoft.Extensions.Logging.LoggerMessage(Level = Microsoft.Extensions.Logging.LogLevel.Warning, Message = "Quick note shortcut {Chord} is registered by another app")]
    private static partial void LogHotkeyTaken(Microsoft.Extensions.Logging.ILogger logger, string chord);

    [Microsoft.Extensions.Logging.LoggerMessage(Level = Microsoft.Extensions.Logging.LogLevel.Information, Message = "Quick note shown")]
    private static partial void LogQuickNoteShown(Microsoft.Extensions.Logging.ILogger logger);

    [Microsoft.Extensions.Logging.LoggerMessage(Level = Microsoft.Extensions.Logging.LogLevel.Error, Message = "Opening the quick note failed")]
    private static partial void LogQuickNoteFailed(Microsoft.Extensions.Logging.ILogger logger, Exception ex);

    [Microsoft.Extensions.Logging.LoggerMessage(Level = Microsoft.Extensions.Logging.LogLevel.Error, Message = "Opening settings failed")]
    private static partial void LogSettingsFailed(Microsoft.Extensions.Logging.ILogger logger, Exception ex);

    [Microsoft.Extensions.Logging.LoggerMessage(Level = Microsoft.Extensions.Logging.LogLevel.Error, Message = "Editor drawing failed")]
    private static partial void LogDrawFailed(Microsoft.Extensions.Logging.ILogger logger, Exception ex);

    private void RestorePlacement()
    {
        if (_host.Settings.Current.Window is { Width: > 300, Height: > 300 } w)
        {
            var area = DisplayArea.GetFromRect(new RectInt32(w.X, w.Y, w.Width, w.Height), DisplayAreaFallback.Primary);
            var work = area.WorkArea;
            var (x, y, width, height) = NoteTexts.FitWindow(w.X, w.Y, w.Width, w.Height, work.X, work.Y, work.Width, work.Height);
            AppWindow.MoveAndResize(new RectInt32(x, y, width, height));
            if (w.IsMaximized && AppWindow.Presenter is OverlappedPresenter p)
            {
                p.Maximize();
            }
        }
        else
        {
            var area = DisplayArea.Primary.WorkArea;
            var width = Math.Min(1180, area.Width);
            var height = Math.Min(900, area.Height);
            AppWindow.MoveAndResize(new RectInt32(area.X + ((area.Width - width) / 2), area.Y + ((area.Height - height) / 2), width, height));
        }
    }

    private void SavePlacement()
    {
        var maximized = AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Maximized };
        var previous = _host.Settings.Current.Window;
        _host.Settings.Current.Window = maximized && previous is not null
            ? new WindowPlacement { X = previous.X, Y = previous.Y, Width = previous.Width, Height = previous.Height, IsMaximized = true }
            : new WindowPlacement
            {
                X = AppWindow.Position.X,
                Y = AppWindow.Position.Y,
                Width = AppWindow.Size.Width,
                Height = AppWindow.Size.Height,
                IsMaximized = maximized,
            };
    }
}
