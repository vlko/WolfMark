using WolfMark.Core.Markdown;

namespace WolfMark.Core.Tests;

/// <summary>Text units for UI Automation (M4-12): what a screen reader gets when it moves by character, word or line.</summary>
public sealed class TextUnitsTests
{
    private static MarkdownDocumentModel Doc(string text)
    {
        var model = new MarkdownDocumentModel();
        model.Update(text);
        return model;
    }

    private static List<int> Starts(string text, TextUnitKind unit)
    {
        var doc = Doc(text);
        var starts = new List<int> { 0 };
        while (true)
        {
            var next = TextUnits.Next(doc, starts[^1], unit);
            if (next >= doc.Length)
            {
                starts.Add(next);
                return starts;
            }

            starts.Add(next);
        }
    }

    [Fact]
    public void Words_keep_the_space_after_them_and_punctuation_is_its_own_word()
    {
        //            0    5    10   15
        var text = "Ahoj, svet  **dnes**";
        Assert.Equal([0, 4, 6, 12, 14, 18, 20], Starts(text, TextUnitKind.Word));
        var doc = Doc(text);
        Assert.Equal((6, 12), TextUnits.Enclosing(doc, 8, TextUnitKind.Word)); // "svet  "
        Assert.Equal((4, 6), TextUnits.Enclosing(doc, 5, TextUnitKind.Word)); // ", " – inside its white space
    }

    [Fact]
    public void A_line_starts_a_word_and_an_empty_line_is_one()
    {
        var text = "one two\n\nthree";
        Assert.Equal([0, 4, 8, 9, 14], Starts(text, TextUnitKind.Word));
        Assert.Equal([0, 8, 9, 14], Starts(text, TextUnitKind.Line));
    }

    [Fact]
    public void A_line_spans_its_line_break()
    {
        var doc = Doc("ab\ncd\n");
        Assert.Equal((0, 3), TextUnits.Enclosing(doc, 1, TextUnitKind.Line));
        Assert.Equal((0, 3), TextUnits.Enclosing(doc, 2, TextUnitKind.Line)); // on the line break
        Assert.Equal((3, 6), TextUnits.Enclosing(doc, 3, TextUnitKind.Line));
        Assert.Equal((6, 6), TextUnits.Enclosing(doc, 6, TextUnitKind.Line)); // the empty last line
        Assert.Equal((0, 6), TextUnits.Enclosing(doc, 4, TextUnitKind.Document));
    }

    [Fact]
    public void A_surrogate_pair_is_one_character()
    {
        var text = "a😀b\nc";
        Assert.Equal([0, 1, 3, 4, 5, 6], Starts(text, TextUnitKind.Character));
        var doc = Doc(text);
        Assert.Equal((1, 3), TextUnits.Enclosing(doc, 2, TextUnitKind.Character)); // in the middle of the pair
        Assert.Equal(1, TextUnits.Previous(doc, 3, TextUnitKind.Character));
        Assert.Equal((4, 5), TextUnits.Enclosing(doc, 4, TextUnitKind.Character)); // the line break
        Assert.Equal((5, 6), TextUnits.Enclosing(doc, 6, TextUnitKind.Character)); // at the end: the last one
    }

    [Theory]
    [InlineData(TextUnitKind.Character)]
    [InlineData(TextUnitKind.Word)]
    [InlineData(TextUnitKind.Line)]
    [InlineData(TextUnitKind.Document)]
    public void Going_back_visits_the_same_starts_as_going_forward(TextUnitKind unit)
    {
        var text = "# Nadpis\n\n- [ ] úloha s **tučným**, `kódom` a 😀\n> citát\n\nkoniec.";
        var doc = Doc(text);
        var forward = Starts(text, unit);
        var back = new List<int> { doc.Length };
        while (back[^1] > 0)
        {
            back.Add(TextUnits.Previous(doc, back[^1], unit));
        }

        back.Reverse();
        Assert.Equal(forward, back);
        foreach (var start in forward.SkipLast(1))
        {
            Assert.Equal(start, TextUnits.Enclosing(doc, start, unit).Start);
        }
    }

    [Fact]
    public void Move_counts_what_it_really_moved()
    {
        var doc = Doc("one two\nthree");
        Assert.Equal((4, 1), TextUnits.Move(doc, 0, TextUnitKind.Word, 1));
        Assert.Equal((8, 2), TextUnits.Move(doc, 0, TextUnitKind.Word, 2));
        Assert.Equal((13, 3), TextUnits.Move(doc, 0, TextUnitKind.Word, 99)); // the end of the text ends the last word
        Assert.Equal((0, -3), TextUnits.Move(doc, 13, TextUnitKind.Word, -99));
        Assert.Equal((4, -1), TextUnits.Move(doc, 6, TextUnitKind.Word, -1)); // from inside a word: to its start
        Assert.Equal((13, 13), TextUnits.Move(doc, 0, TextUnitKind.Character, int.MaxValue));
        Assert.Equal((0, -13), TextUnits.Move(doc, 13, TextUnitKind.Character, int.MinValue));
        Assert.Equal((5, 0), TextUnits.Move(doc, 5, TextUnitKind.Line, 0));
    }

    [Fact]
    public void A_range_moves_to_the_next_unit_and_spans_it()
    {
        var doc = Doc("one two\nthree\nfour");
        // Narrator reading by line: the line, the next one, the last one, and no further.
        var line = TextUnits.Enclosing(doc, 0, TextUnitKind.Line);
        Assert.Equal((0, 8), line);
        Assert.Equal((8, 14, 1), TextUnits.MoveRange(doc, 0, 8, TextUnitKind.Line, 1));
        Assert.Equal((14, 18, 1), TextUnits.MoveRange(doc, 8, 14, TextUnitKind.Line, 1));
        Assert.Equal((14, 18, 0), TextUnits.MoveRange(doc, 14, 18, TextUnitKind.Line, 1));
        Assert.Equal((14, 18, 2), TextUnits.MoveRange(doc, 0, 8, TextUnitKind.Line, 9));
        Assert.Equal((0, 8, -2), TextUnits.MoveRange(doc, 14, 18, TextUnitKind.Line, -9));
        Assert.Equal((0, 8, 0), TextUnits.MoveRange(doc, 0, 8, TextUnitKind.Line, -1));
        // A range inside a word moves by whole words.
        Assert.Equal((4, 8, 1), TextUnits.MoveRange(doc, 1, 2, TextUnitKind.Word, 1));
    }

    [Fact]
    public void A_range_reaches_an_empty_last_line()
    {
        var doc = Doc("a\n");
        Assert.Equal((2, 2, 1), TextUnits.MoveRange(doc, 0, 2, TextUnitKind.Line, 1));
        Assert.Equal((1, 2, 1), TextUnits.MoveRange(doc, 0, 1, TextUnitKind.Character, 5));
    }

    [Fact]
    public void A_caret_moves_and_stays_a_caret()
    {
        var doc = Doc("one two\nthree");
        Assert.Equal((4, 4, 1), TextUnits.MoveRange(doc, 0, 0, TextUnitKind.Word, 1));
        Assert.Equal((8, 8, 1), TextUnits.MoveRange(doc, 3, 3, TextUnitKind.Line, 1));
        Assert.Equal((0, 0, -1), TextUnits.MoveRange(doc, 3, 3, TextUnitKind.Line, -1));
    }

    [Fact]
    public void An_end_that_passes_the_other_takes_it_along()
    {
        var doc = Doc("one two\nthree");
        Assert.Equal((0, 8, 1), TextUnits.MoveEndpoint(doc, 0, 4, endOfRange: true, TextUnitKind.Word, 1));
        Assert.Equal((0, 0, -2), TextUnits.MoveEndpoint(doc, 4, 8, endOfRange: true, TextUnitKind.Word, -2));
        Assert.Equal((13, 13, 2), TextUnits.MoveEndpoint(doc, 4, 8, endOfRange: false, TextUnitKind.Word, 5));
        Assert.Equal((0, 8, -1), TextUnits.MoveEndpoint(doc, 4, 8, endOfRange: false, TextUnitKind.Word, -1));
    }

    [Fact]
    public void An_empty_document_has_one_empty_unit()
    {
        foreach (var doc in new[] { new MarkdownDocumentModel(), Doc(string.Empty) })
        {
            foreach (var unit in Enum.GetValues<TextUnitKind>())
            {
                Assert.Equal((0, 0), TextUnits.Enclosing(doc, 0, unit));
                Assert.Equal(0, TextUnits.Next(doc, 0, unit));
                Assert.Equal(0, TextUnits.Previous(doc, 5, unit));
                Assert.Equal((0, 0), TextUnits.Move(doc, 3, unit, 4));
                Assert.Equal((0, 0, 0), TextUnits.MoveRange(doc, 0, 0, unit, -1));
                Assert.Equal((0, 0, 0), TextUnits.MoveEndpoint(doc, 0, 0, endOfRange: true, unit, 1));
            }
        }
    }

    [Fact]
    public void Offsets_outside_the_text_are_clamped()
    {
        var doc = Doc("ab\ncd");
        Assert.Equal((3, 5), TextUnits.Enclosing(doc, 99, TextUnitKind.Line));
        Assert.Equal((0, 3), TextUnits.Enclosing(doc, -4, TextUnitKind.Line));
        Assert.Equal((5, 5, 0), TextUnits.MoveRange(doc, 40, 50, TextUnitKind.Word, 1));
    }

    [Fact]
    public void Find_stays_inside_the_range()
    {
        var text = "Deploy a deploy\ndeploy";
        Assert.Equal(0, TextUnits.Find(text, 0, text.Length, "deploy", backward: false, ignoreCase: true));
        Assert.Equal(9, TextUnits.Find(text, 0, text.Length, "deploy", backward: false, ignoreCase: false));
        Assert.Equal(16, TextUnits.Find(text, 0, text.Length, "deploy", backward: true, ignoreCase: false));
        Assert.Equal(9, TextUnits.Find(text, 0, 21, "deploy", backward: true, ignoreCase: false)); // the last one does not fit
        Assert.Equal(-1, TextUnits.Find(text, 10, 16, "deploy", backward: false, ignoreCase: true));
        Assert.Equal(-1, TextUnits.Find(text, 0, text.Length, string.Empty, backward: false, ignoreCase: true));
    }
}
