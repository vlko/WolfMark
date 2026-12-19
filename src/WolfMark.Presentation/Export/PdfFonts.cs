using WolfMark.Core.Pdf;

namespace WolfMark.App.Export;

/// <summary>
/// The fonts a PDF is set in (M9-06, ADR 0025), bundled with both apps (SIL OFL): Barlow for the text, Barlow
/// Condensed for the times of the day page – as on screen – and JetBrains Mono for code.
/// </summary>
internal sealed record PdfFonts(TrueTypeFont Regular, TrueTypeFont Italic, TrueTypeFont Bold, TrueTypeFont Mono, TrueTypeFont TimeLight, TrueTypeFont TimeRegular)
{
    private static readonly Lock Gate = new();
    private static PdfFonts? _loaded;

    /// <summary>
    /// Opens a bundled font by its file name. The host plugs in where its fonts are (resources of the Avalonia
    /// app); by default they are files in <c>Assets/Fonts</c> beside the app, as the Windows app ships them.
    /// </summary>
    public static Func<string, Stream>? Source { get; set; }

    /// <summary>The fonts, read once. Reads files: not for the UI thread.</summary>
    /// <exception cref="IOException">A font is missing or cannot be read.</exception>
    public static PdfFonts Load()
    {
        lock (Gate)
        {
            return _loaded ??= new PdfFonts(
                Read("Barlow-Regular.ttf"),
                Read("Barlow-Italic.ttf"),
                Read("Barlow-Bold.ttf"),
                Read("JetBrainsMono-Regular.ttf"),
                Read("BarlowCondensed-Light.ttf"),
                Read("BarlowCondensed-Regular.ttf"));
        }
    }

    private static TrueTypeFont Read(string file)
    {
        try
        {
            using var stream = Source is { } source ? source(file) : File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Assets", "Fonts", file));
            using var memory = new MemoryStream();
            stream.CopyTo(memory);
            return TrueTypeFont.Parse(memory.ToArray());
        }
        catch (Exception ex) when (ex is InvalidDataException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            throw new IOException($"The font {file} cannot be read.", ex);
        }
    }
}
