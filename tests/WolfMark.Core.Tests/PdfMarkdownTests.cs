using WolfMark.Core.Markdown;
using WolfMark.Core.Pdf;
using WolfMark.Tests.Shared;

namespace WolfMark.Core.Tests;

public sealed class PdfMarkdownTests
{
    private const string Note = """
        ---
        tags: [praca]
        ---
        # Plán na **týždeň**

        Obyčajný riadok s *kurzívou*, **tučným**, ~~preškrtnutým~~ a `kódom` – a [odkazom](https://example.sk/a "t").
        Druhý riadok hneď pod ním, #znacka a https://wolfmark.example/x.

        - prvá odrážka
          - vnorená odrážka, ktorá je taká dlhá, že sa na šírku strany určite nezmestí a musí sa zalomiť pod svoj vlastný text, nie pod guľku
        - [ ] otvorená úloha
        - [x] hotová úloha
        1. číslovaná

        > citát prvý riadok
        > citát **druhý** riadok
        >> vnorený citát

        ```csharp
        var a = 1 < 2;   // kód s medzerami
        ```

        ---

        | Stĺpec | Číslo | Poznámka |
        |:-------|------:|:--------:|
        | jeden  | 1     | *prvá* \| s rúrou |
        | dva    | 22    | dlhší text v bunke tabuľky, ktorý sa zalomí do viacerých riadkov, lebo sa nezmestí |

        ![obrázok](assets/pic.png)
        ![chýba](assets/missing.png)
        Emoji 😀 a 字 písmo nemá.
        """;

    private static (PdfDocument Document, PdfMarkdown Markdown, PdfFlow Flow, List<PdfRow> Rows) Create()
    {
        var document = new PdfDocument { Created = new DateTimeOffset(2026, 12, 16, 9, 0, 0, TimeSpan.Zero) };
        var flow = new PdfFlow(document, 48, 48, 48, 48);
        var rows = new List<PdfRow>();
        var markdown = new PdfMarkdown(flow, PdfTestFonts.Set(document), new PdfMarkdownStyle()) { RowPlaced = rows.Add };
        return (document, markdown, flow, rows);
    }

    private static string[] Lines(string text) => text.Replace("\r\n", "\n").Split('\n');

    [Fact]
    public void Sets_a_note_and_leaves_its_syntax_out()
    {
        var (document, markdown, _, rows) = Create();
        var picture = document.AddImage(PdfImage.TryLoad(PdfImageTests.Png(2, 1, 2, [255, 0, 0, 0, 0, 255]))!);
        markdown.ImageOf = url => url == "assets/pic.png" ? picture : null;
        var lines = Lines(Note);
        markdown.Render(lines, 0, lines.Length, LineState.DocumentStart);
        var bytes = document.Save();
        Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "pdf-samples"));
        File.WriteAllBytes(Path.Combine(AppContext.BaseDirectory, "pdf-samples", "markdown.pdf"), bytes);

        var pdf = new PdfText(bytes);
        var text = pdf.All.Replace("\n", string.Empty);
        Assert.DoesNotContain("tags:", text);
        Assert.Contains("Plán na týždeň", text);
        Assert.Contains("Obyčajný riadok s kurzívou, tučným, preškrtnutým a kódom – a odkazom.", text);
        Assert.Contains("#znacka", text);
        Assert.Contains("prvá odrážka", text);
        Assert.Contains("otvorená úloha", text);
        Assert.DoesNotContain("[ ]", text);
        Assert.DoesNotContain("[x]", text);
        Assert.Contains("1.", text);
        Assert.Contains("citát druhý riadok", text);
        Assert.DoesNotContain(">", text.Replace("1 < 2", string.Empty));
        Assert.Contains("var a = 1 < 2;   // kód s medzerami", text);
        Assert.DoesNotContain("```", text);
        Assert.Contains("Stĺpec", text);
        Assert.Contains("prvá | s rúrou", text);
        Assert.DoesNotContain("|:--", text);
        Assert.DoesNotContain("obrázok", text); // drawn as a picture
        Assert.Contains("chýba", text);         // no file: the link's text stays
        Assert.Contains("/Im1 Do", pdf.ContentOf(0));
        Assert.Contains("/URI (https://example.sk/a)", pdf.Raw);
        Assert.Contains("/URI (https://wolfmark.example/x", pdf.Raw);
        // Fonts by what the text is: bold, italic, code.
        Assert.Contains("Barlow-Bold", pdf.Raw);
        Assert.Contains("Barlow-Italic", pdf.Raw);
        Assert.Contains("JetBrainsMono-Regular", pdf.Raw);
        // Every row is reported with its line, in order, none over another.
        Assert.All(rows, r => Assert.InRange(r.Line, 3, lines.Length - 1));
        for (var i = 1; i < rows.Count; i++)
        {
            Assert.True(rows[i].Line >= rows[i - 1].Line);
            Assert.True(!ReferenceEquals(rows[i].Page, rows[i - 1].Page) || rows[i].Top >= rows[i - 1].Bottom - 0.001);
        }
    }

    [Fact]
    public void A_long_line_wraps_inside_the_column()
    {
        var (document, markdown, flow, rows) = Create();
        var words = string.Join(' ', Enumerable.Repeat("slovo", 120));
        markdown.Render([words], 0, 1, LineState.Normal);
        Assert.True(rows.Count > 3);
        var pdf = new PdfText(document.Save());
        var drawn = pdf.Pages[0].Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(rows.Count, drawn.Length);
        Assert.All(drawn, row =>
        {
            Assert.False(row.StartsWith(' ') || row.EndsWith(' '));
            Assert.True(PdfTestFonts.Regular.Measure(row, 10.5) <= flow.Width + 0.01);
        });
        Assert.Equal(words, string.Join(' ', drawn));
    }

    [Fact]
    public void A_word_longer_than_the_column_is_cut()
    {
        var (document, markdown, flow, rows) = Create();
        markdown.Render([new string('x', 400)], 0, 1, LineState.Normal);
        Assert.True(rows.Count >= 3);
        var drawn = new PdfText(document.Save()).Pages[0].Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(400, drawn.Sum(r => r.Length));
        Assert.All(drawn, row => Assert.True(PdfTestFonts.Regular.Measure(row, 10.5) <= flow.Width + 0.01));
    }

    [Fact]
    public void Rows_that_do_not_fit_go_to_the_next_page()
    {
        var (document, markdown, flow, rows) = Create();
        var lines = Enumerable.Range(1, 150).Select(i => "riadok " + i).ToArray();
        markdown.Render(lines, 0, lines.Length, LineState.Normal);
        Assert.Equal(3, document.Pages.Count);
        Assert.All(rows, r => Assert.True(r.Top >= flow.Top - 0.001 && r.Bottom <= flow.Bottom + 0.011));
        var pdf = new PdfText(document.Save());
        Assert.StartsWith("riadok 1\n", pdf.Pages[0]);
        Assert.EndsWith("riadok 150\n", pdf.Pages[2]);
        Assert.Equal(150, pdf.All.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length);
    }

    [Fact]
    public void A_closed_fold_is_one_row_for_its_hidden_lines()
    {
        var (document, markdown, _, rows) = Create();
        var lines = Enumerable.Range(0, 10).Select(i => "> citát " + i).Append("po citáte").ToArray();
        var folds = QuoteFold.Find(lines);
        Assert.Single(folds);
        markdown.Render(lines, 0, lines.Length, LineState.Normal, folds);
        var drawn = new PdfText(document.Save()).Pages[0].Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(["citát 0", "citát 1", "citát 2", "… +7", "po citáte"], drawn);
        Assert.Equal([0, 1, 2, 3, 10], rows.Select(r => r.Line));

        // Open (not among the closed ones): every line.
        var (open, openMarkdown, _, _) = Create();
        openMarkdown.Render(lines, 0, lines.Length, LineState.Normal, []);
        Assert.Equal(11, new PdfText(open.Save()).Pages[0].Split('\n', StringSplitOptions.RemoveEmptyEntries).Length);
    }

    [Fact]
    public void A_part_of_a_text_is_set_from_the_state_given()
    {
        var (document, markdown, _, rows) = Create();
        string[] lines = ["hlavička *nie je* Markdown", "telo **áno**", "", "ďalšia udalosť"];
        markdown.PlainRow(lines[0], PdfTestFonts.Set(document).Bold, 9, PdfColor.Black, 0);
        markdown.Render(lines, 1, 1, LineState.Normal);
        var drawn = new PdfText(document.Save()).Pages[0];
        Assert.Contains("hlavička *nie je* Markdown", drawn);
        Assert.Contains("telo ", drawn);
        Assert.DoesNotContain("**", drawn);
        Assert.DoesNotContain("ďalšia", drawn);
        Assert.Equal([0, 1], rows.Select(r => r.Line));
    }

    [Fact]
    public void A_character_no_font_has_does_not_stop_the_export()
    {
        var (document, markdown, _, _) = Create();
        markdown.Render(["pred 😀 字 po"], 0, 1, LineState.Normal);
        var text = new PdfText(document.Save()).All.Replace("\n", string.Empty);
        Assert.StartsWith("pred ", text);
        Assert.EndsWith(" po", text);
    }
}
