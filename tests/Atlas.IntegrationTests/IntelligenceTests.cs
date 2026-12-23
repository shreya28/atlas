using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Atlas.Modules.TravelIntelligence.Advice;
using Atlas.Modules.TravelIntelligence.Notices;
using Atlas.Modules.TravelIntelligence.Persistence;
using Atlas.Modules.TravelIntelligence.Weather;
using Atlas.SharedKernel.Contracts;
using Atlas.SharedKernel.Time;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Atlas.IntegrationTests;

/// <summary>M11 against real PostgreSQL: what people see when the outside services answer, are slow, talk nonsense or are gone.</summary>
public sealed class IntelligenceTests(AtlasApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed class Watch : IClock
    {
        public DateTimeOffset UtcNow { get; set; } = DateTimeOffset.UtcNow;
    }

    private sealed class Outside(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> answer) : HttpMessageHandler
    {
        private int asked;

        public int Asked => asked;

        public List<string> Addresses { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref asked);
            lock (Addresses)
            {
                Addresses.Add(request.RequestUri!.AbsoluteUri);
            }

            return answer(request, cancellationToken);
        }
    }

    /// <summary>One person's trips, so that other tests running at the same time get no notices from this one.</summary>
    private sealed class Only(ITripDirectory trips, Guid userId) : ITripDirectory
    {
        public Task<TripFacts?> FindAsync(Guid tripId, Guid who, CancellationToken cancellationToken) => trips.FindAsync(tripId, who, cancellationToken);

        public Task<IReadOnlyList<TripFacts>> ListAsync(Guid who, CancellationToken cancellationToken) => trips.ListAsync(who, cancellationToken);

        public async Task<IReadOnlyList<TripStart>> StartingAsync(DateOnly from, DateOnly to, CancellationToken cancellationToken) =>
            [.. (await trips.StartingAsync(from, to, cancellationToken)).Where(t => t.Members.Contains(userId))];
    }

    private static HttpResponseMessage Ok(string body) => new(HttpStatusCode.OK) { Content = new StringContent(body) };

    /// <summary>A forecast for as many places as were asked for, from the given day on.</summary>
    private static string Forecast(HttpRequestMessage request, DateOnly from, double max = 31, int chance = 10)
    {
        var places = Uri.UnescapeDataString(request.RequestUri!.Query).Split('&').Single(p => p.TrimStart('?').StartsWith("latitude=", StringComparison.Ordinal)).Split(',').Length;
        var days = Enumerable.Range(0, 16).ToList();
        object One() => new
        {
            timezone = "Asia/Kolkata",
            daily = new
            {
                time = days.Select(d => from.AddDays(d).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
                weather_code = days.Select(_ => 3), temperature_2m_max = days.Select(_ => max), temperature_2m_min = days.Select(_ => 20.4),
                precipitation_sum = days.Select(_ => 0.0), precipitation_probability_max = days.Select(_ => chance), wind_speed_10m_max = days.Select(_ => 12.0),
                sunrise = days.Select(d => from.AddDays(d).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + "T06:56"),
                sunset = days.Select(d => from.AddDays(d).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + "T18:09"),
            },
        };
        return places == 1 ? JsonSerializer.Serialize(One()) : JsonSerializer.Serialize(Enumerable.Range(0, places).Select(_ => One()));
    }

    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);

    private static WeatherSettings Settings(bool on = true) => new(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Weather:Enabled"] = on ? "true" : "false" }).Build());

    private static ForecastBook Book(IServiceProvider services, HttpClient http, ForecastGate gate, IClock clock, bool on = true) =>
        new(services.GetRequiredService<IntelligenceDbContext>(), new OpenMeteo(http, Settings(on)), Settings(on), gate, clock, NullLogger<ForecastBook>.Instance);

    private static async Task<PlaceRef[]> PlacesAsync(IServiceProvider services, params string[] slugs)
    {
        var directory = services.GetRequiredService<IPlaceDirectory>();
        var found = new List<PlaceRef>();
        foreach (var slug in slugs)
        {
            found.Add((await directory.FindAsync(slug, Ct))!);
        }

        await services.GetRequiredService<IntelligenceDbContext>().Forecasts.Where(f => slugs.Contains(f.PlaceSlug)).ExecuteDeleteAsync(Ct);
        return [.. found];
    }

    [Fact]
    public async Task A_forecast_is_kept_then_refreshed_then_shown_as_old_then_not_at_all()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var places = await PlacesAsync(scope.ServiceProvider, "goa", "jaipur");
        var up = true;
        using var outside = new Outside((r, _) => up ? Task.FromResult(Ok(Forecast(r, Today))) : throw new HttpRequestException("down"));
        using var http = new HttpClient(outside) { BaseAddress = Settings().BaseUrl };
        using var gate = new ForecastGate();
        var clock = new Watch();
        var book = Book(scope.ServiceProvider, http, gate, clock);

        var first = await book.FindAsync(places, Ct);
        first.Values.Should().OnlyContain(f => f.State == ForecastState.Current && f.Forecast!.Days.Count == 16 && f.Forecast.TimeZone == "Asia/Kolkata");
        outside.Asked.Should().Be(1, "both places go in one question");
        outside.Addresses[0].Should().StartWith("https://api.open-meteo.com/v1/forecast?latitude=").And.NotContain("apikey");
        var day = first["goa"].Forecast!.Days[0];
        (day.Date, day.MaxC, day.RainChance, day.Sunrise).Should().Be((Today, 31, 10, new TimeOnly(6, 56)));

        clock.UtcNow += TimeSpan.FromHours(2);
        await book.FindAsync(places, Ct);
        outside.Asked.Should().Be(1, "it is still fresh");

        up = false;
        clock.UtcNow += TimeSpan.FromHours(2);
        var stored = first["goa"].Forecast!.FetchedAt;
        var old = (await book.FindAsync(places, Ct))["goa"];
        old.State.Should().Be(ForecastState.Old, "a page must never pass an old forecast off as new");
        old.Forecast!.FetchedAt.Should().BeCloseTo(stored, TimeSpan.FromMilliseconds(1));
        await book.FindAsync(places, Ct);
        outside.Asked.Should().Be(2, "after a failure it leaves the provider alone for a while");

        clock.UtcNow += ForecastBook.Pause;
        up = true;
        (await book.FindAsync(places, Ct))["goa"].State.Should().Be(ForecastState.Current, "it recovers by itself");
        outside.Asked.Should().Be(3);

        up = false;
        clock.UtcNow += ForecastBook.Usable;
        var gone = (await book.FindAsync(places, Ct))["goa"];
        (gone.State, gone.Forecast).Should().Be((ForecastState.Unavailable, null));
    }

    [Fact]
    public async Task A_provider_that_never_answers_costs_a_few_seconds_and_only_once()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var places = await PlacesAsync(scope.ServiceProvider, "udaipur");
        using var outside = new Outside(async (_, ct) =>
        {
            await Task.Delay(Timeout.Infinite, ct);
            throw new InvalidOperationException();
        });
        using var http = new HttpClient(outside) { BaseAddress = Settings().BaseUrl };
        using var gate = new ForecastGate();
        var book = Book(scope.ServiceProvider, http, gate, new Watch());
        var timer = System.Diagnostics.Stopwatch.StartNew();
        (await book.FindAsync(places, Ct))["udaipur"].State.Should().Be(ForecastState.Unavailable);
        timer.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(8));
        timer.Restart();
        (await book.FindAsync(places, Ct))["udaipur"].State.Should().Be(ForecastState.Unavailable);
        timer.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(1));
        outside.Asked.Should().Be(1);
    }

    [Fact]
    public async Task Many_visitors_at_once_make_one_request()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var places = await PlacesAsync(scope.ServiceProvider, "varanasi");
        using var outside = new Outside(async (r, ct) =>
        {
            await Task.Delay(300, ct);
            return Ok(Forecast(r, Today));
        });
        using var http = new HttpClient(outside) { BaseAddress = Settings().BaseUrl };
        using var gate = new ForecastGate();
        var clock = new Watch();
        var states = await Task.WhenAll(Enumerable.Range(0, 12).Select(async _ =>
        {
            await using var own = factory.Services.CreateAsyncScope();
            return (await Book(own.ServiceProvider, http, gate, clock).FindAsync(places, Ct))["varanasi"].State;
        }));
        states.Should().OnlyContain(s => s == ForecastState.Current);
        outside.Asked.Should().Be(1);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{}")]
    [InlineData("""{"error":true,"reason":"no"}""")]
    [InlineData("""{"timezone":"UTC","daily":{"time":[]}}""")]
    public async Task An_answer_that_makes_no_sense_is_not_stored(string body)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var places = await PlacesAsync(scope.ServiceProvider, "amritsar");
        using var outside = new Outside((_, _) => Task.FromResult(Ok(body)));
        using var http = new HttpClient(outside) { BaseAddress = Settings().BaseUrl };
        using var gate = new ForecastGate();
        (await Book(scope.ServiceProvider, http, gate, new Watch()).FindAsync(places, Ct))["amritsar"].State.Should().Be(ForecastState.Unavailable);
        (await scope.ServiceProvider.GetRequiredService<IntelligenceDbContext>().Forecasts.AnyAsync(f => f.PlaceSlug == "amritsar", Ct)).Should().BeFalse();
    }

    [Fact]
    public async Task Without_a_provider_nothing_is_asked_and_the_rest_still_works()
    {
        var guest = await TestUsers.AnonymousAsync(factory);
        var outlook = await guest.GetJsonAsync("/api/v1/outlook?places=goa,jaipur,goa,atlantis");
        var places = outlook.GetProperty("places");
        places.GetArrayLength().Should().Be(2);
        places[0].GetProperty("weather").GetProperty("state").GetString().Should().Be("off");
        places[0].GetProperty("bestMonths").GetArrayLength().Should().BePositive();
        places[0].GetProperty("advice").EnumerateArray().Select(a => a.GetProperty("writtenFor").GetString()).Should().Equal("British nationals");
        var legs = outlook.GetProperty("legs");
        legs.EnumerateArray().Select(l => (l.GetProperty("from").GetString(), l.GetProperty("to").GetString())).Should().Equal(("goa", "jaipur"), ("jaipur", "goa"));
        legs[0].GetProperty("distanceKm").GetDouble().Should().BeInRange(1200, 1400);
        legs[0].GetProperty("byRoad").ValueKind.Should().Be(JsonValueKind.Null, "it is too far to guess at a drive");
        legs[0].GetProperty("byAir").GetProperty("to").GetDouble().Should().BeInRange(2, 3);

        foreach (var bad in new[] { "", "?places=", "?places=" + string.Join(',', Enumerable.Repeat("goa", 31)), "?places=" + new string('x', 101) })
        {
            (await guest.GetAsync($"/api/v1/outlook{bad}")).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        }
    }

    private static string AdviceList(int countries, string updated = "2026-12-19T08:06:07Z") => JsonSerializer.Serialize(new
    {
        links = new
        {
            children = Enumerable.Range(0, countries).Select(i => new { base_path = $"/foreign-travel-advice/land-{i}", public_updated_at = updated, withdrawn = false, details = new { country = new { name = $"Land {i}", synonyms = Array.Empty<string>() } } })
                .Append(new { base_path = "/foreign-travel-advice/usa", public_updated_at = updated, withdrawn = false, details = new { country = new { name = "USA", synonyms = new[] { "United States", "Land 1" } } } })
                .Append(new { base_path = "/foreign-travel-advice/gone", public_updated_at = updated, withdrawn = true, details = new { country = new { name = "Gone", synonyms = Array.Empty<string>() } } })
                .Append(new { base_path = "//elsewhere.example/x", public_updated_at = updated, withdrawn = false, details = new { country = new { name = "Elsewhere", synonyms = Array.Empty<string>() } } }),
        },
    });

    [Fact]
    public async Task Travel_advice_is_a_link_with_its_date_and_a_broken_list_never_replaces_a_good_one()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<IntelligenceDbContext>();
        await db.AdvicePages.ExecuteDeleteAsync(Ct);
        var advice = new TravelAdvice(db);
        (await advice.FindAsync(["Japan"], Ct))["Japan"].Single(a => a.WrittenFor == "British nationals").Url.Should().Be(TravelAdvice.UkIndex, "before the first list, the index is still right");

        var body = AdviceList(150);
        using var outside = new Outside((_, _) => Task.FromResult(Ok(body)));
        using var http = new HttpClient(outside) { BaseAddress = GovUkFeed.Home };
        var clock = new Watch();
        var feed = new GovUkFeed(http, db, clock);
        (await feed.UpdateAsync(Ct)).Should().Be(152);
        (await feed.UpdateAsync(Ct)).Should().Be(0);
        outside.Addresses.Should().Equal("https://www.gov.uk/api/content/foreign-travel-advice");

        var links = await advice.FindAsync(["United States", "Land 1", "Gone", "Elsewhere", "United Kingdom", "India"], Ct);
        var usa = links["United States"].Single(a => a.WrittenFor == "British nationals");
        (usa.Url, usa.UpdatedAt).Should().Be(("https://www.gov.uk/foreign-travel-advice/usa", new DateTimeOffset(2026, 12, 19, 8, 6, 7, TimeSpan.Zero)));
        links["Land 1"][^1].Url.Should().EndWith("/land-1", "a country's own name goes before another's synonym");
        links["Gone"][^1].Url.Should().Be(TravelAdvice.UkIndex);
        links["Elsewhere"][^1].Url.Should().Be(TravelAdvice.UkIndex);
        links["United Kingdom"].Should().ContainSingle().Which.WrittenFor.Should().Be("Indian citizens");
        links["India"].Should().ContainSingle().Which.WrittenFor.Should().Be("British nationals");

        clock.UtcNow += TimeSpan.FromDays(1);
        foreach (var bad in new[] { AdviceList(20), "{}", """{"links":{"children":[{"base_path":null}]}}""" })
        {
            body = bad;
            await FluentActions.Awaiting(() => feed.UpdateAsync(Ct)).Should().ThrowAsync<FormatException>();
        }

        (await db.AdvicePages.CountAsync(Ct)).Should().Be(152);
        body = AdviceList(151, "2026-12-20T00:00:00Z");
        (await feed.UpdateAsync(Ct)).Should().Be(153);
        await db.AdvicePages.ExecuteDeleteAsync(Ct);
    }

    [Fact]
    public async Task People_on_a_trip_hear_about_the_weather_once()
    {
        var asha = await TestUsers.SignedInAsync(factory);
        async Task<Guid> TripAsync(string title, DateOnly start, string place)
        {
            var made = await asha.Client.PostAsync("/api/v1/trips", new { title, startDate = start.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), endDate = start.AddDays(2).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), currency = "INR", places = new[] { place } });
            made.StatusCode.Should().Be(HttpStatusCode.Created);
            return (await made.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
        }

        var soon = await TripAsync("Goa, soon", Today.AddDays(2), "goa");
        await TripAsync("Goa, later", Today.AddDays(9), "goa");
        await using var scope = factory.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        await PlacesAsync(services, "goa");
        var up = false;
        using var outside = new Outside((r, _) => up ? Task.FromResult(Ok(Forecast(r, Today, 30.6, 70))) : throw new HttpRequestException("down"));
        using var http = new HttpClient(outside) { BaseAddress = Settings().BaseUrl };
        using var gate = new ForecastGate();
        var clock = new Watch();
        var notices = new WeatherNotices(services.GetRequiredService<IntelligenceDbContext>(), new Only(services.GetRequiredService<ITripDirectory>(), asha.UserId), services.GetRequiredService<IPlaceDirectory>(),
            Book(services, http, gate, clock), services.GetRequiredService<INotifier>(), clock);
        async Task<string[]> HeardAsync() => [.. (await asha.Client.GetJsonAsync("/api/v1/notifications")).GetProperty("items").EnumerateArray().Where(n => n.GetProperty("kind").GetString() == "trip.weather").Select(n => n.GetProperty("text").GetString()!)];

        await notices.SendAsync(Ct);
        (await HeardAsync()).Should().BeEmpty("without a forecast there is nothing to say");
        up = true;
        clock.UtcNow += ForecastBook.Pause;
        await notices.SendAsync(Ct);
        await notices.SendAsync(Ct);
        var date = Today.AddDays(2).ToString("d MMMM", CultureInfo.InvariantCulture);
        (await HeardAsync()).Should().Equal($"“Goa, soon” starts on {date}. Forecast for Goa: 20 to 31 °C, rain is likely on 3 of 3 days.");

        var db = services.GetRequiredService<IntelligenceDbContext>();
        (await db.TripNotices.CountAsync(n => n.TripId == soon, Ct)).Should().Be(1);
        (await asha.Client.DeleteAsync($"/api/v1/trips/{soon}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await db.TripNotices.AnyAsync(n => n.TripId == soon, Ct)).Should().BeFalse();
    }
}
