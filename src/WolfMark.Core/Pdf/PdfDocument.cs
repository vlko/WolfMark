using System.Globalization;
using System.Text;

namespace WolfMark.Core.Pdf;

/// <summary>sRGB colour of something drawn in a PDF.</summary>
public readonly record struct PdfColor(byte R, byte G, byte B)
{
    public static PdfColor Black { get; } = new(0, 0, 0);

    public static PdfColor White { get; } = new(255, 255, 255);

    /// <summary>This colour over white at an opacity: the PDF has no see-through paint, a band drawn fainter is a lighter one.</summary>
    public PdfColor Faded(double opacity)
    {
        static byte Mix(byte c, double o) => (byte)Math.Round(255 - ((255 - c) * Math.Clamp(o, 0, 1)));
        return new PdfColor(Mix(R, opacity), Mix(G, opacity), Mix(B, opacity));
    }
}

/// <summary>A font of a document: remembers the glyphs drawn with it, for the widths and the text behind them.</summary>
public sealed class PdfFont
{
    internal PdfFont(TrueTypeFont font, int index)
    {
        Font = font;
        Name = "F" + (index + 1).ToString(CultureInfo.InvariantCulture);
    }

    public TrueTypeFont Font { get; }

    internal string Name { get; }

    /// <summary>Glyph → the text it stood for (the first one seen).</summary>
    internal SortedDictionary<ushort, string> Used { get; } = [];
}

/// <summary>A picture added to a document; drawn with <see cref="PdfPage.Image"/> as often as needed.</summary>
public sealed class PdfImageRef
{
    internal PdfImageRef(PdfImage image, int index)
    {
        Image = image;
        Name = "Im" + (index + 1).ToString(CultureInfo.InvariantCulture);
    }

    public PdfImage Image { get; }

    internal string Name { get; }
}

/// <summary>
/// A page being drawn. Coordinates are points from the page's top left corner, y downwards – as the layout
/// thinks; the page turns them into the PDF's own (from the bottom left).
/// </summary>
public sealed class PdfPage
{
    private readonly StringBuilder _content = new();
    private readonly double _height;

    internal PdfPage(double width, double height)
    {
        Width = width;
        _height = height;
    }

    public double Width { get; }

    public double Height => _height;

    internal StringBuilder Content => _content;

    internal List<(double X, double Y, double W, double H, string Uri)> Links { get; } = [];

    internal HashSet<PdfFont> Fonts { get; } = [];

    internal HashSet<PdfImageRef> Images { get; } = [];

    /// <summary>Text on one line, its baseline at <paramref name="baseline"/>. Characters the font has no glyph for are its "missing" box.</summary>
    public void Text(PdfFont font, double size, double x, double baseline, ReadOnlySpan<char> text, PdfColor color)
    {
        if (text.IsEmpty)
        {
            return;
        }

        Fonts.Add(font);
        Fill(color);
        _content.Append("BT /").Append(font.Name).Append(' ').Append(N(size)).Append(" Tf 1 0 0 1 ").Append(N(x)).Append(' ').Append(N(_height - baseline)).Append(" Tm <");
        foreach (var rune in text.EnumerateRunes())
        {
            var glyph = font.Font.GlyphOf(rune.Value);
            font.Used.TryAdd(glyph, rune.ToString());
            _content.Append(glyph.ToString("X4", CultureInfo.InvariantCulture));
        }

        _content.Append("> Tj ET\n");
    }

    public void Line(double x1, double y1, double x2, double y2, double width, PdfColor color, bool round = false, double dash = 0)
    {
        Stroke(color, width, round, dash);
        _content.Append(N(x1)).Append(' ').Append(N(_height - y1)).Append(" m ").Append(N(x2)).Append(' ').Append(N(_height - y2)).Append(" l S\n");
        if (dash > 0)
        {
            _content.Append("[] 0 d\n");
        }
    }

    public void FillRect(double x, double y, double width, double height, PdfColor color)
    {
        if (width <= 0 || height <= 0)
        {
            return;
        }

        Fill(color);
        Rect(x, y, width, height);
        _content.Append(" f\n");
    }

    public void StrokeRect(double x, double y, double width, double height, double lineWidth, PdfColor color)
    {
        Stroke(color, lineWidth, false, 0);
        Rect(x, y, width, height);
        _content.Append(" S\n");
    }

    /// <summary>A circle: filled, stroked or both.</summary>
    public void Circle(double cx, double cy, double radius, PdfColor? fill, PdfColor? stroke = null, double lineWidth = 1)
    {
        if (fill is null && stroke is null)
        {
            return;
        }

        if (fill is { } f)
        {
            Fill(f);
        }

        if (stroke is { } s)
        {
            Stroke(s, lineWidth, false, 0);
        }

        const double K = 0.5522847498;
        var (y, k) = (_height - cy, radius * K);
        _content.Append(N(cx + radius)).Append(' ').Append(N(y)).Append(" m ");
        Curve(cx + radius, y + k, cx + k, y + radius, cx, y + radius);
        Curve(cx - k, y + radius, cx - radius, y + k, cx - radius, y);
        Curve(cx - radius, y - k, cx - k, y - radius, cx, y - radius);
        Curve(cx + k, y - radius, cx + radius, y - k, cx + radius, y);
        _content.Append(fill is not null && stroke is not null ? "b\n" : fill is not null ? "f\n" : "s\n");
    }

    /// <summary>The picture in the box, turned as its orientation says.</summary>
    public void Image(PdfImageRef image, double x, double y, double width, double height)
    {
        Images.Add(image);
        var bottom = _height - y - height;
        // The unit square of the picture → the box; a picture on its side is turned within it.
        var matrix = image.Image.Orientation switch
        {
            3 or 4 => (-width, 0d, 0d, -height, x + width, bottom + height),
            6 or 5 => (0d, -height, width, 0d, x, bottom + height),
            8 or 7 => (0d, height, -width, 0d, x + width, bottom),
            _ => (width, 0d, 0d, height, x, bottom),
        };
        _content.Append("q ").Append(N(matrix.Item1)).Append(' ').Append(N(matrix.Item2)).Append(' ').Append(N(matrix.Item3)).Append(' ')
            .Append(N(matrix.Item4)).Append(' ').Append(N(matrix.Item5)).Append(' ').Append(N(matrix.Item6)).Append(" cm /").Append(image.Name).Append(" Do Q\n");
    }

    /// <summary>The box leads to a web address when clicked.</summary>
    public void Link(double x, double y, double width, double height, string uri)
    {
        if (width > 0 && height > 0 && uri.Length > 0)
        {
            Links.Add((x, y, width, height, uri));
        }
    }

    private void Curve(double x1, double y1, double x2, double y2, double x3, double y3) =>
        _content.Append(N(x1)).Append(' ').Append(N(y1)).Append(' ').Append(N(x2)).Append(' ').Append(N(y2)).Append(' ').Append(N(x3)).Append(' ').Append(N(y3)).Append(" c ");

    private void Rect(double x, double y, double width, double height) =>
        _content.Append(N(x)).Append(' ').Append(N(_height - y - height)).Append(' ').Append(N(width)).Append(' ').Append(N(height)).Append(" re");

    private void Fill(PdfColor c) => _content.Append(N(c.R / 255d)).Append(' ').Append(N(c.G / 255d)).Append(' ').Append(N(c.B / 255d)).Append(" rg\n");

    private void Stroke(PdfColor c, double width, bool round, double dash)
    {
        _content.Append(N(c.R / 255d)).Append(' ').Append(N(c.G / 255d)).Append(' ').Append(N(c.B / 255d)).Append(" RG ")
            .Append(N(width)).Append(" w ").Append(round ? "1 J\n" : "0 J\n");
        if (dash > 0)
        {
            _content.Append('[').Append(N(dash)).Append(' ').Append(N(dash)).Append("] 0 d\n");
        }
    }

    internal static string N(double value) => (Math.Round(value, 3) + 0d).ToString("0.###", CultureInfo.InvariantCulture);
}

/// <summary>
/// A PDF written by hand (M9-06, ADR 0025): pages of text, lines, rectangles, circles and pictures – what the
/// export of a note and of the day page draws. No dependency, no reflection; the same bytes on every system.
/// Text is drawn with embedded TrueType fonts (the whole file, addressed by glyph) and carries the characters
/// behind the glyphs, so it can be searched and copied. Pure: <see cref="Save"/> returns the file.
/// </summary>
public sealed class PdfDocument
{
    public const double A4Width = 595.28;
    public const double A4Height = 841.89;

    private readonly List<PdfPage> _pages = [];
    private readonly List<PdfFont> _fonts = [];
    private readonly List<PdfImageRef> _images = [];
    private readonly Dictionary<TrueTypeFont, PdfFont> _fontOf = [];

    public PdfDocument(double pageWidth = A4Width, double pageHeight = A4Height)
    {
        PageWidth = pageWidth;
        PageHeight = pageHeight;
    }

    public double PageWidth { get; }

    public double PageHeight { get; }

    public string Title { get; set; } = string.Empty;

    /// <summary>The time written into the file; the caller's clock, so that the same input gives the same bytes.</summary>
    public DateTimeOffset Created { get; set; } = DateTimeOffset.UnixEpoch;

    public IReadOnlyList<PdfPage> Pages => _pages;

    public PdfFont AddFont(TrueTypeFont font)
    {
        if (!_fontOf.TryGetValue(font, out var added))
        {
            added = new PdfFont(font, _fonts.Count);
            _fonts.Add(added);
            _fontOf[font] = added;
        }

        return added;
    }

    public PdfImageRef AddImage(PdfImage image)
    {
        var added = new PdfImageRef(image, _images.Count);
        _images.Add(added);
        return added;
    }

    public PdfPage AddPage()
    {
        var page = new PdfPage(PageWidth, PageHeight);
        _pages.Add(page);
        return page;
    }

    public byte[] Save()
    {
        var output = new MemoryStream();
        var offsets = new List<long> { 0 };

        int Reserve()
        {
            offsets.Add(0);
            return offsets.Count - 1;
        }

        void Ascii(string text) => output.Write(Encoding.Latin1.GetBytes(text));

        void Begin(int id)
        {
            offsets[id] = output.Position;
            Ascii(id.ToString(CultureInfo.InvariantCulture) + " 0 obj\n");
        }

        void Object(int id, string body)
        {
            Begin(id);
            Ascii(body + "\nendobj\n");
        }

        void Stream(int id, string dictionary, ReadOnlySpan<byte> data)
        {
            Begin(id);
            Ascii("<< " + dictionary + " /Length " + data.Length.ToString(CultureInfo.InvariantCulture) + " >>\nstream\n");
            output.Write(data);
            Ascii("\nendstream\nendobj\n");
        }

        Ascii("%PDF-1.7\n%\u00E2\u00E3\u00CF\u00D3\n");
        var catalog = Reserve();
        var pagesId = Reserve();
        var info = Reserve();

        // Fonts that drew something; one that was only measured with is not embedded.
        var fontIds = new Dictionary<PdfFont, int>();
        foreach (var font in _fonts.Where(f => f.Used.Count > 0))
        {
            var (type0, cid, descriptor, file, unicode) = (Reserve(), Reserve(), Reserve(), Reserve(), Reserve());
            fontIds[font] = type0;
            var ttf = font.Font;
            var scale = 1000d / ttf.UnitsPerEm;
            string S(double units) => PdfPage.N(units * scale);
            var baseFont = "/" + ttf.PostScriptName;
            Object(type0, $"<< /Type /Font /Subtype /Type0 /BaseFont {baseFont} /Encoding /Identity-H /DescendantFonts [{cid} 0 R] /ToUnicode {unicode} 0 R >>");
            var widths = new StringBuilder();
            foreach (var glyph in font.Used.Keys)
            {
                widths.Append(glyph.ToString(CultureInfo.InvariantCulture)).Append(" [").Append(S(ttf.AdvanceOf(glyph))).Append("] ");
            }

            Object(cid, $"<< /Type /Font /Subtype /CIDFontType2 /BaseFont {baseFont} /CIDSystemInfo << /Registry (Adobe) /Ordering (Identity) /Supplement 0 >> "
                + $"/FontDescriptor {descriptor} 0 R /DW 1000 /W [ {widths}] /CIDToGIDMap /Identity >>");
            var flags = 4 | (ttf.IsFixedPitch ? 1 : 0) | (ttf.ItalicAngle != 0 ? 64 : 0); // symbolic: glyphs are addressed directly
            var b = ttf.Bounds;
            Object(descriptor, $"<< /Type /FontDescriptor /FontName {baseFont} /Flags {flags} /FontBBox [{S(b.XMin)} {S(b.YMin)} {S(b.XMax)} {S(b.YMax)}] "
                + $"/ItalicAngle {PdfPage.N(ttf.ItalicAngle)} /Ascent {S(ttf.Ascent)} /Descent {S(ttf.Descent)} /CapHeight {S(ttf.CapHeight)} /StemV 80 /FontFile2 {file} 0 R >>");
            Stream(file, "/Filter /FlateDecode /Length1 " + ttf.Data.Length.ToString(CultureInfo.InvariantCulture), PdfImage.Deflate(ttf.Data));
            Stream(unicode, "/Filter /FlateDecode", PdfImage.Deflate(Encoding.ASCII.GetBytes(ToUnicode(font))));
        }

        var imageIds = new Dictionary<PdfImageRef, int>();
        foreach (var image in _images)
        {
            var id = Reserve();
            imageIds[image] = id;
            var img = image.Image;
            var mask = string.Empty;
            if (img.Alpha is { } alpha)
            {
                var maskId = Reserve();
                Stream(maskId, $"/Type /XObject /Subtype /Image /Width {img.Width} /Height {img.Height} /ColorSpace /DeviceGray /BitsPerComponent 8 /Filter /FlateDecode", alpha);
                mask = $" /SMask {maskId} 0 R";
            }

            var parms = img.DecodeParms is null ? string.Empty : " /DecodeParms " + img.DecodeParms;
            Stream(id, $"/Type /XObject /Subtype /Image /Width {img.Width} /Height {img.Height} /ColorSpace {img.ColorSpace} /BitsPerComponent {img.BitsPerComponent} /Filter {img.Filter}{parms}{mask}", img.Data);
        }

        var kids = new StringBuilder();
        foreach (var page in _pages)
        {
            var (pageId, contentId) = (Reserve(), Reserve());
            kids.Append(pageId.ToString(CultureInfo.InvariantCulture)).Append(" 0 R ");
            Stream(contentId, "/Filter /FlateDecode", PdfImage.Deflate(Encoding.ASCII.GetBytes(page.Content.ToString())));
            var resources = new StringBuilder("<< /Font << ");
            foreach (var font in _fonts.Where(page.Fonts.Contains))
            {
                resources.Append('/').Append(font.Name).Append(' ').Append(fontIds[font].ToString(CultureInfo.InvariantCulture)).Append(" 0 R ");
            }

            resources.Append(">> /XObject << ");
            foreach (var image in _images.Where(page.Images.Contains))
            {
                resources.Append('/').Append(image.Name).Append(' ').Append(imageIds[image].ToString(CultureInfo.InvariantCulture)).Append(" 0 R ");
            }

            resources.Append(">> >>");
            var annotations = new StringBuilder();
            foreach (var link in page.Links)
            {
                var id = Reserve();
                annotations.Append(id.ToString(CultureInfo.InvariantCulture)).Append(" 0 R ");
                var rect = $"{PdfPage.N(link.X)} {PdfPage.N(page.Height - link.Y - link.H)} {PdfPage.N(link.X + link.W)} {PdfPage.N(page.Height - link.Y)}";
                Object(id, $"<< /Type /Annot /Subtype /Link /Rect [{rect}] /Border [0 0 0] /A << /S /URI /URI {Literal(link.Uri)} >> >>");
            }

            var annots = annotations.Length > 0 ? $" /Annots [ {annotations}]" : string.Empty;
            Object(pageId, $"<< /Type /Page /Parent {pagesId} 0 R /MediaBox [0 0 {PdfPage.N(page.Width)} {PdfPage.N(page.Height)}] /Resources {resources} /Contents {contentId} 0 R{annots} >>");
        }

        Object(pagesId, $"<< /Type /Pages /Kids [ {kids}] /Count {_pages.Count} >>");
        Object(catalog, $"<< /Type /Catalog /Pages {pagesId} 0 R >>");
        var offset = Created.Offset;
        var zone = offset == TimeSpan.Zero ? "Z" : (offset < TimeSpan.Zero ? "-" : "+") + Math.Abs(offset.Hours).ToString("00", CultureInfo.InvariantCulture) + "'" + Math.Abs(offset.Minutes).ToString("00", CultureInfo.InvariantCulture) + "'";
        Object(info, $"<< /Title {Utf16(Title)} /Creator (WolfMark) /Producer (WolfMark) /CreationDate (D:{Created.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture)}{zone}) >>");

        var xref = output.Position;
        Ascii("xref\n0 " + offsets.Count.ToString(CultureInfo.InvariantCulture) + "\n0000000000 65535 f \n");
        for (var i = 1; i < offsets.Count; i++)
        {
            Ascii(offsets[i].ToString("0000000000", CultureInfo.InvariantCulture) + " 00000 n \n");
        }

        Ascii($"trailer\n<< /Size {offsets.Count} /Root {catalog} 0 R /Info {info} 0 R >>\nstartxref\n{xref.ToString(CultureInfo.InvariantCulture)}\n%%EOF\n");
        return output.ToArray();
    }

    /// <summary>The CMap that leads from the glyphs drawn back to their text.</summary>
    private static string ToUnicode(PdfFont font)
    {
        var sb = new StringBuilder();
        sb.Append("/CIDInit /ProcSet findresource begin\n12 dict begin\nbegincmap\n/CIDSystemInfo << /Registry (Adobe) /Ordering (UCS) /Supplement 0 >> def\n")
            .Append("/CMapName /Adobe-Identity-UCS def\n/CMapType 2 def\n1 begincodespacerange\n<0000> <FFFF>\nendcodespacerange\n");
        var entries = font.Used.ToList();
        for (var from = 0; from < entries.Count; from += 100)
        {
            var count = Math.Min(100, entries.Count - from);
            sb.Append(count.ToString(CultureInfo.InvariantCulture)).Append(" beginbfchar\n");
            for (var i = from; i < from + count; i++)
            {
                sb.Append('<').Append(entries[i].Key.ToString("X4", CultureInfo.InvariantCulture)).Append("> <");
                foreach (var unit in entries[i].Value)
                {
                    sb.Append(((int)unit).ToString("X4", CultureInfo.InvariantCulture));
                }

                sb.Append(">\n");
            }

            sb.Append("endbfchar\n");
        }

        sb.Append("endcmap\nCMapName currentdict /CMap defineresource pop\nend\nend\n");
        return sb.ToString();
    }

    /// <summary>A text string of the file's own (the title): UTF-16 with its mark, as hex.</summary>
    private static string Utf16(string text) => "<FEFF" + Convert.ToHexString(Encoding.BigEndianUnicode.GetBytes(text)) + ">";

    /// <summary>An address as a literal string: ASCII, the rest percent-escaped, the delimiters escaped.</summary>
    private static string Literal(string uri)
    {
        var sb = new StringBuilder("(");
        foreach (var b in Encoding.UTF8.GetBytes(uri))
        {
            if (b is (byte)'(' or (byte)')' or (byte)'\\')
            {
                sb.Append('\\').Append((char)b);
            }
            else if (b is > 32 and < 127)
            {
                sb.Append((char)b);
            }
            else
            {
                sb.Append('%').Append(b.ToString("X2", CultureInfo.InvariantCulture));
            }
        }

        return sb.Append(')').ToString();
    }
}
