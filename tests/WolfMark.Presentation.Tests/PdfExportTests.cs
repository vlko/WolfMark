using System.Globalization;
using WolfMark.App;
using WolfMark.App.Export;
using WolfMark.App.ViewModels;
using WolfMark.Core.Notes;
using WolfMark.Core.Tags;
using WolfMark.Tests.Shared;

namespace WolfMark.Presentation.Tests;

/// <summary>M9-06: the day page and a note as a PDF – what is in the file, and that the app writes it where it is told.</summary>
public sealed class PdfExportTests : IAsyncLifetime
{
    private const string Head = "---\nsource: claudecode\n---\n";
    private static readonly DateTime First = new(2021, 3, 9, 9, 27, 0, DateTimeKind.Local);
    private static readonly DateTimeOffset Now = new(2026, 12, 18, 10, 0, 0, TimeSpan.FromHours(1));
    private static readonly CultureInfo Slovak = CultureInfo.GetCultureInfo("sk-SK");
    private readonly string _demo = Directory.CreateTempSubdirectory("wolfmark-pdf-").FullName;
    private readonly string _out = Directory.CreateTempSubdirectory("wolfmark-pdf-out-").FullName;
    private AppHost _host = null!;
    private MainViewModel _vm = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _host = await AppHost.CreateAsync(_demo);
        _vm = new MainViewModel(_host);
        _host.StartBackground();
        await _host.DatabaseReady.WaitAsync(TimeSpan.FromSeconds(30), Ct);
        await _host.Indexer.FullScanAsync(null, Ct);
        await _vm.InitializeAsync();
    }

    public async ValueTask DisposeAsync()
    {
        await _host.DisposeAsync();
        foreach (var directory in new[] { _demo, _out })
        {
            try
            {
                Directory.Delete(directory, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }

    private static int Minutes(string time) => (int.Parse(time[..2], CultureInfo.InvariantCulture) * 60) + int.Parse(time[3..], CultureInfo.InvariantCulture);

    private static DayNote Note(string path, string time, string? tag, string text, string? modified = null) =>
        new(path, Minutes(time), tag, "title of " + path, false, text, modified is null ? null : Minutes(modified));

    private static DayNote Session(string path, string project, string body) =>
        new(path, 0, "ClaudeCode", project, true, Head + "# " + project + "\n\n> Claude Code · /src/" + project + "\n" + body);

    private static string Turn(string from, string to, string duration, string prompt, string rest = "") =>
        $"\n### {from}\n\n{prompt}\n\n> {from} – {to} · {duration}{rest}\n";

    private static DayPdfInput Input(DayPage page, params int[] open) =>
        new(new DateOnly(2026, 12, 16), "Stránka dňa · poznámky 2", page, DayStrip.From(page, null), [(0, 480), (1020, 1440)], open,
            tag => string.IsNullOrEmpty(tag) ? TagPalette.Untagged : TagPalette.ForTag(tag), Now, Slovak);

    private static string[] Drawn(byte[] pdf) => new PdfText(pdf).All.Split('\n', StringSplitOptions.RemoveEmptyEntries);

    private static void Save(string name, byte[] pdf)
    {
        var directory = Path.Combine(AppContext.BaseDirectory, "pdf-samples");
        Directory.CreateDirectory(directory);
        File.WriteAllBytes(Path.Combine(directory, name), pdf);
    }

    /// <summary>Two sessions at once, a note between their prompts and their ends, a turn the user stopped, one still open.</summary>
    private static DayPage BusyDay() => DayPage.Compose(
    [
        Note("a.md", "09:27", "praca", "# Plán na dnes\n\n- [ ] export do PDF\n- [x] šablóny\n\nPoznámka s **tučným** textom.", modified: "15:30"),
        Session("s1.md", "WolfMark", Turn("10:30", "11:40", "1 h 10 min", "Zrefaktoruj indexer a pridaj testy.", " · súbory 2\n> - súbory: `a.cs`, `b.cs`\n>\n> Hotovo: indexer je rozdelený.\n> Druhý riadok odpovede.\n> Tretí riadok.\n> Štvrtý riadok.\n> Piaty riadok.\n> Šiesty riadok.")
            + Turn("13:00", "13:05", "5 min", "Krátky ťah.")),
        Session("s2.md", "Finstat", Turn("10:45", "11:20", "35 min", "Druhé sedenie beží súbežne.")
            + "\n### 16:00\n\nOtvorený ťah bez konca.\n\n> 16:00 – … · nedokončené\n"),
        Note("b.md", "11:00", null, "Poznámka medzi tým\n" + string.Join('\n', Enumerable.Range(1, 12).Select(i => "riadok " + i))),
    ]);

    [Fact]
    public void The_day_is_set_in_the_order_of_its_timeline_with_times_and_headers()
    {
        var page = BusyDay();
        var bytes = DayPagePdf.Render(Input(page), PdfFonts.Load());
        Save("day.pdf", bytes);
        var drawn = Drawn(bytes).ToList();

        Assert.Equal("streda 16. decembra 2026", drawn[0]);
        Assert.Equal("STRÁNKA DŇA · POZNÁMKY 2", drawn[1]);
        // The headers of the events, in the order of the page; each after its time (the minutes, then the hour).
        var headers = page.Sections.Select(s => page.Lines[s.FirstLine]).ToList();
        var at = 0;
        foreach (var (section, header) in page.Sections.Zip(headers))
        {
            var found = drawn.FindIndex(at, d => d == header);
            Assert.True(found > at, $"'{header}' is not after the event before it");
            Assert.Equal(section.Minutes.ToString("00", CultureInfo.InvariantCulture), drawn[found - 2]);
            Assert.Equal(section.Hours.ToString("00", CultureInfo.InvariantCulture), drawn[found - 1]);
            at = found;
        }

        Assert.Contains("Plán na dnes", drawn);
        Assert.Contains("Zrefaktoruj indexer a pridaj testy.", drawn);
        Assert.Contains("WolfMark · 16. 12. 2026", drawn);
        Assert.Contains("1 / 1", drawn);
        Assert.DoesNotContain(drawn, d => d.Contains("**", StringComparison.Ordinal) || d.StartsWith('#') || d.StartsWith('>'));
    }

    [Fact]
    public void What_is_folded_on_screen_is_folded_and_what_was_opened_is_whole()
    {
        var page = BusyDay();
        var note = Assert.Single(page.Folds); // the long note of 11:00
        var quote = Assert.Single(WolfMark.Core.Markdown.QuoteFold.Find(page.Lines));

        var folded = Drawn(DayPagePdf.Render(Input(page), PdfFonts.Load()));
        Assert.Contains("… +" + note.HiddenCount.ToString(CultureInfo.InvariantCulture), folded);
        Assert.Contains("… +" + quote.HiddenCount.ToString(CultureInfo.InvariantCulture), folded);
        Assert.DoesNotContain("riadok 12", folded);
        Assert.DoesNotContain("Šiesty riadok.", folded);

        var open = Drawn(DayPagePdf.Render(Input(page, note.FirstLine), PdfFonts.Load()));
        Assert.Contains("riadok 12", open);
        Assert.DoesNotContain("Šiesty riadok.", open); // the answer's quote is another fold
        Assert.DoesNotContain("… +" + note.HiddenCount.ToString(CultureInfo.InvariantCulture), open);

        var all = Drawn(DayPagePdf.Render(Input(page, note.FirstLine, quote.FirstLine), PdfFonts.Load()));
        Assert.Contains("Šiesty riadok.", all);
        Assert.DoesNotContain(all, d => d.StartsWith("… +", StringComparison.Ordinal));
    }

    [Fact]
    public void Lanes_and_the_strip_are_drawn_in_the_colours_of_the_tags()
    {
        var page = BusyDay();
        Assert.Equal(2, page.LaneCount);
        var content = new PdfText(DayPagePdf.Render(Input(page), PdfFonts.Load())).ContentOf(0);
        static string N(byte v) => Math.Round(v / 255d, 3).ToString("0.###", CultureInfo.InvariantCulture);
        static string Rgb(TagColor c, string op) => $"{N(c.R)} {N(c.G)} {N(c.B)} {op}";
        var claude = TagPalette.ForTag("ClaudeCode");
        Assert.Contains(Rgb(claude, "RG 2 w"), content);        // a lane
        Assert.Contains("[1.6 1.6] 0 d", content);               // the dashed tail of the open turn
        Assert.Contains(Rgb(claude, "rg"), content);             // a band of the strip, a dot
        Assert.Contains(Rgb(TagPalette.ForTag("praca"), "rg"), content);
        Assert.Contains(Rgb(TagPalette.Untagged, "rg"), content);
    }

    [Fact]
    public void A_long_day_runs_over_pages_and_every_page_says_which_it_is()
    {
        var notes = Enumerable.Range(0, 40).Select(i => Note($"n{i}.md", $"{8 + (i / 4):00}:{i % 4 * 10:00}", "praca", $"# Poznámka {i}\n\nprvý\ndruhý\ntretí")).ToList();
        var pdf = new PdfText(DayPagePdf.Render(Input(DayPage.Compose(notes)), PdfFonts.Load()));
        Assert.True(pdf.Pages.Count >= 3);
        for (var i = 0; i < pdf.Pages.Count; i++)
        {
            Assert.Contains($"{i + 1} / {pdf.Pages.Count}\n", pdf.Pages[i]);
        }

        Assert.Contains("Poznámka 39", pdf.Pages[^1] + pdf.Pages[^2]);
    }

    [Fact]
    public void An_empty_day_is_a_page_with_its_date()
    {
        var drawn = Drawn(DayPagePdf.Render(Input(DayPage.Empty) with { Summary = string.Empty }, PdfFonts.Load()));
        Assert.Equal("streda 16. decembra 2026", drawn[0]);
    }

    [Fact]
    public void A_note_is_set_whole_under_its_day_tag_and_time()
    {
        var text = "---\ntags: [x]\n---\n# Nadpis\n\n" + string.Join('\n', Enumerable.Range(1, 20).Select(i => "> citát " + i));
        var input = new NotePdfInput("praca_1403.md", new DateTime(2026, 12, 16, 14, 3, 0), "praca", TagPalette.ForTag("praca"), text, Now, Slovak);
        var bytes = NotePdf.Render(input, PdfFonts.Load());
        Save("note.pdf", bytes);
        var drawn = Drawn(bytes);
        Assert.Equal("streda 16. decembra 2026", drawn[0]);
        Assert.Equal("praca · 14:03", drawn[1]);
        Assert.Equal("Nadpis", drawn[2]);
        Assert.Contains("citát 20", drawn); // nothing folded
        Assert.DoesNotContain(drawn, d => d.Contains("tags:", StringComparison.Ordinal));
        Assert.Contains("/Title <FEFF", new PdfText(bytes).Raw);
    }

    [Fact]
    public void A_file_that_is_not_a_note_of_a_day_goes_by_its_name()
    {
        var input = new NotePdfInput("README.md", null, "Bez tagu", TagPalette.Untagged, "text", Now, Slovak);
        Assert.Equal(["README.md", "text", "WolfMark · README.md", "1 / 1"], Drawn(NotePdf.Render(input, PdfFonts.Load())));
    }

    [Theory]
    [InlineData("2026/12/16/praca_1403.md", "2026-12-16_praca_1403.pdf")]
    [InlineData("2026/12/16/1403.md", "2026-12-16_1403.pdf")]
    [InlineData("2026/12/16/ClaudeCode_0930-PC.md", "2026-12-16_ClaudeCode_0930-PC.pdf")]
    [InlineData("inbox/README.md", "README.pdf")]
    public void The_offered_name_says_the_day_and_the_note(string note, string expected) =>
        Assert.Equal(expected, PdfExport.SuggestName(note));

    [Fact]
    public void The_offered_name_of_a_day_is_its_date() =>
        Assert.Equal("2026-12-16.pdf", PdfExport.SuggestName(new DateOnly(2026, 12, 16)));

    [Fact]
    public async Task The_app_exports_a_note_with_its_picture()
    {
        var path = await _host.Engine.CreateAsync(First, "praca", "# S obrázkom\n\n![foto](assets/foto.png)\n![nie je](assets/nie-je.png)\n![mimo](../../../../mimo.png)\n\nkoniec", Ct);
        var assets = Path.Combine(_host.Engine.GetDayDirectory(DateOnly.FromDateTime(First)), "assets");
        Directory.CreateDirectory(assets);
        await File.WriteAllBytesAsync(Path.Combine(assets, "foto.png"), Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg=="), Ct);
        var target = Path.Combine(_out, "note.pdf");

        await _vm.ExportNoteAsync(path.RelativePath, target);

        Assert.Null(_vm.ErrorNotice);
        Assert.Contains("note.pdf", _vm.StatusNotice);
        var pdf = new PdfText(await File.ReadAllBytesAsync(target, Ct));
        Assert.Contains("S obrázkom", pdf.All);
        Assert.Contains("koniec", pdf.All);
        Assert.Contains("/Im1 Do", pdf.ContentOf(0));
        Assert.DoesNotContain("/Im2", pdf.Raw);
        Assert.DoesNotContain("foto\n", pdf.All);
        Assert.Contains("nie je", pdf.All); // no file: the link's text
        Assert.Contains("mimo", pdf.All);   // outside the notes' folder: never read
        Assert.Empty(Directory.GetFiles(_out, ".*"));  // no temp file left
    }

    [Fact]
    public async Task The_app_exports_the_day_page_it_shows_and_changes_no_note()
    {
        var note = await _host.Engine.CreateAsync(First, "praca", "# Plán\n\n" + string.Join('\n', Enumerable.Range(1, 12).Select(i => "riadok " + i)), Ct);
        File.SetLastWriteTime(_host.Engine.GetFullPath(note), First);
        var session = await _host.Engine.CreateAsync(First.AddHours(1), "ClaudeCode", "---\nsource: claudecode\nsession: abc\n---\n# WolfMark\n\n> Claude Code · /src/WolfMark · abc\n" + Turn("10:30", "11:40", "1 h 10 min", "Zrefaktoruj indexer."), Ct);
        File.SetLastWriteTime(_host.Engine.GetFullPath(session), First.AddHours(1));
        await _host.Indexer.FullScanAsync(null, Ct);
        await _vm.SelectDayAsync(DateOnly.FromDateTime(First));
        var before = Directory.GetFiles(_host.Engine.GetDayDirectory(DateOnly.FromDateTime(First))).Select(f => (f, File.GetLastWriteTimeUtc(f))).ToList();
        await _vm.ExportDayPageAsync(Path.Combine(_out, "closed.pdf"), []); // the day page is not open: nothing to export
        Assert.False(File.Exists(Path.Combine(_out, "closed.pdf")));

        await _vm.ToggleDayPageAsync();
        var target = Path.Combine(_out, _vm.DayPagePdfName);
        await _vm.ExportDayPageAsync(target, []);
        Assert.Null(_vm.ErrorNotice);
        Assert.Equal("2021-03-09.pdf", Path.GetFileName(target));
        var folded = new PdfText(await File.ReadAllBytesAsync(target, Ct)).All;
        Assert.Contains("Zrefaktoruj indexer.", folded);
        Assert.Contains("1 h 10 min", folded);
        Assert.DoesNotContain("riadok 12", folded);

        var fold = Assert.Single(_vm.Day.Page.Folds);
        await _vm.ExportDayPageAsync(target, [fold.FirstLine]);
        Assert.Contains("riadok 12", new PdfText(await File.ReadAllBytesAsync(target, Ct)).All);
        Assert.Equal(before, Directory.GetFiles(_host.Engine.GetDayDirectory(DateOnly.FromDateTime(First))).Select(f => (f, File.GetLastWriteTimeUtc(f))).ToList());
    }

    [Fact]
    public async Task A_place_that_cannot_be_written_is_said_not_thrown()
    {
        var path = await _host.Engine.CreateAsync(First, "praca", "text", Ct);
        var blocked = Path.Combine(_out, "file");
        await File.WriteAllTextAsync(blocked, "x", Ct);

        await _vm.ExportNoteAsync(path.RelativePath, Path.Combine(blocked, "note.pdf")); // a file where a folder should be

        Assert.NotNull(_vm.ErrorNotice);
    }
}
