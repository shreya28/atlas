using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Atlas.Modules.Trips.Persistence;
using Atlas.Modules.Trips.Reminders;
using Azure.Storage.Blobs;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Atlas.IntegrationTests;

public sealed class TripTests(AtlasApiFactory factory)
{
    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.UtcNow);

    private static readonly byte[] Pdf = Encoding.ASCII.GetBytes("%PDF-1.4\n1 0 obj << /Type /Catalog >> endobj\ntrailer << /Root 1 0 R >>\n%%EOF\n");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string D(DateOnly date) => date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    private static async Task<Guid> CreateTripAsync(ApiClient client, DateOnly start, int days, string title = "Rajasthan loop", string[]? places = null)
    {
        var response = await client.PostAsync("/api/v1/trips", new { title, startDate = D(start), endDate = D(start.AddDays(days - 1)), places = places ?? Array.Empty<string>() });
        response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }

    private static async Task<JsonElement> AddActivityAsync(ApiClient client, Guid trip, DateOnly date, string title, decimal? cost = null)
    {
        var response = await client.PostAsync($"/api/v1/trips/{trip}/activities", new { date = D(date), title, kind = "sight", estimatedCost = cost });
        response.StatusCode.Should().Be(HttpStatusCode.Created, await response.Content.ReadAsStringAsync(Ct));
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    private static List<string?> Titles(JsonElement day) => [.. day.GetProperty("activities").EnumerateArray().Select(a => a.GetProperty("title").GetString())];

    private static Task<HttpResponseMessage> UploadAsync(ApiClient client, Guid trip, byte[] bytes, string name, string declaredType = "application/pdf", string kind = "ticket")
    {
        var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue(declaredType);
        form.Add(file, "file", name);
        form.Add(new StringContent(kind), "kind");
        return client.Http.PostAsync($"/api/v1/trips/{trip}/documents", form, Ct);
    }

    [Fact]
    public async Task Guests_cannot_reach_any_trip_endpoint()
    {
        var guest = await TestUsers.AnonymousAsync(factory);
        (await guest.GetAsync("/api/v1/trips")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await guest.PostAsync("/api/v1/trips", new { title = "x", startDate = D(Today), endDate = D(Today) })).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await guest.GetAsync($"/api/v1/trips/{Guid.NewGuid()}/documents")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Creating_a_trip_makes_one_day_per_date_and_copies_catalogue_places()
    {
        var (asha, _, _) = await TestUsers.SignedInAsync(factory);
        var start = Today.AddDays(30);
        var id = await CreateTripAsync(asha, start, 4, places: ["jaipur", "UDAIPUR", "jaipur"]);

        var trip = await asha.GetJsonAsync($"/api/v1/trips/{id}");
        trip.GetProperty("title").GetString().Should().Be("Rajasthan loop");
        trip.GetProperty("phase").GetString().Should().Be("upcoming");
        trip.GetProperty("status").GetString().Should().Be("Planning");
        trip.GetProperty("role").GetString().Should().Be("Owner");
        trip.GetProperty("currency").GetString().Should().Be("INR"); // From the first place's country.
        trip.GetProperty("timeZone").GetString().Should().Be("UTC");

        var days = trip.GetProperty("days").EnumerateArray().ToList();
        days.Select(d => d.GetProperty("date").GetString()).Should().Equal(D(start), D(start.AddDays(1)), D(start.AddDays(2)), D(start.AddDays(3)));
        days.Select(d => d.GetProperty("number").GetInt32()).Should().Equal(1, 2, 3, 4);

        var stops = trip.GetProperty("stops").EnumerateArray().ToList();
        stops.Select(s => s.GetProperty("slug").GetString()).Should().Equal("jaipur", "udaipur"); // Duplicates dropped, case ignored.
        stops[0].GetProperty("name").GetString().Should().Be("Jaipur");
        stops[0].GetProperty("country").GetString().Should().Be("India");
        stops[0].GetProperty("latitude").GetDouble().Should().BeApproximately(26.9, 0.2);

        var list = await asha.GetJsonAsync("/api/v1/trips");
        list.EnumerateArray().Should().ContainSingle(t => t.GetProperty("id").GetGuid() == id)
            .Which.GetProperty("places").EnumerateArray().Select(p => p.GetString()).Should().Equal("Jaipur", "Udaipur");
    }

    [Theory]
    [InlineData("", 0, 2, "title")]
    [InlineData("Ok", 3, 2, "endDate")]
    [InlineData("Ok", 0, 90, "endDate")]
    public async Task Trip_fields_are_checked(string title, int startOffset, int endOffset, string field)
    {
        var (asha, _, _) = await TestUsers.SignedInAsync(factory);
        var response = await asha.PostAsync("/api/v1/trips", new { title, startDate = D(Today.AddDays(startOffset)), endDate = D(Today.AddDays(endOffset)) });
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        problem.GetProperty("errors").TryGetProperty(field, out _).Should().BeTrue(problem.ToString());
    }

    [Fact]
    public async Task Unknown_time_zones_and_places_are_refused()
    {
        var (asha, _, _) = await TestUsers.SignedInAsync(factory);
        var badZone = await asha.PostAsync("/api/v1/trips", new { title = "x", startDate = D(Today), endDate = D(Today), timeZone = "Mars/Olympus" });
        badZone.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await badZone.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("errors").TryGetProperty("timeZone", out _).Should().BeTrue();

        var ok = await asha.PostAsync("/api/v1/trips", new { title = "x", startDate = D(Today), endDate = D(Today), timeZone = "Asia/Kolkata" });
        ok.StatusCode.Should().Be(HttpStatusCode.Created);

        var badPlace = await asha.PostAsync("/api/v1/trips", new { title = "x", startDate = D(Today), endDate = D(Today), places = new[] { "atlantis" } });
        badPlace.StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await badPlace.ErrorCodeAsync()).Should().Be("destinations.not_found");
    }

    [Fact]
    public async Task Trips_list_by_phase_with_the_trip_under_way_first()
    {
        var (asha, _, _) = await TestUsers.SignedInAsync(factory);
        var later = await CreateTripAsync(asha, Today.AddDays(60), 3, "Later");
        var soon = await CreateTripAsync(asha, Today.AddDays(5), 3, "Soon");
        var now = await CreateTripAsync(asha, Today.AddDays(-1), 3, "Now");
        var old = await CreateTripAsync(asha, new DateOnly(2021, 3, 1), 5, "Old");
        var older = await CreateTripAsync(asha, new DateOnly(2019, 3, 1), 5, "Older");

        (await asha.GetJsonAsync("/api/v1/trips")).EnumerateArray().Select(t => t.GetProperty("id").GetGuid()).Should().Equal(now, soon, later);
        (await asha.GetJsonAsync("/api/v1/trips?when=past")).EnumerateArray().Select(t => t.GetProperty("id").GetGuid()).Should().Equal(old, older);
        (await asha.GetJsonAsync("/api/v1/trips?when=all")).GetArrayLength().Should().Be(5);
        (await asha.GetJsonAsync($"/api/v1/trips/{now}")).GetProperty("phase").GetString().Should().Be("ongoing");
        (await asha.GetJsonAsync($"/api/v1/trips/{old}")).GetProperty("phase").GetString().Should().Be("past");
        (await asha.GetAsync("/api/v1/trips?when=someday")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task Another_person_cannot_see_or_change_a_trip_and_gets_404_everywhere()
    {
        var (asha, _, _) = await TestUsers.SignedInAsync(factory);
        var (ravi, _, _) = await TestUsers.SignedInAsync(factory, "Ravi Iyer");
        var start = Today.AddDays(10);
        var trip = await CreateTripAsync(asha, start, 2, places: ["goa"]);
        var activity = await AddActivityAsync(asha, trip, start, "Fort Aguada");
        var activityId = activity.GetProperty("id").GetGuid();
        var doc = await (await UploadAsync(asha, trip, Pdf, "ticket.pdf")).Content.ReadFromJsonAsync<JsonElement>(Ct);
        var stopId = (await asha.GetJsonAsync($"/api/v1/trips/{trip}")).GetProperty("stops")[0].GetProperty("id").GetGuid();

        (await ravi.GetJsonAsync("/api/v1/trips?when=all")).GetArrayLength().Should().Be(0);

        var attempts = new List<HttpResponseMessage>
        {
            await ravi.GetAsync($"/api/v1/trips/{trip}"),
            await ravi.PutAsync($"/api/v1/trips/{trip}", new { title = "Mine", startDate = D(start), endDate = D(start.AddDays(1)), timeZone = "UTC", currency = "INR", status = "Planning", version = 0 }),
            await ravi.SendAsync(HttpMethod.Delete, $"/api/v1/trips/{trip}"),
            await ravi.PostAsync($"/api/v1/trips/{trip}/activities", new { date = D(start), title = "Sneaky", kind = "sight" }),
            await ravi.PutAsync($"/api/v1/trips/{trip}/activities/{activityId}", new { date = D(start), title = "Renamed", kind = "sight", version = activity.GetProperty("version").GetUInt32() }),
            await ravi.PutAsync($"/api/v1/trips/{trip}/days/{D(start)}", new { title = "Mine" }),
            await ravi.PutAsync($"/api/v1/trips/{trip}/days/{D(start)}/order", new { ids = new[] { activityId } }),
            await ravi.PostAsync($"/api/v1/trips/{trip}/stops", new { name = "Somewhere" }),
            await ravi.PutAsync($"/api/v1/trips/{trip}/stops/{stopId}", new { arriveOn = D(start) }),
            await ravi.PostAsync($"/api/v1/trips/{trip}/stays", new { name = "Hotel", checkIn = D(start), checkOut = D(start.AddDays(1)) }),
            await ravi.PostAsync($"/api/v1/trips/{trip}/transport", new { mode = "train", fromPlace = "A", toPlace = "B", departLocal = $"{D(start)}T09:00:00" }),
            await ravi.GetAsync($"/api/v1/trips/{trip}/documents"),
            await ravi.GetAsync($"/api/v1/trips/{trip}/documents/{doc.GetProperty("id").GetGuid()}/file"),
            await UploadAsync(ravi, trip, Pdf, "x.pdf"),
            await ravi.GetAsync($"/api/v1/trips/{trip}/packing"),
            await ravi.PostAsync($"/api/v1/trips/{trip}/packing", new { text = "Socks" }),
            await ravi.PostAsync($"/api/v1/trips/{trip}/packing/unpack-all"),
            await ravi.GetAsync($"/api/v1/trips/{trip}/reminders"),
            await ravi.PostAsync($"/api/v1/trips/{trip}/reminders", new { remindAt = DateTimeOffset.UtcNow.AddDays(1), text = "x" }),
        };
        foreach (var response in attempts)
        {
            response.StatusCode.Should().Be(HttpStatusCode.NotFound, $"{response.RequestMessage!.Method} {response.RequestMessage.RequestUri} must not reveal the trip");
        }

        // Deletes of someone else's items quietly do nothing.
        (await ravi.SendAsync(HttpMethod.Delete, $"/api/v1/trips/{trip}/activities/{activityId}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await ravi.SendAsync(HttpMethod.Delete, $"/api/v1/trips/{trip}/stops/{stopId}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await ravi.SendAsync(HttpMethod.Delete, $"/api/v1/trips/{trip}/documents/{doc.GetProperty("id").GetGuid()}")).StatusCode.Should().Be(HttpStatusCode.NoContent);

        var after = await asha.GetJsonAsync($"/api/v1/trips/{trip}");
        after.GetProperty("title").GetString().Should().Be("Rajasthan loop");
        Titles(after.GetProperty("days")[0]).Should().Equal("Fort Aguada");
        after.GetProperty("stops").GetArrayLength().Should().Be(1);
        after.GetProperty("counts").GetProperty("documents").GetInt32().Should().Be(1);
        (await asha.GetAsync($"/api/v1/trips/{trip}/documents/{doc.GetProperty("id").GetGuid()}/file")).StatusCode.Should().Be(HttpStatusCode.OK);

        // Even the owner cannot reach one trip's items through another trip's address.
        var other = await CreateTripAsync(asha, start, 2, "Second trip");
        var crossed = new[]
        {
            await asha.PutAsync($"/api/v1/trips/{other}/activities/{activityId}", new { date = D(start), title = "Moved", kind = "sight", version = activity.GetProperty("version").GetUInt32() }),
            await asha.PutAsync($"/api/v1/trips/{other}/stops/{stopId}", new { name = "Moved" }),
            await asha.GetAsync($"/api/v1/trips/{other}/documents/{doc.GetProperty("id").GetGuid()}/file"),
        };
        foreach (var response in crossed)
        {
            response.StatusCode.Should().Be(HttpStatusCode.NotFound, $"{response.RequestMessage!.RequestUri}");
        }
        (await crossed[0].ErrorCodeAsync()).Should().Be("trips.item_not_found");
        (await asha.SendAsync(HttpMethod.Delete, $"/api/v1/trips/{other}/activities/{activityId}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        Titles((await asha.GetJsonAsync($"/api/v1/trips/{trip}")).GetProperty("days")[0]).Should().Equal("Fort Aguada");
    }

    [Fact]
    public async Task Activities_are_added_in_order_reordered_and_moved_between_days()
    {
        var (asha, _, _) = await TestUsers.SignedInAsync(factory);
        var start = Today.AddDays(20);
        var trip = await CreateTripAsync(asha, start, 3);
        var a = (await AddActivityAsync(asha, trip, start, "Amber Fort", 500)).GetProperty("id").GetGuid();
        var b = (await AddActivityAsync(asha, trip, start, "Hawa Mahal", 200)).GetProperty("id").GetGuid();
        var c = (await AddActivityAsync(asha, trip, start, "Dinner at Chokhi Dhani", 1200.555m)).GetProperty("id").GetGuid();

        var detail = await asha.GetJsonAsync($"/api/v1/trips/{trip}");
        Titles(detail.GetProperty("days")[0]).Should().Equal("Amber Fort", "Hawa Mahal", "Dinner at Chokhi Dhani");
        detail.GetProperty("estimatedTotal").GetDecimal().Should().Be(1900.56m); // Costs are kept to two decimals.

        (await asha.PutAsync($"/api/v1/trips/{trip}/days/{D(start)}/order", new { ids = new[] { c, a, b } })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        Titles((await asha.GetJsonAsync($"/api/v1/trips/{trip}")).GetProperty("days")[0]).Should().Equal("Dinner at Chokhi Dhani", "Amber Fort", "Hawa Mahal");

        // An order that does not match the day exactly is refused rather than half-applied.
        foreach (var ids in new[] { new[] { a, b }, new[] { a, a, b }, new[] { a, b, Guid.NewGuid() } })
        {
            var mismatch = await asha.PutAsync($"/api/v1/trips/{trip}/days/{D(start)}/order", new { ids });
            mismatch.StatusCode.Should().Be(HttpStatusCode.Conflict);
            (await mismatch.ErrorCodeAsync()).Should().Be("trips.reorder_mismatch");
        }

        // Moving to day 2 puts it at the end of day 2.
        await AddActivityAsync(asha, trip, start.AddDays(1), "City Palace");
        var current = (await asha.GetJsonAsync($"/api/v1/trips/{trip}")).GetProperty("days")[0].GetProperty("activities").EnumerateArray()
            .Single(x => x.GetProperty("id").GetGuid() == a);
        var moved = await asha.PutAsync($"/api/v1/trips/{trip}/activities/{a}", new { date = D(start.AddDays(1)), title = "Amber Fort", kind = "sight", version = current.GetProperty("version").GetUInt32() });
        moved.StatusCode.Should().Be(HttpStatusCode.OK, await moved.Content.ReadAsStringAsync(Ct));
        var days = (await asha.GetJsonAsync($"/api/v1/trips/{trip}")).GetProperty("days");
        Titles(days[0]).Should().Equal("Dinner at Chokhi Dhani", "Hawa Mahal");
        Titles(days[1]).Should().Equal("City Palace", "Amber Fort");

        // Outside the trip's dates, or an end before the start, is a field error.
        var outside = await asha.PostAsync($"/api/v1/trips/{trip}/activities", new { date = D(start.AddDays(5)), title = "Too late", kind = "sight" });
        outside.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var backwards = await asha.PostAsync($"/api/v1/trips/{trip}/activities", new { date = D(start), title = "Odd", kind = "sight", startTime = "18:00:00", endTime = "09:00:00" });
        (await backwards.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("errors").TryGetProperty("endTime", out _).Should().BeTrue();
        var badKind = await asha.PostAsync($"/api/v1/trips/{trip}/activities", new { date = D(start), title = "Odd", kind = "teleport" });
        badKind.StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task A_stale_version_is_refused_instead_of_overwriting_a_newer_edit()
    {
        var (asha, _, _) = await TestUsers.SignedInAsync(factory);
        var start = Today.AddDays(40);
        var trip = await CreateTripAsync(asha, start, 2);
        var version = (await asha.GetJsonAsync($"/api/v1/trips/{trip}")).GetProperty("version").GetUInt32();

        object Edit(string title) => new { title, startDate = D(start), endDate = D(start.AddDays(1)), timeZone = "UTC", currency = "INR", status = "Booked", version };
        (await asha.PutAsync($"/api/v1/trips/{trip}", Edit("First tab"))).StatusCode.Should().Be(HttpStatusCode.NoContent);
        var second = await asha.PutAsync($"/api/v1/trips/{trip}", Edit("Second tab"));
        second.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await second.ErrorCodeAsync()).Should().Be("trips.changed");
        var trip1 = await asha.GetJsonAsync($"/api/v1/trips/{trip}");
        trip1.GetProperty("title").GetString().Should().Be("First tab");
        trip1.GetProperty("status").GetString().Should().Be("Booked");

        var activity = await AddActivityAsync(asha, trip, start, "Original");
        var stale = activity.GetProperty("version").GetUInt32();
        (await asha.PutAsync($"/api/v1/trips/{trip}/activities/{activity.GetProperty("id").GetGuid()}", new { date = D(start), title = "Edit one", kind = "food", version = stale })).StatusCode.Should().Be(HttpStatusCode.OK);
        var conflict = await asha.PutAsync($"/api/v1/trips/{trip}/activities/{activity.GetProperty("id").GetGuid()}", new { date = D(start), title = "Edit two", kind = "food", version = stale });
        conflict.StatusCode.Should().Be(HttpStatusCode.Conflict);
        Titles((await asha.GetJsonAsync($"/api/v1/trips/{trip}")).GetProperty("days")[0]).Should().Equal("Edit one");
    }

    [Fact]
    public async Task Moving_a_trip_keeps_the_plan_and_shortening_never_drops_plans_silently()
    {
        var (asha, _, _) = await TestUsers.SignedInAsync(factory);
        var start = Today.AddDays(50);
        var trip = await CreateTripAsync(asha, start, 4, places: ["kyoto"]);
        await AddActivityAsync(asha, trip, start, "Fushimi Inari");
        await AddActivityAsync(asha, trip, start.AddDays(1), "Arashiyama");
        await AddActivityAsync(asha, trip, start.AddDays(3), "Kiyomizu-dera");
        var stop = (await asha.GetJsonAsync($"/api/v1/trips/{trip}")).GetProperty("stops")[0].GetProperty("id").GetGuid();
        (await asha.PutAsync($"/api/v1/trips/{trip}/stops/{stop}", new { arriveOn = D(start), departOn = D(start.AddDays(3)) })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await asha.PutAsync($"/api/v1/trips/{trip}/days/{D(start.AddDays(2))}", new { title = "Rest day" })).StatusCode.Should().Be(HttpStatusCode.NoContent);

        async Task<HttpResponseMessage> SetDates(DateOnly s, DateOnly e)
        {
            var version = (await asha.GetJsonAsync($"/api/v1/trips/{trip}")).GetProperty("version").GetUInt32();
            return await asha.PutAsync($"/api/v1/trips/{trip}", new { title = "Kyoto", startDate = D(s), endDate = D(e), timeZone = "Asia/Tokyo", currency = "JPY", status = "Planning", version });
        }

        // Same length, two days later: every day moves, including the overlapping dates (deferred unique check).
        var shifted = start.AddDays(2);
        (await SetDates(shifted, shifted.AddDays(3))).StatusCode.Should().Be(HttpStatusCode.NoContent);
        var detail = await asha.GetJsonAsync($"/api/v1/trips/{trip}");
        var days = detail.GetProperty("days");
        days.GetArrayLength().Should().Be(4);
        days[0].GetProperty("date").GetString().Should().Be(D(shifted));
        Titles(days[0]).Should().Equal("Fushimi Inari");
        Titles(days[1]).Should().Equal("Arashiyama");
        days[2].GetProperty("title").GetString().Should().Be("Rest day");
        Titles(days[3]).Should().Equal("Kiyomizu-dera");
        detail.GetProperty("stops")[0].GetProperty("arriveOn").GetString().Should().Be(D(shifted));
        detail.GetProperty("stops")[0].GetProperty("departOn").GetString().Should().Be(D(shifted.AddDays(3)));

        // Cutting off days that hold plans or a title is refused, naming them.
        var refused = await SetDates(shifted, shifted.AddDays(1));
        refused.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await refused.ErrorCodeAsync()).Should().Be("trips.days_in_use");
        (await asha.GetJsonAsync($"/api/v1/trips/{trip}")).GetProperty("days").GetArrayLength().Should().Be(4);

        // Longer: new empty days at the end. Then trimming those empty days again is fine.
        (await SetDates(shifted, shifted.AddDays(5))).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await asha.GetJsonAsync($"/api/v1/trips/{trip}")).GetProperty("days").GetArrayLength().Should().Be(6);
        (await SetDates(shifted, shifted.AddDays(3))).StatusCode.Should().Be(HttpStatusCode.NoContent);
        var final = await asha.GetJsonAsync($"/api/v1/trips/{trip}");
        final.GetProperty("days").GetArrayLength().Should().Be(4);
        final.GetProperty("timeZone").GetString().Should().Be("Asia/Tokyo");
        final.GetProperty("currency").GetString().Should().Be("JPY");
    }

    [Fact]
    public async Task Stays_and_journeys_are_checked_and_sorted()
    {
        var (asha, _, _) = await TestUsers.SignedInAsync(factory);
        var start = Today.AddDays(70);
        var trip = await CreateTripAsync(asha, start, 5);

        (await asha.PostAsync($"/api/v1/trips/{trip}/stays", new { name = "Lake view haveli", checkIn = D(start.AddDays(2)), checkOut = D(start.AddDays(4)), bookingReference = "HX-221" })).StatusCode.Should().Be(HttpStatusCode.Created);
        (await asha.PostAsync($"/api/v1/trips/{trip}/stays", new { name = "Station hotel", checkIn = D(start), checkOut = D(start.AddDays(2)) })).StatusCode.Should().Be(HttpStatusCode.Created);
        var backwards = await asha.PostAsync($"/api/v1/trips/{trip}/stays", new { name = "Odd", checkIn = D(start.AddDays(2)), checkOut = D(start.AddDays(2)) });
        backwards.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await backwards.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("errors").TryGetProperty("checkOut", out _).Should().BeTrue();

        (await asha.PostAsync($"/api/v1/trips/{trip}/transport", new { mode = "train", fromPlace = "Jaipur", toPlace = "Udaipur", departLocal = $"{D(start.AddDays(2))}T06:15:00", arriveLocal = $"{D(start.AddDays(2))}T13:40:00", carrier = "Indian Railways" })).StatusCode.Should().Be(HttpStatusCode.Created);
        (await asha.PostAsync($"/api/v1/trips/{trip}/transport", new { mode = "flight", fromPlace = "Chennai", toPlace = "Jaipur", departLocal = $"{D(start)}T07:30:00" })).StatusCode.Should().Be(HttpStatusCode.Created);

        // A time with an offset is ambiguous for a wall-clock field, so it is refused.
        var zoned = await asha.PostAsync($"/api/v1/trips/{trip}/transport", new { mode = "bus", fromPlace = "A", toPlace = "B", departLocal = $"{D(start)}T07:30:00Z" });
        zoned.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await asha.PostAsync($"/api/v1/trips/{trip}/transport", new { mode = "rocket", fromPlace = "A", toPlace = "B", departLocal = $"{D(start)}T07:30:00" })).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var detail = await asha.GetJsonAsync($"/api/v1/trips/{trip}");
        var stays = detail.GetProperty("stays");
        stays.EnumerateArray().Select(s => s.GetProperty("name").GetString()).Should().Equal("Station hotel", "Lake view haveli");
        stays[1].GetProperty("nights").GetInt32().Should().Be(2);
        var legs = detail.GetProperty("transport");
        legs.EnumerateArray().Select(l => l.GetProperty("mode").GetString()).Should().Equal("flight", "train");
        legs[1].GetProperty("departLocal").GetString().Should().Be($"{D(start.AddDays(2))}T06:15:00");

        var stayId = stays[0].GetProperty("id").GetGuid();
        var edited = await asha.PutAsync($"/api/v1/trips/{trip}/stays/{stayId}", new { name = "Station hotel", checkIn = D(start), checkOut = D(start.AddDays(1)) });
        (await edited.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("nights").GetInt32().Should().Be(1);
        (await asha.SendAsync(HttpMethod.Delete, $"/api/v1/trips/{trip}/stays/{stayId}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await asha.GetJsonAsync($"/api/v1/trips/{trip}")).GetProperty("stays").GetArrayLength().Should().Be(1);
    }

    [Fact]
    public async Task Documents_are_typed_by_their_bytes_private_and_downloaded_safely()
    {
        var (asha, _, _) = await TestUsers.SignedInAsync(factory);
        var trip = await CreateTripAsync(asha, Today.AddDays(15), 2);

        // A PDF called .html and declared as HTML is stored and served as a PDF, with a safe name.
        var upload = await UploadAsync(asha, trip, Pdf, "..\\..\\boarding<pass>.html", "text/html", "ticket");
        upload.StatusCode.Should().Be(HttpStatusCode.Created, await upload.Content.ReadAsStringAsync(Ct));
        var doc = await upload.Content.ReadFromJsonAsync<JsonElement>(Ct);
        doc.GetProperty("contentType").GetString().Should().Be("application/pdf");
        doc.GetProperty("fileName").GetString().Should().Be("boardingpass.pdf");
        doc.GetProperty("kind").GetString().Should().Be("ticket");

        // Script pretending to be a PDF, and an unknown kind, are refused.
        var html = await UploadAsync(asha, trip, Encoding.UTF8.GetBytes("<script>alert(1)</script>"), "ticket.pdf");
        html.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await UploadAsync(asha, trip, Pdf, "a.pdf", kind: "passport-scan")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await UploadAsync(asha, trip, new byte[(10 * 1024 * 1024) + 1], "big.pdf")).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var file = await asha.GetAsync($"/api/v1/trips/{trip}/documents/{doc.GetProperty("id").GetGuid()}/file");
        file.StatusCode.Should().Be(HttpStatusCode.OK);
        file.Content.Headers.ContentType!.MediaType.Should().Be("application/pdf");
        file.Content.Headers.ContentDisposition!.DispositionType.Should().Be("attachment");
        file.Headers.CacheControl!.NoStore.Should().BeTrue();
        file.Headers.GetValues("X-Content-Type-Options").Should().Contain("nosniff");
        file.Headers.GetValues("Content-Security-Policy").Should().Contain("sandbox");
        (await file.Content.ReadAsByteArrayAsync(Ct)).Should().Equal(Pdf);

        var list = await asha.GetJsonAsync($"/api/v1/trips/{trip}/documents");
        list.GetProperty("documents").GetArrayLength().Should().Be(1);
        list.GetProperty("usedBytes").GetInt64().Should().Be(Pdf.Length);
        list.GetProperty("quotaBytes").GetInt64().Should().Be(200L * 1024 * 1024);

        // Deleting removes the stored file too.
        var blobName = $"{trip}/{doc.GetProperty("id").GetGuid()}";
        var container = factory.Services.GetRequiredService<BlobServiceClient>().GetBlobContainerClient("trip-documents");
        (await container.GetBlobClient(blobName).ExistsAsync(Ct)).Value.Should().BeTrue();
        (await asha.SendAsync(HttpMethod.Delete, $"/api/v1/trips/{trip}/documents/{doc.GetProperty("id").GetGuid()}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await container.GetBlobClient(blobName).ExistsAsync(Ct)).Value.Should().BeFalse();
        (await asha.GetAsync($"/api/v1/trips/{trip}/documents/{doc.GetProperty("id").GetGuid()}/file")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Packing_items_tick_off_and_reset()
    {
        var (asha, _, _) = await TestUsers.SignedInAsync(factory);
        var trip = await CreateTripAsync(asha, Today.AddDays(12), 2);
        var socks = await (await asha.PostAsync($"/api/v1/trips/{trip}/packing", new { text = "Socks", category = "Clothes" })).Content.ReadFromJsonAsync<JsonElement>(Ct);
        var charger = await (await asha.PostAsync($"/api/v1/trips/{trip}/packing", new { text = "Charger" })).Content.ReadFromJsonAsync<JsonElement>(Ct);
        charger.GetProperty("category").GetString().Should().Be("General");
        (await asha.PostAsync($"/api/v1/trips/{trip}/packing", new { text = " " })).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        (await asha.PutAsync($"/api/v1/trips/{trip}/packing/{socks.GetProperty("id").GetGuid()}", new { text = "Socks", category = "Clothes", isPacked = true })).StatusCode.Should().Be(HttpStatusCode.OK);
        var counts = (await asha.GetJsonAsync($"/api/v1/trips/{trip}")).GetProperty("counts");
        counts.GetProperty("packingItems").GetInt32().Should().Be(2);
        counts.GetProperty("packed").GetInt32().Should().Be(1);

        (await asha.PostAsync($"/api/v1/trips/{trip}/packing/unpack-all")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await asha.GetJsonAsync($"/api/v1/trips/{trip}/packing")).EnumerateArray().Should().OnlyContain(p => !p.GetProperty("isPacked").GetBoolean());
    }

    [Fact]
    public async Task A_due_reminder_is_emailed_once_to_the_person_who_set_it()
    {
        var (asha, email, _) = await TestUsers.SignedInAsync(factory);
        var trip = await CreateTripAsync(asha, Today.AddDays(9), 3, "Kerala backwaters");

        var past = await asha.PostAsync($"/api/v1/trips/{trip}/reminders", new { remindAt = DateTimeOffset.UtcNow.AddHours(-1), text = "Too late" });
        past.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var created = await asha.PostAsync($"/api/v1/trips/{trip}/reminders", new { remindAt = DateTimeOffset.UtcNow.AddDays(2), text = "Book the houseboat <b>now</b>" });
        created.StatusCode.Should().Be(HttpStatusCode.Created);
        var id = (await created.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();

        // Make it due, then run the sender twice: one email, and the reminder shows as sent.
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<TripsDbContext>();
            await db.Reminders.Where(r => r.Id == id).ExecuteUpdateAsync(s => s.SetProperty(r => r.RemindAt, DateTimeOffset.UtcNow.AddMinutes(-1)), Ct);
        }

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            (await scope.ServiceProvider.GetRequiredService<ReminderDispatcher>().SendDueAsync(Ct)).Should().BeGreaterThanOrEqualTo(1);
        }

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<ReminderDispatcher>().SendDueAsync(Ct);
        }

        var mail = await factory.Mail.WaitForAsync(email, "Reminder: Book the houseboat");
        mail.Text.Should().Contain("Kerala backwaters").And.Contain($"/trips/{trip}");
        mail.Html.Should().Contain("&lt;b&gt;now&lt;/b&gt;").And.NotContain("<b>now</b>");
        await Task.Delay(1000, Ct);
        (await factory.Mail.CountAsync(email, "Reminder:")).Should().Be(1);

        var reminders = await asha.GetJsonAsync($"/api/v1/trips/{trip}/reminders");
        reminders[0].GetProperty("sentAt").ValueKind.Should().NotBe(JsonValueKind.Null);
    }

    [Fact]
    public async Task Deleting_a_trip_removes_every_row_and_file_under_it_and_only_the_owner_can()
    {
        var (asha, _, _) = await TestUsers.SignedInAsync(factory);
        var start = Today.AddDays(25);
        var trip = await CreateTripAsync(asha, start, 3, places: ["munnar"]);
        var keep = await CreateTripAsync(asha, start, 2, "Keep me");
        await AddActivityAsync(asha, trip, start, "Tea gardens");
        await AddActivityAsync(asha, keep, start, "Stays");
        await asha.PostAsync($"/api/v1/trips/{trip}/stays", new { name = "Homestay", checkIn = D(start), checkOut = D(start.AddDays(2)) });
        await asha.PostAsync($"/api/v1/trips/{trip}/transport", new { mode = "bus", fromPlace = "Kochi", toPlace = "Munnar", departLocal = $"{D(start)}T08:00:00" });
        await asha.PostAsync($"/api/v1/trips/{trip}/packing", new { text = "Rain jacket" });
        await asha.PostAsync($"/api/v1/trips/{trip}/reminders", new { remindAt = DateTimeOffset.UtcNow.AddDays(3), text = "Check the weather" });
        (await UploadAsync(asha, trip, Pdf, "bus.pdf")).StatusCode.Should().Be(HttpStatusCode.Created);
        (await UploadAsync(asha, trip, Pdf, "permit.pdf")).StatusCode.Should().Be(HttpStatusCode.Created);

        (await asha.SendAsync(HttpMethod.Delete, $"/api/v1/trips/{trip}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await asha.GetAsync($"/api/v1/trips/{trip}")).StatusCode.Should().Be(HttpStatusCode.NotFound);

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TripsDbContext>();
        (await db.Members.CountAsync(m => m.TripId == trip, Ct)).Should().Be(0);
        (await db.Stops.CountAsync(s => s.TripId == trip, Ct)).Should().Be(0);
        (await db.Days.CountAsync(d => d.TripId == trip, Ct)).Should().Be(0);
        (await db.Activities.CountAsync(a => a.TripId == trip, Ct)).Should().Be(0);
        (await db.Stays.CountAsync(s => s.TripId == trip, Ct)).Should().Be(0);
        (await db.Transport.CountAsync(l => l.TripId == trip, Ct)).Should().Be(0);
        (await db.Documents.CountAsync(d => d.TripId == trip, Ct)).Should().Be(0);
        (await db.Packing.CountAsync(p => p.TripId == trip, Ct)).Should().Be(0);
        (await db.Reminders.CountAsync(r => r.TripId == trip, Ct)).Should().Be(0);
        var container = scope.ServiceProvider.GetRequiredService<BlobServiceClient>().GetBlobContainerClient("trip-documents");
        var files = new List<string>();
        await foreach (var blob in container.GetBlobsAsync(new Azure.Storage.Blobs.Models.GetBlobsOptions { Prefix = $"{trip}/" }, Ct))
        {
            files.Add(blob.Name);
        }

        files.Should().BeEmpty();

        // The other trip is untouched.
        Titles((await asha.GetJsonAsync($"/api/v1/trips/{keep}")).GetProperty("days")[0]).Should().Equal("Stays");
    }

    [Fact]
    public async Task Trips_are_in_the_data_export_and_erased_with_the_account()
    {
        var (asha, _, userId) = await TestUsers.SignedInAsync(factory);
        var start = Today.AddDays(33);
        var trip = await CreateTripAsync(asha, start, 2, "Hampi weekend", ["hampi"]);
        await AddActivityAsync(asha, trip, start, "Virupaksha Temple");
        await asha.PostAsync($"/api/v1/trips/{trip}/reminders", new { remindAt = DateTimeOffset.UtcNow.AddDays(1), text = "Pack the camera" });
        (await UploadAsync(asha, trip, Pdf, "train.pdf")).StatusCode.Should().Be(HttpStatusCode.Created);

        var export = await asha.GetJsonAsync("/api/v1/me/export");
        var trips = export.GetProperty("savedInOtherAreas").GetProperty("trips").GetProperty("trips");
        trips.GetArrayLength().Should().Be(1);
        trips[0].GetProperty("title").GetString().Should().Be("Hampi weekend");
        trips[0].GetProperty("days")[0].GetProperty("activities")[0].GetProperty("title").GetString().Should().Be("Virupaksha Temple");
        trips[0].GetProperty("documents")[0].GetProperty("fileName").GetString().Should().Be("train.pdf");
        trips[0].GetProperty("reminders")[0].GetProperty("text").GetString().Should().Be("Pack the camera");

        (await asha.PostAsync("/api/v1/me/delete", new { password = TestUsers.Password })).StatusCode.Should().Be(HttpStatusCode.NoContent);

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<TripsDbContext>();
        (await db.Trips.CountAsync(t => t.Id == trip, Ct)).Should().Be(0);
        (await db.Members.CountAsync(m => m.UserId == userId, Ct)).Should().Be(0);
        (await db.Reminders.CountAsync(r => r.UserId == userId, Ct)).Should().Be(0);
        (await db.Documents.CountAsync(d => d.UploadedBy == userId, Ct)).Should().Be(0);
        var container = scope.ServiceProvider.GetRequiredService<BlobServiceClient>().GetBlobContainerClient("trip-documents");
        await foreach (var blob in container.GetBlobsAsync(new Azure.Storage.Blobs.Models.GetBlobsOptions { Prefix = $"{trip}/" }, Ct))
        {
            throw new InvalidOperationException($"File {blob.Name} survived account deletion.");
        }
    }
}
