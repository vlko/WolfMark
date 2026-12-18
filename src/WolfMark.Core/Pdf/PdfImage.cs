using System.Buffers.Binary;
using System.IO.Compression;

namespace WolfMark.Core.Pdf;

/// <summary>
/// A picture as a PDF holds it (M9-06, ADR 0025). A JPEG goes in as it is; a PNG keeps its compressed rows when it
/// has no transparency, else it is unpacked into colour and a soft mask. Anything else (GIF, WebP, BMP, an
/// interlaced or 16-bit transparent PNG, a CMYK JPEG) is not read – <see cref="TryLoad"/> returns null and the
/// export shows the link's text instead.
/// </summary>
public sealed class PdfImage
{
    /// <summary>Pixels past which a picture is not unpacked in memory.</summary>
    private const long MaxPixels = 60_000_000;

    private PdfImage(int width, int height)
    {
        Width = width;
        Height = height;
    }

    /// <summary>Pixels as stored (before <see cref="Orientation"/> turns the picture).</summary>
    public int Width { get; }

    public int Height { get; }

    /// <summary>EXIF orientation of a JPEG (1 upright, 3 upside down, 6 and 8 on its side); mirrored ones are drawn as their unmirrored kin.</summary>
    public int Orientation { get; private init; } = 1;

    /// <summary>Width as the picture is to be seen.</summary>
    public int ShownWidth => Orientation is 5 or 6 or 7 or 8 ? Height : Width;

    public int ShownHeight => Orientation is 5 or 6 or 7 or 8 ? Width : Height;

    /// <summary>The stream's bytes, already encoded with <see cref="Filter"/>.</summary>
    internal byte[] Data { get; private init; } = [];

    internal string Filter { get; private init; } = "/FlateDecode";

    /// <summary>The colour space as PDF syntax.</summary>
    internal string ColorSpace { get; private init; } = "/DeviceRGB";

    internal int BitsPerComponent { get; private init; } = 8;

    /// <summary>PNG rows kept as they were: the predictor's parameters.</summary>
    internal string? DecodeParms { get; private init; }

    /// <summary>The soft mask (8-bit grey, deflated), null for an opaque picture.</summary>
    internal byte[]? Alpha { get; private init; }

    public static PdfImage? TryLoad(byte[] file)
    {
        ArgumentNullException.ThrowIfNull(file);
        try
        {
            if (file.Length > 4 && file[0] == 0xFF && file[1] == 0xD8)
            {
                return LoadJpeg(file);
            }

            if (file.Length > 33 && file.AsSpan(0, 8).SequenceEqual<byte>([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]))
            {
                return LoadPng(file);
            }
        }
        catch (Exception ex) when (ex is InvalidDataException or ArgumentOutOfRangeException or IndexOutOfRangeException or OverflowException or EndOfStreamException)
        {
            // A cut or damaged file: no picture.
        }

        return null;
    }

    private static PdfImage? LoadJpeg(byte[] d)
    {
        var orientation = 1;
        var at = 2;
        while (at + 4 <= d.Length)
        {
            if (d[at] != 0xFF)
            {
                return null;
            }

            var marker = d[at + 1];
            if (marker == 0xFF)
            {
                at++; // padding
                continue;
            }

            if (marker is 0xD8 or 0x01 or (>= 0xD0 and <= 0xD7))
            {
                at += 2;
                continue;
            }

            var length = BinaryPrimitives.ReadUInt16BigEndian(d.AsSpan(at + 2, 2));
            if (marker == 0xE1)
            {
                orientation = ExifOrientation(d.AsSpan(at + 4, Math.Min(length - 2, d.Length - at - 4))) ?? orientation;
            }

            if (marker is >= 0xC0 and <= 0xCF and not (0xC4 or 0xC8 or 0xCC))
            {
                int height = BinaryPrimitives.ReadUInt16BigEndian(d.AsSpan(at + 5, 2)), width = BinaryPrimitives.ReadUInt16BigEndian(d.AsSpan(at + 7, 2));
                var components = d[at + 9];
                if (width == 0 || height == 0 || d[at + 4] != 8 || components is not (1 or 3))
                {
                    return null; // CMYK, 12-bit: not worth their rules
                }

                return new PdfImage(width, height)
                {
                    Data = d,
                    Filter = "/DCTDecode",
                    ColorSpace = components == 1 ? "/DeviceGray" : "/DeviceRGB",
                    Orientation = orientation,
                };
            }

            if (marker == 0xDA)
            {
                return null; // the picture's data before its size
            }

            at += 2 + length;
        }

        return null;
    }

    private static int? ExifOrientation(ReadOnlySpan<byte> app1)
    {
        if (app1.Length < 14 || !app1[..6].SequenceEqual("Exif\0\0"u8))
        {
            return null;
        }

        var tiff = app1[6..];
        var little = tiff[0] == (byte)'I';
        ushort U16(ReadOnlySpan<byte> s) => little ? BinaryPrimitives.ReadUInt16LittleEndian(s) : BinaryPrimitives.ReadUInt16BigEndian(s);
        uint U32(ReadOnlySpan<byte> s) => little ? BinaryPrimitives.ReadUInt32LittleEndian(s) : BinaryPrimitives.ReadUInt32BigEndian(s);
        var ifd = (int)U32(tiff.Slice(4, 4));
        if (ifd < 8 || ifd + 2 > tiff.Length)
        {
            return null;
        }

        var entries = U16(tiff.Slice(ifd, 2));
        for (var i = 0; i < entries; i++)
        {
            var entry = ifd + 2 + (i * 12);
            if (entry + 12 > tiff.Length)
            {
                break;
            }

            if (U16(tiff.Slice(entry, 2)) == 0x0112)
            {
                var value = U16(tiff.Slice(entry + 8, 2));
                return value is >= 1 and <= 8 ? value : null;
            }
        }

        return null;
    }

    private static PdfImage? LoadPng(byte[] d)
    {
        int width = 0, height = 0, depth = 0, colorType = 0;
        byte[]? palette = null, transparency = null;
        using var idat = new MemoryStream();
        var at = 8;
        while (at + 12 <= d.Length)
        {
            var length = checked((int)BinaryPrimitives.ReadUInt32BigEndian(d.AsSpan(at, 4)));
            var type = d.AsSpan(at + 4, 4);
            var body = d.AsSpan(at + 8, length);
            if (type.SequenceEqual("IHDR"u8))
            {
                width = checked((int)BinaryPrimitives.ReadUInt32BigEndian(body[..4]));
                height = checked((int)BinaryPrimitives.ReadUInt32BigEndian(body.Slice(4, 4)));
                depth = body[8];
                colorType = body[9];
                if (body[12] != 0 || body[10] != 0 || body[11] != 0)
                {
                    return null; // interlaced
                }
            }
            else if (type.SequenceEqual("PLTE"u8))
            {
                palette = body.ToArray();
            }
            else if (type.SequenceEqual("tRNS"u8))
            {
                transparency = body.ToArray();
            }
            else if (type.SequenceEqual("IDAT"u8))
            {
                idat.Write(body);
            }
            else if (type.SequenceEqual("IEND"u8))
            {
                break;
            }

            at += 12 + length;
        }

        if (width <= 0 || height <= 0 || idat.Length == 0 || (long)width * height > MaxPixels)
        {
            return null;
        }

        var channels = colorType switch { 0 => 1, 2 => 3, 3 => 1, 4 => 2, 6 => 4, _ => 0 };
        if (channels == 0 || depth is not (1 or 2 or 4 or 8 or 16) || (colorType == 3 && (palette is null || depth == 16)))
        {
            return null;
        }

        var space = colorType switch
        {
            0 or 4 => "/DeviceGray",
            3 => "[/Indexed /DeviceRGB " + ((palette!.Length / 3) - 1).ToString(System.Globalization.CultureInfo.InvariantCulture) + " <" + Convert.ToHexString(palette, 0, palette.Length / 3 * 3) + ">]",
            _ => "/DeviceRGB",
        };
        // Transparency of a grey or RGB picture by one colour (tRNS) is rare: such a picture is drawn opaque.
        var hasAlpha = colorType is 4 or 6 || (colorType == 3 && transparency is not null);
        if (!hasAlpha)
        {
            var colors = colorType == 2 ? 3 : 1;
            return new PdfImage(width, height)
            {
                Data = idat.ToArray(),
                ColorSpace = space,
                BitsPerComponent = depth,
                DecodeParms = FormattableString.Invariant($"<< /Predictor 15 /Colors {colors} /BitsPerComponent {depth} /Columns {width} >>"),
            };
        }

        if (depth == 16)
        {
            return null;
        }

        var rowBytes = ((width * channels * depth) + 7) / 8;
        var pixelBytes = Math.Max(1, channels * depth / 8);
        var raw = Unfilter(idat, rowBytes, pixelBytes, height);
        var alpha = new byte[width * height];
        byte[] color;
        if (colorType == 3)
        {
            // Palette indexes stay; the mask takes each index's transparency.
            color = new byte[rowBytes * height];
            Buffer.BlockCopy(raw, 0, color, 0, color.Length);
            var mask = (1 << depth) - 1;
            for (var y = 0; y < height; y++)
            {
                for (var x = 0; x < width; x++)
                {
                    var bit = x * depth;
                    var index = (raw[(y * rowBytes) + (bit / 8)] >> (8 - depth - (bit % 8))) & mask;
                    alpha[(y * width) + x] = index < transparency!.Length ? transparency[index] : (byte)255;
                }
            }
        }
        else
        {
            var colorChannels = channels - 1;
            color = new byte[width * height * colorChannels];
            for (int i = 0, c = 0, p = 0; i < width * height; i++)
            {
                for (var k = 0; k < colorChannels; k++)
                {
                    color[c++] = raw[p++];
                }

                alpha[i] = raw[p++];
            }
        }

        return new PdfImage(width, height)
        {
            Data = Deflate(color),
            ColorSpace = space,
            BitsPerComponent = depth,
            Alpha = Deflate(alpha),
        };
    }

    /// <summary>Inflates the PNG's rows and undoes their filters.</summary>
    private static byte[] Unfilter(MemoryStream idat, int rowBytes, int pixelBytes, int height)
    {
        idat.Position = 0;
        var raw = new byte[rowBytes * height];
        var line = new byte[rowBytes + 1];
        using var zlib = new ZLibStream(idat, CompressionMode.Decompress, leaveOpen: true);
        for (var y = 0; y < height; y++)
        {
            zlib.ReadExactly(line);
            var row = raw.AsSpan(y * rowBytes, rowBytes);
            var previous = y > 0 ? raw.AsSpan((y - 1) * rowBytes, rowBytes) : default;
            var filter = line[0];
            for (var x = 0; x < rowBytes; x++)
            {
                int left = x >= pixelBytes ? row[x - pixelBytes] : 0;
                int up = y > 0 ? previous[x] : 0;
                int upLeft = y > 0 && x >= pixelBytes ? previous[x - pixelBytes] : 0;
                var predicted = filter switch
                {
                    0 => 0,
                    1 => left,
                    2 => up,
                    3 => (left + up) / 2,
                    4 => Paeth(left, up, upLeft),
                    _ => throw new InvalidDataException("Unknown PNG filter."),
                };
                row[x] = (byte)(line[x + 1] + predicted);
            }
        }

        return raw;
    }

    private static int Paeth(int a, int b, int c)
    {
        var p = a + b - c;
        int pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
        return pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
    }

    internal static byte[] Deflate(ReadOnlySpan<byte> data)
    {
        using var output = new MemoryStream();
        using (var zlib = new ZLibStream(output, CompressionLevel.Optimal, leaveOpen: true))
        {
            zlib.Write(data);
        }

        return output.ToArray();
    }
}
