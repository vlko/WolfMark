using System.Globalization;
using System.Text;

namespace WolfMark.Sync.ClaudeCode;

/// <summary>
/// Renders one note per session and local day (SPEC §4.7, M7-03). Deterministic output, so re-running
/// the sync over the same transcript produces the same file (idempotency without extra state).
/// </summary>
public static class SessionNoteRenderer
{
    /// <summary>A front matter value stays on its line: a line break in it could end the block or add keys of its own.</summary>
    private static string OneLine(string value) => value.ReplaceLineEndings(" ").Trim();

    /// <param name="problems">What the parser did not find in the transcript (M13-07) – written under the header, so the reader knows the note may be incomplete.</param>
    /// <param name="zone">The zone the prompts' local times are in – the end of a turn is shown in it too.</param>
    public static string Render(string sessionId, IReadOnlyList<(DateTime LocalTime, ClaudePrompt Prompt)> prompts, TimeZoneInfo? zone = null, TurnLabels? labels = null, IReadOnlyList<TranscriptProblem>? problems = null, string? version = null)
    {
        zone ??= TimeZoneInfo.Utc;
        labels ??= TurnLabels.Default;
        var first = prompts[0].Prompt;
        var cwd = prompts.Select(p => p.Prompt.Cwd).FirstOrDefault(c => !string.IsNullOrEmpty(c));
        var branch = prompts.Select(p => p.Prompt.GitBranch).LastOrDefault(b => !string.IsNullOrEmpty(b));
        var project = ProjectName(cwd);

        var sb = new StringBuilder();
        sb.Append("---\n");
        sb.Append("source: claudecode\n");
        sb.Append("session: ").Append(OneLine(sessionId)).Append('\n');
        if (cwd is not null)
        {
            sb.Append("project: \"").Append(cwd.Replace("\"", "\\\"")).Append("\"\n");
        }

        if (branch is not null)
        {
            sb.Append("branch: ").Append(OneLine(branch)).Append('\n');
        }

        sb.Append("---\n");
        sb.Append("# ").Append(project ?? "Claude Code").Append('\n');
        sb.Append('\n');
        sb.Append("> Claude Code · ").Append(cwd ?? "?");
        if (branch is not null)
        {
            sb.Append(" · `").Append(branch).Append('`');
        }

        sb.Append(" · ").Append(first.SessionId.Length > 8 ? first.SessionId[..8] : first.SessionId).Append('\n');

        if (problems is { Count: > 0 })
        {
            sb.Append('\n');
            sb.Append("> ⚠ ").Append(FormatWarning(labels, problems, version)).Append('\n');
        }

        foreach (var (time, prompt) in prompts)
        {
            sb.Append('\n');
            sb.Append("### ").Append(time.ToString("HH:mm", CultureInfo.InvariantCulture)).Append('\n');
            sb.Append('\n');
            sb.Append(prompt.Text.Replace("\r\n", "\n").TrimEnd()).Append('\n');
            if (prompt.Turn is { } turn)
            {
                sb.Append('\n');
                sb.Append("> ").Append(TurnLine(time, turn, zone, labels)).Append('\n');
            }
        }

        return sb.ToString();
    }

    internal static string FormatWarning(TurnLabels labels, IReadOnlyList<TranscriptProblem> problems, string? version)
    {
        var what = string.Join(", ", problems.Select(p => p switch
        {
            TranscriptProblem.UnreadableRecords => labels.UnreadableRecords,
            TranscriptProblem.NoPrompts => labels.NoPrompts,
            _ => labels.NoTurnEnd,
        }));

        // Not string.Format: the text comes from resources and a stray brace in it must not throw.
        return OneLine(labels.FormatWarning.Replace("{0}", string.IsNullOrWhiteSpace(version) ? "?" : version, StringComparison.Ordinal).Replace("{1}", what, StringComparison.Ordinal));
    }

    /// <summary>
    /// "14:03 – 14:41 · 38 min", with a word after it when the turn was interrupted or never finished (M13-01).
    /// A turn that is still open has no end yet: the line stays the same while Claude works, so the note is not
    /// rewritten with every import in between.
    /// </summary>
    internal static string TurnLine(DateTime start, TurnTrace turn, TimeZoneInfo zone, TurnLabels labels)
    {
        var from = start.ToString("HH:mm", CultureInfo.InvariantCulture);
        if (turn.Outcome == TurnOutcome.Open)
        {
            return from + " – … · " + OneLine(labels.Unfinished);
        }

        var to = TimeZoneInfo.ConvertTime(turn.End, zone).ToString("HH:mm", CultureInfo.InvariantCulture);
        var line = from + " – " + to + " · " + FormatDuration(turn.Worked);
        return turn.Outcome switch
        {
            TurnOutcome.Interrupted => line + " · " + OneLine(labels.Interrupted),
            TurnOutcome.Unfinished => line + " · " + OneLine(labels.Unfinished),
            _ => line,
        };
    }

    /// <summary>"12 s", "38 min", "2 h 5 min" – units that read the same in every language of the app.</summary>
    internal static string FormatDuration(TimeSpan duration)
    {
        var seconds = (long)Math.Round(Math.Max(0, duration.TotalSeconds), MidpointRounding.AwayFromZero);
        if (seconds < 60)
        {
            return seconds.ToString(CultureInfo.InvariantCulture) + " s";
        }

        var minutes = (seconds + 30) / 60;
        if (minutes < 60)
        {
            return minutes.ToString(CultureInfo.InvariantCulture) + " min";
        }

        var hours = (minutes / 60).ToString(CultureInfo.InvariantCulture) + " h";
        return minutes % 60 == 0 ? hours : hours + " " + (minutes % 60).ToString(CultureInfo.InvariantCulture) + " min";
    }

    public static string? ProjectName(string? cwd)
    {
        if (string.IsNullOrWhiteSpace(cwd))
        {
            return null;
        }

        var trimmed = cwd.TrimEnd('/', '\\');
        var idx = trimmed.LastIndexOfAny(['/', '\\']);
        return idx >= 0 ? trimmed[(idx + 1)..] : trimmed;
    }
}
