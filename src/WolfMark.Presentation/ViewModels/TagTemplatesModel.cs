using System.Globalization;
using WolfMark.App.Infrastructure;
using WolfMark.Core.Notes;
using WolfMark.Storage.Tags;

namespace WolfMark.App.ViewModels;

/// <summary>A variable offered under the template editor: what a click inserts, and what it gives today.</summary>
internal sealed record TemplateChip(string Insert, string Sample);

/// <summary>The variables of one kind, with the title of the group.</summary>
internal sealed record TemplateChipGroup(string Title, IReadOnlyList<TemplateChip> Chips);

/// <summary>
/// Settings → Tags → Templates (M9-05, ADR 0024), shared by both apps: the templates of a tag – listing, the name
/// checks, saving (with a rename), deleting to the trash – and the variables the editor offers. The views lay it
/// out; file work runs off the UI thread.
/// </summary>
internal sealed class TagTemplatesModel(AppHost host)
{
    /// <summary>How many templates each tag has; tags without any are not in it.</summary>
    public async Task<IReadOnlyDictionary<string, int>> CountsAsync()
    {
        try
        {
            return await host.Templates.CountsAsync(host.ShutdownToken);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            return new Dictionary<string, int>();
        }
    }

    /// <summary>The label of the tag's templates button: "Templates" or "Templates (2)".</summary>
    public static string ButtonText(int count) =>
        count == 0 ? Strings.Get(R.Settings_TagsTemplates) : Strings.Format(R.Settings_TagsTemplatesCount, count);

    public async Task<IReadOnlyList<string>> ListAsync(string tag)
    {
        try
        {
            return await host.Templates.ListAsync(tag, host.ShutdownToken);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            return [];
        }
    }

    /// <summary>The text of a template; empty for one that is not there (a new one).</summary>
    public async Task<string> ReadAsync(string tag, string? name) =>
        name is null ? string.Empty : await host.Templates.ReadAsync(tag, name, host.ShutdownToken) ?? string.Empty;

    /// <summary>A name for a new template that the tag does not have yet: "Template", "Template 2", …</summary>
    public static string SuggestName(IReadOnlyList<string> existing)
    {
        var name = Strings.Get(R.Template_DefaultName);
        for (var n = 2; existing.Contains(name, StringComparer.OrdinalIgnoreCase); n++)
        {
            name = Strings.Get(R.Template_DefaultName) + " " + n.ToString(CultureInfo.InvariantCulture);
        }

        return name;
    }

    /// <summary>
    /// What is wrong with the name typed for a template, to show under the field; null when it can be saved under
    /// <paramref name="clean"/>.
    /// </summary>
    /// <param name="original">The name the template has now (null for a new one) – keeping it is no clash.</param>
    public static string? CheckName(string tag, string input, string? original, IReadOnlyList<string> existing, out string clean)
    {
        clean = string.Empty;
        if (string.IsNullOrWhiteSpace(input))
        {
            return Strings.Get(R.Template_NameEmpty);
        }

        if (TemplateStore.CleanName(input) is not { } name)
        {
            return Strings.Get(R.Template_NameInvalid);
        }

        clean = name;
        var taken = existing.Any(e => string.Equals(e, name, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(e, original, StringComparison.OrdinalIgnoreCase));
        return taken ? Strings.Format(R.Template_NameExists, tag, name) : null;
    }

    /// <summary>
    /// Saves the template under the typed name (renaming it when the name changed); the message to show when it
    /// could not be done, null when it is saved.
    /// </summary>
    public async Task<string?> SaveAsync(string tag, string? original, string nameInput, string text)
    {
        var existing = await ListAsync(tag);
        if (CheckName(tag, nameInput, original, existing, out var name) is { } problem)
        {
            return problem;
        }

        try
        {
            if (original is not null && original != name && !await host.Templates.RenameAsync(tag, original, name, CancellationToken.None)
                && existing.Contains(original, StringComparer.OrdinalIgnoreCase))
            {
                return Strings.Format(R.Template_NameExists, tag, name);
            }

            await host.Templates.SaveAsync(tag, name, text.Replace("\r\n", "\n", StringComparison.Ordinal), CancellationToken.None);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return Strings.Format(R.Template_SaveFailed, ex.Message);
        }
    }

    /// <summary>Moves the template to the trash; the message to show.</summary>
    public async Task<string> DeleteAsync(string tag, string name)
    {
        try
        {
            await host.Templates.DeleteAsync(tag, name, CancellationToken.None);
            return Strings.Format(R.Template_Deleted, name);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Strings.Format(R.Template_SaveFailed, ex.Message);
        }
    }

    /// <summary>The variables under the editor, by kind, each with what it gives right now for a note of <paramref name="tag"/>.</summary>
    public IReadOnlyList<TemplateChipGroup> Chips(string tag)
    {
        var now = host.Time.GetLocalNow().DateTime;
        var context = new TemplateContext(DateOnly.FromDateTime(now), TimeOnly.FromDateTime(now), tag, TemplateFiller.Language);
        var groups = new List<TemplateChipGroup>();
        foreach (var group in NoteTemplate.Variables.GroupBy(v => v.Group))
        {
            var chips = group.Select(v =>
            {
                var insert = "{{" + v.Name + "}}";
                var sample = v.Name switch
                {
                    "previous" => Strings.Get(R.Template_Sample_previous),
                    "number" => Strings.Get(R.Template_Sample_number),
                    "open.tasks" => Strings.Get(R.Template_Sample_openTasks),
                    "cursor" => Strings.Get(R.Template_Sample_cursor),
                    _ => NoteTemplate.Expand(insert, context).Text,
                };
                return new TemplateChip(insert, sample);
            }).ToList();
            groups.Add(new TemplateChipGroup(Strings.Get("Template_Group_" + group.Key), chips));
        }

        return groups;
    }
}
