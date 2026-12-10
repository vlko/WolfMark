namespace WolfMark.Sync.ClaudeCode;

/// <summary>A prompt typed by a human in Claude Code.</summary>
public sealed record ClaudePrompt(
    string SessionId,
    string Uuid,
    DateTimeOffset Timestamp,
    string? Cwd,
    string? GitBranch,
    string Text)
{
    /// <summary>The work that followed the prompt; null when nothing did (a local command, a transcript of prompts only).</summary>
    public TurnTrace? Turn { get; init; }

    /// <summary>The context was compacted at this prompt – by <c>/compact</c>, or by itself during its turn (M13-04).</summary>
    public Compaction? Compaction { get; init; }
}

/// <summary>
/// A compaction of the session's context and the summary Claude Code wrote for it – the one connected account of
/// what the session had done until then. <paramref name="Manual"/>: asked for with <c>/compact</c>.
/// </summary>
public sealed record Compaction(string Summary, bool Manual);
