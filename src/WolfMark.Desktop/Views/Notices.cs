using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using WolfMark.App.Infrastructure;
using WolfMark.App.ViewModels;
using WolfMark.Desktop.Theming;

namespace WolfMark.Desktop.Views;

/// <summary>
/// Closable notices above the status bar (the WinUI InfoBars): changed on disk, deleted, sync conflict,
/// non-standard file name, Claude Code clean-up, errors. The area takes no room while none is open.
/// </summary>
internal sealed class Notices : StackPanel
{
    public Notices(MainViewModel vm)
    {
        Spacing = 4;
        var editor = vm.Editor;

        var external = Notice(Strings.Get(R.External_Title), Strings.Get(R.External_Message), warning: true,
            (Strings.Get(R.External_Diff), () => _ = ShowConflictAsync(editor)),
            (Strings.Get(R.External_Reload), () => _ = editor.ReloadFromDiskAsync()),
            (Strings.Get(R.External_Keep), () => _ = editor.KeepMineAsync()));
        Bind(external, editor, nameof(NoteEditorViewModel.ExternalChangePending), () => editor.ExternalChangePending);

        // Both versions are in the text (ADR 0020): why nothing is being saved.
        var merging = Notice(Strings.Get(R.Merging_Title), Strings.Get(R.Merging_Message), warning: true);
        Bind(merging, editor, nameof(NoteEditorViewModel.IsMerging), () => editor.IsMerging);

        var deleted = Notice(Strings.Get(R.Deleted_Title), Strings.Get(R.Deleted_Message), warning: true);
        Bind(deleted, editor, nameof(NoteEditorViewModel.IsDeletedExternally), () => editor.IsDeletedExternally);

        var conflict = Notice(Strings.Get(R.Conflict_Title), string.Empty, warning: true,
            (Strings.Get(R.Conflict_OpenOriginal), () =>
            {
                if (editor.ConflictOriginal is { } original)
                {
                    _ = vm.OpenNoteAsync(original.RelativePath);
                }
            }),
            (Strings.Get(R.Conflict_Discard), () => _ = editor.DeleteAsync()));
        Bind(conflict, editor, nameof(NoteEditorViewModel.ConflictOriginal), () =>
        {
            conflict.Message.Text = editor.ConflictOriginal is { } o ? Strings.Format(R.Conflict_Message, o.FileName) : string.Empty;
            return editor.ConflictOriginal is not null;
        });

        var nonStandard = Notice(Strings.Get(R.NonStandard_Title), Strings.Get(R.NonStandard_Message), warning: false);
        Bind(nonStandard, editor, nameof(NoteEditorViewModel.IsNonStandard), () => editor.IsNonStandard);

        var cleanup = Notice(Strings.Get(R.Claude_CleanupTitle), string.Empty, warning: true,
            (Strings.Get(R.Claude_CleanupFix), () => _ = vm.FixClaudeCleanupAsync()));
        Bind(cleanup, vm, nameof(MainViewModel.CleanupWarning), () =>
        {
            cleanup.Message.Text = vm.CleanupWarning is { } w ? Strings.Format(R.Claude_CleanupMessage, w.Days) : string.Empty;
            return vm.CleanupWarning is not null;
        });

        // The import does not understand some transcripts (M13-07): closable, back when their number changes.
        var format = Notice(Strings.Get(R.Claude_FormatTitle), string.Empty, warning: true);
        format.Closed = vm.CloseFormatWarning;
        Bind(format, vm, nameof(MainViewModel.FormatWarning), () =>
        {
            format.Message.Text = vm.FormatWarning is { } f ? Strings.Format(R.Claude_FormatMessage, f.Transcripts, f.Version) : string.Empty;
            return vm.FormatWarning is not null;
        });

        // A share from the phone (M12): which one, and a way to it. Further shares update the same notice.
        var share = Notice(Strings.Get(R.Share_NoticeTitle), string.Empty, warning: false,
            (Strings.Get(R.Share_NoticeOpen), () => _ = vm.OpenSharedNoteAsync()));
        share.Closed = () => vm.ShareNotice = null;
        Bind(share, vm, nameof(MainViewModel.ShareNotice), () =>
        {
            share.Message.Text = vm.ShareNotice?.Message ?? string.Empty;
            return vm.ShareNotice is not null;
        });

        var error = Notice(Strings.Get(R.Error_Title), string.Empty, warning: true);
        error.Closed = () => vm.ErrorNotice = null;
        Bind(error, vm, nameof(MainViewModel.ErrorNotice), () =>
        {
            error.Message.Text = vm.ErrorNotice ?? string.Empty;
            return vm.ErrorNotice is not null;
        });

        Children.AddRange([error.Root, share.Root, external.Root, merging.Root, deleted.Root, conflict.Root, nonStandard.Root, cleanup.Root, format.Root]);
        Margin = new Thickness(24, 0, 24, 6);
    }

    /// <summary>The difference between the editor and the file, and what the user makes of it.</summary>
    private async Task ShowConflictAsync(NoteEditorViewModel editor)
    {
        if (await editor.LoadConflictAsync() is { } conflict)
        {
            await editor.ResolveAsync(conflict, await ConflictDialog.AskAsync(this, conflict));
        }
    }

    internal static void Bind(Item item, System.ComponentModel.INotifyPropertyChanged source, string property, Func<bool> isOpen) =>
        Ui.Bind(source, property, () => item.Root.IsVisible = isOpen());

    internal static Item Notice(string title, string message, bool warning, params (string Label, Action Action)[] actions)
    {
        var item = new Item();
        var text = Ui.VStack(2, new TextBlock { Text = title, FontWeight = FontWeight.SemiBold, Foreground = Palette.Ink }, item.Message);
        item.Message.Text = message;
        item.Message.Foreground = Palette.InkSecondary;
        item.Message.TextWrapping = TextWrapping.Wrap;
        var buttons = Ui.HStack(6);
        foreach (var (label, action) in actions)
        {
            var b = Ui.FlatButton(label);
            b.Click += (_, _) => action();
            buttons.Children.Add(b);
        }

        var close = Ui.FlatButton("✕", Palette.Transparent);
        ToolTip.SetTip(close, Strings.Get(R.Common_Close));
        Avalonia.Automation.AutomationProperties.SetName(close, Strings.Get(R.Common_Close));
        close.Click += (_, _) =>
        {
            item.Root.IsVisible = false;
            item.Closed?.Invoke();
        };
        buttons.Children.Add(close);
        buttons.VerticalAlignment = VerticalAlignment.Center;
        var stripe = new Border { Width = 4, CornerRadius = new CornerRadius(2), Background = warning ? new SolidColorBrush(Color.FromRgb(0xE0, 0xA1, 0x2B)) : Palette.Accent };
        var grid = Ui.Columns((Ui.Auto, stripe), (Ui.Star, text), (Ui.Auto, buttons));
        grid.ColumnSpacing = 12;
        item.Root.Child = grid;
        item.Root.Background = Palette.SubtleFill;
        item.Root.CornerRadius = new CornerRadius(4);
        item.Root.Padding = new Thickness(8, 8, 8, 8);
        item.Root.IsVisible = false;
        return item;
    }

    internal sealed class Item
    {
        public Border Root { get; } = new();

        public TextBlock Message { get; } = new();

        public Action? Closed { get; set; }
    }
}
