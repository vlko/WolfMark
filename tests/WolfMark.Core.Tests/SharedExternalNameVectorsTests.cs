using System.Text.Json;
using WolfMark.Core.Notes;

namespace WolfMark.Core.Tests;

/// <summary>
/// <c>testdata/external-names.json</c> is also what the Android app's <c>ExternalName</c> is tested against: a copy
/// of a file from outside the notes gets the same name whether it is made on the computer or on the phone (ADR 0021).
/// </summary>
public sealed class SharedExternalNameVectorsTests
{
    private static readonly JsonElement Vectors = Load();

    private static JsonElement Load()
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "testdata", "external-names.json")));
        return doc.RootElement.Clone();
    }

    [Fact]
    public void Names_are_cleaned_as_listed()
    {
        var count = 0;
        foreach (var v in Vectors.GetProperty("names").EnumerateArray())
        {
            var name = v.GetProperty("name").GetString()!;
            Assert.True(v.GetProperty("expected").GetString() == ExternalName.Clean(name), $"'{name}' -> '{ExternalName.Clean(name)}'");
            count++;
        }

        Assert.True(count > 50);
    }

    [Fact]
    public void A_cleaned_name_is_a_note_of_its_day_but_never_one_with_a_time_of_its_own()
    {
        foreach (var v in Vectors.GetProperty("names").EnumerateArray())
        {
            if (ExternalName.Clean(v.GetProperty("name").GetString()) is not { } cleaned)
            {
                continue;
            }

            Assert.True(NotePath.TryParse("2026/12/14/" + cleaned, out var path), cleaned);
            Assert.Equal("2026/12/14/" + cleaned, path.RelativePath);
            Assert.False(path.IsStandard, cleaned);
            Assert.Equal(cleaned, ExternalName.Clean(cleaned)); // cleaning twice changes nothing
            Assert.Equal(-1, cleaned.AsSpan().IndexOfAny(Path.GetInvalidFileNameChars()));
        }
    }

    [Fact]
    public void Halves_of_characters_and_no_name_at_all_are_no_name()
    {
        Assert.Null(ExternalName.Clean(null));
        Assert.Equal("ab.md", ExternalName.Clean("a\uD83Db.md"));
        Assert.Equal("ab.md", ExternalName.Clean("a\uDE80b.md"));
    }
}
