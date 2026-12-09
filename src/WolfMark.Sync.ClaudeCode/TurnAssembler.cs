namespace WolfMark.Sync.ClaudeCode;

internal enum TranscriptRecordKind
{
    Prompt,
    Assistant,
    ToolResult,
    Interruption,
    TurnDuration,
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

    /// <summary>Takes the next line; returns the previous prompt when this line is a new one and so closes its turn.</summary>
    public ClaudePrompt? Add(string line)
    {
        if (!TranscriptParser.TryReadRecord(line, out var record, health))
        {
            return null;
        }

        if (record.Prompt is { } next)
        {
            if (health is not null)
            {
                health.Prompts++;
            }
            var closed = Close(record.Queued ? TurnOutcome.Continued : TurnOutcome.Unfinished);
            _prompt = next;
            _end = next.Timestamp;
            _worked = _finished = _interrupted = false;
            _durationMs = 0;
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
                break;
            case TranscriptRecordKind.ToolResult:
                _finished = false;
                _durationMs = 0;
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
        var last = Close(TurnOutcome.Open);
        _prompt = null;
        return last;
    }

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
        return _prompt with { Turn = new TurnTrace(_end, worked, outcome) };
    }
}
