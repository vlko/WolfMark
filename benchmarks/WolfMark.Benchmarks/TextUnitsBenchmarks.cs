using BenchmarkDotNet.Attributes;
using WolfMark.Core.Markdown;

namespace WolfMark.Benchmarks;

/// <summary>
/// What a screen reader (or a UI test) asks of the editor through UI Automation (M4-12, ADR 0023). Every such call
/// runs on the UI thread, between two keystrokes – so the common ones must stay far below a frame, and the worst
/// one a client can ask for ("move to the end by characters") must not be felt.
/// </summary>
[MemoryDiagnoser]
public class TextUnitsBenchmarks
{
    private const string Line = "- [ ] task with **bold**, *italic*, `code`, [link](https://example.com) and #tag";

    private MarkdownDocumentModel _model = new();
    private int _middle;

    [Params(500, 5000)]
    public int Lines { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        _model = new MarkdownDocumentModel();
        _model.Update(string.Join('\n', Enumerable.Range(0, Lines).Select(i => i % 25 == 0 ? $"## Section {i}" : Line)));
        _middle = _model.GetLineStart(Lines / 2) + 20;
    }

    /// <summary>Reading by word: the word at the caret, then the next one.</summary>
    [Benchmark]
    public int NextWord()
    {
        var word = TextUnits.Enclosing(_model, _middle, TextUnitKind.Word);
        return TextUnits.MoveRange(_model, word.Start, word.End, TextUnitKind.Word, 1).End;
    }

    /// <summary>Reading by line.</summary>
    [Benchmark]
    public int NextLine()
    {
        var line = TextUnits.Enclosing(_model, _middle, TextUnitKind.Line);
        return TextUnits.MoveRange(_model, line.Start, line.End, TextUnitKind.Line, 1).End;
    }

    /// <summary>The worst a client can ask: across the whole note character by character.</summary>
    [Benchmark]
    public int AllCharacters() => TextUnits.Move(_model, 0, TextUnitKind.Character, int.MaxValue).Moved;

    /// <summary>The same by words.</summary>
    [Benchmark]
    public int AllWords() => TextUnits.Move(_model, 0, TextUnitKind.Word, int.MaxValue).Moved;

    /// <summary>The same by lines.</summary>
    [Benchmark]
    public int AllLines() => TextUnits.Move(_model, 0, TextUnitKind.Line, int.MaxValue).Moved;
}
