namespace WolfMark.Sync.ClaudeCode.Tests;

/// <summary>Synthetic transcript lines modelled on several Claude Code versions.</summary>
internal static class Samples
{
    public const string Session = "4f1c2d3e-0000-4000-8000-000000000001";

    public static string User(string uuid, string timestamp, string content, string extra = "", string session = Session, string cwd = "/work/WolfMark") =>
        $$"""{"parentUuid":null,"isSidechain":false,"userType":"external","cwd":"{{cwd}}","sessionId":"{{session}}","version":"2.1.0","gitBranch":"main","type":"user","message":{"role":"user","content":{{content}}},"uuid":"{{uuid}}","timestamp":"{{timestamp}}"{{extra}}}""";

    /// <summary>Claude's answer; <paramref name="stopReason"/> <c>tool_use</c> = more work follows, <c>end_turn</c> = done.</summary>
    public static string Assistant(string uuid, string timestamp, string stopReason = "tool_use", bool sidechain = false, string session = Session) =>
        $$"""{"parentUuid":"p","isSidechain":{{(sidechain ? "true" : "false")}},"type":"assistant","message":{"role":"assistant","model":"claude","content":[{{(stopReason == "tool_use" ? """{"type":"tool_use","id":"t","name":"Bash","input":{"command":"dotnet test","description":"Run tests"}}""" : """{"type":"text","text":"Hotovo."}""")}}],"stop_reason":"{{stopReason}}"},"uuid":"{{uuid}}","timestamp":"{{timestamp}}","sessionId":"{{session}}","cwd":"/work/WolfMark"}""";

    /// <summary>An assistant record with the given content blocks – a part of the message <paramref name="messageId"/>.</summary>
    public static string AssistantBlocks(string uuid, string timestamp, string messageId, string stopReason, params string[] blocks) =>
        $$"""{"parentUuid":"p","isSidechain":false,"type":"assistant","message":{"id":"{{messageId}}","role":"assistant","content":[{{string.Join(",", blocks)}}],"stop_reason":"{{stopReason}}"},"uuid":"{{uuid}}","timestamp":"{{timestamp}}","sessionId":"{{Session}}","cwd":"/work/WolfMark"}""";

    public static string Tool(string id, string name, string input) => $$"""{"type":"tool_use","id":"{{id}}","name":"{{name}}","input":{{input}}}""";

    public static string Bash(string id, string command, string? description = null) =>
        Tool(id, "Bash", $$"""{"command":{{Text(command)}}{{(description is null ? string.Empty : ",\"description\":" + Text(description))}}}""");

    public static string TextBlock(string text) => $$"""{"type":"text","text":{{Text(text)}}}""";

    public static string ToolResult(string uuid, string timestamp) =>
        User(uuid, timestamp, """[{"type":"tool_result","tool_use_id":"t","content":"ok"}]""");

    public static string Interruption(string uuid, string timestamp) =>
        User(uuid, timestamp, """[{"type":"text","text":"[Request interrupted by user for tool use]"}]""");

    /// <summary>Written by Claude Code when a turn ends; the duration leaves out the time spent waiting for the human.</summary>
    public static string TurnDuration(string timestamp, long durationMs, string session = Session) =>
        $$"""{"parentUuid":"p","isSidechain":false,"type":"system","subtype":"turn_duration","durationMs":{{durationMs}},"messageCount":12,"timestamp":"{{timestamp}}","uuid":"d-{{timestamp}}","isMeta":false,"sessionId":"{{session}}"}""";

    /// <summary>Bookkeeping records are written late and carry a time of their own – not a sign of work.</summary>
    public static string Bookkeeping(string timestamp) =>
        $$"""{"type":"api-request","timestamp":"{{timestamp}}","sessionId":"{{Session}}","requestId":"r"}""";

    /// <summary>A message sent while Claude works: handed over inside the turn as an attachment, not a user record.</summary>
    public static string QueuedPrompt(string uuid, string typedAt, string deliveredAt, string text, string mode = "prompt", string origin = "human") =>
        $$"""{"parentUuid":"p","isSidechain":false,"type":"attachment","attachment":{"type":"queued_command","prompt":{{Text(text)}},"source_uuid":"{{uuid}}","commandMode":"{{mode}}","origin":{"kind":"{{origin}}"},"timestamp":"{{typedAt}}","humanTurn":true},"uuid":"att-{{uuid}}","timestamp":"{{deliveredAt}}","sessionId":"{{Session}}","cwd":"/work/WolfMark","gitBranch":"main","version":"2.1.339"}""";

    public static string Text(string text) => System.Text.Json.JsonSerializer.Serialize(text, SampleJson.Default.String);

    public static readonly string[] MixedTranscript =
    [
        // Plain string prompt (current format)
        User("u1", "2026-10-15T12:03:00.000Z", Text("Refaktoruj indexer")),
        // Assistant + tool use – ignored
        """{"type":"assistant","message":{"role":"assistant","content":[{"type":"tool_use","id":"t1","name":"Read","input":{}}]},"uuid":"a1","timestamp":"2026-10-15T12:03:05.000Z","sessionId":"4f1c2d3e-0000-4000-8000-000000000001"}""",
        // Tool result in a user turn – ignored
        User("u2", "2026-10-15T12:03:06.000Z", """[{"type":"tool_result","tool_use_id":"t1","content":"file"}]"""),
        // Meta message injected by the CLI – ignored
        User("u3", "2026-10-15T12:03:07.000Z", Text("Caveat: The messages below were generated by the user while running local commands."), ""","isMeta":true"""),
        // Subagent (sidechain) prompt – ignored
        User("u4", "2026-10-15T12:04:00.000Z", Text("Search the codebase for X"), "").Replace("\"isSidechain\":false", "\"isSidechain\":true"),
        // Older format: content as array of text parts, no gitBranch
        """{"type":"user","sessionId":"4f1c2d3e-0000-4000-8000-000000000001","cwd":"/work/WolfMark","message":{"role":"user","content":[{"type":"text","text":"Pridaj testy"},{"type":"image","source":{}}]},"uuid":"u5","timestamp":"2026-10-15T12:10:00Z"}""",
        // Corrupted line – skipped
        """{"type":"user","message":{"role":"user","content":"broken""",
        // Slash command
        User("u6", "2026-10-15T12:20:00.000Z", Text("<command-message>review</command-message>\n<command-name>/review</command-name>\n<command-args>PR 42</command-args>")),
        // Command output – ignored
        User("u7", "2026-10-15T12:20:01.000Z", Text("<local-command-stdout>done</local-command-stdout>")),
        // Bash mode input
        User("u8", "2026-10-15T12:21:00.000Z", Text("<bash-input>git status</bash-input>")),
        // Compaction summary – ignored
        User("u9", "2026-10-15T12:30:00.000Z", Text("This session is being continued from a previous conversation that ran out of context."), ""","isCompactSummary":true"""),
        // Interrupt marker – ignored
        User("u10", "2026-10-15T12:31:00.000Z", """[{"type":"text","text":"[Request interrupted by user]"}]"""),
        // Unknown future fields are fine
        User("u11", "2026-10-15T12:40:00.000Z", Text("Over AOT build"), ""","futureField":{"x":[1,2,3]},"promptSource":"typed" """.TrimEnd()),
        // Unknown record types
        """{"type":"file-history-snapshot","snapshot":{}}""",
        """{"type":"ai-title","title":"x"}""",
        string.Empty,
    ];
}

[System.Text.Json.Serialization.JsonSerializable(typeof(string))]
internal sealed partial class SampleJson : System.Text.Json.Serialization.JsonSerializerContext;
