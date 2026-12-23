using SkiaSharp;

namespace Atlas.Infrastructure.Imaging;

/// <summary>
/// Reads an uploaded photo safely. Its type comes from its first bytes (name and Content-Type are ignored), and its size in
/// pixels is checked before anything is decoded. Whoever re-encodes the result leaves all metadata behind, GPS included.
/// </summary>
public static class PhotoReader
{
    /// <summary>The upright photo, or what to tell the person. A photo much larger than <paramref name="neededSide"/> is decoded smaller where the format allows it.</summary>
    public static (SKBitmap? Photo, string? Problem) Read(ReadOnlySpan<byte> upload, int maxSide, long maxPixels, int neededSide = int.MaxValue)
    {
        var sniffed = Sniff(upload);
        if (sniffed is null)
        {
            return (null, "Use a JPEG, PNG or WebP photo.");
        }

        using var data = SKData.CreateCopy(upload);
        using var codec = SKCodec.Create(data);
        if (codec is null || codec.EncodedFormat != sniffed)
        {
            return (null, "The photo couldn’t be read. Try another file.");
        }

        var info = codec.Info;
        if (info.Width > maxSide || info.Height > maxSide || (long)info.Width * info.Height > maxPixels)
        {
            return (null, $"The photo’s dimensions are too large. Use one under {maxSide} × {maxSide} pixels and {maxPixels / 1_000_000} megapixels.");
        }

        var longest = Math.Max(info.Width, info.Height);
        // JPEG can be decoded at eighths of its size. Round up, so that the result is never smaller than needed.
        var size = longest > neededSide ? codec.GetScaledDimensions((float)Math.Ceiling(8.0 * neededSide / longest) / 8) : info.Size;
        var target = new SKImageInfo(size.Width, size.Height, SKColorType.Rgba8888, SKAlphaType.Premul, SKColorSpace.CreateSrgb());
        var decoded = new SKBitmap(target);
        if (codec.GetPixels(target, decoded.GetPixels()) is not (SKCodecResult.Success or SKCodecResult.IncompleteInput))
        {
            decoded.Dispose();
            return (null, "The photo couldn’t be read. Try another file.");
        }

        if (Orient(decoded, codec.EncodedOrigin) is not { } upright)
        {
            return (decoded, null);
        }

        decoded.Dispose();
        return (upright, null);
    }

    /// <summary>Real file type from magic bytes.</summary>
    public static SKEncodedImageFormat? Sniff(ReadOnlySpan<byte> b)
    {
        if (b.Length >= 3 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF)
        {
            return SKEncodedImageFormat.Jpeg;
        }

        if (b.Length >= 8 && b[..8].SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }))
        {
            return SKEncodedImageFormat.Png;
        }

        if (b.Length >= 12 && b[..4].SequenceEqual("RIFF"u8) && b[8..12].SequenceEqual("WEBP"u8))
        {
            return SKEncodedImageFormat.Webp;
        }

        return null;
    }

    /// <summary>Applies the EXIF orientation so phone photos are not sideways. Returns null when already upright.</summary>
    private static SKBitmap? Orient(SKBitmap source, SKEncodedOrigin origin)
    {
        if (origin == SKEncodedOrigin.TopLeft)
        {
            return null;
        }

        var swap = origin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;
        var w = swap ? source.Height : source.Width;
        var h = swap ? source.Width : source.Height;
        var result = new SKBitmap(w, h, source.ColorType, source.AlphaType);
        using var canvas = new SKCanvas(result);
        switch (origin)
        {
            case SKEncodedOrigin.TopRight: // mirrored
                canvas.Translate(w, 0);
                canvas.Scale(-1, 1);
                break;
            case SKEncodedOrigin.BottomRight: // rotated 180°
                canvas.Translate(w, h);
                canvas.RotateDegrees(180);
                break;
            case SKEncodedOrigin.BottomLeft: // flipped vertically
                canvas.Translate(0, h);
                canvas.Scale(1, -1);
                break;
            case SKEncodedOrigin.LeftTop: // transposed
                canvas.Translate(w, 0);
                canvas.Scale(-1, 1);
                canvas.Translate(w, 0);
                canvas.RotateDegrees(90);
                break;
            case SKEncodedOrigin.RightTop: // needs 90° clockwise (typical portrait phone photo)
                canvas.Translate(w, 0);
                canvas.RotateDegrees(90);
                break;
            case SKEncodedOrigin.RightBottom: // transverse
                canvas.Translate(0, h);
                canvas.Scale(1, -1);
                canvas.Translate(w, 0);
                canvas.RotateDegrees(90);
                break;
            case SKEncodedOrigin.LeftBottom: // needs 90° anticlockwise
                canvas.Translate(0, h);
                canvas.RotateDegrees(-90);
                break;
        }

        using var image = SKImage.FromBitmap(source);
        canvas.DrawImage(image, 0, 0, SKSamplingOptions.Default, null);
        return result;
    }
}
