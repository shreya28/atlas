using Atlas.Infrastructure.Imaging;
using MetadataExtractor;
using MetadataExtractor.Formats.Exif;
using SkiaSharp;

namespace Atlas.Modules.Memories.Media;

/// <summary>What a photo said about itself before its metadata was dropped.</summary>
internal sealed record PhotoFacts(DateOnly? TakenOn, double? Latitude, double? Longitude);

internal sealed record ProcessedPhoto(byte[] Display, byte[] Thumbnail, int Width, int Height, PhotoFacts Facts);

/// <summary>Makes the two copies Atlas keeps. The original is not stored, so nothing hidden in it is either.</summary>
internal static class PhotoProcessor
{
    public const int DisplaySide = 2560;
    public const int ThumbnailSide = 480;
    private const int MaxSide = 16_000;
    private const long MaxPixels = 64_000_000;

    public static (ProcessedPhoto? Photo, string? Problem) Process(byte[] upload)
    {
        var (bitmap, problem) = PhotoReader.Read(upload, MaxSide, MaxPixels, DisplaySide);
        if (bitmap is null)
        {
            return (null, problem);
        }

        using (bitmap)
        using (var image = SKImage.FromBitmap(bitmap))
        {
            var (display, width, height) = Encode(image, DisplaySide, 85);
            var (thumbnail, _, _) = Encode(image, ThumbnailSide, 80);
            return (new(display, thumbnail, width, height, ReadFacts(upload)), null);
        }
    }

    private static (byte[] Bytes, int Width, int Height) Encode(SKImage image, int maxSide, int quality)
    {
        var scale = Math.Min(1.0, (double)maxSide / Math.Max(image.Width, image.Height));
        var width = Math.Max(1, (int)Math.Round(image.Width * scale));
        var height = Math.Max(1, (int)Math.Round(image.Height * scale));
        using var surface = SKSurface.Create(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul, SKColorSpace.CreateSrgb()));
        surface.Canvas.Clear(SKColors.White);
        surface.Canvas.DrawImage(image, SKRect.Create(width, height), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        using var snapshot = surface.Snapshot();
        using var encoded = snapshot.Encode(SKEncodedImageFormat.Webp, quality);
        return (encoded.ToArray(), width, height);
    }

    internal static PhotoFacts ReadFacts(byte[] upload)
    {
        try
        {
            using var stream = new MemoryStream(upload, writable: false);
            var directories = ImageMetadataReader.ReadMetadata(stream);
            DateOnly? taken = directories.OfType<ExifSubIfdDirectory>().Any(d => d.TryGetDateTime(ExifDirectoryBase.TagDateTimeOriginal, out _))
                ? DateOnly.FromDateTime(directories.OfType<ExifSubIfdDirectory>().Select(d => d.TryGetDateTime(ExifDirectoryBase.TagDateTimeOriginal, out var at) ? at : default).First(at => at != default))
                : null;
            var gps = directories.OfType<GpsDirectory>().Select(d => d.TryGetGeoLocation(out var at) ? at : (GeoLocation?)null).FirstOrDefault(at => at is not null);
            var usable = gps is { IsZero: false } g && Math.Abs(g.Latitude) <= 90 && Math.Abs(g.Longitude) <= 180;
            return new(taken, usable ? gps!.Value.Latitude : null, usable ? gps!.Value.Longitude : null);
        }
        catch (Exception ex) when (ex is ImageProcessingException or IOException or MetadataException or ArgumentException or InvalidOperationException or OverflowException or IndexOutOfRangeException)
        {
            return new(null, null, null); // Damaged metadata: the photo itself was fine.
        }
    }
}
