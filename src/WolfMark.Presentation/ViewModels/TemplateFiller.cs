using System.Globalization;
using WolfMark.Core.Notes;

namespace WolfMark.App.ViewModels;

/// <summary>
/// Fills a template of a tag in for a note (M9-05, ADR 0024): reads the template and – only when it asks for them –
/// the older notes of the tag from the index and their texts from disk. Never on the UI thread.
/// </summary>
internal static class TemplateFiller
{
    /// <summary>The language of the names of days and months: the language of the UI.</summary>
    public static TemplateLanguage Language =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "sk" ? TemplateLanguage.Slovak : TemplateLanguage.English;

    /// <summary>Null when the template is not there (deleted meanwhile, not downloaded).</summary>
    /// <param name="createdAt">When the note was started: its day, and the notes of the tag older than it are "previous".</param>
    public static Task<ExpandedTemplate?> FillAsync(AppHost host, string tag, string name, DateTime createdAt, CancellationToken ct)
    {
        var language = Language; // the caller's culture, not a pool thread's
        return Task.Run<ExpandedTemplate?>(
            async () =>
            {
                if (await host.Templates.ReadAsync(tag, name, ct).ConfigureAwait(false) is not { } template)
                {
                    return null;
                }

                var context = new TemplateContext(DateOnly.FromDateTime(createdAt), TimeOnly.FromDateTime(createdAt), tag, language);
                var needs = NoteTemplate.Needs(template);
                if (needs != TemplateNeeds.None)
                {
                    context = await WithOlderNotesAsync(host, context, tag, createdAt, needs, ct).ConfigureAwait(false);
                }

                return NoteTemplate.Expand(template, context);
            },
            ct);
    }

    private static async Task<TemplateContext> WithOlderNotesAsync(AppHost host, TemplateContext context, string tag, DateTime createdAt, TemplateNeeds needs, CancellationToken ct)
    {
        try
        {
            // Right after the start the index may still be opening; a note must not wait for it for long.
            await host.DatabaseReady.WaitAsync(TimeSpan.FromSeconds(5), ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return context; // no index (yet): the note starts without what other notes would give it
        }

        var limit = needs.HasFlag(TemplateNeeds.Number) ? NoteTemplate.MaxOlderNotes : 1;
        var older = await host.History.GetOlderByTagAsync(tag, createdAt, limit, ct).ConfigureAwait(false);
        if (older.Count == 0)
        {
            return context;
        }

        var texts = new List<string>(older.Count);
        foreach (var note in older)
        {
            if (texts.Count > 0 && !needs.HasFlag(TemplateNeeds.Number))
            {
                break;
            }

            try
            {
                texts.Add(NotePath.TryParse(note.RelativePath, out var path) ? await host.Engine.ReadAsync(path, ct).ConfigureAwait(false) : string.Empty);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                texts.Add(string.Empty); // deleted or locked meanwhile: it just gives nothing
            }
        }

        var previous = older[0].RelativePath;
        if (previous.EndsWith(NoteName.Extension, StringComparison.OrdinalIgnoreCase))
        {
            previous = previous[..^NoteName.Extension.Length];
        }

        return context with { Previous = previous, OpenTasks = texts[0], OlderNotes = needs.HasFlag(TemplateNeeds.Number) ? texts : null };
    }
}
