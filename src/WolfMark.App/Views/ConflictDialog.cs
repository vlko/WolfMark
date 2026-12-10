using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using WolfMark.App.Infrastructure;
using WolfMark.App.Theming;
using WolfMark.App.ViewModels;
using WolfMark.Core.Markdown;

namespace WolfMark.App.Views;

/// <summary>
/// The open note against the file that changed under it (ADR 0020): the difference line by line and the four
/// answers the phone offers too. Closed without one – Esc, the close button – the question stays in the info bar.
/// </summary>
internal static class ConflictDialog
{
    /// <summary>More lines than anyone reads in a dialog: the rest is one closing row.</summary>
    private const int MaxRows = 1500;

    private static readonly FontFamily Mono = new("Cascadia Mono, Consolas");

    /// <summary>Shows the difference; <see cref="ConflictChoice.Later"/> when the dialog was closed without an answer.</summary>
    public static async Task<ConflictChoice> AskAsync(XamlRoot root, NoteConflict conflict)
    {
        var rows = new StackPanel();
        foreach (var line in conflict.Lines.Take(MaxRows))
        {
            rows.Children.Add(Row(line));
        }

        if (conflict.Lines.Count > MaxRows)
        {
            rows.Children.Add(Row(new DiffLine(DiffKind.Gap, (conflict.Lines.Count - MaxRows).ToString(CultureInfo.CurrentCulture))));
        }

        var list = new ScrollViewer
        {
            Content = rows,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            MaxHeight = 420,
        };
        var frame = new Border { Child = list, BorderBrush = Palette.Divider, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4), Padding = new Thickness(0, 4, 0, 4) };

        var dialog = new ContentDialog
        {
            XamlRoot = root,
            RequestedTheme = Palette.CurrentTheme, // a dialog follows the system theme otherwise, not the app's
            Title = Strings.Get(R.Diff_Title),
            CloseButtonText = Strings.Get(R.Diff_Close),
            DefaultButton = ContentDialogButton.Close,
        };
        dialog.Resources["ContentDialogMaxWidth"] = 860.0;

        var choice = ConflictChoice.Later;
        var buttons = Ui.Ui.HStack(8);
        foreach (var (label, value) in new[]
        {
            (Strings.Get(R.Diff_KeepMine), ConflictChoice.KeepMine),
            (Strings.Get(R.Diff_TakeTheirs), ConflictChoice.TakeTheirs),
            (Strings.Get(R.Diff_SaveAsNew), ConflictChoice.SaveMineAsNew),
            (Strings.Get(R.Diff_Merge), ConflictChoice.MergeByHand),
        })
        {
            var button = new Button { Content = label };
            button.Click += (_, _) =>
            {
                choice = value;
                dialog.Hide();
            };
            buttons.Children.Add(button);
        }

        var legend = new TextBlock { Text = Strings.Get(R.Diff_Legend), FontSize = 13, Foreground = Palette.InkSecondary };
        dialog.Content = Ui.Ui.VStack(10, legend, frame, buttons);
        await dialog.ShowAsync();
        return choice;
    }

    private static Border Row(DiffLine line)
    {
        var (mark, fill) = line.Kind switch
        {
            DiffKind.Mine => ("−", new SolidColorBrush(Windows.UI.Color.FromArgb(0x38, 0xE5, 0x53, 0x4B))),
            DiffKind.Theirs => ("+", new SolidColorBrush(Windows.UI.Color.FromArgb(0x38, 0x3F, 0xB9, 0x6E))),
            _ => (" ", Palette.Transparent),
        };
        var gap = line.Kind == DiffKind.Gap;
        var text = new TextBlock
        {
            Text = gap ? Strings.Format(R.Diff_Gap, line.Text) : line.Text.Length == 0 ? " " : line.Text,
            FontSize = 13,
            Foreground = gap ? Palette.InkTertiary : Palette.Ink,
            IsTextSelectionEnabled = !gap,
        };
        if (!gap)
        {
            text.FontFamily = Mono;
        }

        var sign = new TextBlock { Text = mark, FontFamily = Mono, FontSize = 13, Foreground = Palette.InkSecondary, Width = 18, TextAlignment = TextAlignment.Center };
        return new Border { Child = Ui.Ui.HStack(4, sign, text), Background = fill, Padding = new Thickness(6, gap ? 4 : 1, 12, gap ? 4 : 1) };
    }
}
