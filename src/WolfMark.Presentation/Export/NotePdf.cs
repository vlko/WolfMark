using System.Globalization;
using WolfMark.Core.Markdown;
using WolfMark.Core.Pdf;
using WolfMark.Core.Tags;

namespace WolfMark.App.Export;

/// <summary>What the PDF of one note is made of.</summary>
/// <param name="Created">When the note was created, from its name; null for a file that is not a note of a day.</param>
/// <param name="Tag">The tag as shown ("No tag" for none).</param>
/// <param name="Text">The note as it is on disk.</param>
internal sealed record NotePdfInput(string FileName, DateTime? Created, string Tag, TagColor TagColor, string Text, DateTimeOffset Now, CultureInfo Culture);

/// <summary>
/// One note as a PDF (M9-06, ADR 0025): its day, time and tag on top, then the whole text set as the editor shows
/// it – nothing folded, front matter left out. Pure but for the pictures the caller's reader brings.
/// </summary>
internal static class NotePdf
{
    public static byte[] Render(NotePdfInput input, PdfFonts fonts, Func<PdfDocument, Func<string, PdfImageRef?>>? images = null)
    {
        var style = new PdfMarkdownStyle();
        var title = input.Created is { } created ? created.ToString("d", input.Culture) + " " + created.ToString("t", input.Culture) + " · " + input.Tag : input.FileName;
        var document = new PdfDocument { Title = title, Created = input.Now };
        var set = PdfPaper.Add(document, fonts);
        var flow = new PdfFlow(document, PdfPaper.MarginX, PdfPaper.MarginTop, PdfPaper.MarginX, PdfPaper.MarginBottom);
        var markdown = new PdfMarkdown(flow, set, style) { ImageOf = images?.Invoke(document) };

        // The head: the day large, under it the tag's colour, the tag and the time.
        var heading = input.Created is { } day ? day.ToString("D", input.Culture) : input.FileName;
        markdown.PlainRow(heading, set.Bold, 16, style.Ink, 0);
        if (input.Created is { } time)
        {
            const double Size = 9.5;
            var top = markdown.Place(Size * 1.7, 0);
            flow.Page.FillRect(flow.Left, top + 3.2, 7, 7, PdfPaper.Color(input.TagColor));
            flow.Page.Text(set.Regular, Size, flow.Left + 12, top + 10, input.Tag + " · " + time.ToString("t", input.Culture), style.Muted);
        }

        var rule = markdown.Place(14, 0);
        flow.Page.Line(flow.Left, rule + 5, flow.Right, rule + 5, 1.2, style.Ink);

        var lines = input.Text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n');
        var count = lines.Length;
        while (count > 0 && string.IsNullOrWhiteSpace(lines[count - 1]))
        {
            count--;
        }

        markdown.Render(lines, 0, count, LineState.DocumentStart);
        PdfPaper.Footer(document, set.Regular, "WolfMark · " + title, style.Muted);
        return document.Save();
    }
}
