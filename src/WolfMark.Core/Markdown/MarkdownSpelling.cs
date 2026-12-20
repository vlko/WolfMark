namespace WolfMark.Core.Markdown;

/// <summary>What of a line the spell checker sees: the prose, with code, links, tags and markers blanked out.</summary>
public static class MarkdownSpelling
{
    /// <summary>
    /// The line with every non-prose character replaced by a space, so columns stay source columns and the checker
    /// never reports `code`, URLs, #tags, "**" or the variables of a template (<c>{{date:d MMMM}}</c>,
    /// <c>{{open.tasks}}</c>). Equal lines give equal strings – a cache key for the results.
    /// </summary>
    public static string ProseOnly(string line, IReadOnlyList<MarkdownToken> tokens)
    {
        var any = line.Contains("{{", StringComparison.Ordinal);
        foreach (var t in tokens)
        {
            any |= !IsProse(t.Kind) && t.Length > 0;
        }

        if (!any)
        {
            return line;
        }

        return string.Create(line.Length, (line, tokens), static (span, state) =>
        {
            state.line.CopyTo(span);
            foreach (var t in state.tokens)
            {
                if (!IsProse(t.Kind))
                {
                    var start = Math.Clamp(t.Start, 0, span.Length);
                    span[start..Math.Clamp(t.End, start, span.Length)].Fill(' ');
                }
            }

            BlankVariables(span);
        });
    }

    /// <summary>
    /// <c>{{…}}</c> with no brace inside is a variable of a note template (<c>NoteTemplate</c>), known or not: its
    /// name, shift and date format are no words of any language.
    /// </summary>
    private static void BlankVariables(Span<char> line)
    {
        var from = 0;
        while (from < line.Length && line[from..].IndexOf("{{") is var open and >= 0)
        {
            open += from;
            var inside = line[(open + 2)..];
            var end = inside.IndexOfAny('{', '}');
            if (end >= 0 && inside[end] == '}' && end + 1 < inside.Length && inside[end + 1] == '}')
            {
                line.Slice(open, end + 4).Fill(' ');
                from = open + end + 4;
            }
            else
            {
                from = open + 2; // not closed, or another brace first: left as it is
            }
        }
    }

    private static bool IsProse(MarkdownTokenKind kind) => kind is not (
        MarkdownTokenKind.Syntax or MarkdownTokenKind.InlineCode or MarkdownTokenKind.CodeBlock or MarkdownTokenKind.CodeFence
        or MarkdownTokenKind.FrontMatter or MarkdownTokenKind.LinkUrl or MarkdownTokenKind.AutoLink or MarkdownTokenKind.WikiLink
        or MarkdownTokenKind.Image or MarkdownTokenKind.Hashtag or MarkdownTokenKind.ListMarker or MarkdownTokenKind.TaskOpen
        or MarkdownTokenKind.TaskDone or MarkdownTokenKind.HorizontalRule);
}
