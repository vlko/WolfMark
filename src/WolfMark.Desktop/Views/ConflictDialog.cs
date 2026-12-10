using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using WolfMark.App.Infrastructure;
using WolfMark.App.ViewModels;
using WolfMark.Core.Markdown;
using WolfMark.Desktop.Theming;

namespace WolfMark.Desktop.Views;

/// <summary>
/// The open note against the file that changed under it (ADR 0020): the difference line by line and the four
/// answers the phone offers too. Closed without one – Esc, the window's button – the question stays in the notice.
/// </summary>
internal sealed class ConflictDialog : Window
{
    /// <summary>More lines than anyone reads in a dialog: the rest is one closing row.</summary>
    private const int MaxRows = 1500;

    private static readonly FontFamily Mono = new("Cascadia Mono, Consolas, Menlo, DejaVu Sans Mono, monospace");

    private ConflictDialog(NoteConflict conflict)
    {
        Title = Strings.Get(R.Diff_Title);
        Width = 720;
        Height = 560;
        MinWidth = 420;
        MinHeight = 320;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = Palette.WindowTint;

        var rows = new StackPanel();
        foreach (var line in conflict.Lines.Take(MaxRows))
        {
            rows.Children.Add(Row(line));
        }

        if (conflict.Lines.Count > MaxRows)
        {
            rows.Children.Add(Row(new DiffLine(DiffKind.Gap, (conflict.Lines.Count - MaxRows).ToString(System.Globalization.CultureInfo.CurrentCulture))));
        }

        var list = new ScrollViewer
        {
            Content = rows,
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
        };
        var frame = new Border { Child = list, BorderBrush = Palette.Divider, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4), Padding = new Thickness(0, 4, 0, 4) };

        var buttons = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Right };
        Button later = Choice(Strings.Get(R.Diff_Close), ConflictChoice.Later);
        foreach (var b in new[]
        {
            Choice(Strings.Get(R.Diff_KeepMine), ConflictChoice.KeepMine),
            Choice(Strings.Get(R.Diff_TakeTheirs), ConflictChoice.TakeTheirs),
            Choice(Strings.Get(R.Diff_SaveAsNew), ConflictChoice.SaveMineAsNew),
            Choice(Strings.Get(R.Diff_Merge), ConflictChoice.MergeByHand),
            later,
        })
        {
            b.Margin = new Thickness(8, 6, 0, 0);
            buttons.Children.Add(b);
        }

        var legend = Typo.Body(Strings.Get(R.Diff_Legend), 13, Palette.InkSecondary);
        var grid = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto"), RowSpacing = 10, Margin = new Thickness(20) };
        Grid.SetRow(frame, 1);
        Grid.SetRow(buttons, 2);
        grid.Children.AddRange([legend, frame, buttons]);
        Content = grid;
        KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                Close(ConflictChoice.Later);
            }
        };
        Opened += (_, _) => later.Focus();
    }

    private Button Choice(string label, ConflictChoice choice)
    {
        var button = Ui.FlatButton(label, choice == ConflictChoice.Later ? Palette.Transparent : Palette.SubtleFill);
        button.Click += (_, _) => Close(choice);
        return button;
    }

    private static Control Row(DiffLine line)
    {
        var (mark, fill) = line.Kind switch
        {
            DiffKind.Mine => ("−", (IBrush)new SolidColorBrush(Color.FromArgb(0x38, 0xE5, 0x53, 0x4B))),
            DiffKind.Theirs => ("+", new SolidColorBrush(Color.FromArgb(0x38, 0x3F, 0xB9, 0x6E))),
            _ => (" ", Palette.Transparent),
        };
        var gap = line.Kind == DiffKind.Gap;
        var text = new TextBlock
        {
            Text = gap ? Strings.Format(R.Diff_Gap, line.Text) : line.Text.Length == 0 ? " " : line.Text,
            FontFamily = gap ? FontFamily.Default : Mono,
            FontSize = 13,
            Foreground = gap ? Palette.InkTertiary : Palette.Ink,
        };
        var sign = new TextBlock { Text = mark, FontFamily = Mono, FontSize = 13, Foreground = Palette.InkSecondary, Width = 18, TextAlignment = TextAlignment.Center };
        var row = Ui.HStack(4, sign, text);
        return new Border { Child = row, Background = fill, Padding = new Thickness(6, gap ? 4 : 1, 12, gap ? 4 : 1) };
    }

    /// <summary>Shows the difference; <see cref="ConflictChoice.Later"/> when the dialog was closed without an answer.</summary>
    public static async Task<ConflictChoice> AskAsync(Control owner, NoteConflict conflict) =>
        TopLevel.GetTopLevel(owner) is Window window
            ? await new ConflictDialog(conflict).ShowDialog<ConflictChoice>(window)
            : ConflictChoice.Later;
}
