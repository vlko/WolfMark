namespace WolfMark.Sync.ClaudeCode;

/// <summary>What the parser no longer finds in a transcript – the sign of a changed format.</summary>
public enum TranscriptProblem
{
    /// <summary>Many <c>user</c>/<c>assistant</c> records have no time or no message.</summary>
    UnreadableRecords,

    /// <summary>Claude answered, but no prompt of the human was found.</summary>
    NoPrompts,

    /// <summary>Several turns followed one another and none of them has an end.</summary>
    NoTurnEnd,

    /// <summary>Claude's messages hold no tool call and no text the parser knows, or finished turns end without any text.</summary>
    NoContent,
}

/// <summary>
/// Counts of one reading of a transcript (M13-07). The format is Claude Code's own and changes without notice; the
/// parser skips what it does not know, so a change shows only as something missing. The counts tell a transcript
/// that is merely short or old from one the parser does not understand – the thresholds are set so that ordinary
/// sessions never trip them. Like the turns, the verdict depends on the transcript alone.
/// </summary>
public sealed class TranscriptHealth
{
    /// <summary><c>user</c> and <c>assistant</c> records of the main conversation.</summary>
    public int Messages { get; set; }

    /// <summary>Those of them without a time or a message.</summary>
    public int Unreadable { get; set; }

    public int Prompts { get; set; }

    /// <summary>Readable <c>assistant</c> records.</summary>
    public int Answers { get; set; }

    /// <summary>Turns with work that finished.</summary>
    public int EndedTurns { get; set; }

    /// <summary>Turns with work that another prompt followed without an end or an interruption.</summary>
    public int EndlessTurns { get; set; }

    /// <summary>Blocks of a known kind (text, tool call, thinking) in the assistant records.</summary>
    public int ContentBlocks { get; set; }

    /// <summary>Assistant records with text.</summary>
    public int TextBlocks { get; set; }

    /// <summary>Finished turns that end with text – the answer.</summary>
    public int AnsweredTurns { get; set; }

    /// <summary>The Claude Code version that wrote the last record, if records carry one.</summary>
    public string? Version { get; set; }

    public IReadOnlyList<TranscriptProblem> Problems
    {
        get
        {
            var problems = new List<TranscriptProblem>();
            if (Unreadable >= 3 && Unreadable * 5 >= Messages)
            {
                problems.Add(TranscriptProblem.UnreadableRecords);
            }

            if (Prompts == 0 && Answers >= 3)
            {
                problems.Add(TranscriptProblem.NoPrompts);
            }

            if (EndedTurns == 0 && EndlessTurns >= 3)
            {
                problems.Add(TranscriptProblem.NoTurnEnd);
            }

            if ((Answers >= 5 && ContentBlocks == 0) || (EndedTurns >= 3 && AnsweredTurns == 0))
            {
                problems.Add(TranscriptProblem.NoContent);
            }

            return problems;
        }
    }
}
