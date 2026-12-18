using WolfMark.Core.Pdf;

namespace WolfMark.Core.Tests;

/// <summary>The bundled fonts, as the tests' output folder holds them (linked from the app's assets).</summary>
internal static class PdfTestFonts
{
    public static TrueTypeFont Load(string file) => TrueTypeFont.Parse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "fonts", file)));

    public static TrueTypeFont Regular { get; } = Load("Barlow-Regular.ttf");

    public static TrueTypeFont Italic { get; } = Load("Barlow-Italic.ttf");

    public static TrueTypeFont Bold { get; } = Load("Barlow-Bold.ttf");

    public static TrueTypeFont Mono { get; } = Load("JetBrainsMono-Regular.ttf");

    public static PdfFontSet Set(PdfDocument document) =>
        new(document.AddFont(Regular), document.AddFont(Italic), document.AddFont(Bold), document.AddFont(Mono));
}
