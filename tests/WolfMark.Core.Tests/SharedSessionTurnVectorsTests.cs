using System.Text.Json;
using WolfMark.Core.Notes;

namespace WolfMark.Core.Tests;

/// <summary>
/// <c>testdata/session-turns.json</c> is also what the Android app's <c>SessionNoteTurns</c> is to be tested against:
/// the day page (M9-02) shows the same prompts of a Claude Code session at the same times on the computer and on the phone.
/// </summary>
public sealed class SharedSessionTurnVectorsTests
{
    private static JsonElement Load()
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "testdata", "session-turns.json")));
        return doc.RootElement.Clone();
    }

    [Fact]
    public void Turns_are_read_as_listed()
    {
        var count = 0;
        foreach (var c in Load().GetProperty("cases").EnumerateArray())
        {
            var name = c.GetProperty("name").GetString()!;
            var lines = c.GetProperty("lines").EnumerateArray().Select(l => l.GetString()!).ToList();
            var note = SessionNoteTurns.Parse(lines);

            Assert.True(c.GetProperty("project").GetString() == note.Project, $"{name}: project '{note.Project}'");
            var expected = c.GetProperty("turns").EnumerateArray().Select(Describe).ToList();
            var actual = note.Turns.Select(Describe).ToList();
            Assert.True(expected.SequenceEqual(actual), $"{name}:\n expected {string.Join("\n          ", expected)}\n actual   {string.Join("\n          ", actual)}");
            count++;
        }

        Assert.True(count >= 12);
    }

    private static string Describe(JsonElement t) => string.Join(' ',
        t.GetProperty("heading").GetInt32(),
        t.GetProperty("start").GetInt32(),
        t.GetProperty("promptLine").GetInt32(),
        t.GetProperty("promptCount").GetInt32(),
        t.GetProperty("quoteLine").GetInt32(),
        t.GetProperty("quoteCount").GetInt32(),
        t.GetProperty("end").ValueKind == JsonValueKind.Null ? "-" : t.GetProperty("end").GetInt32(),
        "[" + t.GetProperty("duration").GetString() + "]",
        "[" + t.GetProperty("mark").GetString() + "]",
        "[" + t.GetProperty("counts").GetString() + "]",
        t.GetProperty("tailLine").GetInt32(),
        t.GetProperty("tailCount").GetInt32());

    private static string Describe(SessionTurn t) => string.Join(' ',
        t.HeadingLine, t.Start, t.PromptLine, t.PromptCount, t.QuoteLine, t.QuoteCount, t.End?.ToString() ?? "-",
        "[" + t.Duration + "]", "[" + t.Mark + "]", "[" + t.Counts + "]", t.TailLine, t.TailCount);

    [Theory]
    [InlineData("12 s", 12)]
    [InlineData("38 min", 38 * 60)]
    [InlineData("2 h", 7200)]
    [InlineData("2 h 5 min", 7500)]
    [InlineData("", 0)]
    [InlineData(null, 0)]
    [InlineData("soon", 0)]
    [InlineData("5 days", 0)]
    public void A_duration_is_read_back_in_seconds(string? text, int seconds) =>
        Assert.Equal(seconds, SessionNoteTurns.ParseDuration(text));
}
