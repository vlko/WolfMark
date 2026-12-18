using WolfMark.Core.Pdf;

namespace WolfMark.Core.Tests;

public sealed class TrueTypeFontTests
{
    [Theory]
    [InlineData("Barlow-Regular.ttf", "Barlow-Regular")]
    [InlineData("Barlow-Italic.ttf", "Barlow-Italic")]
    [InlineData("Barlow-Bold.ttf", "Barlow-Bold")]
    [InlineData("BarlowCondensed-Light.ttf", "BarlowCondensed-Light")]
    [InlineData("BarlowCondensed-Regular.ttf", "BarlowCondensed-Regular")]
    [InlineData("JetBrainsMono-Regular.ttf", "JetBrainsMono-Regular")]
    public void Reads_the_bundled_fonts(string file, string name)
    {
        var font = PdfTestFonts.Load(file);
        Assert.Equal(name, font.PostScriptName);
        Assert.True(font.UnitsPerEm is 1000 or 2048);
        Assert.True(font.Ascent > 0 && font.Descent < 0);
        Assert.True(font.CapHeight > 0 && font.CapHeight < font.Ascent);
        Assert.True(font.GlyphCount > 200);
        // Slovak needs more than the Western code page has.
        foreach (var c in "áäčďéíĺľňóôŕšťúýžÁÄČĎÉÍĹĽŇÓÔŔŠŤÚÝŽ…–·")
        {
            Assert.True(font.Has(c), $"{file} has no '{c}'");
            Assert.True(font.AdvanceOf(font.GlyphOf(c)) > 0);
        }
    }

    [Fact]
    public void Measures_text_by_the_glyphs_advances()
    {
        var font = PdfTestFonts.Regular;
        var one = font.WidthOf('m', 10);
        Assert.True(one is > 5 and < 12);
        Assert.Equal(one * 3, font.Measure("mmm", 10), 6);
        Assert.True(font.WidthOf('i', 10) < one);
        Assert.Equal(font.Measure("ab", 10) * 2, font.Measure("ab", 20), 6);
    }

    [Fact]
    public void A_code_font_is_of_one_width()
    {
        var mono = PdfTestFonts.Mono;
        Assert.True(mono.IsFixedPitch);
        Assert.Equal(mono.WidthOf('i', 10), mono.WidthOf('W', 10));
        Assert.False(PdfTestFonts.Regular.IsFixedPitch);
        Assert.NotEqual(0, PdfTestFonts.Italic.ItalicAngle);
    }

    [Fact]
    public void A_character_the_font_lacks_is_its_missing_glyph()
    {
        var font = PdfTestFonts.Regular;
        Assert.False(font.Has(0x1F600)); // an emoji
        Assert.Equal(0, font.GlyphOf(0x1F600));
        Assert.False(font.Has('字'));
    }

    [Fact]
    public void Rejects_what_is_not_a_font()
    {
        Assert.Throws<InvalidDataException>(() => TrueTypeFont.Parse([1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12]));
        Assert.Throws<InvalidDataException>(() => TrueTypeFont.Parse(new byte[2]));
        var cut = PdfTestFonts.Regular.Data.AsSpan(0, 400).ToArray();
        Assert.Throws<InvalidDataException>(() => TrueTypeFont.Parse(cut));
    }
}
