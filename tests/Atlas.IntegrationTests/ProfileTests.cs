using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Atlas.Infrastructure.Persistence.Platform;
using Atlas.Modules.Identity.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SkiaSharp;

namespace Atlas.IntegrationTests;

public class ProfileTests(AtlasApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string NewHandle() => "t_" + Guid.NewGuid().ToString("N")[..12];

    [Fact]
    public async Task Profile_and_preferences_round_trip()
    {
        var (client, _, _) = await TestUsers.SignedInAsync(factory);
        var handle = NewHandle();

        var profile = await client.PutAsync("/api/v1/me/profile", new { displayName = "  Kavya  ", handle, bio = "Slow travel, trains and tea.", homeCity = "Chennai", visibility = "public" });
        profile.StatusCode.Should().Be(HttpStatusCode.OK);
        var me = await profile.Content.ReadFromJsonAsync<JsonElement>(Ct);
        me.GetProperty("profile").GetProperty("displayName").GetString().Should().Be("Kavya");
        me.GetProperty("profile").GetProperty("handle").GetString().Should().Be(handle);
        me.GetProperty("profile").GetProperty("visibility").GetString().Should().Be("public");

        var prefs = await client.PutAsync("/api/v1/me/preferences", new { currency = "INR", distanceUnit = "mi", travelStyles = new[] { "food", "culture", "food" } });
        prefs.StatusCode.Should().Be(HttpStatusCode.OK);
        var saved = (await client.GetJsonAsync("/api/v1/me")).GetProperty("preferences");
        saved.GetProperty("currency").GetString().Should().Be("INR");
        saved.GetProperty("distanceUnit").GetString().Should().Be("mi");
        saved.GetProperty("travelStyles").EnumerateArray().Select(s => s.GetString()).Should().Equal("culture", "food");
    }

    [Theory]
    [InlineData("ab", "handle")]
    [InlineData("Has Spaces", "handle")]
    [InlineData("admin", "handle")]
    public async Task Invalid_or_reserved_handles_are_refused(string handle, string field)
    {
        var (client, _, _) = await TestUsers.SignedInAsync(factory);
        var response = await client.PutAsync("/api/v1/me/profile", new { displayName = "X", handle, visibility = "private" });
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("errors").TryGetProperty(field, out _).Should().BeTrue();
    }

    [Fact]
    public async Task Preferences_only_accept_listed_values()
    {
        var (client, _, _) = await TestUsers.SignedInAsync(factory);
        var response = await client.PutAsync("/api/v1/me/preferences", new { currency = "XYZ", distanceUnit = "leagues", travelStyles = new[] { "skydiving" } });
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var errors = (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("errors");
        errors.TryGetProperty("currency", out _).Should().BeTrue();
        errors.TryGetProperty("distanceUnit", out _).Should().BeTrue();
        errors.TryGetProperty("travelStyles", out _).Should().BeTrue();
    }

    [Fact]
    public async Task A_public_profile_needs_a_handle()
    {
        var (client, _, _) = await TestUsers.SignedInAsync(factory);
        var response = await client.PutAsync("/api/v1/me/profile", new { displayName = "X", visibility = "public" });
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Handles_are_unique()
    {
        var (asha, _, _) = await TestUsers.SignedInAsync(factory);
        var (ben, _, _) = await TestUsers.SignedInAsync(factory, "Ben");
        var handle = NewHandle();

        (await asha.PutAsync("/api/v1/me/profile", new { displayName = "Asha", handle, visibility = "private" })).StatusCode.Should().Be(HttpStatusCode.OK);
        var taken = await ben.PutAsync("/api/v1/me/profile", new { displayName = "Ben", handle, visibility = "private" });
        taken.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await taken.ErrorCodeAsync()).Should().Be("profile.handle_taken");
    }

    [Fact]
    public async Task Handle_uniqueness_ignores_case_in_the_database()
    {
        // The API only accepts lowercase handles; the citext column is the last line of defence.
        var (_, _, ashaId) = await TestUsers.SignedInAsync(factory);
        var (_, _, benId) = await TestUsers.SignedInAsync(factory, "Ben");
        var handle = NewHandle();

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<IdentityModuleDbContext>();
        (await db.Profiles.SingleAsync(p => p.UserId == ashaId, Ct)).Handle = handle;
        await db.SaveChangesAsync(Ct);
        (await db.Profiles.SingleAsync(p => p.UserId == benId, Ct)).Handle = handle.ToUpperInvariant();
        var save = () => db.SaveChangesAsync(Ct);
        await save.Should().ThrowAsync<DbUpdateException>();
    }

    [Fact]
    public async Task Isolation_private_profiles_are_invisible_to_others_and_answer_404()
    {
        var (owner, _, _) = await TestUsers.SignedInAsync(factory, "Owner");
        var (stranger, _, _) = await TestUsers.SignedInAsync(factory, "Stranger");
        var anonymous = await TestUsers.AnonymousAsync(factory);
        var handle = NewHandle();

        await owner.PutAsync("/api/v1/me/profile", new { displayName = "Owner", handle, bio = "secret bio", visibility = "private" });
        await UploadAsync(owner, MakePng(300, 300), "me.png", "image/png");

        (await owner.GetAsync($"/api/v1/profiles/{handle}")).StatusCode.Should().Be(HttpStatusCode.OK);
        foreach (var other in new[] { stranger, anonymous })
        {
            var profile = await other.GetAsync($"/api/v1/profiles/{handle}");
            profile.StatusCode.Should().Be(HttpStatusCode.NotFound);
            (await profile.Content.ReadAsStringAsync(Ct)).Should().NotContain("secret bio");
            (await other.GetAsync($"/api/v1/profiles/{handle}/avatar")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        }

        await owner.PutAsync("/api/v1/me/profile", new { displayName = "Owner", handle, bio = "now public", visibility = "public" });
        (await stranger.GetJsonAsync($"/api/v1/profiles/{handle}")).GetProperty("bio").GetString().Should().Be("now public");
        (await anonymous.GetAsync($"/api/v1/profiles/{handle}/avatar")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Isolation_each_account_only_ever_sees_and_changes_its_own_data()
    {
        var (asha, ashaEmail, ashaId) = await TestUsers.SignedInAsync(factory, "Asha");
        var (ben, benEmail, benId) = await TestUsers.SignedInAsync(factory, "Ben");

        await asha.PutAsync("/api/v1/me/profile", new { displayName = "Asha", bio = "Asha's bio", visibility = "private" });
        await asha.PutAsync("/api/v1/me/preferences", new { currency = "INR", distanceUnit = "km", travelStyles = new[] { "food" } });
        // A user id smuggled into the body is ignored: the session decides whose data changes.
        await ben.PutAsync("/api/v1/me/profile", new { userId = ashaId, displayName = "Ben", bio = "Ben's bio", visibility = "private" });

        var asSeenByBen = await ben.GetJsonAsync("/api/v1/me");
        asSeenByBen.GetProperty("id").GetGuid().Should().Be(benId);
        asSeenByBen.GetProperty("email").GetString().Should().Be(benEmail);
        asSeenByBen.GetRawText().Should().NotContain("Asha").And.NotContain(ashaEmail);

        var ashaNow = await asha.GetJsonAsync("/api/v1/me");
        ashaNow.GetProperty("profile").GetProperty("bio").GetString().Should().Be("Asha's bio");

        var benExport = await ben.GetAsync("/api/v1/me/export");
        (await benExport.Content.ReadAsStringAsync(Ct)).Should().NotContain(ashaEmail).And.NotContain(ashaId.ToString());
    }

    [Fact]
    public async Task Avatar_is_cropped_resized_re_encoded_and_stripped_of_metadata()
    {
        var (client, _, _) = await TestUsers.SignedInAsync(factory);
        var jpegWithGps = InjectExif(MakeJpeg(1600, 900), "GPS-MARKER-51.5007N-0.1246W");

        var response = await UploadAsync(client, jpegWithGps, "holiday.jpg", "image/jpeg");
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        var url = (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("profile").GetProperty("avatarUrl").GetString();
        url.Should().StartWith("/api/v1/me/avatar?v=");

        var image = await client.GetAsync(url!);
        image.Content.Headers.ContentType!.MediaType.Should().Be("image/webp");
        var bytes = await image.Content.ReadAsByteArrayAsync(Ct);
        Encoding.ASCII.GetString(bytes).Should().NotContain("GPS-MARKER").And.NotContain("Exif");
        using var decoded = SKBitmap.Decode(bytes);
        decoded.Width.Should().Be(512);
        decoded.Height.Should().Be(512);

        var removed = await client.Http.DeleteAsync("/api/v1/me/avatar", Ct);
        (await removed.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("profile").GetProperty("avatarUrl").ValueKind.Should().Be(JsonValueKind.Null);
        (await client.GetAsync("/api/v1/me/avatar")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Avatar_type_is_decided_by_content_not_by_name()
    {
        var (client, _, _) = await TestUsers.SignedInAsync(factory);
        var fake = await UploadAsync(client, Encoding.UTF8.GetBytes("<script>alert(1)</script> not an image"), "photo.png", "image/png");
        fake.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await fake.ErrorCodeAsync()).Should().Be("avatar.invalid");

        var tooBig = await UploadAsync(client, new byte[6 * 1024 * 1024], "huge.png", "image/png");
        tooBig.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Data_export_contains_the_account_profile_preferences_and_consents()
    {
        var (client, email, userId) = await TestUsers.SignedInAsync(factory);
        var response = await client.GetAsync("/api/v1/me/export");
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        response.Content.Headers.ContentDisposition!.FileName.Should().Contain("atlas-my-data.json");

        var export = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        export.GetProperty("account").GetProperty("email").GetString().Should().Be(email);
        export.GetProperty("account").GetProperty("id").GetGuid().Should().Be(userId);
        export.GetProperty("consents").EnumerateArray().Select(c => c.GetProperty("consentType").GetString()).Should().BeEquivalentTo("terms", "privacy");
        export.GetRawText().Should().NotContainEquivalentOf("passwordHash");
    }

    [Fact]
    public async Task Deleting_the_account_needs_the_password_and_removes_everything()
    {
        var (client, email, userId) = await TestUsers.SignedInAsync(factory);
        await UploadAsync(client, MakePng(200, 200), "me.png", "image/png");

        (await client.PostAsync("/api/v1/me/delete", new { password = "not my password" })).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await client.PostAsync("/api/v1/me/delete", new { password = TestUsers.Password })).StatusCode.Should().Be(HttpStatusCode.NoContent);

        (await client.GetAsync("/api/v1/me")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        var again = await TestUsers.AnonymousAsync(factory);
        (await again.PostAsync("/api/v1/auth/sign-in", new { email, password = TestUsers.Password, rememberMe = false })).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        await using var scope = factory.Services.CreateAsyncScope();
        var identity = scope.ServiceProvider.GetRequiredService<IdentityModuleDbContext>();
        (await identity.Users.AnyAsync(u => u.Id == userId, Ct)).Should().BeFalse();
        (await identity.Profiles.AnyAsync(p => p.UserId == userId, Ct)).Should().BeFalse();
        (await identity.Preferences.AnyAsync(p => p.UserId == userId, Ct)).Should().BeFalse();
        (await identity.Consents.AnyAsync(c => c.UserId == userId, Ct)).Should().BeFalse();

        var platform = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        var entry = await platform.AuditLogs.SingleAsync(a => a.Action == "user.deleted" && a.EntityId == userId.ToString(), Ct);
        entry.ActorId.Should().BeNull();
        entry.Changes.Should().BeNull();
    }

    private static async Task<HttpResponseMessage> UploadAsync(ApiClient client, byte[] bytes, string name, string contentType)
    {
        using var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        form.Add(file, "file", name);
        return await client.Http.PutAsync("/api/v1/me/avatar", form, Ct);
    }

    private static byte[] MakePng(int w, int h) => Encode(w, h, SKEncodedImageFormat.Png);

    private static byte[] MakeJpeg(int w, int h) => Encode(w, h, SKEncodedImageFormat.Jpeg);

    private static byte[] Encode(int w, int h, SKEncodedImageFormat format)
    {
        using var bitmap = new SKBitmap(w, h);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(new SKColor(30, 74, 56));
            using var paint = new SKPaint { Color = new SKColor(164, 83, 47) };
            canvas.DrawCircle(w / 2f, h / 2f, Math.Min(w, h) / 3f, paint);
        }

        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(format, 90);
        return data.ToArray();
    }

    /// <summary>Inserts an APP1 "Exif" segment (with a recognisable marker standing in for GPS data) right after the JPEG SOI marker.</summary>
    private static byte[] InjectExif(byte[] jpeg, string marker)
    {
        var payload = Encoding.ASCII.GetBytes("Exif\0\0" + "II*\0" + marker);
        var length = payload.Length + 2;
        byte[] segment = [0xFF, 0xE1, (byte)(length >> 8), (byte)(length & 0xFF), .. payload];
        return [.. jpeg[..2], .. segment, .. jpeg[2..]];
    }
}
