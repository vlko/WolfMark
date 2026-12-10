namespace WolfMark.Sync.ClaudeCode;

internal enum TranscriptRecordKind
{
    Prompt,
    Assistant,
    ToolResult,
    Interruption,
    TurnDuration,

    /// <summary>The context was compacted here (<c>system/compact_boundary</c>): by the human's <c>/compact</c> or by itself.</summary>
    CompactBoundary,

    /// <summary>The summary the compaction left (a <c>user</c> record with <c>isCompactSummary</c>).</summary>
    CompactSummary,
}

/// <summary>A transcript line that matters for a turn (<see cref="TranscriptParser.TryReadRecord"/>).</summary>
internal readonly record struct TranscriptRecord(TranscriptRecordKind Kind, DateTimeOffset Timestamp)
{
    public ClaudePrompt? Prompt { get; init; }

    /// <summary>A prompt typed while Claude was working (<c>promptSource: queued</c>).</summary>
    public bool Queued { get; init; }

    /// <summary>An answer that is not followed by more work (<c>stop_reason</c> other than <c>tool_use</c>).</summary>
    public bool EndsTurn { get; init; }

    public long DurationMs { get; init; }

    /// <summary>The id of the assistant message a record is a part of (a streamed message is written in several records).</summary>
    public string? MessageId { get; init; }

    /// <summary>Tool calls of an assistant record that leave a trace.</summary>
    public IReadOnlyList<ToolUse>? Tools { get; init; }

    /// <summary>Text of an assistant record, or of a compaction's summary.</summary>
    public string? Text { get; init; }

    /// <summary>A compaction the human asked for (<c>/compact</c>), not one Claude Code made by itself.</summary>
    public bool Manual { get; init; }
}

/// <summary>
/// Puts a transcript's lines together into turns: a human prompt and what Claude did until the next one (M13-01).
/// Only the transcript decides the result, so the same transcript always gives the same turns.
/// </summary>
internal sealed class TurnAssembler(TranscriptHealth? health = null)
{
    private ClaudePrompt? _prompt;
    private DateTimeOffset _end;
    private bool _worked;
    private bool _finished;
    private bool _interrupted;

    /// <summary>The turn's own duration, as long as nothing happened after Claude Code wrote it.</summary>
    private long _durationMs;

    private readonly TurnActivityBuilder _activity = new();

    /// <summary>The text of the newest assistant message – the final answer if the turn ends with it (M13-03).</summary>
    private readonly System.Text.StringBuilder _answer = new();
    private string? _answerMessage;

    /// <summary>
    /// The summary of a compaction that waits for its prompt (M13-04): Claude Code writes it before the record of
    /// the <c>/compact</c> command that asked for it, so it belongs to the next prompt if that is the command, and
    /// to the prompt it happened under otherwise. (A compaction Claude Code made by itself does not wait: it is
    /// its prompt's at once.)
    /// </summary>
    private Compaction? _compaction;
    private bool _compactionManual = true;

    /// <summary>Takes the next line; returns the previous prompt when this line is a new one and so closes its turn.</summary>
    public ClaudePrompt? Add(string line)
    {
        if (!TranscriptParser.TryReadRecord(line, out var record, health))
        {
            return null;
        }

        if (record.Kind == TranscriptRecordKind.CompactBoundary)
        {
            _compactionManual = record.Manual;
            return null;
        }

        if (record.Kind == TranscriptRecordKind.CompactSummary)
        {
            var compaction = new Compaction(CompactSummaryText.Clean(record.Text ?? string.Empty), _compactionManual);
            _compactionManual = true;
            if (!compaction.Manual && _prompt is not null)
            {
                _prompt = _prompt with { Compaction = compaction }; // made by Claude Code itself: no command will follow
            }
            else
            {
                _compaction = compaction;
            }

            return null;
        }

        if (record.Prompt is { } next)
        {
            if (health is not null)
            {
                health.Prompts++;
            }

            if (_prompt is not null && !_worked && IsSameCommand(_prompt, next))
            {
                // Newer versions write a slash command twice – as typed, and as the command's own record: one prompt.
                if (_compaction is not null && IsCompact(next))
                {
                    _prompt = _prompt with { Compaction = _compaction };
                    _compaction = null;
                }

                return null;
            }

            if (_compaction is not null)
            {
                if (IsCompact(next))
                {
                    next = next with { Compaction = _compaction };
                }
                else if (_prompt is not null)
                {
                    _prompt = _prompt with { Compaction = _compaction };
                }

                _compaction = null;
            }

            var closed = Close(record.Queued ? TurnOutcome.Continued : TurnOutcome.Unfinished);
            _prompt = next;
            _end = next.Timestamp;
            _worked = _finished = _interrupted = false;
            _durationMs = 0;
            _activity.Clear();
            _answer.Clear();
            _answerMessage = null;
            return closed;
        }

        if (record.Kind == TranscriptRecordKind.Assistant)
        {
            if (health is not null)
            {
                health.Answers++;
            }
        }

        if (_prompt is null)
        {
            return null; // work before the first prompt of the file (a resumed session) belongs to no prompt here
        }

        _worked = true;
        if (record.Timestamp > _end)
        {
            _end = record.Timestamp; // records are not strictly in time order
        }

        switch (record.Kind)
        {
            case TranscriptRecordKind.Assistant:
                // Work that goes on after an interruption or a finished answer (a background task reported back).
                _finished = record.EndsTurn;
                _interrupted = false;
                _durationMs = 0;
                foreach (var tool in record.Tools ?? [])
                {
                    _activity.Add(tool);
                }

                // Text before a tool call is talk along the way; only the text of the last message is the answer.
                if (record.MessageId is null ? record.Tools is { Count: > 0 } : record.MessageId != _answerMessage)
                {
                    _answer.Clear();
                }

                _answerMessage = record.MessageId;
                if (record.Text is { Length: > 0 } text)
                {
                    if (_answer.Length > 0)
                    {
                        _answer.Append("\n\n");
                    }

                    _answer.Append(text);
                }

                break;
            case TranscriptRecordKind.ToolResult:
                _finished = false;
                _durationMs = 0;
                _answer.Clear(); // the message before it called a tool: its text was not the last word
                break;
            case TranscriptRecordKind.Interruption:
                _interrupted = true;
                _durationMs = 0;
                break;
            case TranscriptRecordKind.TurnDuration:
                _finished = true;
                _durationMs = record.DurationMs;
                break;
        }

        return null;
    }

    /// <summary>The end of the transcript: returns the last prompt, its turn still open unless it finished.</summary>
    public ClaudePrompt? Finish()
    {
        if (_compaction is not null && _prompt is not null)
        {
            _prompt = _prompt with { Compaction = _compaction };
            _compaction = null;
        }

        var last = Close(TurnOutcome.Open);
        _prompt = null;
        return last;
    }

    private static bool IsCompact(ClaudePrompt prompt) =>
        prompt.Text == "/compact" || prompt.Text.StartsWith("/compact ", StringComparison.Ordinal);

    /// <summary>The same slash command at the same moment: one command written as two records.</summary>
    private static bool IsSameCommand(ClaudePrompt first, ClaudePrompt second) =>
        first.Text.StartsWith('/') && first.Text == second.Text && (second.Timestamp - first.Timestamp).Duration() < TimeSpan.FromSeconds(2);

    private ClaudePrompt? Close(TurnOutcome whenNotFinished)
    {
        if (_prompt is null || !_worked)
        {
            return _prompt;
        }

        var outcome = _interrupted ? TurnOutcome.Interrupted : _finished ? TurnOutcome.Completed : whenNotFinished;
        if (health is not null)
        {
            if (outcome == TurnOutcome.Completed)
            {
                health.EndedTurns++;
            }
            else if (outcome is TurnOutcome.Continued or TurnOutcome.Unfinished)
            {
                health.EndlessTurns++;
            }
        }

        var span = _end - _prompt.Timestamp;
        var own = TimeSpan.FromMilliseconds(_durationMs);
        var worked = own > TimeSpan.Zero && own < span ? own : span;
        var answer = outcome == TurnOutcome.Completed ? _answer.ToString().Trim() : string.Empty;
        if (health is not null && outcome == TurnOutcome.Completed && answer.Length > 0)
        {
            health.AnsweredTurns++;
        }

        return _prompt with
        {
            Turn = new TurnTrace(_end, worked, outcome) { Activity = _activity.Build(), Answer = answer.Length > 0 ? answer : null },
        };
    }
}
