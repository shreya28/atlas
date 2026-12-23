using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Atlas.Modules.Community.Features;
using Atlas.Modules.Community.Persistence;
using Atlas.Modules.Identity.Features;
using Atlas.Modules.Identity.Persistence;
using Atlas.UnitTests;
using Azure.Storage.Blobs;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Atlas.IntegrationTests;

/// <summary>The community (M10) on real PostgreSQL and blob storage: what strangers can see, what they can't, and who may do what.</summary>
public sealed class CommunityTests(AtlasApiFactory factory)
{
    private const string Api = "/api/v1/community";
    private static readonly DateOnly Start = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(40);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string D(DateOnly date) => date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    private sealed record Person(ApiClient Client, string Email, Guid Id, string Name, string Handle);

    private async Task<Person> PersonAsync(string name, bool open = true, bool listed = false, string[]? styles = null)
    {
        var (client, email, id) = await TestUsers.SignedInAsync(factory, name);
        var person = new Person(client, email, id, name, $"t{Guid.NewGuid():N}"[..20]);
        if (styles is not null)
        {
            (await client.PutAsync("/api/v1/me/preferences", new { distanceUnit = "km", travelStyles = styles })).StatusCode.Should().Be(HttpStatusCode.OK);
        }

        await ProfileAsync(person, open, listed);
        return person;
    }

    private static async Task ProfileAsync(Person person, bool open, bool listed = false) =>
        (await person.Client.PutAsync("/api/v1/me/profile", new { displayName = person.Name, handle = person.Handle, homeCity = "Chennai", visibility = open ? "public" : "private", discoverable = listed }))
            .StatusCode.Should().Be(HttpStatusCode.OK);

    private static async Task<Guid> IdAsync(HttpResponseMessage response)
    {
        response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }

    private static Task<HttpResponseMessage> PostAsync(Person person, string body = "Boats at dawn.", string audience = "public", object[]? photos = null, string? place = null) =>
        person.Client.PostAsync($"{Api}/posts", new { kind = "post", body, audience, photos, placeSlug = place });

    private static async Task<HttpStatusCode> StatusAsync(ApiClient client, string url) => (await client.GetAsync(url)).StatusCode;

    private static async Task DoneAsync(Task<HttpResponseMessage> request)
    {
        var response = await request;
        response.StatusCode.Should().Be(HttpStatusCode.NoContent, await response.Content.ReadAsStringAsync(Ct));
    }

    private static async Task RefusedAsync(Task<HttpResponseMessage> request, HttpStatusCode status, string code)
    {
        var response = await request;
        response.StatusCode.Should().Be(status, await response.Content.ReadAsStringAsync(Ct));
        (await response.ErrorCodeAsync()).Should().Be(code);
    }

    private static Task<HttpResponseMessage> OnAsync(Person person, string path) => person.Client.SendAsync(HttpMethod.Put, Api + path);

    private static Task<HttpResponseMessage> OffAsync(Person person, string path) => person.Client.SendAsync(HttpMethod.Delete, Api + path);

    private static async Task<List<Guid>> IdsAsync(ApiClient client, string path) =>
        [.. (await client.GetJsonAsync(Api + path)).GetProperty("items").EnumerateArray().Select(i => i.GetProperty("id").GetGuid())];

    private static async Task<JsonElement> PostOfAsync(ApiClient client, Guid id) => await client.GetJsonAsync($"{Api}/posts/{id}");

    private static async Task<Guid> PhotoAsync(Person person)
    {
        using var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(TestMedia.Jpeg());
        file.Headers.ContentType = new MediaTypeHeaderValue("image/jpeg");
        form.Add(file, "file", "beach.jpg");
        form.Add(new StringContent("true"), "keepLocation");
        return await IdAsync(await person.Client.Http.PostAsync("/api/v1/media", form, Ct));
    }

    private async Task<Person> ModeratorAsync()
    {
        var person = await PersonAsync("Mod Erator");
        using (var scope = factory.Services.CreateScope())
        {
            (await RoleGrants.SetModeratorAsync(scope.ServiceProvider.GetRequiredService<IdentityModuleDbContext>(), person.Email, true, Ct)).Should().BeTrue();
        }

        await SignInAgainAsync(person);
        return person;
    }

    /// <summary>A change of role ends the sessions, and with them the antiforgery token.</summary>
    private static async Task SignInAgainAsync(Person person)
    {
        await person.Client.RefreshCsrfAsync();
        (await person.Client.PostAsync("/api/v1/auth/sign-in", new { email = person.Email, password = TestUsers.Password, rememberMe = false })).StatusCode.Should().Be(HttpStatusCode.OK);
        await person.Client.RefreshCsrfAsync();
    }

    private static Task<HttpResponseMessage> ReportAsync(Person person, string subject, Guid id, string reason = "spam", string? details = null) =>
        person.Client.PostAsync($"{Api}/reports", new { subject, id, reason, details });

    private static Task<HttpResponseMessage> DecideAsync(Person person, string subject, Guid id, string decision) =>
        person.Client.PostAsync("/api/v1/moderation/decisions", new { subject, id, decision });

    private static async Task<List<string?>> NoticesAsync(Person person) =>
        [.. (await person.Client.GetJsonAsync("/api/v1/notifications")).GetProperty("items").EnumerateArray().Select(n => n.GetProperty("text").GetString())];

    // ---- Privacy ----

    [Fact]
    public async Task Sharing_a_trip_as_an_itinerary_leaks_nothing_private_of_it()
    {
        var asha = await PersonAsync("Asha Rao");
        var ravi = await PersonAsync("Ravi Menon");
        const string secret = "SECRET";
        var trip = await IdAsync(await asha.Client.PostAsync("/api/v1/trips", new { title = "Goa together", startDate = D(Start), endDate = D(Start.AddDays(1)), currency = "INR", notes = $"{secret}-trip-notes", places = new[] { "goa" } }));
        await IdAsync(await asha.Client.PostAsync($"/api/v1/trips/{trip}/activities", new { date = D(Start), title = "Fort Aguada", kind = "sight", place = "Candolim", startTime = "09:41:00", estimatedCost = 987654, notes = $"{secret}-notes", bookingReference = $"{secret}-REF" }));
        (await asha.Client.PostAsync($"/api/v1/trips/{trip}/stays", new { name = $"{secret}-hotel", address = $"{secret}-address", checkIn = D(Start), checkOut = D(Start.AddDays(1)), bookingReference = $"{secret}-REF" })).IsSuccessStatusCode.Should().BeTrue();
        (await asha.Client.PostAsync($"/api/v1/trips/{trip}/invitations", new { email = ravi.Email, role = "Editor" })).IsSuccessStatusCode.Should().BeTrue();
        var invitation = (await ravi.Client.GetJsonAsync("/api/v1/trips/invitations")).EnumerateArray().First().GetProperty("id").GetGuid();
        (await ravi.Client.PostAsync($"/api/v1/trips/invitations/{invitation}/accept")).StatusCode.Should().Be(HttpStatusCode.OK);

        // Not even somebody who can edit the trip may take it for publishing.
        (await StatusAsync(ravi.Client, $"{Api}/trips/{trip}/outline")).Should().Be(HttpStatusCode.NotFound);
        var outline = await asha.Client.GetJsonAsync($"{Api}/trips/{trip}/outline");
        outline.GetProperty("place").GetProperty("slug").GetString().Should().Be("goa");

        var post = await IdAsync(await asha.Client.PostAsync($"{Api}/posts", new { kind = "itinerary", title = "Two slow days", audience = "public", placeSlug = "goa", itinerary = outline.GetProperty("itinerary") }));
        var stranger = await TestUsers.AnonymousAsync(factory);
        var seen = await (await stranger.GetAsync($"{Api}/posts/{post}")).Content.ReadAsStringAsync(Ct);
        seen.Should().Contain("Fort Aguada").And.Contain("Candolim");
        foreach (var text in new[] { outline.GetRawText(), seen, await (await stranger.GetAsync($"{Api}/guides?place=goa")).Content.ReadAsStringAsync(Ct) })
        {
            text.Should().NotContain(secret).And.NotContain("987654").And.NotContain("09:41").And.NotContain(D(Start)).And.NotContain(trip.ToString()).And.NotContain("Ravi").And.NotContain(asha.Email);
        }

        // The post is a copy: changing or deleting the trip doesn't reach it.
        await IdAsync(await asha.Client.PostAsync($"/api/v1/trips/{trip}/activities", new { date = D(Start), title = "Surprise party", kind = "other" }));
        (await PostOfAsync(stranger, post)).GetRawText().Should().NotContain("Surprise");
        await DoneAsync(asha.Client.DeleteAsync($"/api/v1/trips/{trip}"));
        (await PostOfAsync(stranger, post)).GetProperty("itinerary").GetProperty("days")[0].GetProperty("items")[0].GetProperty("title").GetString().Should().Be("Fort Aguada");

        // Anyone can make a trip of their own from it, which is private to them.
        var mine = await IdAsync(await ravi.Client.PostAsync($"{Api}/posts/{post}/trip", new { title = "My Goa", startDate = D(Start.AddDays(30)), currency = "INR" }));
        (await ravi.Client.GetJsonAsync($"/api/v1/trips/{mine}")).GetRawText().Should().Contain("Fort Aguada");
        (await StatusAsync(asha.Client, $"/api/v1/trips/{mine}")).Should().Be(HttpStatusCode.NotFound);

        // The place is optional in an itinerary, and so it is in the trip made from it.
        var nowhere = await IdAsync(await asha.Client.PostAsync($"{Api}/posts", new { kind = "itinerary", title = "Anywhere", audience = "public", itinerary = new { days = new[] { new { title = (string?)null, items = new[] { new { title = "Walk", kind = "sight" } } } } } }));
        var walk = await IdAsync(await ravi.Client.PostAsync($"{Api}/posts/{nowhere}/trip", new { title = "My walk", startDate = D(Start.AddDays(30)), currency = "INR" }));
        (await ravi.Client.GetJsonAsync($"/api/v1/trips/{walk}")).GetRawText().Should().Contain("Walk");
    }

    [Fact]
    public async Task Each_audience_sees_only_what_is_meant_for_it()
    {
        var asha = await PersonAsync("Asha Rao");
        var fan = await PersonAsync("Ravi Menon");
        var other = await PersonAsync("Nila Kumar");
        var stranger = await TestUsers.AnonymousAsync(factory);
        await DoneAsync(OnAsync(fan, $"/people/{asha.Id}/follow"));
        var draft = await IdAsync(await PostAsync(asha, "Draft", "private"));
        var circle = await IdAsync(await PostAsync(asha, "For followers", "followers"));
        var open = await IdAsync(await PostAsync(asha, "For everyone"));

        async Task Sees(ApiClient client, params Guid[] expected)
        {
            foreach (var id in new[] { draft, circle, open })
            {
                (await StatusAsync(client, $"{Api}/posts/{id}")).Should().Be(expected.Contains(id) ? HttpStatusCode.OK : HttpStatusCode.NotFound);
                (await StatusAsync(client, $"{Api}/posts/{id}/comments")).Should().Be(expected.Contains(id) ? HttpStatusCode.OK : HttpStatusCode.NotFound);
            }

            (await IdsAsync(client, $"/people/{asha.Id}/posts")).Should().BeEquivalentTo(expected);
        }

        await Sees(asha.Client, draft, circle, open);
        await Sees(fan.Client, circle, open);
        await Sees(other.Client, open);
        await Sees(stranger, open);
        (await IdsAsync(fan.Client, "/feed/following")).Should().Equal(open, circle);
        (await IdsAsync(asha.Client, "/feed/following")).Should().Equal(open, circle);
        (await IdsAsync(stranger, "/feed")).Should().Contain(open).And.NotContain([draft, circle]);

        // What can't be seen can't be liked, kept, answered, reported or put in a collection.
        foreach (var request in new[] { OnAsync(other, $"/posts/{circle}/like"), OnAsync(other, $"/posts/{circle}/save"), other.Client.PostAsync($"{Api}/posts/{circle}/comments", new { body = "Hi" }), ReportAsync(other, "post", circle) })
        {
            (await request).StatusCode.Should().Be(HttpStatusCode.NotFound);
        }

        // Ending the following ends the access.
        await DoneAsync(OffAsync(asha, $"/followers/{fan.Id}"));
        await Sees(fan.Client, open);

        // A private profile hides everything at once, the public posts too; opening it again brings them back.
        await ProfileAsync(asha, false);
        await Sees(stranger);
        await Sees(other.Client);
        (await StatusAsync(stranger, $"{Api}/profiles/{asha.Handle}")).Should().Be(HttpStatusCode.NotFound);
        (await IdsAsync(stranger, "/feed")).Should().NotContain(open);
        await ProfileAsync(asha, true);
        await Sees(stranger, open);
    }

    [Fact]
    public async Task Photos_are_copies_and_follow_the_post()
    {
        var asha = await PersonAsync("Asha Rao");
        var ravi = await PersonAsync("Ravi Menon");
        var stranger = await TestUsers.AnonymousAsync(factory);
        var original = await PhotoAsync(asha);
        await RefusedAsync(PostAsync(ravi, photos: [new { mediaId = original }]), HttpStatusCode.BadRequest, "validation.failed");

        var post = await IdAsync(await PostAsync(asha, "", photos: [new { mediaId = original, description = "A beach at dusk" }]));
        var shown = (await PostOfAsync(stranger, post)).GetProperty("photos")[0];
        shown.GetProperty("description").GetString().Should().Be("A beach at dusk");
        var photo = shown.GetProperty("id").GetGuid();
        photo.Should().NotBe(original);
        var file = await stranger.GetAsync($"{Api}/photos/{photo}");
        file.StatusCode.Should().Be(HttpStatusCode.OK);
        file.Headers.CacheControl!.Public.Should().BeFalse();
        (await file.Content.ReadAsByteArrayAsync(Ct)).AsSpan().IndexOf(System.Text.Encoding.ASCII.GetBytes(TestMedia.Secret)).Should().Be(-1);
        (await StatusAsync(stranger, $"{Api}/photos/{photo}/thumbnail")).Should().Be(HttpStatusCode.OK);
        (await StatusAsync(ravi.Client, $"/api/v1/media/{original}/file")).Should().Be(HttpStatusCode.NotFound, "the memory itself stays private");

        await DoneAsync(asha.Client.DeleteAsync($"/api/v1/media/{original}"));
        (await StatusAsync(stranger, $"{Api}/photos/{photo}")).Should().Be(HttpStatusCode.OK);
        var revision = (await PostOfAsync(asha.Client, post)).GetProperty("revision").GetInt32();
        await DoneAsync(asha.Client.PutAsync($"{Api}/posts/{post}", new { kind = "post", body = "", audience = "private", photos = new[] { new { id = photo } }, revision }));
        (await StatusAsync(stranger, $"{Api}/photos/{photo}")).Should().Be(HttpStatusCode.NotFound);
        (await StatusAsync(asha.Client, $"{Api}/photos/{photo}")).Should().Be(HttpStatusCode.OK);
        await DoneAsync(asha.Client.DeleteAsync($"{Api}/posts/{post}"));
        (await StoredAsync(asha.Id)).Should().Be(0);
    }

    private async Task<int> StoredAsync(Guid owner)
    {
        var count = 0;
        await foreach (var _ in factory.Services.GetRequiredService<BlobServiceClient>().GetBlobContainerClient("community").GetBlobsAsync(new Azure.Storage.Blobs.Models.GetBlobsOptions { Prefix = $"{owner}/" }, Ct))
        {
            count++;
        }

        return count;
    }

    [Fact]
    public async Task Blocking_separates_two_people_both_ways()
    {
        var asha = await PersonAsync("Asha Rao");
        var pest = await PersonAsync("Pesky Person", listed: true);
        var witness = await PersonAsync("Nila Kumar");
        var post = await IdAsync(await PostAsync(asha));
        var theirs = await IdAsync(await PostAsync(pest));
        await DoneAsync(OnAsync(pest, $"/people/{asha.Id}/follow"));
        await IdAsync(await pest.Client.PostAsync($"{Api}/posts/{post}/comments", new { body = "First!" }));

        await DoneAsync(OnAsync(asha, $"/people/{pest.Id}/block"));

        (await StatusAsync(pest.Client, $"{Api}/posts/{post}")).Should().Be(HttpStatusCode.NotFound);
        (await StatusAsync(pest.Client, $"{Api}/profiles/{asha.Handle}")).Should().Be(HttpStatusCode.NotFound);
        (await StatusAsync(asha.Client, $"{Api}/posts/{theirs}")).Should().Be(HttpStatusCode.NotFound);
        (await IdsAsync(asha.Client, "/feed")).Should().NotContain(theirs);
        (await asha.Client.GetJsonAsync($"{Api}/posts/{post}/comments")).GetProperty("items").GetArrayLength().Should().Be(0);
        (await witness.Client.GetJsonAsync($"{Api}/posts/{post}/comments")).GetProperty("items").GetArrayLength().Should().Be(1);
        (await OnAsync(pest, $"/people/{asha.Id}/follow")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await asha.Client.GetJsonAsync($"{Api}/followers")).GetArrayLength().Should().Be(0);
        (await asha.Client.GetJsonAsync($"{Api}/people?text={pest.Handle}")).GetProperty("items").GetArrayLength().Should().Be(0);
        (await asha.Client.GetJsonAsync($"{Api}/profiles/{pest.Handle}")).GetProperty("blocked").GetBoolean().Should().BeTrue();
        (await asha.Client.GetJsonAsync($"{Api}/blocks"))[0].GetProperty("name").GetString().Should().Be("Pesky Person");

        await DoneAsync(OffAsync(asha, $"/people/{pest.Id}/block"));
        (await StatusAsync(pest.Client, $"{Api}/posts/{post}")).Should().Be(HttpStatusCode.OK);
        (await asha.Client.GetJsonAsync($"{Api}/followers")).GetArrayLength().Should().Be(0, "unblocking doesn't bring the following back");
    }

    [Fact]
    public async Task Travellers_lists_only_people_who_asked_to_be_found()
    {
        var name = $"Zeb{Guid.NewGuid():N}"[..12];
        var listed = await PersonAsync(name, listed: true, styles: ["food", "nature"]);
        var open = await PersonAsync(name, styles: ["food"]);
        var closed = await PersonAsync(name, open: false, listed: true, styles: ["food"]);
        var viewer = await PersonAsync("Asha Rao");

        var found = (await viewer.Client.GetJsonAsync($"{Api}/people?text={name}&style=food")).GetProperty("items");
        found.EnumerateArray().Select(p => p.GetProperty("id").GetGuid()).Should().Equal(listed.Id);
        found[0].GetProperty("travelStyles").GetArrayLength().Should().Be(2);
        (await viewer.Client.GetJsonAsync($"{Api}/people?text={name}&style=beaches")).GetProperty("items").GetArrayLength().Should().Be(0);
        (await viewer.Client.GetJsonAsync($"{Api}/people?text=%25")).GetProperty("items").GetArrayLength().Should().Be(0, "a percent sign is a percent sign");
        (await viewer.Client.GetJsonAsync($"{Api}/profiles/{open.Handle}")).GetProperty("person").GetProperty("travelStyles").GetArrayLength().Should().Be(0, "their styles were given for suggestions, not for others");
        (await StatusAsync(viewer.Client, $"{Api}/profiles/{closed.Handle}")).Should().Be(HttpStatusCode.NotFound);
        (await StatusAsync(await TestUsers.AnonymousAsync(factory), $"{Api}/people")).Should().Be(HttpStatusCode.Unauthorized);
    }

    // ---- Permissions ----

    [Fact]
    public async Task Taking_part_needs_an_account_and_a_public_profile()
    {
        var hidden = await PersonAsync("Hidden Person", open: false);
        var asha = await PersonAsync("Asha Rao");
        var post = await IdAsync(await PostAsync(asha));
        var stranger = await TestUsers.AnonymousAsync(factory);
        (await stranger.PostAsync($"{Api}/posts", new { kind = "post", body = "x", audience = "public" })).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await StatusAsync(stranger, $"{Api}/feed/following")).Should().Be(HttpStatusCode.Unauthorized);

        await RefusedAsync(PostAsync(hidden), HttpStatusCode.Conflict, "community.profile_needed");
        await RefusedAsync(hidden.Client.PostAsync($"{Api}/posts/{post}/comments", new { body = "Hi" }), HttpStatusCode.Conflict, "community.profile_needed");
        await RefusedAsync(OnAsync(hidden, $"/people/{asha.Id}/follow"), HttpStatusCode.Conflict, "community.profile_needed");
        await RefusedAsync(hidden.Client.PostAsync($"{Api}/collections", new { title = "Mine", audience = "public" }), HttpStatusCode.Conflict, "community.profile_needed");
        await IdAsync(await hidden.Client.PostAsync($"{Api}/collections", new { title = "Mine", audience = "private" }));
        await DoneAsync(OnAsync(hidden, $"/posts/{post}/like"));
        await RefusedAsync(OnAsync(asha, $"/people/{asha.Id}/follow"), HttpStatusCode.Conflict, "community.own");
    }

    [Fact]
    public async Task Nobody_changes_what_belongs_to_somebody_else()
    {
        var asha = await PersonAsync("Asha Rao");
        var ravi = await PersonAsync("Ravi Menon");
        var post = await IdAsync(await PostAsync(asha));
        var comment = await IdAsync(await asha.Client.PostAsync($"{Api}/posts/{post}/comments", new { body = "Mine" }));
        var collection = await IdAsync(await asha.Client.PostAsync($"{Api}/collections", new { title = "Coast", audience = "public", places = new[] { "goa" } }));
        var item = (await asha.Client.GetJsonAsync($"{Api}/collections/{collection}")).GetProperty("items")[0].GetProperty("id").GetGuid();

        foreach (var request in new[]
        {
            ravi.Client.PutAsync($"{Api}/posts/{post}", new { kind = "post", body = "Changed", audience = "public", revision = 1 }),
            ravi.Client.DeleteAsync($"{Api}/posts/{post}"),
            ravi.Client.DeleteAsync($"{Api}/comments/{comment}"),
            ravi.Client.PutAsync($"{Api}/collections/{collection}", new { title = "Changed", audience = "public", version = 1 }),
            ravi.Client.PostAsync($"{Api}/collections/{collection}/items", new { placeSlug = "jaipur" }),
            ravi.Client.DeleteAsync($"{Api}/collections/{collection}"),
        })
        {
            (await request).StatusCode.Should().Be(HttpStatusCode.NotFound);
        }

        await DoneAsync(ravi.Client.DeleteAsync($"{Api}/collections/{collection}/items/{item}"));
        (await asha.Client.GetJsonAsync($"{Api}/collections/{collection}")).GetProperty("items").GetArrayLength().Should().Be(1);
        foreach (var url in new[] { "/api/v1/moderation/reports", "/api/v1/moderation/reports?decided=true" })
        {
            (await StatusAsync(ravi.Client, url)).Should().Be(HttpStatusCode.Forbidden);
            (await StatusAsync(await TestUsers.AnonymousAsync(factory), url)).Should().Be(HttpStatusCode.Unauthorized);
        }

        (await DecideAsync(ravi, "post", post, "remove")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Likes_and_comments_are_counted_once_even_at_the_same_moment()
    {
        var asha = await PersonAsync("Asha Rao");
        var ravi = await PersonAsync("Ravi Menon");
        var post = await IdAsync(await PostAsync(asha));
        await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => OnAsync(ravi, $"/posts/{post}/like")).Concat(Enumerable.Range(0, 6).Select(i => ravi.Client.PostAsync($"{Api}/posts/{post}/comments", new { body = $"No {i}" }))));
        await DoneAsync(OnAsync(asha, $"/posts/{post}/like"));
        var seen = await PostOfAsync(ravi.Client, post);
        (seen.GetProperty("likes").GetInt32(), seen.GetProperty("comments").GetInt32(), seen.GetProperty("liked").GetBoolean()).Should().Be((2, 6, true));

        // An answer to an answer belongs to the first comment, and goes with it. The post's author may remove any.
        var first = (await ravi.Client.GetJsonAsync($"{Api}/posts/{post}/comments")).GetProperty("items")[0].GetProperty("id").GetGuid();
        var reply = await IdAsync(await asha.Client.PostAsync($"{Api}/posts/{post}/comments", new { body = "Thanks", parentId = first }));
        await IdAsync(await ravi.Client.PostAsync($"{Api}/posts/{post}/comments", new { body = "Any time", parentId = reply }));
        (await ravi.Client.GetJsonAsync($"{Api}/posts/{post}/comments")).GetProperty("items")[0].GetProperty("replies").GetArrayLength().Should().Be(2);
        await DoneAsync(OffAsync(ravi, $"/posts/{post}/like"));
        await DoneAsync(OffAsync(ravi, $"/posts/{post}/like"));
        await DoneAsync(asha.Client.DeleteAsync($"{Api}/comments/{first}"));
        seen = await PostOfAsync(ravi.Client, post);
        (seen.GetProperty("likes").GetInt32(), seen.GetProperty("comments").GetInt32()).Should().Be((1, 5));
        (await NoticesAsync(asha)).Should().Contain("Ravi Menon commented on your post.");
        (await NoticesAsync(ravi)).Should().Contain("Asha Rao replied to your comment.");
    }

    [Fact]
    public async Task Editing_checks_the_revision_and_a_like_in_between_does_no_harm()
    {
        var asha = await PersonAsync("Asha Rao");
        var post = await IdAsync(await asha.Client.PostAsync($"{Api}/posts", new { kind = "guide", title = "Goa by bus", body = "Take the bus.", audience = "private", placeSlug = "goa" }));
        await DoneAsync(OnAsync(asha, $"/posts/{post}/like"));
        object Body(int revision, string audience = "public") => new { kind = "guide", title = "Goa by bus", body = new string('x', 3000), audience, placeSlug = "goa", revision };
        await DoneAsync(asha.Client.PutAsync($"{Api}/posts/{post}", Body(1)));
        await RefusedAsync(asha.Client.PutAsync($"{Api}/posts/{post}", Body(1)), HttpStatusCode.Conflict, "community.changed");
        var listed = (await asha.Client.GetJsonAsync($"{Api}/guides?place=goa")).GetProperty("items").EnumerateArray().Single(p => p.GetProperty("id").GetGuid() == post);
        listed.GetProperty("isExcerpt").GetBoolean().Should().BeTrue();
        listed.GetProperty("editedAt").ValueKind.Should().Be(JsonValueKind.Null, "nobody saw the draft");
        foreach (var bad in new object[]
        {
            new { kind = "guide", body = "No title", audience = "public" },
            new { kind = "post", body = " ", audience = "public" },
            new { kind = "post", body = new string('x', 2001), audience = "public", photos = new[] { new { mediaId = Guid.NewGuid() } } },
            new { kind = "itinerary", title = "Empty", audience = "public", itinerary = new { days = Array.Empty<object>() } },
            new { kind = "post", body = "x", audience = "everyone" },
            new { kind = "post", body = "x", audience = "public", photos = new object?[] { null } },
            new { kind = "itinerary", title = "Holes", audience = "public", itinerary = new { days = new object?[] { null } } },
            new { kind = "post", body = "x", audience = "public", placeSlug = "atlantis" },
        })
        {
            await RefusedAsync(asha.Client.PostAsync($"{Api}/posts", bad), HttpStatusCode.BadRequest, "validation.failed");
        }

        await RefusedAsync(asha.Client.GetAsync($"{Api}/feed?cursor=nonsense"), HttpStatusCode.BadRequest, "validation.failed");
    }

    // ---- Collections ----

    [Fact]
    public async Task A_collection_does_not_open_what_is_in_it()
    {
        var asha = await PersonAsync("Asha Rao");
        var ravi = await PersonAsync("Ravi Menon");
        await DoneAsync(OnAsync(ravi, $"/people/{asha.Id}/follow"));
        var circle = await IdAsync(await PostAsync(asha, "For followers", "followers"));
        var open = await IdAsync(await PostAsync(asha));
        var collection = await IdAsync(await ravi.Client.PostAsync($"{Api}/collections", new { title = "Coast", audience = "public", places = new[] { "goa", "goa" } }));
        foreach (var body in new object[] { new { postId = circle }, new { postId = open }, new { postId = open }, new { placeSlug = "goa" } })
        {
            await DoneAsync(ravi.Client.PostAsync($"{Api}/collections/{collection}/items", body));
        }

        (await ravi.Client.GetJsonAsync($"{Api}/collections/{collection}")).GetProperty("items").GetArrayLength().Should().Be(3);
        var seen = await (await TestUsers.AnonymousAsync(factory)).GetJsonAsync($"{Api}/collections/{collection}");
        seen.GetProperty("items").GetArrayLength().Should().Be(2);
        seen.GetProperty("unavailable").GetInt32().Should().Be(1);
        seen.GetRawText().Should().NotContain("For followers");
        await RefusedAsync(ravi.Client.PostAsync($"{Api}/collections/{collection}/items", new { }), HttpStatusCode.BadRequest, "validation.failed");
        (await IdsAsync(asha.Client, "/collections")).Should().Contain(collection);
    }

    // ---- Moderation ----

    [Fact]
    public async Task A_moderator_acts_on_reports_and_can_undo_it()
    {
        var moderator = await ModeratorAsync();
        var author = await PersonAsync("Asha Rao");
        var reader = await PersonAsync("Ravi Menon");
        var second = await PersonAsync("Nila Kumar");
        var photo = await PhotoAsync(author);
        await DoneAsync(OnAsync(reader, $"/people/{author.Id}/follow"));
        var post = await IdAsync(await PostAsync(author, "Buy cheap tickets", "followers", [new { mediaId = photo }]));
        var picture = (await PostOfAsync(author.Client, post)).GetProperty("photos")[0].GetProperty("id").GetGuid();

        (await StatusAsync(moderator.Client, $"{Api}/posts/{post}")).Should().Be(HttpStatusCode.NotFound, "being a moderator opens nothing that nobody reported");
        (await StatusAsync(moderator.Client, $"{Api}/photos/{picture}")).Should().Be(HttpStatusCode.NotFound);
        (await DecideAsync(moderator, "post", post, "remove")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        await RefusedAsync(ReportAsync(author, "post", post), HttpStatusCode.Conflict, "community.own");
        await RefusedAsync(ReportAsync(reader, "post", post, "other"), HttpStatusCode.BadRequest, "validation.failed");
        await DoneAsync(ReportAsync(reader, "post", post, "spam", "Selling tickets"));
        await DoneAsync(ReportAsync(reader, "post", post));

        async Task<JsonElement?> Queue(Guid id, bool decided = false) => (await moderator.Client.GetJsonAsync($"/api/v1/moderation/reports?decided={decided}")).EnumerateArray().Where(r => r.GetProperty("id").GetGuid() == id).Cast<JsonElement?>().SingleOrDefault();
        var item = (await Queue(post))!.Value;
        item.GetProperty("reports").GetInt32().Should().Be(1, "the same person reported it twice");
        item.GetProperty("text").GetString().Should().Be("Buy cheap tickets");
        item.GetRawText().Should().NotContain("Ravi").And.NotContain(reader.Id.ToString());
        (await StatusAsync(moderator.Client, $"{Api}/photos/{picture}")).Should().Be(HttpStatusCode.OK);

        await DoneAsync(DecideAsync(moderator, "post", post, "remove"));
        (await Queue(post)).Should().BeNull();
        (await StatusAsync(reader.Client, $"{Api}/posts/{post}")).Should().Be(HttpStatusCode.NotFound);
        (await StatusAsync(reader.Client, $"{Api}/photos/{picture}")).Should().Be(HttpStatusCode.NotFound);
        (await PostOfAsync(author.Client, post)).GetProperty("removed").GetBoolean().Should().BeTrue();
        (await NoticesAsync(author)).Should().Contain(n => n!.StartsWith("A moderator removed your post."));
        // Editing doesn't bring it back.
        await DoneAsync(author.Client.PutAsync($"{Api}/posts/{post}", new { kind = "post", body = "Nicer words", audience = "public", revision = 1 }));
        (await StatusAsync(reader.Client, $"{Api}/posts/{post}")).Should().Be(HttpStatusCode.NotFound);
        (await Queue(post, true)).Should().NotBeNull();
        await DoneAsync(DecideAsync(moderator, "post", post, "restore"));
        (await StatusAsync(reader.Client, $"{Api}/posts/{post}")).Should().Be(HttpStatusCode.OK);

        // A comment, and then the person.
        var comment = await IdAsync(await author.Client.PostAsync($"{Api}/posts/{post}/comments", new { body = "Rude" }));
        await DoneAsync(ReportAsync(second, "comment", comment, "harassment"));
        await DoneAsync(DecideAsync(moderator, "comment", comment, "remove"));
        (await PostOfAsync(reader.Client, post)).GetProperty("comments").GetInt32().Should().Be(0);
        await DoneAsync(ReportAsync(second, "profile", author.Id, "harassment"));
        await DoneAsync(DecideAsync(moderator, "profile", author.Id, "suspend"));
        await RefusedAsync(PostAsync(author), HttpStatusCode.Forbidden, "community.suspended");
        (await StatusAsync(reader.Client, $"{Api}/posts/{post}")).Should().Be(HttpStatusCode.NotFound);
        (await StatusAsync(reader.Client, $"{Api}/profiles/{author.Handle}")).Should().Be(HttpStatusCode.NotFound);
        await DoneAsync(DecideAsync(moderator, "profile", author.Id, "reinstate"));
        (await StatusAsync(reader.Client, $"{Api}/posts/{post}")).Should().Be(HttpStatusCode.OK);

        // Not on their own things.
        var own = await IdAsync(await PostAsync(moderator));
        await DoneAsync(ReportAsync(second, "post", own));
        await RefusedAsync(DecideAsync(moderator, "post", own, "dismiss"), HttpStatusCode.Conflict, "community.moderate_own");

        // The role ends as it began.
        using var scope = factory.Services.CreateScope();
        (await RoleGrants.SetModeratorAsync(scope.ServiceProvider.GetRequiredService<IdentityModuleDbContext>(), moderator.Email, false, Ct)).Should().BeTrue();
        (await RoleGrants.SetModeratorAsync(scope.ServiceProvider.GetRequiredService<IdentityModuleDbContext>(), "nobody@example.test", true, Ct)).Should().BeFalse();
        await SignInAgainAsync(moderator);
        (await StatusAsync(moderator.Client, "/api/v1/moderation/reports")).Should().Be(HttpStatusCode.Forbidden);
    }

    // ---- Personal data ----

    [Fact]
    public async Task Export_holds_it_all_and_deleting_the_account_leaves_nothing()
    {
        var asha = await PersonAsync("Asha Rao");
        var ravi = await PersonAsync("Ravi Menon");
        var kept = await IdAsync(await PostAsync(ravi));
        await IdAsync(await PostAsync(asha, "Only from Asha", photos: [new { mediaId = await PhotoAsync(asha) }]));
        await IdAsync(await asha.Client.PostAsync($"{Api}/posts/{kept}/comments", new { body = "Asha was here" }));
        await DoneAsync(OnAsync(asha, $"/posts/{kept}/like"));
        await DoneAsync(OnAsync(asha, $"/posts/{kept}/save"));
        await DoneAsync(OnAsync(asha, $"/people/{ravi.Id}/follow"));
        await IdAsync(await asha.Client.PostAsync($"{Api}/collections", new { title = "Asha's coast", audience = "public", places = new[] { "goa" } }));
        await DoneAsync(ReportAsync(asha, "post", kept, "other", "Asha's reason"));

        var export = await (await asha.Client.GetAsync("/api/v1/me/export")).Content.ReadAsStringAsync(Ct);
        export.Should().Contain("Only from Asha").And.Contain("Asha was here").And.Contain("coast").And.Contain("reason").And.Contain($"{Api}/photos/");

        (await asha.Client.PostAsync("/api/v1/me/delete", new { password = TestUsers.Password })).IsSuccessStatusCode.Should().BeTrue();
        var seen = await PostOfAsync(ravi.Client, kept);
        (seen.GetProperty("likes").GetInt32(), seen.GetProperty("comments").GetInt32()).Should().Be((0, 0));
        (await ravi.Client.GetJsonAsync($"{Api}/followers")).GetArrayLength().Should().Be(0);
        (await StoredAsync(asha.Id)).Should().Be(0);
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CommunityDbContext>();
        foreach (var table in new[] { ("posts", "author_id"), ("comments", "author_id"), ("likes", "user_id"), ("saved_posts", "user_id"), ("follows", "follower_id"), ("collections", "owner_id"), ("reports", "reporter_id") })
        {
#pragma warning disable EF1002 // Names from the list above.
            (await db.Database.SqlQueryRaw<int>($"SELECT count(*)::int AS \"Value\" FROM community.{table.Item1} WHERE {table.Item2} = {{0}}", asha.Id).SingleAsync(Ct)).Should().Be(0, table.Item1);
#pragma warning restore EF1002
        }
    }

    [Fact]
    public async Task Posting_has_a_speed_limit_by_person()
    {
        using var limited = factory.WithWebHostBuilder(b => b.UseSetting("RateLimiting:CommunityPermitPerMinute", "3"));
        limited.Services.GetRequiredService<Microsoft.Extensions.Configuration.IConfiguration>()["RateLimiting:CommunityPermitPerMinute"].Should().Be("3");
        var http = limited.CreateClient();
        var cookies = new ApiClient(http);
        await cookies.RefreshCsrfAsync();
        var email = TestUsers.NewEmail();
        (await cookies.PostAsync("/api/v1/auth/register", new { email, password = TestUsers.Password, displayName = "Fast", acceptTerms = true })).StatusCode.Should().Be(HttpStatusCode.Accepted);
        var (userId, token) = (await factory.Mail.WaitForAsync(email, "Confirm your email")).LinkParameters();
        await cookies.PostAsync("/api/v1/auth/verify-email", new { userId, token });
        await cookies.PostAsync("/api/v1/auth/sign-in", new { email, password = TestUsers.Password, rememberMe = false });
        var statuses = new List<HttpStatusCode>();
        for (var i = 0; i < 4; i++)
        {
            statuses.Add((await cookies.PostAsync($"{Api}/posts", new { kind = "post", body = "x", audience = "private" })).StatusCode);
        }

        statuses.Should().Equal(HttpStatusCode.Conflict, HttpStatusCode.Conflict, HttpStatusCode.Conflict, HttpStatusCode.TooManyRequests);
    }

    // ---- Speed ----

    /// <summary>
    /// With 100,000 posts, a page deep in the feed must cost the same as the first. Measured in pages of data the database
    /// reads, which is the same on every computer, and not in seconds.
    /// </summary>
    [Fact]
    public async Task A_feed_page_costs_the_same_however_much_there_is()
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<CommunityDbContext>();
        db.Database.SetCommandTimeout(120);
        var writers = Enumerable.Range(0, 300).Select(_ => Guid.CreateVersion7()).ToArray();
        // Long ago, so that these come after everything the other tests look at.
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO community.posts (id, author_id, kind, body, audience, like_count, comment_count, revision, created_at, published_at)
            SELECT gen_random_uuid(), ({writers}::uuid[])[1 + n % 300], CASE WHEN n % 5 = 0 THEN 'Guide' ELSE 'Post' END, repeat('text ', 40), 'Public', 0, 0, 1, t, t
            FROM generate_series(1, 100000) n, LATERAL (SELECT timestamptz '2001-01-01' + n * interval '1 minute' AS t) x
            """, Ct);
        try
        {
            await db.Database.ExecuteSqlRawAsync("VACUUM ANALYZE community.posts", Ct);
            var open = db.Posts.Where(p => p.Audience == Atlas.Modules.Community.Domain.Audience.Public && p.RemovedAt == null);
            var deep = new Cursor(new DateTimeOffset(2001, 1, 10, 0, 0, 0, TimeSpan.Zero), Guid.AllBitsSet);
            foreach (var (name, at, limit) in new[] { ("first", Cursor.Newest, 60), ("deep", deep, 60) })
            {
                (await BlocksAsync(db, PostReader.Before(open, at, 21))).Should().BeLessThan(limit, $"{name} page of the feed");
                (await BlocksAsync(db, PostReader.Before(open.Where(p => p.Kind != Atlas.Modules.Community.Domain.PostKind.Post), at, 21))).Should().BeLessThan(limit, $"{name} page of the guides");
                (await BlocksAsync(db, FeedHandler.ByAuthors(db, writers, at, 21))).Should().BeLessThan(300 * 30, $"{name} page from 300 people followed");
            }
        }
        finally
        {
            await db.Posts.Where(p => writers.Contains(p.AuthorId)).ExecuteDeleteAsync(CancellationToken.None);
        }
    }

    private static async Task<long> BlocksAsync(CommunityDbContext db, IQueryable<Atlas.Modules.Community.Domain.Post> query)
    {
        await using var command = query.CreateDbCommand();
#pragma warning disable CA2100 // The command EF made, with EXPLAIN in front.
        command.CommandText = "EXPLAIN (ANALYZE, BUFFERS, FORMAT JSON) " + command.CommandText;
#pragma warning restore CA2100
        await db.Database.OpenConnectionAsync(Ct);
        try
        {
            var plan = JsonDocument.Parse((string)(await command.ExecuteScalarAsync(Ct))!).RootElement[0];
            var top = plan.GetProperty("Plan");
            top.GetProperty("Actual Rows").GetDouble().Should().Be(21);
            var blocks = top.GetProperty("Shared Hit Blocks").GetInt64() + top.GetProperty("Shared Read Blocks").GetInt64();
            TestContext.Current.TestOutputHelper?.WriteLine($"{blocks} blocks, {plan.GetProperty("Execution Time").GetDouble():0.0} ms");
            return blocks;
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
        }
    }
}
