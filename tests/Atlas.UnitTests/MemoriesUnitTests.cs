using System.Text;
using Atlas.Modules.Memories.Media;
using SkiaSharp;

namespace Atlas.UnitTests;

/// <summary>What Atlas keeps of a photo or video (M9): the picture, and nothing hidden in the file.</summary>
public sealed class MemoriesUnitTests
{
    private static bool Holds(byte[] file, string text) => file.AsSpan().IndexOf(Encoding.ASCII.GetBytes(text)) >= 0;

    [Fact]
    public void A_photo_is_kept_without_its_hidden_data()
    {
        var original = TestMedia.Jpeg();
        Holds(original, TestMedia.Secret).Should().BeTrue("the test photo must have something to hide");

        var (photo, problem) = PhotoProcessor.Process(original);

        problem.Should().BeNull();
        foreach (var stored in new[] { photo!.Display, photo.Thumbnail })
        {
            Holds(stored, TestMedia.Secret).Should().BeFalse();
            Holds(stored, "Exif").Should().BeFalse();
            PhotoProcessor.ReadFacts(stored).Should().Be(new PhotoFacts(null, null, null));
        }
    }

    [Fact]
    public void The_day_and_place_are_read_before_they_go()
    {
        var facts = PhotoProcessor.Process(TestMedia.Jpeg()).Photo!.Facts;
        facts.TakenOn.Should().Be(new DateOnly(2024, 3, 5));
        facts.Latitude.Should().BeApproximately(12.9716, 0.0001);
        facts.Longitude.Should().BeApproximately(77.5946, 0.0001);

        PhotoProcessor.Process(TestMedia.Jpeg(gps: false)).Photo!.Facts.Latitude.Should().BeNull();
    }

    [Fact]
    public void Large_photos_become_smaller_and_small_ones_stay_as_they_are()
    {
        var large = PhotoProcessor.Process(TestMedia.Jpeg(6000, 3000)).Photo!;
        (large.Width, large.Height).Should().Be((2560, 1280));
        using var thumbnail = SKBitmap.Decode(large.Thumbnail);
        (thumbnail.Width, thumbnail.Height).Should().Be((480, 240));

        var small = PhotoProcessor.Process(TestMedia.Jpeg(60, 40)).Photo!;
        (small.Width, small.Height).Should().Be((60, 40));
    }

    [Fact]
    public void A_photo_taken_upright_stays_upright()
    {
        var photo = PhotoProcessor.Process(TestMedia.Jpeg(60, 40, orientation: 6)).Photo!;
        (photo.Width, photo.Height).Should().Be((40, 60));
    }

    [Theory]
    [InlineData("GIF89a and some more")]
    [InlineData("%PDF-1.7")]
    [InlineData("")]
    public void Other_files_are_refused(string content) =>
        PhotoProcessor.Process(Encoding.ASCII.GetBytes(content)).Problem.Should().Be("Use a JPEG, PNG or WebP photo.");

    [Fact]
    public void A_damaged_photo_is_refused() =>
        PhotoProcessor.Process([0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3, 4]).Problem.Should().StartWith("The photo couldn’t be read");

    [Theory]
    [InlineData(false, 1920, 1080)]
    [InlineData(true, 1080, 1920)]
    public void A_video_loses_everything_but_picture_and_sound(bool turned, int width, int height)
    {
        var original = TestMedia.Mp4(turned: turned);
        using var file = new MemoryStream();
        file.Write(original);

        Mp4Cleaner.Clean(file).Should().Be(new VideoFacts(width, height, 5));

        var cleaned = file.ToArray();
        cleaned.Length.Should().Be(original.Length, "nothing in the file may move");
        Holds(cleaned, TestMedia.Secret).Should().BeFalse();
        Holds(cleaned, "PICTUREPICTURE!!").Should().BeTrue("the film itself stays");
        Holds(cleaned, "xyz").Should().BeFalse();
        file.Position = 0;
        Mp4Cleaner.Clean(file).Should().NotBeNull("a cleaned video is still a video");
    }

    [Fact]
    public void Files_that_only_look_like_videos_are_refused()
    {
        var film = TestMedia.Mp4();
        byte[][] wrong =
        [
            TestMedia.Mp4(withPicture: false),
            TestMedia.Mp4(sampleOffset: 5_000_000),
            film[..40],
            TestMedia.Box("ftyp", Encoding.ASCII.GetBytes("isom")),
            [.. film, .. TestMedia.Box("moof", new byte[8])],
            [.. film[..^4], 0xFF, 0xFF, 0xFF, 0xFF, 0, 0, 0, 1, (byte)'f', (byte)'r', (byte)'e', (byte)'e'],
        ];
        foreach (var bytes in wrong)
        {
            using var file = new MemoryStream();
            file.Write(bytes);
            Mp4Cleaner.Clean(file).Should().BeNull();
        }
    }

    [Fact]
    public void Damaged_videos_never_crash_the_reader()
    {
        var film = TestMedia.Mp4();
        var random = new Random(20261223);
        for (var i = 0; i < 20_000; i++)
        {
            var bytes = (byte[])film.Clone();
            for (var change = random.Next(1, 5); change > 0; change--)
            {
                bytes[random.Next(bytes.Length)] = (byte)random.Next(256);
            }

            using var file = new MemoryStream();
            file.Write(bytes, 0, random.Next(4) == 0 ? random.Next(bytes.Length) : bytes.Length);
            var act = () => Mp4Cleaner.Clean(file);
            act.Should().NotThrow();
        }
    }
}
