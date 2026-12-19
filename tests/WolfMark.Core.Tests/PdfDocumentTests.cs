using System.Globalization;
using System.Text;
using WolfMark.Core.Pdf;
using WolfMark.Tests.Shared;

namespace WolfMark.Core.Tests;

public sealed class PdfDocumentTests
{
    private static PdfDocument Sample(out PdfFont font)
    {
        var document = new PdfDocument { Title = "Streda – čaj", Created = new DateTimeOffset(2026, 12, 16, 9, 27, 0, TimeSpan.FromHours(1)) };
        font = document.AddFont(PdfTestFonts.Regular);
        var page = document.AddPage();
        page.Text(font, 12, 40, 60, "Žltý kôň – úpěl", new PdfColor(0x22, 0x22, 0x22));
        page.Line(40, 70, 200, 70, 1, PdfColor.Black, dash: 2);
        page.FillRect(40, 80, 20, 10, new PdfColor(255, 0, 0));
        page.Circle(100, 100, 5, PdfColor.Black, PdfColor.White);
        page.Link(40, 50, 100, 14, "https://example.sk/a (b)");
        document.AddPage().Text(font, 12, 40, 60, "druhá strana", PdfColor.Black);
        return document;
    }

    [Fact]
    public void Writes_a_file_whose_table_points_at_its_objects()
    {
        var bytes = Sample(out _).Save();
        var text = Encoding.Latin1.GetString(bytes);
        Assert.StartsWith("%PDF-1.7\n", text);
        Assert.EndsWith("%%EOF\n", text);

        var xref = int.Parse(text[(text.LastIndexOf("startxref\n", StringComparison.Ordinal) + 10)..].Split('\n')[0], CultureInfo.InvariantCulture);
        Assert.StartsWith("xref\n0 ", text[xref..]);
        var lines = text[xref..].Split('\n');
        var count = int.Parse(lines[1].Split(' ')[1], CultureInfo.InvariantCulture);
        Assert.Equal("0000000000 65535 f ", lines[2]);
        for (var id = 1; id < count; id++)
        {
            var offset = int.Parse(lines[2 + id][..10], CultureInfo.InvariantCulture);
            Assert.StartsWith(id.ToString(CultureInfo.InvariantCulture) + " 0 obj\n", text[offset..]);
        }
    }

    [Fact]
    public void The_text_can_be_read_back()
    {
        var pdf = new PdfText(Sample(out _).Save());
        Assert.Equal(2, pdf.Pages.Count);
        Assert.Equal("Žltý kôň – úpěl\n", pdf.Pages[0]);
        Assert.Equal("druhá strana\n", pdf.Pages[1]);
        Assert.Contains("/Count 2", pdf.Raw);
    }

    [Fact]
    public void Embeds_the_font_whole_with_the_widths_of_what_was_drawn()
    {
        var pdf = new PdfText(Sample(out var font).Save());
        Assert.Contains("/BaseFont /Barlow-Regular /Encoding /Identity-H", pdf.Raw);
        var file = pdf.Objects.Single(o => o.Value.Contains("/Length1 ", StringComparison.Ordinal));
        Assert.Equal(font.Font.Data, pdf.Streams[file.Key]);
        var glyph = font.Font.GlyphOf('Ž');
        var width = PdfPage.N(font.Font.AdvanceOf(glyph) * 1000d / font.Font.UnitsPerEm);
        Assert.Contains($"{glyph} [{width}] ", pdf.Raw);
    }

    [Fact]
    public void A_font_nothing_was_drawn_with_is_left_out()
    {
        var document = new PdfDocument();
        document.AddFont(PdfTestFonts.Mono);
        var font = document.AddFont(PdfTestFonts.Regular);
        document.AddPage().Text(font, 10, 10, 10, "a", PdfColor.Black);
        var raw = Encoding.Latin1.GetString(document.Save());
        Assert.DoesNotContain("JetBrainsMono", raw);
        Assert.Same(font, document.AddFont(PdfTestFonts.Regular));
    }

    [Fact]
    public void Draws_from_the_top_left_corner()
    {
        var content = new PdfText(Sample(out _).Save()).ContentOf(0);
        // y 60 from the top of an A4 page is 781.89 from its bottom.
        Assert.Contains("1 0 0 1 40 781.89 Tm", content);
        Assert.Contains("40 751.89 20 10 re f", content);
        Assert.Contains("[2 2] 0 d", content);
    }

    [Fact]
    public void A_link_is_an_annotation_with_the_address_escaped()
    {
        var pdf = new PdfText(Sample(out _).Save());
        Assert.Contains("/Subtype /Link /Rect [40 777.89 140 791.89]", pdf.Raw);
        Assert.Contains(@"/URI (https://example.sk/a%20\(b\))", pdf.Raw);
    }

    [Fact]
    public void Says_its_title_and_time_and_the_same_input_gives_the_same_bytes()
    {
        var bytes = Sample(out _).Save();
        var raw = Encoding.Latin1.GetString(bytes);
        Assert.Contains("/Title <FEFF" + Convert.ToHexString(Encoding.BigEndianUnicode.GetBytes("Streda – čaj")) + ">", raw);
        Assert.Contains("/CreationDate (D:20261216092700+01'00')", raw);
        Assert.Equal(bytes, Sample(out _).Save());
    }

    [Fact]
    public void A_faded_colour_is_lighter()
    {
        Assert.Equal(new PdfColor(128, 128, 128), PdfColor.Black.Faded(0.5));
        Assert.Equal(PdfColor.White, PdfColor.Black.Faded(0));
        Assert.Equal(new PdfColor(10, 20, 30), new PdfColor(10, 20, 30).Faded(1));
    }
}
