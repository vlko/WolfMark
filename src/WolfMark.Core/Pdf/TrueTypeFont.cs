using System.Buffers.Binary;
using System.Text;

namespace WolfMark.Core.Pdf;

/// <summary>
/// What a PDF needs to know of a TrueType font (M9-06, ADR 0025): which glyph draws a character, how wide it is
/// and the metrics of the font descriptor. The file itself is embedded whole. Only fonts with TrueType outlines
/// and a Unicode <c>cmap</c> (format 4 or 12) are read – the bundled ones are.
/// </summary>
public sealed class TrueTypeFont
{
    private readonly ushort[] _advances;
    private readonly Dictionary<int, ushort> _glyphs;

    private TrueTypeFont(byte[] data, string name, int unitsPerEm, ushort[] advances, Dictionary<int, ushort> glyphs)
    {
        Data = data;
        PostScriptName = name;
        UnitsPerEm = unitsPerEm;
        _advances = advances;
        _glyphs = glyphs;
    }

    /// <summary>The font file, as it is embedded.</summary>
    public byte[] Data { get; }

    public string PostScriptName { get; }

    public int UnitsPerEm { get; }

    /// <summary>Above the baseline, font units (positive).</summary>
    public int Ascent { get; private init; }

    /// <summary>Below the baseline, font units (negative).</summary>
    public int Descent { get; private init; }

    public int CapHeight { get; private init; }

    public double ItalicAngle { get; private init; }

    public bool IsFixedPitch { get; private init; }

    public (int XMin, int YMin, int XMax, int YMax) Bounds { get; private init; }

    public int GlyphCount => _advances.Length;

    /// <summary>The glyph of a character; 0 (the font's "missing" box) when it has none.</summary>
    public ushort GlyphOf(int codePoint) => _glyphs.GetValueOrDefault(codePoint);

    public bool Has(int codePoint) => _glyphs.ContainsKey(codePoint);

    /// <summary>The advance of a glyph in font units.</summary>
    public int AdvanceOf(ushort glyph) => glyph < _advances.Length ? _advances[glyph] : _advances.Length > 0 ? _advances[^1] : 0;

    /// <summary>The width of a character at a size, in the size's units.</summary>
    public double WidthOf(int codePoint, double size) => AdvanceOf(GlyphOf(codePoint)) * size / UnitsPerEm;

    /// <summary>The width of a text at a size.</summary>
    public double Measure(ReadOnlySpan<char> text, double size)
    {
        long units = 0;
        foreach (var rune in text.EnumerateRunes())
        {
            units += AdvanceOf(GlyphOf(rune.Value));
        }

        return units * size / UnitsPerEm;
    }

    /// <exception cref="InvalidDataException">Not a TrueType font this reader understands.</exception>
    public static TrueTypeFont Parse(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        try
        {
            return ParseCore(data);
        }
        catch (Exception ex) when (ex is ArgumentOutOfRangeException or IndexOutOfRangeException or OverflowException)
        {
            throw new InvalidDataException("The font file is cut or damaged.", ex);
        }
    }

    private static TrueTypeFont ParseCore(byte[] data)
    {
        var version = U32(data, 0);
        if (version is not (0x00010000 or 0x74727565))
        {
            throw new InvalidDataException("Not a TrueType font (OpenType/CFF and collections are not supported).");
        }

        var tables = new Dictionary<string, (int Offset, int Length)>(StringComparer.Ordinal);
        var count = U16(data, 4);
        for (var i = 0; i < count; i++)
        {
            var record = 12 + (i * 16);
            tables[Encoding.ASCII.GetString(data, record, 4)] = (checked((int)U32(data, record + 8)), checked((int)U32(data, record + 12)));
        }

        (int Offset, int Length) Table(string tag) =>
            tables.TryGetValue(tag, out var t) && t.Offset >= 0 && t.Length >= 0 && (long)t.Offset + t.Length <= data.Length
                ? t
                : throw new InvalidDataException($"The font has no usable '{tag}' table.");

        var head = Table("head").Offset;
        var unitsPerEm = U16(data, head + 18);
        if (unitsPerEm == 0)
        {
            throw new InvalidDataException("The font has no units per em.");
        }

        var bounds = (I16(data, head + 36), I16(data, head + 38), I16(data, head + 40), I16(data, head + 42));
        var hhea = Table("hhea").Offset;
        int ascent = I16(data, hhea + 4), descent = I16(data, hhea + 6);
        var metricCount = U16(data, hhea + 34);
        var glyphCount = U16(data, Table("maxp").Offset + 4);

        var hmtx = Table("hmtx").Offset;
        var advances = new ushort[glyphCount];
        ushort last = 0;
        for (var g = 0; g < glyphCount; g++)
        {
            if (g < metricCount)
            {
                last = U16(data, hmtx + (g * 4));
            }

            advances[g] = last; // glyphs past the metrics share the last advance (monospaced fonts)
        }

        var capHeight = (int)Math.Round(ascent * 0.7);
        if (tables.TryGetValue("OS/2", out var os2) && os2.Length >= 90 && U16(data, os2.Offset) >= 2)
        {
            capHeight = I16(data, os2.Offset + 88);
        }

        double italic = 0;
        var fixedPitch = false;
        if (tables.TryGetValue("post", out var post) && post.Length >= 16)
        {
            italic = (int)U32(data, post.Offset + 4) / 65536.0;
            fixedPitch = U32(data, post.Offset + 12) != 0;
        }

        var glyphs = ReadCmap(data, Table("cmap"), glyphCount);
        var name = tables.TryGetValue("name", out var names) ? ReadPostScriptName(data, names.Offset) : null;
        return new TrueTypeFont(data, Sanitize(name), unitsPerEm, advances, glyphs)
        {
            Ascent = ascent,
            Descent = descent,
            CapHeight = capHeight,
            ItalicAngle = italic,
            IsFixedPitch = fixedPitch,
            Bounds = bounds,
        };
    }

    private static Dictionary<int, ushort> ReadCmap(byte[] data, (int Offset, int Length) cmap, int glyphCount)
    {
        // The widest Unicode subtable wins: format 12 (all planes) before format 4 (the basic plane).
        int best = -1, bestRank = 0;
        var subtables = U16(data, cmap.Offset + 2);
        for (var i = 0; i < subtables; i++)
        {
            var record = cmap.Offset + 4 + (i * 8);
            int platform = U16(data, record), encoding = U16(data, record + 2);
            var offset = cmap.Offset + checked((int)U32(data, record + 4));
            var format = U16(data, offset);
            var unicode = platform == 0 || (platform == 3 && encoding is 1 or 10);
            var rank = !unicode ? 0 : format == 12 ? 2 : format == 4 ? 1 : 0;
            if (rank > bestRank)
            {
                (best, bestRank) = (offset, rank);
            }
        }

        var map = new Dictionary<int, ushort>();
        if (best < 0)
        {
            throw new InvalidDataException("The font has no Unicode character map.");
        }

        if (bestRank == 2)
        {
            var groups = checked((int)U32(data, best + 12));
            for (var g = 0; g < groups; g++)
            {
                var at = best + 16 + (g * 12);
                long first = U32(data, at), end = U32(data, at + 4), glyph = U32(data, at + 8);
                if (end < first || end > 0x10FFFF || end - first > 0x10FFFF)
                {
                    continue;
                }

                for (var c = first; c <= end; c++)
                {
                    var id = glyph + (c - first);
                    if (id > 0 && id < glyphCount)
                    {
                        map[(int)c] = (ushort)id;
                    }
                }
            }

            return map;
        }

        var segments = U16(data, best + 6) / 2;
        var ends = best + 14;
        var starts = ends + (segments * 2) + 2;
        var deltas = starts + (segments * 2);
        var ranges = deltas + (segments * 2);
        for (var s = 0; s < segments; s++)
        {
            int end = U16(data, ends + (s * 2)), start = U16(data, starts + (s * 2));
            int delta = I16(data, deltas + (s * 2)), range = U16(data, ranges + (s * 2));
            for (var c = start; c <= end && c < 0xFFFF; c++)
            {
                int glyph;
                if (range == 0)
                {
                    glyph = (c + delta) & 0xFFFF;
                }
                else
                {
                    glyph = U16(data, ranges + (s * 2) + range + ((c - start) * 2));
                    if (glyph != 0)
                    {
                        glyph = (glyph + delta) & 0xFFFF;
                    }
                }

                if (glyph > 0 && glyph < glyphCount)
                {
                    map[c] = (ushort)glyph;
                }
            }
        }

        return map;
    }

    private static string? ReadPostScriptName(byte[] data, int table)
    {
        var count = U16(data, table + 2);
        var strings = table + U16(data, table + 4);
        string? mac = null;
        for (var i = 0; i < count; i++)
        {
            var record = table + 6 + (i * 12);
            if (U16(data, record + 6) != 6)
            {
                continue;
            }

            int platform = U16(data, record), length = U16(data, record + 8), offset = strings + U16(data, record + 10);
            if (platform == 3)
            {
                return Encoding.BigEndianUnicode.GetString(data, offset, length);
            }

            mac ??= Encoding.ASCII.GetString(data, offset, length);
        }

        return mac;
    }

    /// <summary>A PDF name: printable ASCII without the delimiters.</summary>
    private static string Sanitize(string? name)
    {
        var sb = new StringBuilder();
        foreach (var c in name ?? string.Empty)
        {
            if (c is > ' ' and < (char)127 && "()<>[]{}/%#".IndexOf(c) < 0)
            {
                sb.Append(c);
            }
        }

        return sb.Length > 0 ? sb.ToString() : "Font";
    }

    private static ushort U16(byte[] d, int at) => BinaryPrimitives.ReadUInt16BigEndian(d.AsSpan(at, 2));

    private static short I16(byte[] d, int at) => BinaryPrimitives.ReadInt16BigEndian(d.AsSpan(at, 2));

    private static uint U32(byte[] d, int at) => BinaryPrimitives.ReadUInt32BigEndian(d.AsSpan(at, 4));
}
