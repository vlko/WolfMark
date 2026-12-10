using System.Globalization;
using System.Text.Json;
using WolfMark.Core.Markdown;

namespace WolfMark.Core.Tests;

/// <summary>
/// <c>testdata/markdown-editing.json</c> and <c>testdata/markdown-lexer.json</c> are also what the Android app's
/// editor is tested against (ADR 0018): a formatting command or a highlighted line that came out differently on the
/// phone would be a different editor. A change of <see cref="MarkdownEditing"/> or <see cref="MarkdownLineLexer"/>
/// is a change of the Kotlin port and of the vectors.
/// </summary>
public sealed class SharedMarkdownVectorsTests
{
    private static JsonElement Load(string name)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "testdata", name)));
        return doc.RootElement.Clone();
    }

    [Fact]
    public void Editing_commands_give_the_listed_text_and_selection()
    {
        var count = 0;
        foreach (var c in Load("markdown-editing.json").GetProperty("cases").EnumerateArray())
        {
            var op = c.GetProperty("op").GetString()!;
            var arg = c.TryGetProperty("arg", out var a) ? a.GetString()! : string.Empty;
            var text = c.GetProperty("text").GetString()!;
            var start = c.GetProperty("selStart").GetInt32();
            var length = c.GetProperty("selLength").GetInt32();
            var what = $"{op} {arg} '{text}' {start}+{length}";

            TextEdit? edit = op switch
            {
                "wrap" => MarkdownEditing.ToggleWrap(text, start, length, arg),
                "code" => MarkdownEditing.ToggleCode(text, start, length),
                "link" => MarkdownEditing.InsertLink(text, start, length),
                "task" => MarkdownEditing.ToggleTask(text, start),
                "block" => MarkdownEditing.ToggleBlock(text, start, length, Enum.Parse<BlockKind>(arg)),
                "heading" => MarkdownEditing.ToggleHeading(text, start, int.Parse(arg, CultureInfo.InvariantCulture)),
                "continue" => MarkdownEditing.ContinueList(text, start),
                "indent" => MarkdownEditing.Indent(text, start, length, arg == "out"),
                _ => throw new InvalidOperationException(what),
            };

            Assert.True(c.GetProperty("block").GetString() == MarkdownEditing.GetBlock(text, start).ToString(), what);
            var expected = c.GetProperty("expectedText");
            if (expected.ValueKind == JsonValueKind.Null)
            {
                Assert.True(edit is null, what);
            }
            else
            {
                Assert.True(edit is not null, what);
                Assert.True(expected.GetString() == edit.Value.ApplyTo(text), what);
                Assert.True(c.GetProperty("expectedSelStart").GetInt32() == edit.Value.SelectionStart, what);
                Assert.True(c.GetProperty("expectedSelLength").GetInt32() == edit.Value.SelectionLength, what);
            }

            count++;
        }

        Assert.True(count > 80);
    }

    [Fact]
    public void Lines_give_the_listed_tokens()
    {
        var count = 0;
        var tokens = new List<MarkdownToken>();
        foreach (var document in Load("markdown-lexer.json").GetProperty("documents").EnumerateArray())
        {
            var state = document.GetProperty("start").GetString() == "DocumentStart" ? LineState.DocumentStart : LineState.Normal;
            foreach (var expected in document.GetProperty("lines").EnumerateArray())
            {
                var line = expected.GetProperty("line").GetString()!;
                tokens.Clear();
                state = MarkdownLineLexer.Tokenize(line, state, tokens);

                Assert.Equal(
                    expected.GetProperty("tokens").EnumerateArray().Select(t => t.GetString()),
                    tokens.Select(t => $"{t.Start} {t.Length} {t.Kind}"));
                var after = state.Kind == LineStateKind.FencedCode ? $"FencedCode {state.FenceChar} {state.FenceLength}" : state.Kind.ToString();
                Assert.True(expected.GetProperty("stateAfter").GetString() == after, line);
                count++;
            }
        }

        Assert.True(count > 50);
    }

    /// <summary><c>testdata/quote-folds.json</c>: which quotes fold (M13-08) – the same on the desktop and on the phone.</summary>
    [Fact]
    public void Long_quotes_fold_as_listed()
    {
        var root = Load("quote-folds.json");
        Assert.Equal(QuoteFold.ShownLines, root.GetProperty("shownLines").GetInt32());
        Assert.Equal(QuoteFold.MinHidden, root.GetProperty("minHidden").GetInt32());
        var count = 0;
        foreach (var c in root.GetProperty("cases").EnumerateArray())
        {
            var lines = c.GetProperty("lines").EnumerateArray().Select(l => l.GetString()!).ToList();
            var folds = QuoteFold.Find(lines);

            Assert.True(
                c.GetProperty("folds").EnumerateArray().Select(f => f.GetString()).SequenceEqual(folds.Select(f => $"{f.FirstLine} {f.LineCount} {f.ShownCount}")),
                c.GetProperty("name").GetString());
            foreach (var fold in folds)
            {
                Assert.Same(fold, QuoteFold.At(folds, fold.FirstLine));
                Assert.Same(fold, QuoteFold.At(folds, fold.LastLine));
                Assert.False(fold.Hides(fold.FirstLine + fold.ShownCount - 1));
                Assert.True(fold.Hides(fold.FirstHidden) && fold.Hides(fold.LastLine));
                Assert.Equal(fold.LineCount - fold.ShownCount, fold.HiddenCount);
                Assert.True(fold.HiddenCount >= QuoteFold.MinHidden && fold.ShownCount >= 1);
            }

            Assert.Null(QuoteFold.At(folds, lines.Count));
            count++;
        }

        Assert.True(count >= 24);
    }

    /// <summary><c>testdata/line-diff.json</c>: the difference of two versions of a note – the same on the desktop and on the phone.</summary>
    [Fact]
    public void Two_versions_differ_as_listed()
    {
        var root = Load("line-diff.json");
        var context = root.GetProperty("context").GetInt32();
        var mineLabel = root.GetProperty("mineLabel").GetString()!;
        var theirsLabel = root.GetProperty("theirsLabel").GetString()!;
        var count = 0;
        foreach (var c in root.GetProperty("cases").EnumerateArray())
        {
            var name = c.GetProperty("name").GetString();
            var mine = c.GetProperty("mine").GetString()!;
            var theirs = c.GetProperty("theirs").GetString()!;
            var diff = LineDiff.Diff(mine, theirs);

            Assert.True(Listed(c, "diff").SequenceEqual(diff.Select(Written)), name);
            Assert.True(Listed(c, "compact").SequenceEqual(LineDiff.Compact(diff, context).Select(Written)), name);
            Assert.Equal(c.GetProperty("merged").GetString(), LineDiff.Merged(mine, theirs, mineLabel, theirsLabel));
            Assert.Equal(mine != theirs, LineDiff.HasMarkers(LineDiff.Merged(mine, theirs, mineLabel, theirsLabel)));
            count++;
        }

        foreach (var m in root.GetProperty("markers").EnumerateArray())
        {
            Assert.Equal(m.GetProperty("has").GetBoolean(), LineDiff.HasMarkers(m.GetProperty("text").GetString()!));
            count++;
        }

        Assert.True(count >= 15);

        static IEnumerable<string?> Listed(JsonElement c, string name) => c.GetProperty(name).EnumerateArray().Select(l => l.GetString());

        static string Written(DiffLine line) => line.Kind switch
        {
            DiffKind.Same => "= ",
            DiffKind.Mine => "- ",
            DiffKind.Theirs => "+ ",
            _ => "~ ",
        } + line.Text;
    }
}
