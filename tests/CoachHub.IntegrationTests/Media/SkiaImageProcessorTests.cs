using CoachHub.Application.Common.Exceptions;
using CoachHub.Infrastructure.Media;
using Microsoft.AspNetCore.Http;
using SkiaSharp;

namespace CoachHub.IntegrationTests.Media;

public sealed class SkiaImageProcessorTests
{
    private readonly SkiaImageProcessor _processor = new();

    [Fact]
    public async Task A_photo_loses_its_exif_and_is_stored_upright()
    {
        // 40 × 20: red on the left, blue on the right, tagged "rotate 90° clockwise" with a GPS block.
        var jpeg = WithExif(Encode(Halves(40, 20), SKEncodedImageFormat.Jpeg), orientation: 6);
        Assert.True(Contains(jpeg, "Exif"u8));

        var result = (await _processor.ProcessAsync(new MemoryStream(jpeg), "image/jpeg", default)).Content;

        Assert.False(Contains(result, "Exif"u8));
        using var upright = SKBitmap.Decode(result);
        Assert.Equal((20, 40), (upright.Width, upright.Height));
        Assert.True(IsRed(upright.GetPixel(10, 5)), "The left half turns into the top half.");
        Assert.False(IsRed(upright.GetPixel(10, 35)));
    }

    [Fact]
    public async Task Large_images_are_capped_on_the_longer_side_and_keep_their_format()
    {
        var png = Encode(Halves(3000, 1000), SKEncodedImageFormat.Png);

        var result = (await _processor.ProcessAsync(new MemoryStream(png), "image/png", default)).Content;

        using var codec = SKCodec.Create(new MemoryStream(result));
        Assert.Equal(SKEncodedImageFormat.Png, codec.EncodedFormat);
        Assert.Equal(SkiaImageProcessor.MaximumDimension, codec.Info.Width);
        Assert.Equal(853, codec.Info.Height);
    }

    [Fact]
    public async Task Content_that_is_not_an_image_is_refused()
    {
        var exception = await Assert.ThrowsAsync<ValidationException>(() =>
            _processor.ProcessAsync(new MemoryStream([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0]), "image/png", default));

        Assert.Equal("The image could not be read.", Assert.Single(exception.Errors["file"]));
    }

    [Fact]
    public async Task A_damaged_jpeg_is_refused_like_any_unreadable_image()
    {
        // A segment that says it is longer than the file.
        byte[] bytes = [0xFF, 0xD8, 0xFF, 0xE1, 0xFF, 0xFF, .. new byte[200]];
        // As uploaded: this stream does not allow a position past its end.
        await using var upload = new FormFile(new MemoryStream(bytes), 0, bytes.Length, "file", "photo.jpg").OpenReadStream();

        var exception = await Assert.ThrowsAsync<ValidationException>(() => _processor.ProcessAsync(upload, "image/jpeg", default));

        Assert.Equal("The image could not be read.", Assert.Single(exception.Errors["file"]));
    }

    [Fact]
    public async Task Images_that_would_not_fit_in_a_small_hosts_memory_are_refused()
    {
        using var large = new SKBitmap(new SKImageInfo(8000, 6500, SKColorType.Gray8, SKAlphaType.Opaque));
        var exception = await Assert.ThrowsAsync<ValidationException>(() =>
            _processor.ProcessAsync(new MemoryStream(Encode(large, SKEncodedImageFormat.Png)), "image/png", default));

        Assert.Equal("The image has more than 50 megapixels.", Assert.Single(exception.Errors["file"]));
    }

    [Fact]
    public async Task A_progressive_jpeg_has_a_lower_limit_because_its_decoder_keeps_the_whole_image()
    {
        var exception = await Assert.ThrowsAsync<ValidationException>(() =>
            _processor.ProcessAsync(new MemoryStream(Declaring(6000, 5000, progressive: true)), "image/jpeg", default));
        Assert.Equal("The image has more than 25 megapixels.", Assert.Single(exception.Errors["file"]));

        // The same size as an ordinary photo is within the limit.
        var photo = (await _processor.ProcessAsync(new MemoryStream(Declaring(6000, 5000, progressive: false)), "image/jpeg", default)).Content;
        using var codec = SKCodec.Create(new MemoryStream(photo));
        Assert.Equal(SkiaImageProcessor.MaximumDimension, codec.Info.Width);
    }

    /// <summary>A small JPEG whose frame header declares another size, and optionally progressive coding.</summary>
    private static byte[] Declaring(int width, int height, bool progressive)
    {
        var jpeg = Encode(Halves(64, 64), SKEncodedImageFormat.Jpeg);
        var frame = jpeg.AsSpan().IndexOf(new byte[] { 0xFF, 0xC0 });
        if (progressive) jpeg[frame + 1] = 0xC2;
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16BigEndian(jpeg.AsSpan(frame + 5), (ushort)height);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16BigEndian(jpeg.AsSpan(frame + 7), (ushort)width);
        return jpeg;
    }

    [Theory]
    [InlineData("image/jpeg", true)]
    [InlineData("image/png", true)]
    [InlineData("image/webp", true)]
    [InlineData("image/gif", false)]
    [InlineData("application/pdf", false)]
    public void Only_jpeg_png_and_webp_are_rewritten(string contentType, bool rewritten) =>
        Assert.Equal(rewritten, _processor.Rewrites(contentType));

    private static SKBitmap Halves(int width, int height)
    {
        var bitmap = new SKBitmap(width, height);
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.Blue);
        using var red = new SKPaint { Color = SKColors.Red };
        canvas.DrawRect(0, 0, width / 2f, height, red);
        return bitmap;
    }

    private static byte[] Encode(SKBitmap bitmap, SKEncodedImageFormat format)
    {
        using (bitmap)
        using (var image = SKImage.FromBitmap(bitmap))
        using (var data = image.Encode(format, 95))
        {
            return data.ToArray();
        }
    }

    /// <summary>Inserts an APP1 EXIF segment (orientation plus a GPS latitude reference) after the JPEG's SOI marker.</summary>
    private static byte[] WithExif(byte[] jpeg, ushort orientation)
    {
        using var tiff = new MemoryStream();
        using (var writer = new BinaryWriter(tiff))
        {
            writer.Write("II"u8);
            writer.Write((ushort)42);
            writer.Write(8u);
            writer.Write((ushort)2);
            writer.Write((ushort)0x0112); writer.Write((ushort)3); writer.Write(1u); writer.Write(orientation); writer.Write((ushort)0);
            writer.Write((ushort)0x8825); writer.Write((ushort)4); writer.Write(1u); writer.Write(38u);
            writer.Write(0u);
            writer.Write((ushort)1);
            writer.Write((ushort)0x0001); writer.Write((ushort)2); writer.Write(2u); writer.Write("N\0\0\0"u8);
            writer.Write(0u);
        }

        byte[] payload = [.. "Exif\0\0"u8, .. tiff.ToArray()];
        var length = payload.Length + 2;
        return [0xFF, 0xD8, 0xFF, 0xE1, (byte)(length >> 8), (byte)length, .. payload, .. jpeg[2..]];
    }

    private static bool Contains(byte[] data, ReadOnlySpan<byte> value) => data.AsSpan().IndexOf(value) >= 0;

    private static bool IsRed(SKColor color) => color.Red > 200 && color.Blue < 60;
}
