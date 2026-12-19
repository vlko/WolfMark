using System.Globalization;
using WolfMark.Core.Markdown;
using WolfMark.Core.Pdf;
using WolfMark.Core.Tags;

namespace WolfMark.App.Export;

/// <summary>What the two exports share: the sheet's margins, the fonts added to a document, pictures, the footer.</summary>
internal static class PdfPaper
{
    public const double MarginX = 46;
    public const double MarginTop = 48;
    public const double MarginBottom = 56;

    /// <summary>A picture file past this is not put into a PDF.</summary>
    private const long MaxImageBytes = 40 * 1024 * 1024;

    public static PdfColor Color(TagColor c) => new(c.R, c.G, c.B);

    public static PdfFontSet Add(PdfDocument document, PdfFonts fonts) =>
        new(document.AddFont(fonts.Regular), document.AddFont(fonts.Italic), document.AddFont(fonts.Bold), document.AddFont(fonts.Mono));

    /// <summary>
    /// The pictures of image links, each read once: only local files inside the notes' folder
    /// (<see cref="MarkdownImageLink.TryResolveLocal"/>), as the editor shows them. Reads files.
    /// </summary>
    public static Func<string, PdfImageRef?> Images(PdfDocument document, string? noteDirectory, string notesRoot)
    {
        var known = new Dictionary<string, PdfImageRef?>(StringComparer.Ordinal);
        return url =>
        {
            if (known.TryGetValue(url, out var image))
            {
                return image;
            }

            image = null;
            if (noteDirectory is not null && MarkdownImageLink.TryResolveLocal(noteDirectory, notesRoot, url, out var path))
            {
                try
                {
                    var file = new FileInfo(path);
                    if (file.Exists && file.Length <= MaxImageBytes && PdfImage.TryLoad(File.ReadAllBytes(path)) is { } loaded)
                    {
                        image = document.AddImage(loaded);
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // A picture that cannot be read: the link's text stays.
                }
            }

            known[url] = image;
            return image;
        };
    }

    /// <summary>Under every page: what the document is, and "2 / 5".</summary>
    public static void Footer(PdfDocument document, PdfFont font, string text, PdfColor color)
    {
        const double Size = 8;
        var y = document.PageHeight - 30;
        for (var i = 0; i < document.Pages.Count; i++)
        {
            var page = document.Pages[i];
            page.Text(font, Size, MarginX, y, text, color);
            var number = (i + 1).ToString(CultureInfo.InvariantCulture) + " / " + document.Pages.Count.ToString(CultureInfo.InvariantCulture);
            page.Text(font, Size, document.PageWidth - MarginX - font.Font.Measure(number, Size), y, number, color);
        }
    }
}
