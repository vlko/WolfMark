using System.Globalization;
using WolfMark.Core.Notes;
using WolfMark.Core.Pdf;
using WolfMark.Storage;

namespace WolfMark.App.Export;

/// <summary>
/// Export to PDF (M9-06, ADR 0025): the day page as it is shown, or one note. Reads the fonts, the note and its
/// pictures and writes the file – all off the UI thread; the file is written whole or not at all
/// (<see cref="AtomicFile"/>). Nothing in the notes' folder is changed.
/// </summary>
internal sealed class PdfExport(AppHost host)
{
    public const string Extension = ".pdf";

    /// <summary>"2026-12-16.pdf" – the day page of a day.</summary>
    public static string SuggestName(DateOnly day) => day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + Extension;

    /// <summary>"2026-12-16_praca_1403.pdf" – a note of a day; any other file keeps its own name.</summary>
    public static string SuggestName(string relativePath)
    {
        if (NotePath.TryParse(relativePath, out var path) && path is { IsStandard: true, Date: { } date })
        {
            return date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + "_" + Path.GetFileNameWithoutExtension(path.FileName) + Extension;
        }

        var name = Path.GetFileNameWithoutExtension(relativePath.Replace('\\', '/').Split('/')[^1]);
        return (name.Length > 0 ? name : "note") + Extension;
    }

    /// <summary>The day page into a file. <paramref name="input"/> is what the page shows now (taken on the UI thread).</summary>
    public Task ExportDayAsync(DayPdfInput input, string target, CancellationToken ct) => Task.Run(
        async () =>
        {
            var root = host.Engine.Root;
            var directory = host.Engine.GetDayDirectory(input.Day); // image links of the day's notes resolve against its folder
            var bytes = DayPagePdf.Render(input, PdfFonts.Load(), document => PdfPaper.Images(document, directory, root));
            ct.ThrowIfCancellationRequested();
            await AtomicFile.WriteAllBytesAsync(target, bytes, overwrite: true, ct).ConfigureAwait(false);
        },
        ct);

    /// <summary>One note into a file.</summary>
    /// <exception cref="FileNotFoundException">The note is not there (any more).</exception>
    public Task ExportNoteAsync(string relativePath, string tagLabel, string target, CancellationToken ct) => Task.Run(
        async () =>
        {
            if (!NotePath.TryParse(relativePath, out var path))
            {
                throw new FileNotFoundException("Not a note.", relativePath);
            }

            var text = await host.Engine.ReadAsync(path, ct).ConfigureAwait(false);
            var input = new NotePdfInput(
                path.FileName,
                path.CreatedAt,
                string.IsNullOrEmpty(path.Tag) ? tagLabel : path.Tag,
                host.Tags.GetColor(path.Tag),
                text,
                host.Time.GetLocalNow(),
                CultureInfo.CurrentCulture);
            var root = host.Engine.Root;
            var directory = Path.GetDirectoryName(host.Engine.GetFullPath(relativePath));
            var bytes = NotePdf.Render(input, PdfFonts.Load(), document => PdfPaper.Images(document, directory, root));
            ct.ThrowIfCancellationRequested();
            await AtomicFile.WriteAllBytesAsync(target, bytes, overwrite: true, ct).ConfigureAwait(false);
        },
        ct);
}
