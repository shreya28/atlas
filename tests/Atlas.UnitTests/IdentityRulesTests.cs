using Atlas.Modules.Identity.Avatars;
using Atlas.Modules.Identity.Domain;
using Atlas.Modules.Identity.Emails;
using Atlas.Modules.Identity.Security;
using SkiaSharp;

namespace Atlas.UnitTests;

public class CommonPasswordValidatorTests
{
    private static readonly CommonPasswordValidator Validator = new();

    private static async Task<bool> Accepts(string password, string email = "meera.iyer@example.test") =>
        (await Validator.ValidateAsync(null!, new AtlasUser { Email = email }, password)).Succeeded;

    [Theory]
    [InlineData("1234567890")]
    [InlineData("Password123!")]
    [InlineData("qwertyuiop")]
    [InlineData("zzzzzzzzzzzz")]
    [InlineData("password1!")]
    [InlineData("ILoveMySchool")]
    [InlineData("travel12345")]
    public async Task Refuses_well_known_and_single_character_passwords(string password) =>
        (await Accepts(password)).Should().BeFalse();

    [Fact]
    public async Task Refuses_passwords_built_from_the_email_address() =>
        (await Accepts("meera.iyer2026!")).Should().BeFalse();

    [Theory]
    [InlineData("correct horse battery")]
    [InlineData("monsoon-in-kerala-77")]
    public async Task Accepts_ordinary_long_passphrases(string password) =>
        (await Accepts(password)).Should().BeTrue();
}

public class AvatarProcessorTests
{
    private static byte[] Image(int w, int h, SKEncodedImageFormat format = SKEncodedImageFormat.Png)
    {
        using var bitmap = new SKBitmap(w, h);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.SeaGreen);
        }

        using var image = SKImage.FromBitmap(bitmap);
        return image.Encode(format, 90).ToArray();
    }

    [Theory]
    [InlineData(SKEncodedImageFormat.Png)]
    [InlineData(SKEncodedImageFormat.Jpeg)]
    [InlineData(SKEncodedImageFormat.Webp)]
    public void Recognises_supported_formats_by_their_first_bytes(SKEncodedImageFormat format) =>
        Atlas.Infrastructure.Imaging.PhotoReader.Sniff(Image(10, 10, format)).Should().Be(format);

    [Fact]
    public void Rejects_files_that_are_not_images_whatever_they_are_called()
    {
        Atlas.Infrastructure.Imaging.PhotoReader.Sniff("GIF89a"u8).Should().BeNull();
        AvatarProcessor.Process("<svg onload=alert(1)>"u8).IsSuccess.Should().BeFalse();
        AvatarProcessor.Process([]).IsSuccess.Should().BeFalse();
    }

    [Fact]
    public void Rejects_a_png_header_followed_by_garbage()
    {
        byte[] bytes = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3, 4, 5, 6, 7, 8];
        var result = AvatarProcessor.Process(bytes);
        result.IsSuccess.Should().BeFalse();
        result.Error!.Code.Should().Be("avatar.invalid");
    }

    [Fact]
    public void Refuses_images_with_huge_dimensions_before_decoding_them() =>
        AvatarProcessor.Process(Image(8001, 2)).IsSuccess.Should().BeFalse();

    [Fact]
    public void Produces_a_centred_512px_square_webp()
    {
        var result = AvatarProcessor.Process(Image(1600, 900));
        result.IsSuccess.Should().BeTrue();
        Atlas.Infrastructure.Imaging.PhotoReader.Sniff(result.Value).Should().Be(SKEncodedImageFormat.Webp);
        using var decoded = SKBitmap.Decode(result.Value);
        (decoded.Width, decoded.Height).Should().Be((512, 512));
    }

    [Fact]
    public void Never_upscales_small_photos()
    {
        using var decoded = SKBitmap.Decode(AvatarProcessor.Process(Image(120, 80)).Value);
        (decoded.Width, decoded.Height).Should().Be((80, 80));
    }
}

public class AccountEmailTokenTests
{
    [Fact]
    public void Tokens_survive_the_round_trip_through_a_url()
    {
        const string token = "CfDJ8+abc/def==";
        var encoded = AccountEmails.EncodeToken(token);
        encoded.Should().MatchRegex("^[A-Za-z0-9_-]+$");
        AccountEmails.DecodeToken(encoded).Should().Be(token);
    }

    [Fact]
    public void A_malformed_token_decodes_to_null_instead_of_throwing() =>
        AccountEmails.DecodeToken("not*base64!").Should().BeNull();
}
