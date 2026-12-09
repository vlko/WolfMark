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
}
