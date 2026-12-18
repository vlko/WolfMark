using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using WolfMark.App;
using WolfMark.App.Infrastructure;
using WolfMark.App.ViewModels;
using WolfMark.Core.Markdown;
using WolfMark.Desktop.Editor;
using WolfMark.Desktop.Theming;

namespace WolfMark.Desktop.Views;

/// <summary>
/// A template of a tag in its own window (M9-05, ADR 0024; opened from Settings → Tags), as
/// src/WolfMark.App/Views/TemplateEditorWindow.cs: its name, the Markdown editor, Save and Cancel, and below it the
/// variables – a click puts one in at the caret, its tooltip shows what it gives today. Names, saving and the
/// variables are <see cref="TagTemplatesModel"/>'s.
/// </summary>
internal sealed class TemplateEditorWindow : Window
{
    private readonly TagTemplatesModel _model;
    private readonly string _tag;
    private readonly string? _original;
    private readonly Action _saved;
    private readonly MarkdownTextEditor _editor = new();
    private readonly TextBox _name = new() { PlaceholderText = Strings.Get(R.Template_NamePlaceholder), MinWidth = 280 };
    private readonly TextBlock _problem = new() { Foreground = Brushes.IndianRed, FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
    private readonly Button _save = Ui.FlatButton(Strings.Get(R.Common_Save));
    private IReadOnlyList<string> _existing = [];

    /// <param name="name">The template to edit; null for a new one.</param>
    /// <param name="saved">Called after a save – the list in Settings shows the new state.</param>
    public TemplateEditorWindow(AppHost host, Window owner, string tag, string? name, Action saved)
    {
        _model = new TagTemplatesModel(host);
        _tag = tag;
        _original = name;
        _saved = saved;
        Background = Palette.WindowTint;
        Ui.OnPaletteChangedUntilClosed(this, () => Background = Palette.WindowTint);
        Icon = owner.Icon;
        Width = 900;
        Height = 780;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var cancel = Ui.FlatButton(Strings.Get(R.Common_Cancel), Palette.Transparent);
        cancel.Click += (_, _) => Close();
        _save.Click += async (_, _) => await SaveAsync();
        _name.TextChanged += (_, _) => CheckName();
        Avalonia.Automation.AutomationProperties.SetAutomationId(_name, AutomationIds.TemplateName);
        Avalonia.Automation.AutomationProperties.SetAutomationId(_save, AutomationIds.TemplateSave);

        var tagLabel = new TextBlock { Text = "#" + tag, Foreground = Palette.InkSecondary, FontSize = 13.5, VerticalAlignment = VerticalAlignment.Center };
        var heading = Ui.Columns((Ui.Auto, tagLabel), (Ui.Auto, _name), (Ui.Star, _problem), (Ui.Auto, _save), (Ui.Auto, cancel));
        heading.ColumnSpacing = 10;

        var variables = BuildVariables();
        var main = new Grid { RowDefinitions = new RowDefinitions("Auto,*,Auto"), Margin = new Thickness(24, 16, 24, 14), RowSpacing = 10 };
        Grid.SetRow(_editor, 1);
        Grid.SetRow(variables, 2);
        main.Children.Add(heading);
        main.Children.Add(_editor);
        main.Children.Add(variables);
        Content = main;

        _editor.SetAutomation(AutomationIds.TemplateEditor, Strings.Get(R.Editor_AutomationName));
        _editor.ImagePasteHandler = null;
        MainWindow.ApplyEditorTheme(_editor, host);
        Ui.OnPaletteChangedUntilClosed(this, () => MainWindow.ApplyEditorTheme(_editor, host));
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
            _name.Focus();
            _name.SelectAll();
        }
        else
        {
            _editor.FocusEditor();
        }
    }

    private void UpdateTitle() => Title = Strings.Format(R.Template_EditorTitle, _name.Text ?? string.Empty, _tag) + " – " + Strings.Get(R.AppTitle);

    private bool CheckName()
    {
        var problem = TagTemplatesModel.CheckName(_tag, _name.Text ?? string.Empty, _original, _existing, out _);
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
        if (await _model.SaveAsync(_tag, _original, _name.Text ?? string.Empty, _editor.Text) is { } problem)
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
        var mono = FontFamily.Parse("Cascadia Mono, Menlo, DejaVu Sans Mono, monospace");
        foreach (var group in _model.Chips(_tag))
        {
            var row = new WrapPanel(); // many date variables: they wrap, nothing hides behind a scroll bar
            foreach (var chip in group.Chips)
            {
                var insert = chip.Insert;
                var button = Ui.FlatButton(insert);
                button.FontFamily = mono;
                button.FontSize = 12;
                button.Padding = new Thickness(6, 2, 6, 2);
                button.Margin = new Thickness(0, 0, 4, 4);
                ToolTip.SetTip(button, chip.Sample);
                button.Click += (_, _) =>
                {
                    var (start, length) = _editor.SelectedRange;
                    _editor.ApplyEdit(new TextEdit(start, length, insert, start + insert.Length, 0));
                    _editor.FocusEditor();
                };
                row.Children.Add(button);
            }

            var title = new TextBlock { Text = group.Title, Width = 190, FontSize = 12.5, Foreground = Palette.InkSecondary, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) };
            panel.Children.Add(Ui.Columns((Ui.Auto, title), (Ui.Star, row)));
        }

        panel.Children.Add(new TextBlock { Text = Strings.Get(R.Template_VariablesHint), FontSize = 12, Foreground = Palette.InkTertiary, TextWrapping = TextWrapping.Wrap });
        return panel;
    }
}
