using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using WolfMark.App.Infrastructure;
using WolfMark.App.ViewModels;
using WolfMark.Core.Settings;
using WolfMark.Core.Tags;
using WolfMark.Index.Queries;
using WolfMark.Desktop.Infrastructure;
using WolfMark.Desktop.Theming;
using WolfMark.Storage;
using WolfMark.Storage.Settings;
using WolfMark.Storage.Trash;

namespace WolfMark.Desktop.Views;

/// <summary>
/// Settings that apply off Windows (the twin of src/WolfMark.App/Views/SettingsDialog.cs, without the Windows-only
/// parts: start with Windows, window rendering, app icon; the .md association is done the macOS/Linux way).
/// Changes that need a restart offer one.
/// </summary>
internal sealed class SettingsWindow : Window
{
    private readonly MainViewModel _vm;
    private readonly Action _applyAppearance;
    private readonly Action<string?> _previewIcon;
    private bool _restartNeeded;

    /// <param name="previewIcon">Shows an icon variant on the windows at once; Save keeps it, closing otherwise reverts.</param>
    public SettingsWindow(MainViewModel vm, Action applyAppearance, Action<string?> previewIcon)
    {
        _vm = vm;
        _applyAppearance = applyAppearance;
        _previewIcon = previewIcon;
        var host = vm.Host;
        var s = host.Settings.Current;
        var portableData = host.PortableDataDirectory;
        var isPortable = portableData is not null;
        Title = $"{Strings.Get(R.Settings_Title)} · {DiagnosticInfo.ShortVersion}{(isPortable ? " · " + Strings.Get(R.Settings_PortableTitle) : string.Empty)}";
        Width = 820;
        Height = 640;
        Background = Palette.WindowTint;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        // Notes folder: switch to another one, or move the notes there.
        var rootText = Typo.Body(host.Root, 13, Palette.InkSecondary);
        var restart = Ui.FlatButton(Strings.Get(R.Settings_Restart));
        var restartText = Typo.Body(Strings.Get(R.Settings_RestartRequired), 12.5, Palette.InkSecondary);
        var restartRow = Ui.HStack(10, restartText, restart);
        restartRow.IsVisible = false;
        restart.Click += async (_, _) =>
        {
            await SaveAsync();
            Program.RestartRequested = true;
            Close();
            (Owner as Window)?.Close();
        };
        string? picked = null;
        var moveText = Typo.Body(string.Empty, 12.5, Palette.InkSecondary);
        moveText.TextWrapping = TextWrapping.Wrap;
        var move = Ui.FlatButton(Strings.Get(R.Settings_Move));
        var switchTo = Ui.FlatButton(Strings.Get(R.Settings_Switch));
        var cancelMove = Ui.FlatButton(Strings.Get(R.Common_Cancel), Palette.Transparent);
        var movePanel = Ui.VStack(6, moveText, Ui.HStack(6, move, switchTo, cancelMove));
        movePanel.IsVisible = false;
        var browse = Ui.FlatButton(Strings.Get(R.Settings_Browse));
        browse.Click += async (_, _) =>
        {
            var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { AllowMultiple = false });
            if (folders.Count > 0 && folders[0].TryGetLocalPath() is { } path && !string.Equals(path, host.Root, StringComparison.Ordinal))
            {
                picked = path;
                moveText.Text = Strings.Get(R.Settings_MoveMessage) + Environment.NewLine + path;
                movePanel.IsVisible = true;
            }
        };
        async Task ApplyRootAsync(bool moveNotes)
        {
            if (picked is not { } newRoot)
            {
                return;
            }

            if (moveNotes)
            {
                browse.IsEnabled = move.IsEnabled = switchTo.IsEnabled = cancelMove.IsEnabled = false;
                var outcome = await vm.MoveNotesAsync(newRoot);
                if (outcome.RestartNow)
                {
                    // The old folder is in the trash – nothing may be written there any more.
                    Program.RestartRequested = true;
                    Close();
                    (Owner as Window)?.Close();
                    return;
                }

                // Watcher and Claude Code sync are stopped: only a restart brings them back.
                moveText.Text = outcome.Message ?? string.Empty;
                cancelMove.IsEnabled = true;
                _restartNeeded = true;
                restartRow.IsVisible = true;
                return;
            }

            movePanel.IsVisible = false;
            await vm.SwitchNotesRootAsync(newRoot);
            rootText.Text = newRoot;
            _restartNeeded = true;
            restartRow.IsVisible = true;
        }

        move.Click += async (_, _) => await ApplyRootAsync(moveNotes: true);
        switchTo.Click += async (_, _) => await ApplyRootAsync(moveNotes: false);
        cancelMove.Click += (_, _) => movePanel.IsVisible = false;

        // Portable mode (ADR 0009): copy everything next to the app, or back; then a restart.
        var portableStatus = Typo.Body(isPortable ? Strings.Format(R.Settings_PortableOn, portableData!) : Strings.Get(R.Settings_PortableOff), 13, Palette.InkSecondary);
        portableStatus.TextWrapping = TextWrapping.Wrap;
        var portableButton = Ui.FlatButton(Strings.Get(isPortable ? R.Settings_PortableDisable : R.Settings_PortableEnable));
        portableButton.IsEnabled = false;
        var portableReason = Typo.Body(string.Empty, 12.5, Palette.InkTertiary);
        portableReason.TextWrapping = TextWrapping.Wrap;
        portableReason.IsVisible = false;
        if (!LaunchOptions.Current.IsDemo)
        {
            _ = Task.Run(() => isPortable ? PortableUnavailableReason.None : PortableMode.CheckAvailability(PortableMode.AppDirectory)).ContinueWith(
                t =>
                {
                    var reason = t.IsCompletedSuccessfully ? t.Result : PortableUnavailableReason.NotWritable;
                    portableButton.IsEnabled = reason == PortableUnavailableReason.None;
                    portableReason.Text = reason switch
                    {
                        PortableUnavailableReason.NotWritable => Strings.Format(R.Settings_PortableNotWritable, PortableMode.AppDirectory),
                        PortableUnavailableReason.AppBundle => Strings.Get(R.Settings_PortableAppBundle),
                        _ => string.Empty,
                    };
                    portableReason.IsVisible = reason != PortableUnavailableReason.None;
                },
                TaskScheduler.FromCurrentSynchronizationContext());
        }

        var portableWarning = Typo.Body(string.Empty, 12.5, Palette.InkSecondary);
        portableWarning.TextWrapping = TextWrapping.Wrap;
        var portableCopy = Ui.FlatButton(Strings.Get(isPortable ? R.Settings_PortableCopyBack : R.Settings_PortableCopy));
        var portableMove = Ui.FlatButton(Strings.Get(R.Settings_PortableMove));
        portableMove.IsVisible = !isPortable;
        var portableCancel = Ui.FlatButton(Strings.Get(R.Common_Cancel), Palette.Transparent);
        var portableProgress = Typo.Body(string.Empty, 12.5, Palette.InkSecondary);
        portableProgress.TextWrapping = TextWrapping.Wrap;
        var portablePanel = Ui.VStack(6, portableWarning, Ui.HStack(6, portableCopy, portableMove, portableCancel), portableProgress);
        portablePanel.IsVisible = false;
        portableButton.Click += async (_, _) =>
        {
            portableWarning.Text = isPortable
                ? Strings.Format(R.Settings_PortableDisableWarning, await Task.Run(() => PortableMigrator.StandardNotesRoot(LocalPaths.Standard)), portableData!)
                : Strings.Format(R.Settings_PortableEnableWarning, PortableMode.DefaultDataDirectory(PortableMode.AppDirectory));
            portableProgress.Text = string.Empty;
            portablePanel.IsVisible = true;
        };
        portableCancel.Click += (_, _) => portablePanel.IsVisible = false;

        async Task SwitchPortableAsync(bool moveNotes)
        {
            portableButton.IsEnabled = portableCopy.IsEnabled = portableMove.IsEnabled = portableCancel.IsEnabled = browse.IsEnabled = false;
            var progress = new Progress<int>(n => portableProgress.Text = Strings.Format(R.Settings_PortableProgress, n));
            var outcome = await vm.SwitchPortableAsync(moveNotes, progress, RemoveSystemIntegration);
            if (outcome.RestartNow)
            {
                Program.RestartRequested = true;
                Close();
                (Owner as Window)?.Close();
                return;
            }

            // Watcher and Claude Code sync are stopped: only a restart brings them back.
            portableProgress.Text = outcome.Message ?? string.Empty;
            portableCancel.IsEnabled = outcome.Failed;
            _restartNeeded = true;
            restartRow.IsVisible = true;
        }

        portableCopy.Click += async (_, _) => await SwitchPortableAsync(moveNotes: false);
        portableMove.Click += async (_, _) => await SwitchPortableAsync(moveNotes: true);

        var theme = Combo([Strings.Get(R.Settings_ThemeSystem), Strings.Get(R.Settings_ThemeLight), Strings.Get(R.Settings_ThemeDark)], (int)s.Theme);
        var language = Combo([Strings.Get(R.Settings_LanguageSystem), "Slovenčina", "English"], SettingsEdit.LanguageIndex(s.Language));
        // App icon: thumbnails, a click previews it on the window and the taskbar; Save keeps it. Not on macOS – the
        // Dock shows the icon of the app bundle, which a running app cannot change.
        var chosenIcon = AppIconCatalog.Normalize(s.AppIcon);
        var iconFrames = new List<(string Id, Border Frame)>();
        var iconRow = new WrapPanel { Orientation = Orientation.Horizontal };
        void MarkIcon()
        {
            foreach (var (id, frame) in iconFrames)
            {
                frame.BorderBrush = id == chosenIcon ? Palette.Accent : Palette.Transparent;
            }
        }

        foreach (var (id, nameKey) in AppIconCatalog.All)
        {
            var name = Strings.Get(nameKey);
            var button = new Button
            {
                Content = new Image { Width = 40, Height = 40, Source = MainWindow.IconImage(id) },
                Padding = new Thickness(3),
                Background = Palette.Transparent,
                BorderThickness = new Thickness(0),
            };
            ToolTip.SetTip(button, name);
            Avalonia.Automation.AutomationProperties.SetName(button, name);
            var iconId = id;
            button.Click += (_, _) =>
            {
                chosenIcon = iconId;
                MarkIcon();
                _previewIcon(iconId);
            };
            var frame = new Border { Child = button, BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(4), Margin = new Thickness(0, 0, 6, 6) };
            iconFrames.Add((id, frame));
            iconRow.Children.Add(frame);
        }

        MarkIcon();
        var iconSaved = false;
        Closed += (_, _) =>
        {
            if (!iconSaved)
            {
                _previewIcon(s.AppIcon); // closed without saving: back to the icon in the settings
            }
        };

        var dateFormats = new ToggleSwitch { IsChecked = s.DateFormatsFromLanguage, Content = Strings.Get(R.Settings_DateFormatsFromLanguage) };
        var time24 = new ToggleSwitch { IsChecked = s.Use24HourTime, Content = Strings.Get(R.Settings_Use24HourTime) };
        var closeToTray = new ToggleSwitch { IsChecked = s.CloseToTray, Content = Strings.Get(R.Settings_CloseToTray) };

        // Working hours: the day page shades the time outside them (M9-02).
        var work = s.WorkHours;
        var workEnabled = new ToggleSwitch { IsChecked = work.Enabled, Content = Strings.Get(R.Settings_WorkHoursEnabled) };
        var workTimes = SettingsEdit.WorkTimeChoices(work.From, work.To);
        var workTexts = workTimes.Select(SettingsEdit.WorkTimeText).ToArray();
        var workFrom = Combo(workTexts, Array.IndexOf(workTimes, work.From));
        var workTo = Combo(workTexts, Array.IndexOf(workTimes, work.To));
        workFrom.MinWidth = workTo.MinWidth = 110;
        var dayNames = WolfMark.Core.Calendar.CalendarMath.WeekdayNames(System.Globalization.CultureInfo.CurrentCulture, abbreviated: true);
        var workDays = new CheckBox[7]; // Monday first, as the calendar
        var workDaysRow = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 12 };
        for (var i = 0; i < 7; i++)
        {
            workDays[i] = new CheckBox { Content = dayNames[i], IsChecked = work.Days.Contains((i + 1) % 7) };
            workDaysRow.Children.Add(workDays[i]);
        }

        // Start at sign-in (Linux: an XDG autostart entry – the file is the truth). Not in a demo; portable mode
        // writes nothing to this computer.
        bool? autostartWas = null;
        var autostart = new ToggleSwitch { Content = Strings.Get(R.Settings_StartAtLogin), IsEnabled = false, IsVisible = Autostart.IsSupported };
        if (Autostart.IsSupported && !isPortable && !LaunchOptions.Current.IsDemo)
        {
            _ = Task.Run(() => Autostart.IsEnabled).ContinueWith(
                t =>
                {
                    autostartWas = t.IsCompletedSuccessfully && t.Result;
                    autostart.IsChecked = autostartWas;
                    autostart.IsEnabled = true;
                },
                TaskScheduler.FromCurrentSynchronizationContext());
        }

        // Quick note (M8-01): no global shortcut of the app's own here (Wayland has none, ADR 0012) – the command
        // for a shortcut of the system.
        var quickNoteHint = Typo.Body(Strings.Get(R.Settings_QuickNoteCommand), 12.5, Palette.InkTertiary);
        quickNoteHint.TextWrapping = TextWrapping.Wrap;
        var quickNoteCommand = new TextBox { Text = LaunchCommand.QuickNote(), IsReadOnly = true, MinWidth = 320 };
        var quickNoteCopy = Ui.FlatButton(Strings.Get(R.Settings_QuickNoteCopy));
        quickNoteCopy.Click += async (_, _) =>
        {
            if (Clipboard is { } clipboard)
            {
                await clipboard.SetTextAsync(quickNoteCommand.Text);
            }
        };

        // .md files: the system's default handler is the truth – read off the UI thread (xdg-mime runs a process).
        bool? associationWas = null;
        var fileAssociation = new ToggleSwitch { Content = Strings.Get(R.Settings_FileAssociation), IsEnabled = false };
        var associationHint = Typo.Body(Strings.Get(R.Settings_FileAssociationHintDesktop), 12.5, Palette.InkTertiary);
        associationHint.TextWrapping = TextWrapping.Wrap;
        // Portable mode writes nothing to this computer's system settings.
        var associationPortable = Typo.Body(Strings.Get(R.Settings_PortableUnavailable), 12.5, Palette.InkTertiary);
        associationPortable.TextWrapping = TextWrapping.Wrap;
        associationPortable.IsVisible = isPortable;
        associationHint.IsVisible = !isPortable;
        if (DefaultHandler.IsSupported && !isPortable)
        {
            _ = Task.Run(() => DefaultHandler.IsEnabled).ContinueWith(
                t =>
                {
                    associationWas = t.IsCompletedSuccessfully && t.Result;
                    fileAssociation.IsChecked = associationWas;
                    fileAssociation.IsEnabled = true;
                },
                TaskScheduler.FromCurrentSynchronizationContext());
        }

        // wolfmark:// links (M8-03): Linux switches its handler here; macOS registers them with the app bundle.
        bool? linksWas = null;
        var links = new ToggleSwitch { Content = Strings.Get(R.Settings_LinkProtocol), IsEnabled = false, IsVisible = DefaultHandler.LinksSupported };
        var linksHint = Typo.Body(Strings.Get(DefaultHandler.LinksSupported ? R.Settings_LinkProtocolHint : R.Settings_LinkProtocolMac), 12.5, Palette.InkTertiary);
        linksHint.TextWrapping = TextWrapping.Wrap;
        linksHint.IsVisible = !isPortable;
        if (DefaultHandler.LinksSupported && !isPortable)
        {
            _ = Task.Run(() => DefaultHandler.LinksEnabled).ContinueWith(
                t =>
                {
                    linksWas = t.IsCompletedSuccessfully && t.Result;
                    links.IsChecked = linksWas;
                    links.IsEnabled = true;
                },
                TaskScheduler.FromCurrentSynchronizationContext());
        }

        var lineNumbers = new ToggleSwitch { IsChecked = s.EditorLineNumbers, Content = Strings.Get(R.Settings_LineNumbers) };
        var monospace = new ToggleSwitch { IsChecked = s.EditorMonospace, Content = Strings.Get(R.Settings_Monospace) };
        var font = new TextBox { Text = s.EditorFontFamily, MinWidth = 260, IsEnabled = !s.EditorMonospace };
        monospace.IsCheckedChanged += (_, _) => font.IsEnabled = monospace.IsChecked != true;
        var monoFont = new ComboBox { MinWidth = 260, ItemsSource = new[] { s.EditorMonoFontFamily }, SelectedIndex = 0 };
        // Looking at every installed font takes a while (it loads each typeface): the window opens first and the
        // list fills in afterwards.
        Avalonia.Threading.Dispatcher.UIThread.Post(
            () =>
            {
                var selected = monoFont.SelectedItem as string ?? s.EditorMonoFontFamily;
                var monoFonts = FontManager.Current.SystemFonts.Select(f => f.Name).Where(IsMonospaced).Order(StringComparer.CurrentCultureIgnoreCase).ToList();
                if (!monoFonts.Contains(selected, StringComparer.OrdinalIgnoreCase))
                {
                    monoFonts.Insert(0, selected);
                }

                monoFont.ItemsSource = monoFonts;
                monoFont.SelectedItem = monoFonts.First(f => string.Equals(f, selected, StringComparison.OrdinalIgnoreCase));
            },
            Avalonia.Threading.DispatcherPriority.Background);
        var fontSize = new NumericUpDown { Value = (decimal)s.EditorFontSize, Minimum = 10, Maximum = 28, Increment = 1, MinWidth = 140 };
        var mode = Combo([Strings.Get(R.Mode_Raw), Strings.Get(R.Mode_Formatted)], (int)s.DefaultEditorMode);
        // Text width: the offered lengths, plus a value written into settings.json by hand.
        var widths = SettingsEdit.TextWidthChoices(s);
        var textWidth = Combo(
            [.. widths.Select(n => n == 0 ? Strings.Get(R.Settings_TextWidthFull) : Strings.Format(R.Settings_TextWidthChars, n))],
            Array.IndexOf(widths, Math.Max(0, s.EditorMaxLineLength)));
        var textWidthHint = Typo.Body(Strings.Get(R.Settings_TextWidthHint), 12.5, Palette.InkTertiary);
        textWidthHint.TextWrapping = TextWrapping.Wrap;

        var cc = s.ClaudeCode;
        var ccEnabled = new ToggleSwitch { IsChecked = cc.Enabled, Content = Strings.Get(R.Settings_ClaudeEnabled) };
        var ccPath = new TextBox { Text = cc.ClaudeDirectory ?? string.Empty, PlaceholderText = host.ClaudeDirectory, MinWidth = 320 };
        var ccExcluded = new TextBox
        {
            Text = string.Join(Environment.NewLine, cc.ExcludedProjects),
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            MinHeight = 70,
            MinWidth = 320,
        };
        var ccRedact = new CheckBox { IsChecked = cc.RedactSecrets, Content = Strings.Get(R.Settings_ClaudeRedact) };
        var ccAnswers = new CheckBox { IsChecked = cc.ImportAnswers, Content = Strings.Get(R.Settings_ClaudeAnswers) };
        var ccCompact = new CheckBox { IsChecked = cc.ImportCompactSummaries, Content = Strings.Get(R.Settings_ClaudeCompact) };
        var ccWatch = new CheckBox { IsChecked = cc.WatchInRealTime, Content = Strings.Get(R.Settings_ClaudeWatch) };
        var ccInterval = new NumericUpDown { Value = cc.IntervalMinutes, Minimum = 1, Maximum = 1440, Increment = 1, MinWidth = 140, FormatString = "0" };
        var ccSyncNow = Ui.FlatButton(Strings.Get(R.Settings_ClaudeSyncNow));
        ccSyncNow.IsEnabled = host.ClaudeSync is not null;
        ccSyncNow.Click += (_, _) => host.TriggerClaudeSync();

        // Sharing from the phone (M12)
        var shareEnabled = new ToggleSwitch { IsChecked = s.Share.Enabled, Content = Strings.Get(R.Settings_ShareEnabled) };
        var sharePort = new NumericUpDown { Value = s.Share.Port, Minimum = 1024, Maximum = 65535, Increment = 1, MinWidth = 140, FormatString = "0" };
        var shareNewKey = new CheckBox { Content = Strings.Get(R.Settings_ShareNewKey) };
        var shareHint = Typo.Body(Strings.Get(R.Settings_ShareHint), 12.5, Palette.InkSecondary);
        shareHint.TextWrapping = TextWrapping.Wrap;
        var shareNewKeyHint = Typo.Body(Strings.Get(R.Settings_ShareNewKeyHint), 12.5, Palette.InkTertiary);
        shareNewKeyHint.TextWrapping = TextWrapping.Wrap;

        // Index and diagnostics, as in the Windows app: where the data is, and version + environment for bug reports.
        var semantic = Typo.Body(Strings.Get(host.EmbeddingProvider is not null && host.Db.VectorsAvailable ? R.Settings_IndexSemanticOn : R.Settings_IndexSemanticOff), 12.5, Palette.InkSecondary);
        semantic.TextWrapping = TextWrapping.Wrap;
        var paths = new SelectableTextBlock { Text = $"{host.Paths.IndexDatabase}\n{host.Paths.LogsDirectory}", FontSize = 11.5, Foreground = Palette.InkTertiary, TextWrapping = TextWrapping.Wrap };
        var diagnosticText = new SelectableTextBlock { FontSize = 11.5, Foreground = Palette.InkTertiary, TextWrapping = TextWrapping.Wrap };
        var copyDiagnostics = Ui.FlatButton(Strings.Get(R.Settings_CopyDiagnostics));
        copyDiagnostics.IsEnabled = false;
        copyDiagnostics.Click += async (_, _) =>
        {
            if (Clipboard is { } clipboard && diagnosticText.Text is { Length: > 0 } text)
            {
                await clipboard.SetTextAsync(text);
            }
        };
        Opened += async (_, _) =>
        {
            // Once shown: the display scale is known, and the index size is read off the UI thread.
            var scale = RenderScaling;
            var noteCount = vm.NoteCount;
            diagnosticText.Text = await Task.Run(() => DiagnosticInfo.Build(host, noteCount, scale));
            copyDiagnostics.IsEnabled = true;
        };
        var rebuild = Ui.FlatButton(Strings.Get(R.Settings_IndexRebuild));
        rebuild.Click += async (_, _) =>
        {
            rebuild.IsEnabled = false;
            await host.RebuildIndexAsync();
            rebuild.IsEnabled = true;
        };

        // OneDrive: shown only when the notes live there. What the index and the folder tell, and a check of the
        // whole folder for when something OneDrive brought does not show up.
        var oneDriveText = new SelectableTextBlock { FontSize = 12.5, Foreground = Palette.InkSecondary, TextWrapping = TextWrapping.Wrap };
        var oneDriveHint = Typo.Body(Strings.Get(R.Settings_OneDriveCheckHint), 12.5, Palette.InkTertiary);
        oneDriveHint.TextWrapping = TextWrapping.Wrap;
        var oneDriveCheck = Ui.FlatButton(Strings.Get(R.Settings_OneDriveCheck));
        async Task LoadOneDriveAsync()
        {
            try
            {
                if (await host.LoadOneDriveInfoAsync(host.ShutdownToken) is { } info)
                {
                    oneDriveText.Text = info.Describe();
                }
            }
            catch (OperationCanceledException)
            {
                // The app is closing.
            }
        }

        oneDriveCheck.Click += async (_, _) =>
        {
            oneDriveCheck.IsEnabled = false;
            try
            {
                await host.CheckFolderAsync();
            }
            catch (Exception ex) when (ex is OperationCanceledException or IOException or UnauthorizedAccessException)
            {
                _vm.ErrorNotice = ex.Message;
            }

            await LoadOneDriveAsync();
            oneDriveCheck.IsEnabled = true;
        };
        var oneDrivePage = Ui.VStack(10, oneDriveText, Ui.HStack(8, oneDriveCheck), oneDriveHint);
        if (host.OneDrive is not null)
        {
            Opened += async (_, _) => await LoadOneDriveAsync();
        }

        var save = Ui.FlatButton(Strings.Get(R.Common_Save));
        save.Background = Palette.TodayFill;
        save.Foreground = Palette.TodayInk;
        var cancel = Ui.FlatButton(Strings.Get(R.Common_Cancel));
        cancel.Click += (_, _) => Close();
        save.Click += async (_, _) =>
        {
            // What both apps have in common is checked and written by SettingsEdit (tested there).
            var edit = SettingsEdit.From(s);
            edit.Theme = (AppTheme)Math.Max(0, theme.SelectedIndex);
            edit.AppIcon = AppIconCatalog.ToSetting(chosenIcon);
            iconSaved = true;
            edit.Language = SettingsEdit.Languages[Math.Max(0, language.SelectedIndex)];
            edit.DateFormatsFromLanguage = dateFormats.IsChecked == true;
            edit.Use24HourTime = time24.IsChecked == true;
            edit.CloseToTray = closeToTray.IsChecked == true;
            edit.WorkHoursEnabled = workEnabled.IsChecked == true;
            edit.WorkFrom = workTimes[Math.Max(0, workFrom.SelectedIndex)];
            edit.WorkTo = workTimes[Math.Max(0, workTo.SelectedIndex)];
            edit.WorkDays = [.. Enumerable.Range(0, 7).Where(i => workDays[i].IsChecked == true).Select(i => (i + 1) % 7)];
            edit.EditorLineNumbers = lineNumbers.IsChecked == true;
            edit.EditorMonospace = monospace.IsChecked == true;
            edit.EditorFontFamily = font.Text;
            edit.EditorMonoFontFamily = monoFont.SelectedItem as string;
            edit.EditorFontSize = (double?)fontSize.Value;
            edit.EditorMaxLineLength = widths[Math.Max(0, textWidth.SelectedIndex)];
            edit.DefaultEditorMode = (EditorMode)Math.Max(0, mode.SelectedIndex);
            edit.ClaudeEnabled = ccEnabled.IsChecked == true;
            edit.ClaudeDirectory = ccPath.Text;
            edit.ClaudeExcludedProjects = ccExcluded.Text ?? string.Empty;
            edit.ClaudeRedactSecrets = ccRedact.IsChecked == true;
            edit.ClaudeImportAnswers = ccAnswers.IsChecked == true;
            edit.ClaudeImportCompactSummaries = ccCompact.IsChecked == true;
            edit.ClaudeWatchInRealTime = ccWatch.IsChecked == true;
            edit.ClaudeIntervalMinutes = (double?)ccInterval.Value;
            edit.ShareEnabled = shareEnabled.IsChecked == true;
            edit.SharePort = (double?)sharePort.Value;
            edit.ShareNewKey = shareNewKey.IsChecked == true;
            _restartNeeded |= edit.ApplyTo(s);
            if (autostartWas is { } startedBefore && (autostart.IsChecked == true) != startedBefore)
            {
                var on = autostart.IsChecked == true;
                try
                {
                    await Task.Run(() => Autostart.Set(on));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    _vm.ErrorNotice = Strings.Format(R.Settings_StartAtLoginFailed, ex.Message);
                }
            }

            if (associationWas is { } was && (fileAssociation.IsChecked == true) != was)
            {
                var on = fileAssociation.IsChecked == true;
                try
                {
                    await Task.Run(() => DefaultHandler.Set(on));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    _vm.ErrorNotice = Strings.Format(R.Settings_FileAssociationFailed, ex.Message);
                }
            }

            if (linksWas is { } linksBefore && (links.IsChecked == true) != linksBefore)
            {
                var on = links.IsChecked == true;
                try
                {
                    await Task.Run(() => DefaultHandler.SetLinks(on));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    _vm.ErrorNotice = Strings.Format(R.Settings_LinkProtocolFailed, ex.Message);
                }
            }

            await SaveAsync();
            _applyAppearance();
            if (_restartNeeded)
            {
                restartRow.IsVisible = true;
                return;
            }

            Close();
        };

        var pages = new (string Icon, string Title, StackPanel Page)[]
        {
            (Icons.Settings, Strings.Get(R.Settings_General), Ui.VStack(
                10,
                Section(Strings.Get(R.Settings_Notes)),
                rootText,
                Ui.HStack(8, browse),
                movePanel,
                Field(Strings.Get(R.Settings_Language), language),
                dateFormats,
                time24,
                autostart,
                closeToTray,
                Section(Strings.Get(R.Settings_WorkHours)),
                workEnabled,
                Ui.HStack(16, Field(Strings.Get(R.Settings_WorkFrom), workFrom), Field(Strings.Get(R.Settings_WorkTo), workTo)),
                Field(Strings.Get(R.Settings_WorkDays), workDaysRow),
                Section(Strings.Get(R.Settings_QuickNote)),
                quickNoteHint,
                Ui.HStack(8, quickNoteCommand, quickNoteCopy),
                Section(Strings.Get(R.Settings_Files)),
                fileAssociation,
                associationHint,
                associationPortable,
                links,
                linksHint,
                Section(Strings.Get(R.Settings_Portable)),
                portableStatus,
                Ui.HStack(8, portableButton),
                portableReason,
                portablePanel)),
            (Icons.Appearance, Strings.Get(R.Settings_Appearance), Ui.VStack(
                10,
                Field(Strings.Get(R.Settings_Theme), theme),
                OperatingSystem.IsMacOS() ? new Panel() : Field(Strings.Get(R.Settings_AppIcon), iconRow))),
            (Icons.Pencil, Strings.Get(R.Settings_Editor), Ui.VStack(
                10,
                lineNumbers,
                monospace,
                Field(Strings.Get(R.Settings_MonoFont), monoFont),
                Field(Strings.Get(R.Settings_FontFamily), font),
                Field(Strings.Get(R.Settings_FontSize), fontSize),
                Field(Strings.Get(R.Settings_TextWidth), textWidth),
                textWidthHint,
                Field(Strings.Get(R.Settings_DefaultMode), mode))),
            (Icons.Tag, Strings.Get(R.Settings_Tags), TagsPage(vm, () => save.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)))),
            (Icons.Trash, Strings.Get(R.Settings_Trash), TrashPage(vm)),
            (Icons.Cloud, Strings.Get(R.Settings_OneDrive), oneDrivePage),
            (Icons.Code, Strings.Get(R.Settings_ClaudeCode), Ui.VStack(
                10,
                ccEnabled,
                Field(Strings.Get(R.Settings_ClaudePath), ccPath),
                Ui.VStack(4, Typo.Body(Strings.Get(R.Settings_ClaudeExcluded), 13, Palette.InkSecondary), ccExcluded),
                Ui.HStack(16, ccRedact, ccWatch),
                ccAnswers,
                ccCompact,
                Field(Strings.Get(R.Settings_ClaudeInterval), ccInterval),
                ccSyncNow)),
            (Icons.Share, Strings.Get(R.Settings_Share), Ui.VStack(
                10,
                shareEnabled,
                shareHint,
                Field(Strings.Get(R.Settings_SharePort), sharePort),
                shareNewKey,
                shareNewKeyHint)),
            (Icons.Sync, Strings.Get(R.Settings_IndexDiagnostics), Ui.VStack(
                10,
                Section(Strings.Get(R.Settings_Index)),
                semantic,
                Ui.HStack(8, rebuild),
                paths,
                Section(Strings.Get(R.Settings_Diagnostics)),
                diagnosticText,
                Ui.HStack(8, copyDiagnostics))),
        };
        if (host.OneDrive is null)
        {
            // The page exists only for notes kept in OneDrive.
            pages = [.. pages.Where(p => !ReferenceEquals(p.Page, oneDrivePage))];
        }

        var buttons = Ui.HStack(8, restartRow, cancel, save);
        buttons.HorizontalAlignment = HorizontalAlignment.Right;
        buttons.Margin = new Thickness(24, 10);
        var root = new DockPanel();
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(buttons);
        root.Children.Add(Categories(pages));
        Content = root;
    }

    private Task SaveAsync() => _vm.Host.SaveSettingsAsync();

    /// <summary>Portable mode leaves nothing registered on this computer: the .md handler and the link handler go.</summary>
    private static void RemoveSystemIntegration()
    {
        try
        {
            if (Autostart.IsEnabled)
            {
                Autostart.Set(false);
            }

            if (!DefaultHandler.IsSupported)
            {
                return;
            }

            if (DefaultHandler.IsEnabled)
            {
                DefaultHandler.Set(false);
            }

            if (DefaultHandler.LinksEnabled)
            {
                DefaultHandler.SetLinks(false);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // best effort – the mode switch already happened
        }
    }

    /// <summary>
    /// Tags (M8-05), as src/WolfMark.App/Views/SettingsDialog.cs: the list of tags, a field to add one, and per tag a
    /// flyout (the arrow) with its colour, calendar labels, "show notes", rename (or merge) and removal. Everything
    /// applies at once. The checks, texts and the work are in <see cref="TagManagerModel"/>.
    /// </summary>
    /// <param name="showNotes">Closes Settings as Save, so the main window shows the filtered history.</param>
    private static StackPanel TagsPage(MainViewModel vm, Action showNotes)
    {
        var model = new TagManagerModel(vm);
        var templates = new TagTemplatesModel(vm.Host);
        var intro = Typo.Body(Strings.Get(R.Settings_TagsIntro), 13, Palette.InkSecondary);
        intro.TextWrapping = TextWrapping.Wrap;
        var mergeNote = Typo.Body(Strings.Get(R.Settings_TagsMergeNote), 12.5, Palette.InkTertiary);
        mergeNote.TextWrapping = TextWrapping.Wrap;
        mergeNote.Margin = new Thickness(0, 8, 0, 0);
        var status = Typo.Body(string.Empty, 12.5, Palette.InkSecondary);
        status.TextWrapping = TextWrapping.Wrap;

        var newName = new TextBox { PlaceholderText = Strings.Get(R.Settings_TagsNewPlaceholder), MinWidth = 220 };
        var add = Ui.FlatButton(Strings.Get(R.Settings_TagsAdd));
        add.IsEnabled = false;
        var newHint = Typo.Body(string.Empty, 12.5, Brushes.IndianRed);
        var newTag = string.Empty;
        newName.TextChanged += (_, _) =>
        {
            var problem = model.CheckNew(newName.Text ?? string.Empty, out newTag);
            newHint.Text = problem ?? string.Empty;
            add.IsEnabled = problem is null;
        };

        var list = new StackPanel { Spacing = 2 };
        var busy = false;

        async Task RunAsync(Func<IProgress<int>, Task<string>> work)
        {
            busy = true;
            list.IsHitTestVisible = false;
            list.Opacity = 0.6;
            try
            {
                status.Text = await work(new Progress<int>(n => status.Text = Strings.Format(R.Settings_TagsProgress, n)));
            }
            finally
            {
                busy = false;
                list.IsHitTestVisible = true;
                list.Opacity = 1;
                Render();
            }
        }

        async Task AddAsync()
        {
            if (busy || !add.IsEnabled)
            {
                return;
            }

            var tag = newTag;
            newName.Text = string.Empty;
            await RunAsync(_ => model.AddAsync(tag));
        }

        add.Click += async (_, _) => await AddAsync();
        newName.KeyDown += async (_, e) =>
        {
            if (e.Key == Avalonia.Input.Key.Enter)
            {
                e.Handled = true;
                await AddAsync();
            }
        };

        void Render()
        {
            list.Children.Clear();
            foreach (var t in model.Tags)
            {
                list.Children.Add(TagRow(model, templates, vm.Host, t, RunAsync, showNotes));
            }

            if (model.Tags.Count == 0)
            {
                list.Children.Add(Typo.Body(Strings.Get(R.Settings_TagsNone), 13, Palette.InkTertiary));
            }
        }

        _ = LoadAsync();

        async Task LoadAsync()
        {
            await model.LoadAsync();
            Render();
        }

        return Ui.VStack(10, intro, Ui.HStack(8, newName, add), newHint, list, status, mergeNote);
    }

    /// <summary>One tag: colour square, name, count and the arrow that opens its flyout.</summary>
    private static Grid TagRow(TagManagerModel model, TagTemplatesModel templates, WolfMark.App.AppHost host, TagUsage t, Func<Func<IProgress<int>, Task<string>>, Task> run, Action showNotes)
    {
        var square = new Border
        {
            Width = 12,
            Height = 12,
            Background = new SolidColorBrush(Palette.ToColor(model.ColorOf(t))),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 10, 0),
        };
        var flyout = new Flyout { Placement = PlacementMode.BottomEdgeAlignedRight };
        var arrow = Ui.IconButton(Icons.Create(Icons.ChevronDown, 16, Palette.InkSecondary), Strings.Get(R.Settings_TagsMenu), () => { });
        arrow.Flyout = flyout;
        flyout.Opening += (_, _) => flyout.Content = TagFlyout(model, templates, host, t, flyout, square, run, showNotes);
        var name = Typo.Body("#" + t.Tag, 13.5);
        name.VerticalAlignment = VerticalAlignment.Center;
        var count = Typo.Body(model.CountText(t), 12.5, Palette.InkTertiary);
        count.VerticalAlignment = VerticalAlignment.Center;
        count.Margin = new Thickness(0, 0, 8, 0);
        var row = Ui.Columns((Ui.Auto, square), (Ui.Star, name), (Ui.Auto, count), (Ui.Auto, arrow));
        row.Margin = new Thickness(4, 0, 0, 0);
        return row;
    }

    /// <summary>The tag's flyout: colour, calendar labels, show notes, rename, remove (the last two confirm inside).</summary>
    private static StackPanel TagFlyout(TagManagerModel model, TagTemplatesModel templates, WolfMark.App.AppHost host, TagUsage t, Flyout flyout, Border square, Func<Func<IProgress<int>, Task<string>>, Task> run, Action showNotes)
    {
        var panel = new StackPanel { Spacing = 8, Width = 280 };
        panel.Children.Add(Typo.Caps(Strings.Get(R.Tag_Color) + " · #" + t.Tag));
        var current = model.ColorOf(t);
        var swatches = new WrapPanel { MaxWidth = 7 * 34 };
        foreach (var color in TagPalette.Colors)
        {
            var c = color;
            var swatch = new Button
            {
                Width = 28,
                Height = 28,
                Margin = new Thickness(3),
                Background = new SolidColorBrush(Palette.ToColor(c)),
                BorderThickness = new Thickness(c == current ? 3 : 0),
                BorderBrush = Palette.Ink,
                CornerRadius = new CornerRadius(4),
            };
            Avalonia.Automation.AutomationProperties.SetName(swatch, c.ToHex());
            swatch.Click += async (_, _) =>
            {
                flyout.Hide();
                square.Background = new SolidColorBrush(Palette.ToColor(c));
                await model.SetColorAsync(t, c);
            };
            swatches.Children.Add(swatch);
        }

        panel.Children.Add(swatches);
        var labels = new CheckBox { Content = Strings.Get(R.Tag_ShowLabels), IsChecked = model.ShowsLabels(t) };
        labels.Click += async (_, _) => await model.SetLabelsAsync(t, labels.IsChecked == true);
        panel.Children.Add(labels);
        panel.Children.Add(new Border { Height = 1, Background = Palette.Divider });

        var actions = new StackPanel { Spacing = 4 };
        var confirm = new StackPanel { Spacing = 8, IsVisible = false };
        Button Action(string text, Action onClick)
        {
            var b = Ui.FlatButton(text);
            b.HorizontalAlignment = HorizontalAlignment.Stretch;
            b.HorizontalContentAlignment = HorizontalAlignment.Left;
            b.Click += (_, _) => onClick();
            return b;
        }

        void ShowConfirm(Control[] texts, Button ok)
        {
            confirm.Children.Clear();
            foreach (var text in texts)
            {
                confirm.Children.Add(text);
            }

            var cancel = Ui.FlatButton(Strings.Get(R.Common_Cancel), Palette.Transparent);
            cancel.Click += (_, _) =>
            {
                confirm.IsVisible = false;
                actions.IsVisible = true;
            };
            confirm.Children.Add(Ui.HStack(8, ok, cancel));
            actions.IsVisible = false;
            confirm.IsVisible = true;
        }

        actions.Children.Add(Action(Strings.Get(R.Settings_TagsShowNotes), () =>
        {
            flyout.Hide();
            _ = model.ShowNotesAsync(t);
            showNotes();
        }));
        // Templates of the tag (M9-05): the list opens below like the confirmations; a template opens in its own window.
        Button templatesAction = null!;
        templatesAction = Action(Strings.Get(R.Settings_TagsTemplates), () => _ = ShowTemplatesAsync());
        actions.Children.Add(templatesAction);
        _ = LabelTemplatesAsync();

        async Task LabelTemplatesAsync() =>
            templatesAction.Content = TagTemplatesModel.ButtonText((await templates.ListAsync(t.Tag)).Count);

        async Task ShowTemplatesAsync()
        {
            var names = await templates.ListAsync(t.Tag);
            var rows = new StackPanel { Spacing = 2 };
            void Open(string? name)
            {
                if (TopLevel.GetTopLevel(square) is not Window owner)
                {
                    return;
                }

                flyout.Hide();
                new TemplateEditorWindow(host, owner, t.Tag, name, () => { }).Show(owner);
            }

            foreach (var name in names)
            {
                var template = name;
                var edit = Action(template, () => Open(template));
                var delete = Ui.FlatButton("✕", Palette.Transparent);
                ToolTip.SetTip(delete, Strings.Get(R.Template_Delete) + " " + template);
                Avalonia.Automation.AutomationProperties.SetName(delete, Strings.Get(R.Template_Delete) + " " + template);
                delete.Click += async (_, _) =>
                {
                    await templates.DeleteAsync(t.Tag, template);
                    await ShowTemplatesAsync();
                    await LabelTemplatesAsync();
                };
                rows.Children.Add(Ui.Columns((Ui.Star, edit), (Ui.Auto, delete)));
            }

            if (names.Count == 0)
            {
                var empty = Typo.Body(Strings.Get(R.Template_ListEmpty), 12.5, Palette.InkSecondary);
                empty.TextWrapping = TextWrapping.Wrap;
                rows.Children.Add(empty);
            }

            var hint = Typo.Body(Strings.Get(R.Template_ListHint), 12, Palette.InkTertiary);
            hint.TextWrapping = TextWrapping.Wrap;
            var create = Ui.FlatButton(Strings.Get(R.Template_New));
            create.Click += (_, _) => Open(null);
            ShowConfirm([Typo.Caps(Strings.Format(R.Template_ListTitle, t.Tag)), rows, hint], create);
        }

        if (!TagManagerModel.IsReserved(t))
        {
            actions.Children.Add(Action(Strings.Get(R.Settings_TagsRenameAction), () =>
            {
                var name = new TextBox { Text = t.Tag };
                var hint = Typo.Body(string.Empty, 12.5, Brushes.IndianRed);
                hint.TextWrapping = TextWrapping.Wrap;
                var warning = Typo.Body(string.Empty, 12.5, Palette.InkSecondary);
                warning.TextWrapping = TextWrapping.Wrap;
                var ok = Ui.FlatButton(Strings.Get(R.Settings_TagsConfirmRename));
                ok.IsEnabled = false;
                var target = string.Empty;
                name.TextChanged += (_, _) =>
                {
                    var problem = TagManagerModel.CheckRename(t, name.Text ?? string.Empty, out target);
                    hint.Text = problem ?? string.Empty;
                    warning.Text = problem is null ? model.RenameWarning(t, target) : string.Empty;
                    ok.Content = problem is null ? model.RenameConfirmText(t, target) : Strings.Get(R.Settings_TagsConfirmRename);
                    ok.IsEnabled = problem is null;
                };
                ok.Click += async (_, _) =>
                {
                    flyout.Hide();
                    var to = target;
                    await run(progress => model.RenameAsync(t, to, progress));
                };
                ShowConfirm([name, hint, warning], ok);
                Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                {
                    name.Focus();
                    name.SelectAll();
                });
            }));
            actions.Children.Add(Action(Strings.Get(R.Settings_TagsDelete), () =>
            {
                var warning = Typo.Body(TagManagerModel.DeleteWarning(t), 12.5, Palette.InkSecondary);
                warning.TextWrapping = TextWrapping.Wrap;
                var ok = Ui.FlatButton(Strings.Get(R.Settings_TagsConfirmDelete));
                ok.Click += async (_, _) =>
                {
                    flyout.Hide();
                    await run(progress => model.DeleteAsync(t, progress));
                };
                ShowConfirm([warning], ok);
            }));
        }

        panel.Children.Add(actions);
        panel.Children.Add(confirm);
        return panel;
    }

    /// <summary>The category last shown – the window opens on it again while the app runs.</summary>
    private static int _lastCategory;

    /// <summary>Categories in a column on the left (as the Windows app), the chosen one's page on the right.</summary>
    /// <summary>
    /// Trash (ADR 0016), as src/WolfMark.App/Views/SettingsDialog.cs: the deleted notes with Restore and Remove, how
    /// long they are kept, and emptying. Everything applies at once; the texts and the work are in
    /// <see cref="TrashModel"/>. Removing for good asks first – the button turns into the question.
    /// </summary>
    private static StackPanel TrashPage(MainViewModel vm)
    {
        var model = new TrashModel(vm);
        var intro = Typo.Body(Strings.Get(R.Trash_Intro), 13, Palette.InkSecondary);
        intro.TextWrapping = TextWrapping.Wrap;
        var hint = Typo.Body(model.RemovalHint, 12.5, Palette.InkTertiary);
        hint.TextWrapping = TextWrapping.Wrap;
        var summary = Typo.Body(string.Empty, 13, Palette.InkSecondary);
        summary.VerticalAlignment = VerticalAlignment.Center;
        var status = Typo.Body(string.Empty, 12.5, Palette.InkSecondary);
        status.TextWrapping = TextWrapping.Wrap;
        var retention = Combo([.. TrashModel.RetentionChoices.Select(TrashModel.RetentionText)], model.RetentionIndex);
        retention.SelectionChanged += async (_, _) => await model.SetRetentionAsync(Math.Max(0, retention.SelectedIndex));
        var emptyAll = Ui.FlatButton(Strings.Get(R.Trash_EmptyAll));
        var list = new StackPanel { Spacing = 2 };
        object? asked = null; // the row (or the "empty" button) whose removal waits for a second click

        void Render()
        {
            summary.Text = model.Summary;
            emptyAll.IsEnabled = model.Items.Count > 0;
            emptyAll.Content = ReferenceEquals(asked, emptyAll) ? Strings.Format(R.Trash_EmptyConfirm, model.Items.Count) : Strings.Get(R.Trash_EmptyAll);
            list.Children.Clear();
            foreach (var row in model.Items)
            {
                var item = row;
                var title = Typo.Body(row.Title, 13.5);
                title.TextTrimming = TextTrimming.CharacterEllipsis;
                var details = Typo.Body(row.Details, 12, Palette.InkTertiary);
                details.TextTrimming = TextTrimming.CharacterEllipsis;
                var restore = Ui.FlatButton(Strings.Get(R.Trash_Restore));
                restore.Click += async (_, _) => await RunAsync(async () => await model.RestoreAsync(item));
                var remove = Ui.FlatButton(Strings.Get(ReferenceEquals(asked, item) ? R.Trash_RemoveConfirm : R.Trash_Remove), Palette.Transparent);
                remove.Click += async (_, _) =>
                {
                    if (model.RemovesForGood && !ReferenceEquals(asked, item))
                    {
                        asked = item;
                        Render();
                        return;
                    }

                    await RunAsync(() => model.RemoveAsync(item));
                };
                var line = Ui.Columns((Ui.Star, Ui.VStack(1, title, details)), (Ui.Auto, restore), (Ui.Auto, remove));
                line.ColumnSpacing = 8;
                line.Margin = new Thickness(0, 4);
                Avalonia.Automation.AutomationProperties.SetName(restore, Strings.Get(R.Trash_Restore) + " " + row.Title);
                Avalonia.Automation.AutomationProperties.SetName(remove, Strings.Get(R.Trash_Remove) + " " + row.Title);
                list.Children.Add(line);
            }
        }

        async Task RunAsync(Func<Task<string?>> work)
        {
            list.IsHitTestVisible = false;
            list.Opacity = 0.6;
            try
            {
                status.Text = await work() ?? string.Empty;
            }
            finally
            {
                asked = null;
                list.IsHitTestVisible = true;
                list.Opacity = 1;
                Render();
            }
        }

        emptyAll.Click += async (_, _) =>
        {
            if (!ReferenceEquals(asked, emptyAll))
            {
                asked = emptyAll;
                Render();
                return;
            }

            await RunAsync(model.EmptyAsync);
        };

        async Task LoadAsync()
        {
            await model.LoadAsync();
            Render();
        }

        Render();
        _ = LoadAsync();
        return Ui.VStack(
            10,
            intro,
            Ui.VStack(4, Typo.Body(Strings.Get(R.Trash_Retention), 13, Palette.InkSecondary), retention),
            hint,
            Ui.HStack(12, emptyAll, summary),
            status,
            list);
    }

    private static Grid Categories((string Icon, string Title, StackPanel Page)[] pages)
    {
        var host = new ScrollViewer { Padding = new Thickness(20, 16, 24, 16) };
        var items = new List<(Button Button, Border Bar)>();
        void Show(int index)
        {
            _lastCategory = index;
            host.Content = pages[index].Page;
            host.Offset = default;
            for (var k = 0; k < items.Count; k++)
            {
                items[k].Button.Background = k == index ? Palette.SubtleFill : Palette.Transparent;
                items[k].Bar.Background = k == index ? Palette.Accent : Palette.Transparent;
            }
        }

        var nav = new StackPanel { Spacing = 2, Margin = new Thickness(12, 16, 8, 16) };
        for (var k = 0; k < pages.Length; k++)
        {
            var index = k;
            var label = Ui.HStack(10, Icons.Create(pages[k].Icon, 16, Palette.InkSecondary), Typo.Body(pages[k].Title, 14));
            var button = Ui.FlatButton(label, Palette.Transparent);
            button.HorizontalAlignment = HorizontalAlignment.Stretch;
            button.HorizontalContentAlignment = HorizontalAlignment.Left;
            button.Padding = new Thickness(10, 7);
            button.Click += (_, _) => Show(index);
            var bar = new Border { Width = 3, Margin = new Thickness(0, 6) };
            items.Add((button, bar));
            nav.Children.Add(Ui.Columns((Ui.Px(3), bar), (Ui.Star, button)));
        }

        var layout = Ui.Columns((Ui.Px(210), nav), (Ui.Px(1), new Border { Width = 1, Background = Palette.Divider }), (Ui.Star, host));
        Show(Math.Clamp(_lastCategory, 0, pages.Length - 1));
        return layout;
    }

    private static ComboBox Combo(string[] items, int selected) => new() { ItemsSource = items, SelectedIndex = selected, MinWidth = 220 };

    private static TextBlock Section(string title)
    {
        var text = Typo.Caps(title.ToUpperInvariant(), 14, Palette.Ink);
        text.Margin = new Thickness(0, 12, 0, 0);
        return text;
    }

    private static Control Field(string label, Control control)
    {
        var grid = Ui.Columns((Ui.Px(200), Typo.Body(label, 13.5, Palette.InkSecondary)), (Ui.Star, control));
        ((Control)grid.Children[0]).VerticalAlignment = VerticalAlignment.Center;
        control.HorizontalAlignment = HorizontalAlignment.Left;
        return grid;
    }

    /// <summary>The font's own fixed-pitch flag (as the Windows picker uses GDI's).</summary>
    private static bool IsMonospaced(string family)
    {
        try
        {
            var typeface = new Typeface(family);
            if (!FontManager.Current.TryGetGlyphTypeface(typeface, out var glyphs))
            {
                return false;
            }

            return glyphs.Metrics.IsFixedPitch;
        }
        catch (Exception)
        {
            return false;
        }
    }
}
