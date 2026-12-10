namespace WolfMark.Sync.ClaudeCode;

/// <summary>How the work Claude did after a prompt ended (M13-01).</summary>
public enum TurnOutcome
{
    /// <summary>Claude finished its answer.</summary>
    Completed,

    /// <summary>The human stopped it.</summary>
    Interrupted,

    /// <summary>The next prompt was typed while Claude worked; the work goes on under that prompt.</summary>
    Continued,

    /// <summary>Another prompt follows, but this turn never finished (the session died or was closed).</summary>
    Unfinished,

    /// <summary>The transcript ends inside the turn: Claude is still working, or the session was abandoned.</summary>
    Open,
}

/// <summary>
/// What happened after a prompt, read from the records between it and the next prompt.
/// <paramref name="Worked"/> is Claude Code's own <c>turn_duration</c> where the transcript has one – it leaves out
/// the time spent waiting for the human (a permission or a question) – and the plain span otherwise.
/// </summary>
public sealed record TurnTrace(DateTimeOffset End, TimeSpan Worked, TurnOutcome Outcome)
{
    /// <summary>What the tool calls of the turn tell (M13-02); null when it called none that leave a trace.</summary>
    public TurnActivity? Activity { get; init; }

    /// <summary>The text Claude ended a completed turn with (M13-03).</summary>
    public string? Answer { get; init; }
}

/// <summary>
/// The words the import writes into the notes. They are part of the note's text, so they come from the app's
/// language; a change of them makes the import write the notes again.
/// </summary>
public sealed record TurnLabels(string Interrupted, string Unfinished)
{
    public static TurnLabels Default { get; } = new("interrupted", "unfinished");

    /// <summary>The warning of a transcript the parser does not understand: {0} Claude Code version, {1} what is missing.</summary>
    public string FormatWarning { get; init; } = "The import does not understand this transcript (Claude Code {0}): {1}. Something may be missing here – WolfMark needs an update.";

    public string UnreadableRecords { get; init; } = "records without a time";

    public string NoPrompts { get; init; } = "no prompts found";

    public string NoTurnEnd { get; init; } = "no end of a turn found";

    public string NoContent { get; init; } = "answers without readable content";

    public string Files { get; init; } = "files";

    public string Commands { get; init; } = "commands";

    public string Tests { get; init; } = "tests";

    public string Commit { get; init; } = "commit";

    public string Agents { get; init; } = "subagents";

    public string Web { get; init; } = "web";

    public string Compacted { get; init; } = "context compacted";

    public string CompactManual { get; init; } = "by hand";

    public string CompactAuto { get; init; } = "automatically";

    /// <summary>Everything that ends up in a note – the import compares it to know the notes need writing again.</summary>
    internal string Stamp => string.Join('|', Interrupted, Unfinished, FormatWarning, UnreadableRecords, NoPrompts, NoTurnEnd, NoContent, Files, Commands, Tests, Commit, Agents, Web, Compacted, CompactManual, CompactAuto);
}
