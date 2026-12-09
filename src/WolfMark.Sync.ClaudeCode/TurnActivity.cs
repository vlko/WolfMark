using System.Text.Json;
using System.Text.RegularExpressions;

namespace WolfMark.Sync.ClaudeCode;

/// <summary>
/// What Claude did in a turn, counted from its tool calls (M13-02) – facts read from the calls themselves, never
/// from what the tools answered: the files it edited (names only), the commands it ran (by the description Claude
/// gave them), how many of those ran tests, the commits it made (the first line of the message), the subagents it
/// started and how often it went to the web.
/// </summary>
public sealed record TurnActivity(
    IReadOnlyList<string> Files,
    int CommandCount,
    IReadOnlyList<string> Commands,
    int TestRuns,
    IReadOnlyList<string> Commits,
    IReadOnlyList<string> Agents,
    int Web)
{
    public bool IsEmpty => Files.Count == 0 && CommandCount == 0 && Commits.Count == 0 && Agents.Count == 0 && Web == 0;
}

internal enum ToolUseKind
{
    File,
    Command,
    Agent,
    Web,
}

/// <summary>One tool call that leaves a trace; the others (reading, searching, the to-do list) do not.</summary>
internal readonly record struct ToolUse(string Id, ToolUseKind Kind, string Text)
{
    /// <summary>A command that runs tests.</summary>
    public bool IsTest { get; init; }

    /// <summary>A command that commits: the first line of the commit message.</summary>
    public string? Commit { get; init; }
}

internal static partial class ToolUses
{
    private const int MaxTextLength = 80;

    /// <summary>A <c>tool_use</c> block of an assistant message as a trace, or null for a tool that leaves none.</summary>
    public static ToolUse? Read(JsonElement block)
    {
        var name = Str(block, "name");
        var id = Str(block, "id") ?? string.Empty;
        if (name is null || !block.TryGetProperty("input", out var input) || input.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        switch (name)
        {
            case "Edit" or "Write" or "MultiEdit" or "NotebookEdit":
                var path = Str(input, "file_path") ?? Str(input, "notebook_path");
                return FileName(path) is { Length: > 0 } file ? new ToolUse(id, ToolUseKind.File, file) : null;

            case "Bash":
                var command = Str(input, "command") ?? string.Empty;
                var label = OneLine(Str(input, "description") is { } d && !string.IsNullOrWhiteSpace(d) ? d : FirstLine(command));
                return label.Length == 0
                    ? null
                    : new ToolUse(id, ToolUseKind.Command, label) { IsTest = TestRegex().IsMatch(command), Commit = CommitSubject(command) };

            case "Agent" or "Task":
                var what = OneLine(Str(input, "description") ?? Str(input, "subagent_type") ?? name);
                return new ToolUse(id, ToolUseKind.Agent, what);

            case "WebSearch" or "WebFetch":
                return new ToolUse(id, ToolUseKind.Web, name);

            default:
                return null;
        }
    }

    /// <summary>The first line of the message of a <c>git commit -m</c> in a shell command – quoted, or in a here-document.</summary>
    internal static string? CommitSubject(string command)
    {
        var match = CommitRegex().Match(command);
        if (!match.Success)
        {
            return null;
        }

        var rest = command.AsSpan(match.Index + match.Length);
        var heredoc = HeredocRegex().Match(command, match.Index + match.Length);
        if (heredoc.Success && heredoc.Index == match.Index + match.Length)
        {
            rest = command.AsSpan(heredoc.Index + heredoc.Length);
        }
        else if (rest.Length > 0 && rest[0] is '"' or '\'')
        {
            var quote = rest[0];
            rest = rest[1..];
            var close = rest.IndexOf(quote);
            if (close >= 0)
            {
                rest = rest[..close];
            }
        }
        else
        {
            return null; // -m $VARIABLE and the like: not a message that can be read here
        }

        var end = rest.IndexOf('\n');
        var subject = OneLine((end >= 0 ? rest[..end] : rest).ToString());
        return subject.Length == 0 ? null : subject;
    }

    private static string? FileName(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        var trimmed = path.TrimEnd('/', '\\');
        var cut = trimmed.LastIndexOfAny(['/', '\\']);
        return OneLine(cut >= 0 ? trimmed[(cut + 1)..] : trimmed).Replace("`", string.Empty, StringComparison.Ordinal);
    }

    private static string FirstLine(string text)
    {
        var trimmed = text.AsSpan().Trim();
        var end = trimmed.IndexOf('\n');
        return (end >= 0 ? trimmed[..end] : trimmed).ToString();
    }

    private static string OneLine(string text)
    {
        var line = WhitespaceRegex().Replace(text, " ").Trim();
        return line.Length <= MaxTextLength ? line : line[..(MaxTextLength - 1)].TrimEnd() + "…";
    }

    private static string? Str(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    /// <summary><c>git commit … -m</c> where a command starts: at the start, on a new line or after <c>&amp;&amp;</c>, <c>;</c>, <c>|</c>.</summary>
    [GeneratedRegex(@"(?:^|[\n;&|(])\s*git\s+(?:-[cC]\s+\S+\s+)*commit\b[^\n]*?\s-[a-zA-Z]*m\s*")]
    private static partial Regex CommitRegex();

    [GeneratedRegex(@"""\$\(cat\s+<<-?\s*['""]?\w+['""]?\s*\n")]
    private static partial Regex HeredocRegex();

    /// <summary>The usual test runners, where a command starts or after another one.</summary>
    [GeneratedRegex(@"\b(?:dotnet\s+test|gradlew?\b[^\n;&|]*\b[tT]est\w*|(?:npm|pnpm|yarn|bun)\s+(?:run\s+)?test|npx\s+(?:jest|vitest|playwright)|pytest|python3?\s+-m\s+(?:pytest|unittest)|cargo\s+test|go\s+test|mvn\b[^\n;&|]*\btest|ctest|xcodebuild\b[^\n;&|]*\btest)\b")]
    private static partial Regex TestRegex();

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhitespaceRegex();
}

/// <summary>Collects a turn's tool calls; a call written twice (the same id) counts once.</summary>
internal sealed class TurnActivityBuilder
{
    private readonly HashSet<string> _ids = new(StringComparer.Ordinal);
    private readonly List<string> _files = [];
    private readonly List<string> _commands = [];
    private readonly List<string> _commits = [];
    private readonly List<string> _agents = [];
    private int _commandCount;
    private int _tests;
    private int _web;

    public void Add(ToolUse tool)
    {
        if (tool.Id.Length > 0 && !_ids.Add(tool.Id))
        {
            return;
        }

        switch (tool.Kind)
        {
            case ToolUseKind.File:
                AddOnce(_files, tool.Text);
                break;
            case ToolUseKind.Command:
                _commandCount++;
                AddOnce(_commands, tool.Text);
                if (tool.IsTest)
                {
                    _tests++;
                }

                if (tool.Commit is { } commit)
                {
                    _commits.Add(commit);
                }

                break;
            case ToolUseKind.Agent:
                _agents.Add(tool.Text);
                break;
            case ToolUseKind.Web:
                _web++;
                break;
        }
    }

    public TurnActivity? Build()
    {
        var activity = new TurnActivity([.. _files], _commandCount, [.. _commands], _tests, [.. _commits], [.. _agents], _web);
        return activity.IsEmpty ? null : activity;
    }

    public void Clear()
    {
        _ids.Clear();
        _files.Clear();
        _commands.Clear();
        _commits.Clear();
        _agents.Clear();
        _commandCount = _tests = _web = 0;
    }

    private static void AddOnce(List<string> list, string value)
    {
        if (!list.Contains(value, StringComparer.Ordinal))
        {
            list.Add(value);
        }
    }
}
