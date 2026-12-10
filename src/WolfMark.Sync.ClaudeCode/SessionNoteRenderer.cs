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
    /// <param name="compactions">The summary of a compaction under the prompt it happened at (M13-04).</param>
    /// <param name="answers">Claude's final answer under each finished turn (M13-03).</param>
    /// <param name="zone">The zone the prompts' local times are in – the end of a turn is shown in it too.</param>
    public static string Render(string sessionId, IReadOnlyList<(DateTime LocalTime, ClaudePrompt Prompt)> prompts, TimeZoneInfo? zone = null, TurnLabels? labels = null, IReadOnlyList<TranscriptProblem>? problems = null, string? version = null, bool answers = true, bool compactions = true)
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
                sb.Append("> ").Append(TurnLine(time, turn, zone, labels));
                if (turn.Outcome == TurnOutcome.Open)
                {
                    sb.Append('\n'); // no trace while the turn is open: the note would be rewritten with every tool call
                }
                else
                {
                    // One quote for the turn: the line of the time with the counts, the names under it and – after
                    // an empty quote line – the answer. The editor folds it to its first lines (ADR 0019).
                    sb.Append(ActivitySummary(turn.Activity, labels)).Append('\n');
                    AppendActivity(sb, turn.Activity, labels);
                    if (answers && !string.IsNullOrWhiteSpace(turn.Answer))
                    {
                        sb.Append(">\n");
                        AppendQuoted(sb, turn.Answer);
                    }
                }
            }

            if (compactions && prompt.Compaction is { } compaction)
            {
                // A quote of its own: "context compacted (by hand)" and, after an empty quote line, the whole summary.
                sb.Append('\n');
                sb.Append("> ").Append(OneLine(labels.Compacted)).Append(" (").Append(OneLine(compaction.Manual ? labels.CompactManual : labels.CompactAuto)).Append(")\n");
                if (!string.IsNullOrWhiteSpace(compaction.Summary))
                {
                    sb.Append(">\n");
                    AppendQuoted(sb, compaction.Summary);
                }
            }
        }

        return sb.ToString();
    }

    private const int MaxFiles = 6;
    private const int MaxCommands = 4;
    private const int MaxCommits = 3;
    private const int MaxAgents = 3;

    /// <summary>
    /// The counts of the trace for the turn's first line: " · files 2 · commands 12 · tests 2 · commit 1" (M13-02).
    /// The label before the number: the same form of the word for every count, in every language.
    /// </summary>
    internal static string ActivitySummary(TurnActivity? activity, TurnLabels labels)
    {
        if (activity is null)
        {
            return string.Empty;
        }

        var sb = new StringBuilder();
        void Count(string label, int count)
        {
            if (count > 0)
            {
                sb.Append(" · ").Append(OneLine(label)).Append(' ').Append(count.ToString(CultureInfo.InvariantCulture));
            }
        }

        Count(labels.Files, activity.Files.Count);
        Count(labels.Commands, activity.CommandCount);
        Count(labels.Tests, activity.TestRuns);
        Count(labels.Commit, activity.Commits.Count);
        Count(labels.Agents, activity.Agents.Count);
        Count(labels.Web, activity.Web);
        return sb.ToString();
    }

    /// <summary>
    /// The names behind the counts, as a short list under the turn's line: files, commands (by their description),
    /// commit messages, subagents – up to a few of each and the number of the rest. What is only a count (test
    /// runs, the web) is in the first line alone.
    /// </summary>
    private static void AppendActivity(StringBuilder sb, TurnActivity? activity, TurnLabels labels)
    {
        if (activity is null)
        {
            return;
        }

        if (activity.Files.Count > 0)
        {
            Item(sb, labels.Files, activity.Files.Count, activity.Files.Select(f => "`" + f + "`"), MaxFiles, ", ");
        }

        if (activity.CommandCount > 0)
        {
            Item(sb, labels.Commands, activity.CommandCount, activity.Commands.Select(Plain), MaxCommands, " · ");
        }

        foreach (var commit in activity.Commits.Take(MaxCommits))
        {
            sb.Append("> - ").Append(OneLine(labels.Commit)).Append(": ").Append(Plain(commit)).Append('\n');
        }

        if (activity.Commits.Count > MaxCommits)
        {
            sb.Append("> - ").Append(OneLine(labels.Commit)).Append(": +").Append((activity.Commits.Count - MaxCommits).ToString(CultureInfo.InvariantCulture)).Append('\n');
        }

        if (activity.Agents.Count > 0)
        {
            Item(sb, labels.Agents, activity.Agents.Count, activity.Agents.Select(Plain), MaxAgents, " · ");
        }
    }

    private static void Item(StringBuilder sb, string label, int count, IEnumerable<string> names, int max, string separator)
    {
        var shown = names.Take(max).ToList();
        sb.Append("> - ").Append(OneLine(label)).Append(": ").AppendJoin(separator, shown);
        if (count > shown.Count)
        {
            sb.Append(separator == ", " ? ", " : " ").Append('+').Append((count - shown.Count).ToString(CultureInfo.InvariantCulture));
        }

        sb.Append('\n');
    }

    /// <summary>
    /// A description or a commit message inside a list item: one line, and no pipe – a quote line with pipes could be
    /// taken for a table row.
    /// </summary>
    private static string Plain(string text) => OneLine(text).Replace('|', '/');

    /// <summary>
    /// A text of several lines as lines of a quote – Claude's final answer (M13-03), a compaction's summary (M13-04):
    /// whole; the editor folds a long quote to its first lines (ADR 0019).
    /// </summary>
    private static void AppendQuoted(StringBuilder sb, string text)
    {
        foreach (var line in text.ReplaceLineEndings("\n").Trim().Split('\n'))
        {
            var content = line.TrimEnd();
            sb.Append(content.Length == 0 ? ">" : "> ").Append(content).Append('\n');
        }
    }

    internal static string FormatWarning(TurnLabels labels, IReadOnlyList<TranscriptProblem> problems, string? version)
    {
        var what = string.Join(", ", problems.Select(p => p switch
        {
            TranscriptProblem.UnreadableRecords => labels.UnreadableRecords,
            TranscriptProblem.NoPrompts => labels.NoPrompts,
            TranscriptProblem.NoContent => labels.NoContent,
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
