using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Atlas.Modules.Memories.Persistence;
using Atlas.UnitTests;
using Azure.Storage.Blobs;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Atlas.IntegrationTests;

/// <summary>Journals, photos, videos and albums (M9) on real PostgreSQL and blob storage: who sees what, what is kept, and what goes.</summary>
public sealed class MemoryTests(AtlasApiFactory factory)
{
    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.UtcNow);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string D(DateOnly date) => date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    private sealed record Person(ApiClient Client, string Email, Guid Id);

    private async Task<Person> PersonAsync(string name)
    {
        var (client, email, id) = await TestUsers.SignedInAsync(factory, name);
        return new(client, email, id);
    }

    private static async Task<JsonElement> JsonAsync(HttpResponseMessage response, HttpStatusCode expected)
    {
        response.StatusCode.Should().Be(expected, await response.Content.ReadAsStringAsync(Ct));
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    private static async Task<Guid> IdAsync(HttpResponseMessage response) => (await JsonAsync(response, HttpStatusCode.Created)).GetProperty("id").GetGuid();

    private static async Task RefusedAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        response.StatusCode.Should().Be(status, await response.Content.ReadAsStringAsync(Ct));
        (await response.ErrorCodeAsync()).Should().Be(code);
    }

    private static async Task<Guid> TripAsync(Person owner) =>
        await IdAsync(await owner.Client.PostAsync("/api/v1/trips", new { title = "Goa together", startDate = D(Today.AddDays(-2)), endDate = D(Today.AddDays(2)), currency = "INR" }));

    private static async Task JoinAsync(Person owner, Guid trip, Person guest)
    {
        var id = await IdAsync(await owner.Client.PostAsync($"/api/v1/trips/{trip}/invitations", new { email = guest.Email, role = "Viewer" }));
        (await guest.Client.PostAsync($"/api/v1/trips/invitations/{id}/accept")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    private static async Task<HttpResponseMessage> UploadAsync(Person person, byte[] bytes, bool keepLocation = false, Guid? trip = null, Guid? key = null, DateOnly? date = null)
    {
        using var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue("text/html"); // Ignored: the type is read from the file.
        form.Add(file, "file", "../../evil.html");
        form.Add(new StringContent(keepLocation ? "true" : "false"), "keepLocation");
        if (trip is not null)
        {
            form.Add(new StringContent(trip.Value.ToString()), "tripId");
        }

        if (date is not null)
        {
            form.Add(new StringContent(D(date.Value)), "date");
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/media") { Content = form };
        if (key is not null)
        {
            request.Headers.Add("Idempotency-Key", key.Value.ToString());
        }

        return await person.Client.Http.SendAsync(request, Ct);
    }

    private static Task<HttpResponseMessage> JournalAsync(Person person, Guid? trip = null, string visibility = "private") =>
        person.Client.PostAsync("/api/v1/journals", new { title = "Slow days in Goa", tripId = trip, visibility });

    private static object Entry(string body = "We watched the boats come in.", Guid[]? media = null, uint? version = null, DateOnly? date = null) =>
        new { title = "First evening", body, date = D(date ?? Today), place = "Palolem", mediaIds = media, version };

    private static async Task<HttpStatusCode> StatusAsync(Person person, string url) => (await person.Client.GetAsync(url)).StatusCode;

    private async Task<int> StoredFilesAsync(Guid owner)
    {
        var count = 0;
        var container = factory.Services.GetRequiredService<BlobServiceClient>().GetBlobContainerClient("memories");
        await container.CreateIfNotExistsAsync(cancellationToken: Ct);
        await foreach (var _ in container.GetBlobsAsync(new Azure.Storage.Blobs.Models.GetBlobsOptions { Prefix = $"{owner}/" }, Ct))
        {
            count++;
        }

        return count;
    }

    private static bool Holds(byte[] file, string text) => file.AsSpan().IndexOf(Encoding.ASCII.GetBytes(text)) >= 0;

    [Fact]
    public async Task What_is_stored_of_a_photo_or_video_hides_nothing()
    {
        var asha = await PersonAsync("Asha Rao");
        var photo = await JsonAsync(await UploadAsync(asha, TestMedia.Jpeg()), HttpStatusCode.Created);
        photo.GetProperty("latitude").ValueKind.Should().Be(JsonValueKind.Null, "nobody asked to keep it");
        photo.GetProperty("date").GetString().Should().Be("2024-03-05");
        var kept = await JsonAsync(await UploadAsync(asha, TestMedia.Jpeg(), keepLocation: true), HttpStatusCode.Created);
        kept.GetProperty("latitude").GetDouble().Should().BeApproximately(12.9716, 0.001);
        var video = await JsonAsync(await UploadAsync(asha, TestMedia.Mp4(), date: Today), HttpStatusCode.Created);
        video.GetProperty("durationSeconds").GetInt32().Should().Be(5);

        foreach (var id in new[] { photo, kept, video }.Select(m => m.GetProperty("id").GetGuid()))
        {
            var file = await asha.Client.GetAsync($"/api/v1/media/{id}/file");
            Holds(await file.Content.ReadAsByteArrayAsync(Ct), TestMedia.Secret).Should().BeFalse();
            file.Headers.CacheControl!.NoCache.Should().BeTrue("the browser must ask every time");
            file.Headers.CacheControl.Public.Should().BeFalse();
            file.Headers.GetValues("Content-Security-Policy").Should().Equal("sandbox");
        }

        // Forgetting the place later is final.
        var keptId = kept.GetProperty("id").GetGuid();
        (await JsonAsync(await asha.Client.PutAsync($"/api/v1/media/{keptId}", new { caption = "Sunset", date = D(Today), keepLocation = false }), HttpStatusCode.OK)).GetProperty("latitude").ValueKind.Should().Be(JsonValueKind.Null);
        (await JsonAsync(await asha.Client.PutAsync($"/api/v1/media/{keptId}", new { caption = "Sunset", date = D(Today), keepLocation = true }), HttpStatusCode.OK)).GetProperty("latitude").ValueKind.Should().Be(JsonValueKind.Null);
    }

    [Fact]
    public async Task A_video_can_be_read_from_the_middle_and_an_unchanged_photo_is_not_sent_again()
    {
        var asha = await PersonAsync("Asha Rao");
        var video = await IdAsync(await UploadAsync(asha, TestMedia.Mp4()));
        using var part = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/media/{video}/file");
        part.Headers.Range = new RangeHeaderValue(4, 7);
        var answer = await asha.Client.Http.SendAsync(part, Ct);
        answer.StatusCode.Should().Be(HttpStatusCode.PartialContent);
        (await answer.Content.ReadAsStringAsync(Ct)).Should().Be("ftyp");

        var photo = await IdAsync(await UploadAsync(asha, TestMedia.Jpeg()));
        var first = await asha.Client.GetAsync($"/api/v1/media/{photo}/thumbnail");
        using var again = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/media/{photo}/thumbnail");
        again.Headers.IfNoneMatch.Add(first.Headers.ETag!);
        (await asha.Client.Http.SendAsync(again, Ct)).StatusCode.Should().Be(HttpStatusCode.NotModified);
    }

    [Fact]
    public async Task Other_files_and_wrong_details_are_refused_and_leave_nothing_behind()
    {
        var asha = await PersonAsync("Asha Rao");
        foreach (var bytes in new[] { "<html>hello</html> and more"u8.ToArray(), "%PDF-1.7 and more text"u8.ToArray(), TestMedia.Mp4(withPicture: false) })
        {
            (await UploadAsync(asha, bytes)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        }

        (await UploadAsync(asha, TestMedia.Jpeg(), trip: Guid.NewGuid())).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await UploadAsync(asha, TestMedia.Jpeg(), date: Today.AddDays(5))).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await JournalAsync(asha, visibility: "public")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await JournalAsync(asha, visibility: "trip")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await StoredFilesAsync(asha.Id)).Should().Be(0);
    }

    [Fact]
    public async Task The_same_upload_sent_twice_is_stored_once()
    {
        var asha = await PersonAsync("Asha Rao");
        var key = Guid.NewGuid();
        var bytes = TestMedia.Jpeg();
        var answers = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => UploadAsync(asha, bytes, key: key)));
        var ids = new List<Guid>();
        foreach (var answer in answers)
        {
            ids.Add(await IdAsync(answer));
        }

        ids.Distinct().Should().ContainSingle();
        (await StoredFilesAsync(asha.Id)).Should().Be(2, "a photo and its small copy");
    }

    [Fact]
    public async Task Memories_are_private_until_they_are_shared_with_the_trip()
    {
        var asha = await PersonAsync("Asha Rao");
        var ravi = await PersonAsync("Ravi Menon");
        var stranger = await PersonAsync("Some One");
        var trip = await TripAsync(asha);
        await JoinAsync(asha, trip, ravi);
        var inEntry = await IdAsync(await UploadAsync(asha, TestMedia.Jpeg(), keepLocation: true, trip: trip));
        var inAlbum = await IdAsync(await UploadAsync(asha, TestMedia.Jpeg(), trip: trip));
        var loose = await IdAsync(await UploadAsync(asha, TestMedia.Jpeg(), trip: trip));
        var journal = await IdAsync(await JournalAsync(asha, trip));
        var entry = await IdAsync(await asha.Client.PostAsync($"/api/v1/journals/{journal}/entries", Entry(media: [inEntry])));
        var album = await IdAsync(await asha.Client.PostAsync("/api/v1/albums", new { title = "Beaches", tripId = trip, visibility = "private" }));
        (await asha.Client.PostAsync($"/api/v1/albums/{album}/items", new { mediaIds = new[] { inAlbum } })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        string[] all = [$"/api/v1/journals/{journal}", $"/api/v1/albums/{album}", $"/api/v1/media/{inEntry}/file", $"/api/v1/media/{inEntry}/thumbnail", $"/api/v1/media/{inAlbum}/file", $"/api/v1/media/{loose}/file"];

        foreach (var url in all)
        {
            (await StatusAsync(asha, url)).Should().Be(HttpStatusCode.OK);
            (await StatusAsync(ravi, url)).Should().Be(HttpStatusCode.NotFound, $"{url} is private, even for someone on its trip");
        }

        (await ravi.Client.GetJsonAsync("/api/v1/journals")).GetArrayLength().Should().Be(0);

        // Shared: the journal and the photo in it, and nothing else.
        var version = (await asha.Client.GetJsonAsync($"/api/v1/journals/{journal}")).GetProperty("version").GetUInt32();
        (await asha.Client.PutAsync($"/api/v1/journals/{journal}", new { title = "Slow days in Goa", tripId = trip, visibility = "trip", version })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        var seen = await ravi.Client.GetJsonAsync($"/api/v1/journals/{journal}");
        seen.GetProperty("isMine").GetBoolean().Should().BeFalse();
        var photo = seen.GetProperty("entries")[0].GetProperty("media")[0];
        photo.GetProperty("latitude").ValueKind.Should().Be(JsonValueKind.Null, "the exact place stays with the owner");
        photo.GetProperty("sizeBytes").ValueKind.Should().Be(JsonValueKind.Null);
        (await StatusAsync(ravi, $"/api/v1/media/{inEntry}/file")).Should().Be(HttpStatusCode.OK);
        (await StatusAsync(ravi, $"/api/v1/media/{inAlbum}/file")).Should().Be(HttpStatusCode.NotFound);
        (await StatusAsync(ravi, $"/api/v1/media/{loose}/file")).Should().Be(HttpStatusCode.NotFound);
        (await ravi.Client.GetJsonAsync("/api/v1/journals")).GetArrayLength().Should().Be(1);
        (await ravi.Client.GetJsonAsync("/api/v1/media")).GetProperty("items").GetArrayLength().Should().Be(0, "the timeline is one's own");
        var notice = (await ravi.Client.GetJsonAsync("/api/v1/notifications")).GetProperty("items").EnumerateArray().Select(n => n.GetProperty("text").GetString());
        notice.Should().Contain("Asha Rao shared a journal from “Goa together”.");

        // Seeing is not changing.
        (await ravi.Client.PutAsync($"/api/v1/journals/{journal}", new { title = "Mine", visibility = "private", version })).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await ravi.Client.PostAsync($"/api/v1/journals/{journal}/entries", Entry())).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await ravi.Client.PutAsync($"/api/v1/media/{inEntry}", new { date = D(Today), keepLocation = true })).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await ravi.Client.PostAsync($"/api/v1/albums/{album}/items", new { mediaIds = new[] { inEntry } })).StatusCode.Should().Be(HttpStatusCode.NotFound);
        foreach (var url in new[] { $"/api/v1/journals/{journal}", $"/api/v1/journals/{journal}/entries/{entry}", $"/api/v1/albums/{album}", $"/api/v1/media/{inEntry}" })
        {
            await ravi.Client.DeleteAsync(url);
        }

        foreach (var url in all)
        {
            (await StatusAsync(asha, url)).Should().Be(HttpStatusCode.OK, "nobody else can delete it");
            (await StatusAsync(stranger, url)).Should().Be(HttpStatusCode.NotFound);
        }

        // Leaving the trip ends it at once.
        (await ravi.Client.DeleteAsync($"/api/v1/trips/{trip}/members/{ravi.Id}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await StatusAsync(ravi, $"/api/v1/journals/{journal}")).Should().Be(HttpStatusCode.NotFound);
        (await StatusAsync(ravi, $"/api/v1/media/{inEntry}/file")).Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task What_a_person_shared_goes_from_view_when_they_leave_and_stays_theirs_when_the_trip_is_deleted()
    {
        var asha = await PersonAsync("Asha Rao");
        var ravi = await PersonAsync("Ravi Menon");
        var trip = await TripAsync(asha);
        await JoinAsync(asha, trip, ravi);
        var journal = await IdAsync(await JournalAsync(ravi, trip, "trip"));
        (await StatusAsync(asha, $"/api/v1/journals/{journal}")).Should().Be(HttpStatusCode.OK);
        (await asha.Client.DeleteAsync($"/api/v1/trips/{trip}/members/{ravi.Id}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await StatusAsync(asha, $"/api/v1/journals/{journal}")).Should().Be(HttpStatusCode.NotFound, "its writer is no longer on the trip");
        (await asha.Client.GetJsonAsync("/api/v1/journals")).GetArrayLength().Should().Be(0);

        var own = await IdAsync(await JournalAsync(asha, trip, "trip"));
        var photo = await IdAsync(await UploadAsync(asha, TestMedia.Jpeg(), trip: trip));
        (await asha.Client.DeleteAsync($"/api/v1/trips/{trip}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        var after = await asha.Client.GetJsonAsync($"/api/v1/journals/{own}");
        after.GetProperty("visibility").GetString().Should().Be("private");
        after.GetProperty("trip").ValueKind.Should().Be(JsonValueKind.Null);
        (await StatusAsync(asha, $"/api/v1/media/{photo}/file")).Should().Be(HttpStatusCode.OK);
        (await ravi.Client.GetJsonAsync($"/api/v1/journals/{journal}")).GetProperty("visibility").GetString().Should().Be("private");
    }

    [Fact]
    public async Task Entries_keep_to_ones_own_photos_and_never_overwrite_a_newer_version()
    {
        var asha = await PersonAsync("Asha Rao");
        var ravi = await PersonAsync("Ravi Menon");
        var theirs = await IdAsync(await UploadAsync(ravi, TestMedia.Jpeg()));
        var photo = await IdAsync(await UploadAsync(asha, TestMedia.Jpeg()));
        var journal = await IdAsync(await JournalAsync(asha));
        var url = $"/api/v1/journals/{journal}/entries";
        (await asha.Client.PostAsync(url, Entry(media: [theirs]))).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await asha.Client.PostAsync(url, Entry(body: " "))).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await asha.Client.PostAsync(url, Entry(date: Today.AddDays(3)))).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var entry = await IdAsync(await asha.Client.PostAsync(url, Entry(media: [photo])));
        (await asha.Client.PostAsync(url, Entry(media: [photo]))).StatusCode.Should().Be(HttpStatusCode.BadRequest, "a photo is in one entry at most");

        async Task<JsonElement> ReadAsync() => (await asha.Client.GetJsonAsync($"/api/v1/journals/{journal}")).GetProperty("entries")[0];
        var version = (await ReadAsync()).GetProperty("version").GetUInt32();
        (await asha.Client.PutAsync($"{url}/{entry}", Entry(media: [], version: version))).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await ReadAsync()).GetProperty("media").GetArrayLength().Should().Be(0);
        await RefusedAsync(await asha.Client.PutAsync($"{url}/{entry}", Entry(body: "Older text", version: version)), HttpStatusCode.Conflict, "memories.changed");

        // Deleting the journal keeps the photos.
        (await asha.Client.DeleteAsync($"/api/v1/journals/{journal}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await StatusAsync(asha, $"/api/v1/media/{photo}/file")).Should().Be(HttpStatusCode.OK);
        (await asha.Client.DeleteAsync($"/api/v1/media/{photo}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await StoredFilesAsync(asha.Id)).Should().Be(0);
    }

    [Fact]
    public async Task The_timeline_pages_through_everything_once_newest_first()
    {
        var asha = await PersonAsync("Asha Rao");
        var journal = await IdAsync(await JournalAsync(asha));
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MemoriesDbContext>();
            for (var i = 0; i < 100; i++)
            {
                db.Media.Add(new(Guid.CreateVersion7()) { OwnerId = asha.Id, TakenOn = Today.AddDays(-i / 7), SizeBytes = 1000 });
                if (i % 4 == 0)
                {
                    db.Entries.Add(new(Guid.CreateVersion7()) { JournalId = journal, Body = "A day", HappenedOn = Today.AddDays(-i / 7) });
                }
            }

            await db.SaveChangesAsync(Ct);
        }

        var seen = new List<(string Date, Guid Id)>();
        string? cursor = null;
        var pages = 0;
        do
        {
            var page = await asha.Client.GetJsonAsync($"/api/v1/media?cursor={cursor}");
            seen.AddRange(page.GetProperty("items").EnumerateArray().Select(i => (i.GetProperty("date").GetString()!, (i.GetProperty("media").ValueKind == JsonValueKind.Null ? i.GetProperty("entry") : i.GetProperty("media")).GetProperty("id").GetGuid())));
            page.GetProperty("storage").GetProperty("usedBytes").GetInt64().Should().Be(100_000);
            cursor = page.GetProperty("nextCursor").GetString();
            pages++;
        }
        while (cursor is not null);

        pages.Should().Be(3);
        seen.Should().HaveCount(125);
        seen.Select(s => s.Id).Should().OnlyHaveUniqueItems();
        seen.Select(s => s.Date).Should().BeInDescendingOrder(StringComparer.Ordinal);
        (await asha.Client.GetAsync("/api/v1/media?cursor=nonsense")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await asha.Client.GetJsonAsync("/api/v1/media?mediaOnly=true")).GetProperty("items").EnumerateArray().Should().OnlyContain(i => i.GetProperty("entry").ValueKind == JsonValueKind.Null);
    }

    [Fact]
    public async Task A_full_storage_takes_nothing_more()
    {
        var asha = await PersonAsync("Asha Rao");
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MemoriesDbContext>();
            db.Media.Add(new(Guid.CreateVersion7()) { OwnerId = asha.Id, TakenOn = Today, SizeBytes = Atlas.Modules.Memories.Domain.MediaItem.QuotaBytesPerPerson - 10 });
            await db.SaveChangesAsync(Ct);
        }

        await RefusedAsync(await UploadAsync(asha, TestMedia.Jpeg()), HttpStatusCode.Conflict, "memories.storage_full");
        (await StoredFilesAsync(asha.Id)).Should().Be(0);
    }

    [Fact]
    public async Task Everything_is_in_the_download_and_goes_with_the_account()
    {
        var asha = await PersonAsync("Asha Rao");
        var journal = await IdAsync(await JournalAsync(asha));
        var photo = await IdAsync(await UploadAsync(asha, TestMedia.Jpeg(), keepLocation: true));
        await IdAsync(await asha.Client.PostAsync($"/api/v1/journals/{journal}/entries", Entry(body: "Only for me", media: [photo])));
        var album = await IdAsync(await asha.Client.PostAsync("/api/v1/albums", new { title = "Beaches", visibility = "private" }));
        await asha.Client.PostAsync($"/api/v1/albums/{album}/items", new { mediaIds = new[] { photo } });

        var export = await (await asha.Client.GetAsync("/api/v1/me/export")).Content.ReadAsStringAsync(Ct);
        export.Should().Contain("Only for me").And.Contain("Beaches").And.Contain($"/api/v1/media/{photo}/file").And.Contain("12.97");

        (await asha.Client.PostAsync("/api/v1/me/delete", new { password = TestUsers.Password })).IsSuccessStatusCode.Should().BeTrue();
        (await StoredFilesAsync(asha.Id)).Should().Be(0);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<MemoriesDbContext>();
        (await db.Media.AnyAsync(m => m.OwnerId == asha.Id, Ct)).Should().BeFalse();
        (await db.Journals.AnyAsync(j => j.OwnerId == asha.Id, Ct)).Should().BeFalse();
        (await db.Albums.AnyAsync(a => a.OwnerId == asha.Id, Ct)).Should().BeFalse();
    }

    [Fact]
    public async Task Nobody_gets_in_without_signing_in()
    {
        var anonymous = await TestUsers.AnonymousAsync(factory);
        foreach (var url in new[] { "/api/v1/journals", "/api/v1/media", "/api/v1/albums", $"/api/v1/media/{Guid.NewGuid()}/file" })
        {
            (await anonymous.GetAsync(url)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        }
    }

    [Fact]
    public async Task A_page_of_photos_does_not_use_up_the_requests_for_everything_else()
    {
        var asha = await PersonAsync("Asha Rao");
        using var limited = factory.WithWebHostBuilder(b => b.UseSetting("RateLimiting:GlobalPermitPerMinute", "8").UseSetting("RateLimiting:MediaReadPermitPerMinute", "12"));
        var client = new ApiClient(limited.CreateDefaultClient(new Microsoft.AspNetCore.Mvc.Testing.Handlers.CookieContainerHandler()));
        await client.RefreshCsrfAsync();
        (await client.PostAsync("/api/v1/auth/sign-in", new { email = asha.Email, password = TestUsers.Password, rememberMe = false })).IsSuccessStatusCode.Should().BeTrue();

        var photos = new List<HttpStatusCode>();
        for (var i = 0; i < 13; i++)
        {
            photos.Add((await client.GetAsync($"/api/v1/media/{Guid.NewGuid()}/thumbnail")).StatusCode);
        }

        photos.Take(12).Should().AllBeEquivalentTo(HttpStatusCode.NotFound, "more than the general limit allows");
        photos[12].Should().Be(HttpStatusCode.TooManyRequests, "photos have a limit too");
        (await client.GetAsync("/api/v1/media")).StatusCode.Should().Be(HttpStatusCode.OK, "everything else still works");
    }
}
