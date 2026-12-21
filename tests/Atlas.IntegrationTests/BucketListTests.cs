using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Atlas.Modules.Destinations.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Atlas.IntegrationTests;

public sealed class BucketListTests(AtlasApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<Guid> CreateCollection(ApiClient client, string name, string? description = null)
    {
        var response = await client.PostAsync("/api/v1/me/collections", new { name, description });
        response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }

    [Fact]
    public async Task Guests_cannot_save_places_or_see_collections()
    {
        var guest = await TestUsers.AnonymousAsync(factory);
        (await guest.SendAsync(HttpMethod.Put, "/api/v1/me/saved-places/kyoto")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await guest.GetAsync("/api/v1/me/saved-places")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await guest.GetAsync("/api/v1/me/collections")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await guest.GetJsonAsync("/api/v1/destinations/kyoto")).GetProperty("place").GetProperty("isSaved").GetBoolean().Should().BeFalse();
    }

    [Fact]
    public async Task Saving_is_idempotent_and_shows_only_for_the_person_who_saved()
    {
        var (asha, _, _) = await TestUsers.SignedInAsync(factory);
        var (ravi, _, _) = await TestUsers.SignedInAsync(factory, "Ravi Iyer");

        (await asha.SendAsync(HttpMethod.Put, "/api/v1/me/saved-places/kyoto")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await asha.SendAsync(HttpMethod.Put, "/api/v1/me/saved-places/KYOTO")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await asha.SendAsync(HttpMethod.Put, "/api/v1/me/saved-places/hampi")).StatusCode.Should().Be(HttpStatusCode.NoContent);

        var saved = (await asha.GetJsonAsync("/api/v1/me/saved-places")).EnumerateArray().Select(s => s.GetProperty("place").GetProperty("slug").GetString()).ToList();
        saved.Should().Equal("hampi", "kyoto"); // newest first

        (await asha.GetJsonAsync("/api/v1/destinations/kyoto")).GetProperty("place").GetProperty("isSaved").GetBoolean().Should().BeTrue();
        (await asha.GetJsonAsync("/api/v1/destinations?q=kyoto")).GetProperty("items")[0].GetProperty("isSaved").GetBoolean().Should().BeTrue();

        // Isolation: Ravi sees none of it.
        (await ravi.GetJsonAsync("/api/v1/me/saved-places")).GetArrayLength().Should().Be(0);
        (await ravi.GetJsonAsync("/api/v1/destinations/kyoto")).GetProperty("place").GetProperty("isSaved").GetBoolean().Should().BeFalse();
        (await ravi.SendAsync(HttpMethod.Delete, "/api/v1/me/saved-places/kyoto")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await asha.GetJsonAsync("/api/v1/me/saved-places")).GetArrayLength().Should().Be(2);

        (await asha.SendAsync(HttpMethod.Delete, "/api/v1/me/saved-places/kyoto")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await asha.SendAsync(HttpMethod.Delete, "/api/v1/me/saved-places/kyoto")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await asha.GetJsonAsync("/api/v1/me/saved-places")).GetArrayLength().Should().Be(1);
    }

    [Fact]
    public async Task Saving_an_unknown_place_is_not_found()
    {
        var (asha, _, _) = await TestUsers.SignedInAsync(factory);
        var response = await asha.SendAsync(HttpMethod.Put, "/api/v1/me/saved-places/atlantis");
        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await response.ErrorCodeAsync()).Should().Be("destinations.not_found");
    }

    [Fact]
    public async Task Collections_round_trip()
    {
        var (asha, _, _) = await TestUsers.SignedInAsync(factory);
        var id = await CreateCollection(asha, "  Monsoon weekends  ", "Short trips from Chennai");

        (await asha.SendAsync(HttpMethod.Put, $"/api/v1/me/collections/{id}/places/munnar")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await asha.SendAsync(HttpMethod.Put, $"/api/v1/me/collections/{id}/places/puducherry")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await asha.SendAsync(HttpMethod.Put, $"/api/v1/me/collections/{id}/places/munnar")).StatusCode.Should().Be(HttpStatusCode.NoContent);

        var detail = await asha.GetJsonAsync($"/api/v1/me/collections/{id}");
        detail.GetProperty("name").GetString().Should().Be("Monsoon weekends");
        detail.GetProperty("places").EnumerateArray().Select(p => p.GetProperty("slug").GetString()).Should().Equal("munnar", "puducherry");

        var list = await asha.GetJsonAsync("/api/v1/me/collections");
        list[0].GetProperty("placeCount").GetInt32().Should().Be(2);
        list[0].GetProperty("previewNames").EnumerateArray().Select(n => n.GetString()).Should().Equal("Munnar", "Puducherry");

        (await asha.GetJsonAsync("/api/v1/destinations/munnar")).GetProperty("inMyCollections")[0].GetProperty("name").GetString().Should().Be("Monsoon weekends");

        (await asha.PutAsync($"/api/v1/me/collections/{id}", new { name = "Rainy-season escapes", description = "" })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await asha.SendAsync(HttpMethod.Delete, $"/api/v1/me/collections/{id}/places/munnar")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        detail = await asha.GetJsonAsync($"/api/v1/me/collections/{id}");
        detail.GetProperty("name").GetString().Should().Be("Rainy-season escapes");
        detail.GetProperty("description").ValueKind.Should().Be(JsonValueKind.Null);
        detail.GetProperty("places").GetArrayLength().Should().Be(1);

        (await asha.SendAsync(HttpMethod.Delete, $"/api/v1/me/collections/{id}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await asha.GetAsync($"/api/v1/me/collections/{id}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("A name that is far too long to be a useful collection name, honestly")]
    public async Task Collection_names_are_validated(string name)
    {
        var (asha, _, _) = await TestUsers.SignedInAsync(factory);
        var response = await asha.PostAsync("/api/v1/me/collections", new { name });
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("errors").TryGetProperty("name", out _).Should().BeTrue();
    }

    [Fact]
    public async Task Another_persons_collection_answers_as_if_it_did_not_exist()
    {
        var (asha, _, _) = await TestUsers.SignedInAsync(factory);
        var (ravi, _, _) = await TestUsers.SignedInAsync(factory, "Ravi Iyer");
        var id = await CreateCollection(asha, "Private plans");
        (await asha.SendAsync(HttpMethod.Put, $"/api/v1/me/collections/{id}/places/leh")).StatusCode.Should().Be(HttpStatusCode.NoContent);

        foreach (var response in new[]
        {
            await ravi.GetAsync($"/api/v1/me/collections/{id}"),
            await ravi.PutAsync($"/api/v1/me/collections/{id}", new { name = "Taken over" }),
            await ravi.SendAsync(HttpMethod.Put, $"/api/v1/me/collections/{id}/places/goa"),
            await ravi.SendAsync(HttpMethod.Delete, $"/api/v1/me/collections/{id}/places/leh"),
            await ravi.SendAsync(HttpMethod.Delete, $"/api/v1/me/collections/{id}"),
            await ravi.GetAsync($"/api/v1/me/collections/{Guid.NewGuid()}"),
        })
        {
            response.StatusCode.Should().Be(HttpStatusCode.NotFound);
            (await response.ErrorCodeAsync()).Should().Be("collections.not_found");
        }

        (await ravi.GetJsonAsync("/api/v1/me/collections")).GetArrayLength().Should().Be(0);
        (await ravi.GetJsonAsync("/api/v1/destinations/leh")).GetProperty("inMyCollections").GetArrayLength().Should().Be(0);

        var untouched = await asha.GetJsonAsync($"/api/v1/me/collections/{id}");
        untouched.GetProperty("name").GetString().Should().Be("Private plans");
        untouched.GetProperty("places").GetArrayLength().Should().Be(1);
    }

    [Fact]
    public async Task There_is_a_limit_on_collections()
    {
        var (asha, _, _) = await TestUsers.SignedInAsync(factory);
        for (var i = 0; i < 50; i++)
        {
            await CreateCollection(asha, $"List {i}");
        }

        var response = await asha.PostAsync("/api/v1/me/collections", new { name = "One too many" });
        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await response.ErrorCodeAsync()).Should().Be("collections.limit");
    }

    [Fact]
    public async Task Export_includes_the_bucket_list_and_deleting_the_account_erases_it()
    {
        var (asha, _, userId) = await TestUsers.SignedInAsync(factory);
        (await asha.SendAsync(HttpMethod.Put, "/api/v1/me/saved-places/petra")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        var id = await CreateCollection(asha, "Deserts");
        (await asha.SendAsync(HttpMethod.Put, $"/api/v1/me/collections/{id}/places/petra")).StatusCode.Should().Be(HttpStatusCode.NoContent);

        var export = await asha.GetJsonAsync("/api/v1/me/export");
        var bucket = export.GetProperty("savedInOtherAreas").GetProperty("bucketList");
        bucket.GetProperty("savedPlaces")[0].GetProperty("slug").GetString().Should().Be("petra");
        bucket.GetProperty("collections")[0].GetProperty("places")[0].GetProperty("place").GetString().Should().Be("Petra");

        (await asha.PostAsync("/api/v1/me/delete", new { password = TestUsers.Password })).StatusCode.Should().Be(HttpStatusCode.NoContent);

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<DestinationsDbContext>();
        (await db.SavedPlaces.CountAsync(s => s.UserId == userId, Ct)).Should().Be(0);
        (await db.Collections.CountAsync(c => c.OwnerId == userId, Ct)).Should().Be(0);
        (await db.CollectionItems.CountAsync(i => i.CollectionId == id, Ct)).Should().Be(0);
    }
}
