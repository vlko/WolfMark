using System.Text.Json;
using WolfMark.Core.Notes;

namespace WolfMark.Core.Tests;

/// <summary>
/// <c>testdata/note-templates.json</c> is also what the Android app's <c>NoteTemplate</c> is tested against: a
/// template gives the same note on the computer and on the phone (M9-05, ADR 0024).
/// </summary>
public sealed class SharedNoteTemplateVectorsTests
{
    private static readonly JsonElement Vectors = Load();

    private static JsonElement Load()
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "testdata", "note-templates.json")));
        return doc.RootElement.Clone();
    }

    private static JsonElement Field(JsonElement vector, string name) =>
        vector.TryGetProperty(name, out var own) ? own : Vectors.GetProperty("defaults").GetProperty(name);

    private static TemplateContext Context(JsonElement v) => new(
        DateOnly.ParseExact(Field(v, "date").GetString()!, "yyyy-MM-dd"),
        TimeOnly.ParseExact(Field(v, "time").GetString()!, "HH:mm"),
        Field(v, "tag").GetString(),
        Field(v, "language").GetString() == "sk" ? TemplateLanguage.Slovak : TemplateLanguage.English,
        Field(v, "previous").GetString()!,
        Field(v, "openTasks").GetString()!,
        [.. Field(v, "olderNotes").EnumerateArray().Select(n => n.GetString()!)]);

    [Fact]
    public void Templates_are_filled_in_as_listed()
    {
        var count = 0;
        foreach (var v in Vectors.GetProperty("expand").EnumerateArray())
        {
            var name = v.GetProperty("name").GetString();
            var result = NoteTemplate.Expand(v.GetProperty("template").GetString()!, Context(v));
            Assert.True(v.GetProperty("expected").GetString() == result.Text, $"{name}: '{result.Text.Replace("\n", "~")}'");
            Assert.True(v.GetProperty("caret").GetInt32() == result.Caret, $"{name}: caret {result.Caret}");
            count++;
        }

        Assert.True(count > 30);
    }

    [Fact]
    public void A_template_says_what_it_needs_from_other_notes()
    {
        foreach (var v in Vectors.GetProperty("expand").EnumerateArray())
        {
            var expected = TemplateNeeds.None;
            foreach (var need in v.GetProperty("needs").EnumerateArray())
            {
                expected |= need.GetString() switch
                {
                    "previous" => TemplateNeeds.Previous,
                    "openTasks" => TemplateNeeds.OpenTasks,
                    "number" => TemplateNeeds.Number,
                    var other => throw new InvalidOperationException(other),
                };
            }

            Assert.True(expected == NoteTemplate.Needs(v.GetProperty("template").GetString()!), v.GetProperty("name").GetString());
        }
    }

    [Fact]
    public void Every_variable_offered_in_the_editor_is_one()
    {
        var context = new TemplateContext(new DateOnly(2026, 12, 17), new TimeOnly(21, 40), "meeting", TemplateLanguage.Slovak);
        foreach (var variable in NoteTemplate.Variables)
        {
            var written = "{{" + variable.Name + "}}";
            Assert.DoesNotContain("{{", NoteTemplate.Expand(written, context).Text);
        }

        Assert.Equal(NoteTemplate.Variables.Count, NoteTemplate.Variables.Select(v => v.Name).Distinct().Count());
    }

    [Fact]
    public void Only_as_many_older_notes_as_the_limit_are_looked_through()
    {
        var older = Enumerable.Repeat("nothing here", NoteTemplate.MaxOlderNotes).Append("# Standup 5").ToList();
        var context = new TemplateContext(new DateOnly(2026, 12, 17), default, "t", TemplateLanguage.English, OlderNotes: older);
        Assert.Equal("# Standup 1", NoteTemplate.Expand("# Standup {{number}}", context).Text);
        older.RemoveAt(0);
        Assert.Equal("# Standup 6", NoteTemplate.Expand("# Standup {{number}}", context with { OlderNotes = older }).Text);
    }
}
