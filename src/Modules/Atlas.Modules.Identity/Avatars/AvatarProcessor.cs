using Atlas.Infrastructure.Imaging;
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

        var (photo, problem) = PhotoReader.Read(upload, MaxSide, MaxPixels);
        if (photo is null)
        {
            return Invalid(problem!);
        }

        using var bitmap = photo;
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

    private static Error Invalid(string message) => new("avatar.invalid", message, ErrorKind.Validation);
}
