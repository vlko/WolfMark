using System.Text.RegularExpressions;

namespace WolfMark.Sync.ClaudeCode;

/// <summary>
/// The summary of a compaction as a note keeps it (M13-04): what Claude Code wrote about the session, without the
/// frame around it that is meant for the model – the opening sentence, injected reminders, the label, and the
/// closing instructions with the path of the transcript. The frame changes between versions: what is not known is
/// left as it is, so a summary in another form comes through whole.
/// </summary>
internal static partial class CompactSummaryText
{
    private const string Opening = "This session is being continued from a previous conversation";

    /// <summary>The first lines of the instructions after the summary; everything from the earliest of them goes.</summary>
    private static readonly string[] Closings =
    [
        "If you need specific details from before compaction",
        "Continue the conversation from where it left off",
        "Please continue the conversation from where we left",
        "The messages after this summary are",
    ];

    public static string Clean(string text)
    {
        text = text.ReplaceLineEndings("\n").Trim();
        var end = text.Length;
        foreach (var closing in Closings)
        {
            var at = text.IndexOf(closing, StringComparison.Ordinal);
            if (at >= 0 && at < end && (at == 0 || text[at - 1] == '\n'))
            {
                end = at;
            }
        }

        text = text[..end].TrimEnd();
        if (text.StartsWith(Opening, StringComparison.Ordinal))
        {
            var paragraph = text.IndexOf("\n\n", StringComparison.Ordinal);
            text = paragraph < 0 ? string.Empty : text[(paragraph + 2)..];
        }

        text = ReminderRegex().Replace(text, string.Empty).Trim();
        if (text.StartsWith("Summary:", StringComparison.Ordinal))
        {
            text = text["Summary:".Length..].TrimStart();
        }

        return text;
    }

    [GeneratedRegex(@"<system-reminder>.*?</system-reminder>\s*", RegexOptions.Singleline)]
    private static partial Regex ReminderRegex();
}
