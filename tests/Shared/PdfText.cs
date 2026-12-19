using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;

namespace WolfMark.Tests.Shared;

/// <summary>
/// Reads back what <c>PdfDocument</c> wrote, for the tests: the objects, the unpacked streams and the text of each
/// page (the glyphs led back to characters by the fonts' ToUnicode maps). Understands only the writer's own output.
/// </summary>
internal sealed partial class PdfText
{
    private readonly Dictionary<int, string> _objects = [];
    private readonly Dictionary<int, byte[]> _streams = [];

    public PdfText(byte[] pdf)
    {
        var text = Encoding.Latin1.GetString(pdf);
        Raw = text;
        foreach (Match m in ObjectPattern().Matches(text))
        {
            var id = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
            var body = m.Groups[2].Value;
            var at = body.IndexOf("stream\n", StringComparison.Ordinal);
            if (at < 0)
            {
                _objects[id] = body;
                continue;
            }

            var dictionary = body[..at];
            _objects[id] = dictionary;
            var length = int.Parse(LengthPattern().Match(dictionary).Groups[1].Value, CultureInfo.InvariantCulture);
            var data = Encoding.Latin1.GetBytes(body.Substring(at + 7, length));
            _streams[id] = dictionary.Contains("/FlateDecode", StringComparison.Ordinal) && !dictionary.Contains("/Predictor", StringComparison.Ordinal) ? Inflate(data) : data;
        }

        foreach (var (id, body) in _objects.OrderBy(o => o.Key))
        {
            if (body.Contains("/Type /Page ", StringComparison.Ordinal))
            {
                Pages.Add(ReadPage(id, body));
            }
        }
    }

    public string Raw { get; }

    /// <summary>The text of each page, in the order it was drawn; one drawn piece per line.</summary>
    public List<string> Pages { get; } = [];

    public string All => string.Join("\n", Pages);

    public IReadOnlyDictionary<int, string> Objects => _objects;

    public IReadOnlyDictionary<int, byte[]> Streams => _streams;

    /// <summary>The drawing commands of a page (0-based).</summary>
    public string ContentOf(int page)
    {
        var pageObject = _objects.OrderBy(o => o.Key).Where(o => o.Value.Contains("/Type /Page ", StringComparison.Ordinal)).ElementAt(page).Value;
        return Encoding.Latin1.GetString(_streams[int.Parse(ContentsPattern().Match(pageObject).Groups[1].Value, CultureInfo.InvariantCulture)]);
    }

    private string ReadPage(int id, string body)
    {
        _ = id;
        var maps = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);
        foreach (Match f in FontPattern().Matches(body))
        {
            var font = _objects[int.Parse(f.Groups[2].Value, CultureInfo.InvariantCulture)];
            var unicode = int.Parse(ToUnicodePattern().Match(font).Groups[1].Value, CultureInfo.InvariantCulture);
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (Match c in CharPattern().Matches(Encoding.Latin1.GetString(_streams[unicode])))
            {
                var units = c.Groups[2].Value;
                var sb = new StringBuilder();
                for (var i = 0; i < units.Length; i += 4)
                {
                    sb.Append((char)int.Parse(units.AsSpan(i, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
                }

                map[c.Groups[1].Value] = sb.ToString();
            }

            maps[f.Groups[1].Value] = map;
        }

        var content = Encoding.Latin1.GetString(_streams[int.Parse(ContentsPattern().Match(body).Groups[1].Value, CultureInfo.InvariantCulture)]);
        var page = new StringBuilder();
        foreach (Match t in TextPattern().Matches(content))
        {
            var map = maps[t.Groups[1].Value];
            var hex = t.Groups[2].Value;
            for (var i = 0; i < hex.Length; i += 4)
            {
                page.Append(map[hex.Substring(i, 4)]);
            }

            page.Append('\n');
        }

        return page.ToString();
    }

    private static byte[] Inflate(byte[] data)
    {
        using var input = new MemoryStream(data);
        using var zlib = new ZLibStream(input, CompressionMode.Decompress);
        using var output = new MemoryStream();
        zlib.CopyTo(output);
        return output.ToArray();
    }

    [GeneratedRegex(@"(?<![0-9])(\d+) 0 obj\n(.*?)\nendobj\n", RegexOptions.Singleline)]
    private static partial Regex ObjectPattern();

    [GeneratedRegex(@"/Length (\d+) >>")]
    private static partial Regex LengthPattern();

    [GeneratedRegex(@"/(F\d+) (\d+) 0 R")]
    private static partial Regex FontPattern();

    [GeneratedRegex(@"/ToUnicode (\d+) 0 R")]
    private static partial Regex ToUnicodePattern();

    [GeneratedRegex(@"/Contents (\d+) 0 R")]
    private static partial Regex ContentsPattern();

    [GeneratedRegex(@"<([0-9A-F]{4})> <([0-9A-F]+)>")]
    private static partial Regex CharPattern();

    [GeneratedRegex(@"BT /(F\d+) [0-9.]+ Tf [^<]*<([0-9A-F]*)> Tj ET")]
    private static partial Regex TextPattern();
}
