using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace WolfMark.Sync.ClaudeCode;

/// <summary>
/// Tolerant parser of Claude Code transcripts (<c>~/.claude/projects/&lt;project&gt;/&lt;session&gt;.jsonl</c>, M7-01/M7-02).
/// The format changes between versions: unknown fields are ignored, broken lines skipped, and only
/// prompts typed by a human are returned (no tool results, system-injected or compaction messages).
/// Uses <see cref="JsonDocument"/> – no reflection, AOT-safe.
/// </summary>
public static partial class TranscriptParser
{
    /// <summary>
    /// The prompts of a transcript, each with the work that followed it (<see cref="ClaudePrompt.Turn"/>). A prompt is
    /// returned once its turn is closed – by the next prompt or by the end of the transcript.
    /// </summary>
    /// <param name="health">Filled with what the reading saw, to tell a transcript the parser no longer understands (M13-07).</param>
    public static async IAsyncEnumerable<ClaudePrompt> ReadAsync(Stream stream, TranscriptHealth? health = null, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        var turns = new TurnAssembler(health);
        while (await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false) is { } line)
        {
            if (turns.Add(line) is { } closed)
            {
                yield return closed;
            }
        }

        if (turns.Finish() is { } last)
        {
            yield return last;
        }
    }

    /// <inheritdoc cref="ReadAsync"/>
    public static IEnumerable<ClaudePrompt> Parse(IEnumerable<string> lines, TranscriptHealth? health = null)
    {
        var turns = new TurnAssembler(health);
        foreach (var line in lines)
        {
            if (turns.Add(line) is { } closed)
            {
                yield return closed;
            }
        }

        if (turns.Finish() is { } last)
        {
            yield return last;
        }
    }

    /// <summary>One line as a human prompt, without the work that followed it.</summary>
    public static bool TryParseLine(string line, out ClaudePrompt prompt)
    {
        prompt = null!;
        if (TryReadRecord(line, out var record) && record.Prompt is { } found)
        {
            prompt = found;
            return true;
        }

        return false;
    }

    /// <summary>
    /// One line as something a turn is made of: a human prompt, or a sign of Claude's work after it (an answer,
    /// a tool result, an interruption, the turn's duration). Everything else – bookkeeping records, subagent
    /// transcripts (<c>isSidechain</c>), broken lines – is not a record.
    /// </summary>
    internal static bool TryReadRecord(string line, out TranscriptRecord record, TranscriptHealth? health = null)
    {
        record = default;
        if (string.IsNullOrWhiteSpace(line) || line[0] != '{')
        {
            return false;
        }

        try
        {
            using var doc = JsonDocument.Parse(line);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object || IsTrue(root, "isSidechain"))
            {
                return false;
            }

            if (health is not null && GetString(root, "version") is { } version)
            {
                health.Version = version;
            }

            var type = GetString(root, "type");
            if (type is "user" or "assistant")
            {
                // The two records everything here is read from: one without a time or a message is a changed format.
                if (health is not null)
                {
                    health.Messages++;
                }
                if (!TryGetTimestamp(root, out _) || !root.TryGetProperty("message", out var body) || body.ValueKind != JsonValueKind.Object)
                {
                    if (health is not null)
                    {
                        health.Unreadable++;
                    }
                    return false;
                }
            }

            switch (type)
            {
                case "user":
                    if (IsTrue(root, "isCompactSummary"))
                    {
                        TryGetTimestamp(root, out var summaryTime);
                        record = new TranscriptRecord(TranscriptRecordKind.CompactSummary, summaryTime) { Text = RawText(root.GetProperty("message")) };
                        return true;
                    }

                    if (TryParsePrompt(root, out var prompt))
                    {
                        record = new TranscriptRecord(TranscriptRecordKind.Prompt, prompt.Timestamp) { Prompt = prompt, Queued = GetString(root, "promptSource") == "queued" };
                        return true;
                    }

                    if (TryGetTimestamp(root, out var userTime) && UserActivity(root) is { } activity)
                    {
                        record = new TranscriptRecord(activity, userTime);
                        return true;
                    }

                    return false;

                case "attachment":
                    if (TryParseQueuedPrompt(root, out var queued))
                    {
                        record = new TranscriptRecord(TranscriptRecordKind.Prompt, queued.Timestamp) { Prompt = queued, Queued = true };
                        return true;
                    }

                    return false;

                case "assistant":
                    TryGetTimestamp(root, out var answerTime);

                    // tool_use: more work follows; no stop reason: a partial record of a streamed answer.
                    var answer = root.GetProperty("message");
                    var stop = GetString(answer, "stop_reason");
                    ReadAnswer(answer, out var tools, out var text, out var blocks);
                    if (health is not null)
                    {
                        health.ContentBlocks += blocks;
                        health.TextBlocks += text is null ? 0 : 1;
                    }

                    record = new TranscriptRecord(TranscriptRecordKind.Assistant, answerTime)
                    {
                        EndsTurn = stop is not (null or "tool_use" or "pause_turn"),
                        MessageId = GetString(answer, "id"),
                        Tools = tools,
                        Text = text,
                    };
                    return true;

                case "system":
                    if (GetString(root, "subtype") == "compact_boundary")
                    {
                        // "manual": the human's /compact; "auto": Claude Code ran out of room. Unknown: taken as asked for.
                        var trigger = root.TryGetProperty("compactMetadata", out var metadata) && metadata.ValueKind == JsonValueKind.Object ? GetString(metadata, "trigger") : null;
                        record = new TranscriptRecord(TranscriptRecordKind.CompactBoundary, default) { Manual = trigger != "auto" };
                        return true;
                    }

                    if (GetString(root, "subtype") != "turn_duration" || !TryGetTimestamp(root, out var durationTime))
                    {
                        return false;
                    }

                    var ms = root.TryGetProperty("durationMs", out var duration) && duration.ValueKind == JsonValueKind.Number && duration.TryGetInt64(out var value) ? value : 0;
                    record = new TranscriptRecord(TranscriptRecordKind.TurnDuration, durationTime) { DurationMs = Math.Max(0, ms) };
                    return true;

                default:
                    return false;
            }
        }
        catch (JsonException)
        {
            return false; // corrupted line – skip
        }
    }

    private static bool TryParsePrompt(JsonElement root, out ClaudePrompt prompt)
    {
        prompt = null!;
        if (IsTrue(root, "isMeta")
            || IsTrue(root, "isCompactSummary")
            || IsTrue(root, "isVisibleInTranscriptOnly")
            || !root.TryGetProperty("message", out var message)
            || message.ValueKind != JsonValueKind.Object
            || (GetString(message, "role") is { } role && role != "user")
            || !TryGetHumanText(message, out var text)
            || GetString(root, "sessionId") is not { } sessionId
            || !TryGetTimestamp(root, out var timestamp))
        {
            return false;
        }

        prompt = new ClaudePrompt(
            sessionId,
            GetString(root, "uuid") ?? string.Empty,
            timestamp,
            GetString(root, "cwd"),
            GetString(root, "gitBranch"),
            text);
        return true;
    }

    /// <summary>
    /// The content of an assistant message: the tool calls that leave a trace (M13-02), its text (M13-03) and how many
    /// blocks of a known kind it has at all.
    /// </summary>
    private static void ReadAnswer(JsonElement message, out List<ToolUse>? tools, out string? text, out int blocks)
    {
        tools = null;
        text = null;
        blocks = 0;
        if (!message.TryGetProperty("content", out var content))
        {
            return;
        }

        if (content.ValueKind == JsonValueKind.String)
        {
            text = content.GetString();
            blocks = 1;
            return;
        }

        if (content.ValueKind != JsonValueKind.Array)
        {
            return;
        }

        StringBuilder? sb = null;
        foreach (var part in content.EnumerateArray())
        {
            switch (part.ValueKind == JsonValueKind.Object ? GetString(part, "type") : null)
            {
                case "text":
                    blocks++;
                    if (GetString(part, "text") is { Length: > 0 } t)
                    {
                        sb ??= new StringBuilder();
                        if (sb.Length > 0)
                        {
                            sb.Append("\n\n");
                        }

                        sb.Append(t);
                    }

                    break;
                case "tool_use":
                    blocks++;
                    if (ToolUses.Read(part) is { } tool)
                    {
                        (tools ??= []).Add(tool);
                    }

                    break;
                case "thinking" or "redacted_thinking":
                    blocks++;
                    break;
            }
        }

        text = sb?.ToString();
    }

    /// <summary>A <c>user</c> record that is not a prompt: a tool's result or the marker of an interruption.</summary>
    private static TranscriptRecordKind? UserActivity(JsonElement root)
    {
        if (!root.TryGetProperty("message", out var message) || message.ValueKind != JsonValueKind.Object
            || !message.TryGetProperty("content", out var content))
        {
            return null;
        }

        if (content.ValueKind == JsonValueKind.String)
        {
            return IsInterruption(content.GetString()) ? TranscriptRecordKind.Interruption : null;
        }

        if (content.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        foreach (var part in content.EnumerateArray())
        {
            var type = part.ValueKind == JsonValueKind.Object ? GetString(part, "type") : null;
            if (type == "tool_result")
            {
                return TranscriptRecordKind.ToolResult;
            }

            if (type == "text" && IsInterruption(GetString(part, "text")))
            {
                return TranscriptRecordKind.Interruption;
            }
        }

        return null;
    }

    private static bool IsInterruption(string? text) =>
        text is not null && text.AsSpan().TrimStart().StartsWith(InterruptionPrefix, StringComparison.Ordinal);

    private static bool TryGetTimestamp(JsonElement root, out DateTimeOffset timestamp)
    {
        timestamp = default;
        return GetString(root, "timestamp") is { } text
            && DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out timestamp);
    }

    /// <summary>
    /// A message the human sent while Claude was working (M13-09): Claude Code hands it over inside the running turn
    /// as an attachment, not as a <c>user</c> record. The same attachment carries task notifications – those are not
    /// the human's.
    /// </summary>
    private static bool TryParseQueuedPrompt(JsonElement root, out ClaudePrompt prompt)
    {
        prompt = null!;
        if (!root.TryGetProperty("attachment", out var attachment) || attachment.ValueKind != JsonValueKind.Object
            || GetString(attachment, "type") != "queued_command"
            || (GetString(attachment, "commandMode") is { } mode && mode != "prompt")
            || (attachment.TryGetProperty("origin", out var origin) && origin.ValueKind == JsonValueKind.Object && GetString(origin, "kind") is { } kind && kind != "human")
            || !attachment.TryGetProperty("prompt", out var content)
            || !TryGetContentText(content, out var text)
            || GetString(root, "sessionId") is not { } sessionId)
        {
            return false;
        }

        // The attachment's own time is when the message was typed; the record's is when it was handed over.
        if (!TryGetTimestamp(attachment, out var timestamp) && !TryGetTimestamp(root, out timestamp))
        {
            return false;
        }

        prompt = new ClaudePrompt(
            sessionId,
            GetString(attachment, "source_uuid") ?? GetString(root, "uuid") ?? string.Empty,
            timestamp,
            GetString(root, "cwd"),
            GetString(root, "gitBranch"),
            text);
        return true;
    }

    /// <summary>A message's text as it was written – every text part, nothing filtered (a compaction's summary).</summary>
    private static string RawText(JsonElement message)
    {
        if (!message.TryGetProperty("content", out var content))
        {
            return string.Empty;
        }

        if (content.ValueKind == JsonValueKind.String)
        {
            return content.GetString() ?? string.Empty;
        }

        if (content.ValueKind != JsonValueKind.Array)
        {
            return string.Empty;
        }

        var sb = new StringBuilder();
        foreach (var part in content.EnumerateArray())
        {
            if (part.ValueKind == JsonValueKind.Object && GetString(part, "type") == "text" && GetString(part, "text") is { } t)
            {
                if (sb.Length > 0)
                {
                    sb.Append("\n\n");
                }

                sb.Append(t);
            }
        }

        return sb.ToString();
    }

    internal static bool TryGetHumanText(JsonElement message, out string text)
    {
        text = string.Empty;
        return message.TryGetProperty("content", out var content) && TryGetContentText(content, out text);
    }

    private static bool TryGetContentText(JsonElement content, out string text)
    {
        text = string.Empty;
        string raw;
        if (content.ValueKind == JsonValueKind.String)
        {
            raw = content.GetString() ?? string.Empty;
        }
        else if (content.ValueKind == JsonValueKind.Array)
        {
            var sb = new StringBuilder();
            foreach (var part in content.EnumerateArray())
            {
                var type = part.ValueKind == JsonValueKind.Object ? GetString(part, "type") : null;
                if (type == "tool_result")
                {
                    return false;
                }

                if (type == "text" && GetString(part, "text") is { } t)
                {
                    if (sb.Length > 0)
                    {
                        sb.Append("\n\n");
                    }

                    sb.Append(t);
                }
            }

            raw = sb.ToString();
        }
        else
        {
            return false;
        }

        return TryNormalizeHumanText(raw, out text);
    }

    /// <summary>Filters system-injected content and turns slash commands / bash input into readable text.</summary>
    internal static bool TryNormalizeHumanText(string raw, out string text)
    {
        text = string.Empty;
        var trimmed = raw.Trim();
        if (trimmed.Length == 0)
        {
            return false;
        }

        foreach (var prefix in IgnoredPrefixes)
        {
            if (trimmed.StartsWith(prefix, StringComparison.Ordinal))
            {
                return false;
            }
        }

        // Slash command typed by the user: <command-name>/foo</command-name><command-args>bar</command-args>
        var command = CommandNameRegex().Match(trimmed);
        if (command.Success)
        {
            var args = CommandArgsRegex().Match(trimmed);
            text = (command.Groups[1].Value.Trim() + " " + (args.Success ? args.Groups[1].Value.Trim() : string.Empty)).Trim();
            if (!text.StartsWith('/'))
            {
                text = "/" + text;
            }

            return true;
        }

        var bash = BashInputRegex().Match(trimmed);
        if (bash.Success)
        {
            text = "!" + bash.Groups[1].Value.Trim();
            return true;
        }

        // Strip system reminders injected into the user turn.
        var cleaned = SystemReminderRegex().Replace(trimmed, string.Empty).Trim();
        if (cleaned.Length == 0)
        {
            return false;
        }

        text = cleaned;
        return true;
    }

    private const string InterruptionPrefix = "[Request interrupted by user";

    private static readonly string[] IgnoredPrefixes =
    [
        "<local-command-stdout>",
        "<local-command-stderr>",
        "<local-command-caveat>",
        "<bash-stdout>",
        "<bash-stderr>",
        "<task-notification>",
        "<user-prompt-submit-hook>",
        "Caveat: The messages below were generated by the user while running local commands",
        InterruptionPrefix,
        "This session is being continued from a previous conversation",
    ];

    private static string? GetString(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static bool IsTrue(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;

    [GeneratedRegex(@"<command-name>(.*?)</command-name>", RegexOptions.Singleline)]
    private static partial Regex CommandNameRegex();

    [GeneratedRegex(@"<command-args>(.*?)</command-args>", RegexOptions.Singleline)]
    private static partial Regex CommandArgsRegex();

    [GeneratedRegex(@"^<bash-input>(.*?)</bash-input>$", RegexOptions.Singleline)]
    private static partial Regex BashInputRegex();

    [GeneratedRegex(@"<system-reminder>.*?</system-reminder>", RegexOptions.Singleline)]
    private static partial Regex SystemReminderRegex();
}
