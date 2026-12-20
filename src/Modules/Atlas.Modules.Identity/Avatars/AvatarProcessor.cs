using Atlas.SharedKernel.Results;
using SkiaSharp;

namespace Atlas.Modules.Identity.Avatars;

/// <summary>
/// Turns an uploaded photo into a safe square avatar. The file's real type is read from its first bytes
/// (the name and Content-Type are ignored), oversized images are refused before decoding, the photo is
/// turned upright, centre-cropped, scaled and re-encoded as WebP. Re-encoding drops all metadata,
/// including EXIF GPS location.
/// </summary>
internal static class AvatarProcessor
{
    public const long MaxUploadBytes = 5 * 1024 * 1024;
    public const int OutputSize = 512;
    private const int MaxSide = 8000;
    private const long MaxPixels = 40_000_000;

    public static Result<byte[]> Process(ReadOnlySpan<byte> upload)
    {
        if (upload.Length == 0)
        {
            return Invalid("The file is empty.");
        }

        if (upload.Length > MaxUploadBytes)
        {
            return Invalid("The photo is larger than 5 MB.");
        }

        var sniffed = Sniff(upload);
        if (sniffed is null)
        {
            return Invalid("Use a JPEG, PNG or WebP photo.");
        }

        using var data = SKData.CreateCopy(upload);
        using var codec = SKCodec.Create(data);
        if (codec is null || codec.EncodedFormat != sniffed)
        {
            return Invalid("The photo couldn’t be read. Try another file.");
        }

        var info = codec.Info;
        if (info.Width > MaxSide || info.Height > MaxSide || (long)info.Width * info.Height > MaxPixels)
        {
            return Invalid("The photo’s dimensions are too large. Use one under 8000 × 8000 pixels.");
        }

        using var decoded = SKBitmap.Decode(codec);
        if (decoded is null)
        {
            return Invalid("The photo couldn’t be read. Try another file.");
        }

        using var upright = Orient(decoded, codec.EncodedOrigin);
        var bitmap = upright ?? decoded;

        var side = Math.Min(bitmap.Width, bitmap.Height);
        var size = Math.Min(OutputSize, side);
        var src = SKRectI.Create((bitmap.Width - side) / 2, (bitmap.Height - side) / 2, side, side);

        using var surface = SKSurface.Create(new SKImageInfo(size, size, SKColorType.Rgba8888, SKAlphaType.Premul));
        using (var image = SKImage.FromBitmap(bitmap))
        {
            surface.Canvas.Clear(SKColors.White);
            surface.Canvas.DrawImage(image, src, SKRect.Create(size, size), new SKSamplingOptions(SKCubicResampler.Mitchell));
        }

        using var snapshot = surface.Snapshot();
        using var encoded = snapshot.Encode(SKEncodedImageFormat.Webp, 85);
        return encoded.ToArray();
    }

    /// <summary>Real file type from magic bytes.</summary>
    internal static SKEncodedImageFormat? Sniff(ReadOnlySpan<byte> b)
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

    private static Error Invalid(string message) => new("avatar.invalid", message, ErrorKind.Validation);
}
