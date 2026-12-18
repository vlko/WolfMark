using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;
using WolfMark.App.Infrastructure;
using WolfMark.App.Theming;
using WolfMark.App.Ui;
using WolfMark.App.ViewModels;
using WolfMark.Core.Markdown;
using WolfMark.Editor;

namespace WolfMark.App.Views;

/// <summary>
/// A template of a tag in its own window (M9-05, ADR 0024; opened from Settings → Tags): its name, the same
/// Markdown editor as a note has, Save and Cancel, and below it the variables – a click puts one in at the caret,
/// its tooltip shows what it gives today. Names, saving and the variables are <see cref="TagTemplatesModel"/>'s.
/// </summary>
internal sealed partial class TemplateEditorWindow : Window
{
    private readonly AppHost _host;
    private readonly TagTemplatesModel _model;
    private readonly string _tag;
    private readonly string? _original;
    private readonly Action _saved;
    private readonly MarkdownEditor _editor = new();
    private readonly Grid _root = new();
    private readonly TextBox _name = new() { PlaceholderText = Strings.Get(R.Template_NamePlaceholder), MinWidth = 280 };
    private readonly TextBlock _problem;
    private readonly Button _save;
    private IReadOnlyList<string> _existing = [];

    /// <summary>For <see cref="Infrastructure.ScreenshotRunner"/>: the window content.</summary>
    internal Grid RootElement => _root;

    /// <param name="name">The template to edit; null for a new one.</param>
    /// <param name="saved">Called after a save – the list in Settings shows the new state.</param>
    public TemplateEditorWindow(AppHost host, WindowId owner, ElementTheme theme, string tag, string? name, Action saved)
    {
        _host = host;
        _model = new TagTemplatesModel(host);
        _tag = tag;
        _original = name;
        _saved = saved;

        ExtendsContentIntoTitleBar = true;
        AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Tall;
        var icon = AppIcons.IcoPath(host.Settings.Current.AppIcon);
        if (File.Exists(icon))
        {
            AppWindow.SetIcon(icon);
        }

        var appName = Typo.Caps(Strings.Get(R.AppTitle), 16, Palette.Ink);
        appName.FontFamily = Typo.CondensedBold;
        var titleBar = Ui.Ui.Columns(
            (Ui.Ui.Px(20), null),
            (Ui.Ui.Auto, Ui.Ui.HStack(10, Typo.Icon(Glyphs.Edit, 14, Palette.Accent), appName)),
            (Ui.Ui.Star, null),
            (Ui.Ui.Px(150), null)); // caption buttons
        titleBar.Background = Palette.Transparent;

        _problem = Typo.Body(string.Empty, 12.5, new SolidColorBrush(Colors.IndianRed));
        _problem.VerticalAlignment = VerticalAlignment.Center;
        _problem.TextWrapping = TextWrapping.Wrap;
        _save = Ui.Ui.TextButton(Strings.Get(R.Common_Save));
        _save.Click += async (_, _) => await SaveAsync();
        var cancel = Ui.Ui.TextButton(Strings.Get(R.Common_Cancel), Close);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetAutomationId(_name, AutomationIds.TemplateName);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetAutomationId(_save, AutomationIds.TemplateSave);
        _name.TextChanged += (_, _) => CheckName();

        var heading = Ui.Ui.Columns(
            (Ui.Ui.Auto, Typo.Body("#" + tag, 13.5, Palette.InkSecondary)),
            (Ui.Ui.Auto, _name),
            (Ui.Ui.Star, _problem),
            (Ui.Ui.Auto, _save),
            (Ui.Ui.Auto, cancel));
        heading.ColumnSpacing = 10;
        ((FrameworkElement)heading.Children[0]).VerticalAlignment = VerticalAlignment.Center;

        var main = Ui.Ui.Rows(
            (Ui.Ui.Auto, heading),
            (Ui.Ui.Star, _editor),
            (Ui.Ui.Auto, BuildVariables()));
        main.Padding = new Thickness(24, 4, 24, 14);
        main.RowSpacing = 10;

        _root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(48) });
        _root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        _root.Background = Palette.WindowTint;
        Grid.SetRow(titleBar, 0);
        Grid.SetRow(main, 1);
        _root.Children.Add(titleBar);
        _root.Children.Add(main);
        _root.RequestedTheme = theme;
        Content = _root;
        SetTitleBar(titleBar);

        EditorSetup.ConfigureTexts(_editor, AutomationIds.TemplateEditor);
        _editor.PlaceholderText = string.Empty;
        _editor.AlignLeft = true;
        _editor.ImagePasteHandler = null;
        _editor.IsSpellCheckEnabled = host.Settings.Current.SpellCheckEnabled;
        EditorSetup.ApplyTheme(_editor, host);
        var tb = AppWindow.TitleBar;
        tb.ButtonBackgroundColor = Colors.Transparent;
        tb.ButtonInactiveBackgroundColor = Colors.Transparent;
        tb.ButtonForegroundColor = Palette.Ink.Color;
        tb.ButtonHoverBackgroundColor = Palette.SubtleFill.Color;
        tb.ButtonHoverForegroundColor = Palette.Ink.Color;
        tb.ButtonInactiveForegroundColor = Palette.InkTertiary.Color;

        var area = DisplayArea.GetFromWindowId(owner, DisplayAreaFallback.Primary).WorkArea;
        var width = Math.Min(900, area.Width);
        var height = Math.Min(820, area.Height);
        AppWindow.MoveAndResize(new RectInt32(area.X + (area.Width - width) / 2, area.Y + (area.Height - height) / 2, width, height));
        _ = LoadAsync();
    }

    private async Task LoadAsync()
    {
        _existing = await _model.ListAsync(_tag);
        var text = await _model.ReadAsync(_tag, _original);
        _name.Text = _original ?? TagTemplatesModel.SuggestName(_existing);
        UpdateTitle();
        _editor.Load(text, caretToEnd: false, readOnly: false);
        if (_original is null)
        {
            _name.Focus(FocusState.Programmatic);
            _name.SelectAll();
        }
        else
        {
            _editor.FocusEditor();
        }
    }

    private void UpdateTitle() => Title = Strings.Format(R.Template_EditorTitle, _name.Text, _tag) + " – " + Strings.Get(R.AppTitle);

    private bool CheckName()
    {
        var problem = TagTemplatesModel.CheckName(_tag, _name.Text, _original, _existing, out _);
        _problem.Text = problem ?? string.Empty;
        _save.IsEnabled = problem is null;
        UpdateTitle();
        return problem is null;
    }

    private async Task SaveAsync()
    {
        if (!CheckName())
        {
            return;
        }

        _save.IsEnabled = false;
        var (name, text) = (_name.Text, _editor.Text); // read on the UI thread; the files are written off it
        if (await _model.SaveAsync(_tag, _original, name, text) is { } problem)
        {
            _problem.Text = problem;
            _save.IsEnabled = true;
            return;
        }

        _saved();
        Close();
    }

    /// <summary>The variables by kind; a click inserts one at the caret (over the selection) and the editor keeps the focus.</summary>
    private StackPanel BuildVariables()
    {
        var panel = new StackPanel { Spacing = 6 };
        panel.Children.Add(Typo.Caps(Strings.Get(R.Template_Variables)));
        foreach (var group in _model.Chips(_tag))
        {
            // WinUI has no wrapping panel for items of different widths: the chips go into rows of about a line's length.
            var rows = new StackPanel { Spacing = 4 };
            StackPanel? row = null;
            var length = 0;
            foreach (var chip in group.Chips)
            {
                var insert = chip.Insert;
                if (row is null || length + insert.Length > 84)
                {
                    row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
                    rows.Children.Add(row);
                    length = 0;
                }

                length += insert.Length + 2;
                var button = Ui.Ui.TextButton(insert, () =>
                {
                    var (start, selected) = _editor.SelectedRange;
                    _editor.ApplyEdit(new TextEdit(start, selected, insert, start + insert.Length, 0));
                    _editor.FocusEditor();
                });
                button.FontFamily = new FontFamily("Cascadia Mono, Consolas");
                button.FontSize = 12;
                button.Padding = new Thickness(6, 2, 6, 2);
                ToolTipService.SetToolTip(button, chip.Sample);
                row.Children.Add(button);
            }

            var title = Typo.Body(group.Title, 12.5, Palette.InkSecondary);
            title.Width = 190;
            title.TextWrapping = TextWrapping.Wrap;
            title.Margin = new Thickness(0, 4, 0, 0);
            panel.Children.Add(Ui.Ui.Columns((Ui.Ui.Auto, title), (Ui.Ui.Star, rows)));
        }

        var hint = Typo.Body(Strings.Get(R.Template_VariablesHint), 12, Palette.InkTertiary);
        hint.TextWrapping = TextWrapping.Wrap;
        panel.Children.Add(hint);
        return panel;
    }
}
