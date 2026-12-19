using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using WolfMark.Core.Pdf;
using WolfMark.Tests.Shared;

namespace WolfMark.Core.Tests;

public sealed class PdfImageTests
{
    /// <summary>A PNG of rows given unfiltered (filter 0 is put before each).</summary>
    internal static byte[] Png(int width, int height, byte colorType, byte[] pixels, byte depth = 8, byte[]? palette = null, byte[]? transparency = null, byte interlace = 0)
    {
        var output = new MemoryStream();
        output.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        void Chunk(string type, byte[] body)
        {
            Span<byte> length = stackalloc byte[4];
            BinaryPrimitives.WriteUInt32BigEndian(length, (uint)body.Length);
            output.Write(length);
            output.Write(Encoding.ASCII.GetBytes(type));
            output.Write(body);
            output.Write([0, 0, 0, 0]); // the checksum is not read
        }

        var header = new byte[13];
        BinaryPrimitives.WriteUInt32BigEndian(header, (uint)width);
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(4), (uint)height);
        (header[8], header[9], header[12]) = (depth, colorType, interlace);
        Chunk("IHDR", header);
        if (palette is not null)
        {
            Chunk("PLTE", palette);
        }

        if (transparency is not null)
        {
            Chunk("tRNS", transparency);
        }

        var rowBytes = pixels.Length / height;
        var raw = new MemoryStream();
        using (var zlib = new ZLibStream(raw, CompressionLevel.Fastest, leaveOpen: true))
        {
            for (var y = 0; y < height; y++)
            {
                zlib.WriteByte(0);
                zlib.Write(pixels, y * rowBytes, rowBytes);
            }
        }

        Chunk("IDAT", raw.ToArray());
        Chunk("IEND", []);
        return output.ToArray();
    }

    internal static byte[] Jpeg(int width, int height, byte components = 3, byte orientation = 0)
    {
        var output = new MemoryStream();
        output.Write([0xFF, 0xD8]);
        if (orientation > 0)
        {
            byte[] exif = [.. "Exif\0\0"u8, .. "MM\0*"u8, 0, 0, 0, 8, 0, 1, 0x01, 0x12, 0, 3, 0, 0, 0, 1, 0, orientation, 0, 0, 0, 0, 0, 0];
            output.Write([0xFF, 0xE1, 0, (byte)(exif.Length + 2)]);
            output.Write(exif);
        }

        output.Write([0xFF, 0xC0, 0, 11, 8, (byte)(height >> 8), (byte)height, (byte)(width >> 8), (byte)width, components, 1, 0x11, 0]);
        output.Write([0xFF, 0xD9]);
        return output.ToArray();
    }

    [Fact]
    public void A_jpeg_goes_in_as_it_is()
    {
        var file = Jpeg(640, 480);
        var image = PdfImage.TryLoad(file)!;
        Assert.Equal((640, 480, 1), (image.Width, image.Height, image.Orientation));
        Assert.Equal("/DCTDecode", image.Filter);
        Assert.Same(file, image.Data);
        Assert.Equal("/DeviceGray", PdfImage.TryLoad(Jpeg(2, 2, components: 1))!.ColorSpace);
        Assert.Null(PdfImage.TryLoad(Jpeg(2, 2, components: 4))); // CMYK
    }

    [Fact]
    public void A_photo_taken_on_its_side_is_shown_upright()
    {
        var image = PdfImage.TryLoad(Jpeg(4000, 3000, orientation: 6))!;
        Assert.Equal(6, image.Orientation);
        Assert.Equal((3000, 4000), (image.ShownWidth, image.ShownHeight));

        var document = new PdfDocument();
        document.AddPage().Image(document.AddImage(image), 10, 20, 30, 40);
        var content = new PdfText(document.Save()).ContentOf(0);
        Assert.Contains("q 0 -40 30 0 10 821.89 cm /Im1 Do Q", content);
    }

    [Fact]
    public void An_opaque_png_keeps_its_rows()
    {
        var image = PdfImage.TryLoad(Png(2, 1, colorType: 2, [255, 0, 0, 0, 0, 255]))!;
        Assert.Equal((2, 1), (image.Width, image.Height));
        Assert.Equal("/DeviceRGB", image.ColorSpace);
        Assert.Equal("<< /Predictor 15 /Colors 3 /BitsPerComponent 8 /Columns 2 >>", image.DecodeParms);
        Assert.Null(image.Alpha);
    }

    [Fact]
    public void A_transparent_png_is_colour_and_a_mask()
    {
        var image = PdfImage.TryLoad(Png(2, 2, colorType: 6, [1, 2, 3, 255, 4, 5, 6, 128, 7, 8, 9, 0, 10, 11, 12, 64]))!;
        var document = new PdfDocument();
        document.AddPage().Image(document.AddImage(image), 0, 0, 10, 10);
        var pdf = new PdfText(document.Save());
        var color = pdf.Objects.Single(o => o.Value.Contains("/SMask", StringComparison.Ordinal)).Key;
        var mask = pdf.Objects.Single(o => o.Value.Contains("/DeviceGray", StringComparison.Ordinal)).Key;
        Assert.Equal([1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12], pdf.Streams[color]);
        Assert.Equal([255, 128, 0, 64], pdf.Streams[mask]);
    }

    [Fact]
    public void A_palette_with_transparency_keeps_its_indexes()
    {
        // 2-bit indexes 0 1 2 3 in one byte: 00 01 10 11.
        var image = PdfImage.TryLoad(Png(4, 1, colorType: 3, [0b00011011], depth: 2, palette: [0, 0, 0, 255, 0, 0, 0, 255, 0, 0, 0, 255], transparency: [0, 128]))!;
        Assert.Equal("[/Indexed /DeviceRGB 3 <000000FF000000FF000000FF>]", image.ColorSpace);
        Assert.Equal(2, image.BitsPerComponent);
        var document = new PdfDocument();
        document.AddPage().Image(document.AddImage(image), 0, 0, 10, 10);
        var pdf = new PdfText(document.Save());
        Assert.Equal([0, 128, 255, 255], pdf.Streams[pdf.Objects.Single(o => o.Value.Contains("/DeviceGray", StringComparison.Ordinal)).Key]);
    }

    [Fact]
    public void What_cannot_be_drawn_is_no_picture()
    {
        Assert.Null(PdfImage.TryLoad("GIF89a\u0001\0\u0001\0"u8.ToArray()));
        Assert.Null(PdfImage.TryLoad([]));
        Assert.Null(PdfImage.TryLoad(Png(1, 1, colorType: 2, [1, 2, 3], interlace: 1)));
        var cut = Png(2, 2, colorType: 6, new byte[16]).AsSpan(0, 40).ToArray();
        Assert.Null(PdfImage.TryLoad(cut));
        Assert.Null(PdfImage.TryLoad([0xFF, 0xD8, 0xFF, 0xDA, 0, 2]));
    }
}
