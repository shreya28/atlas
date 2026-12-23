using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Atlas.Modules.Expenses.Domain;
using Atlas.Modules.Expenses.Persistence;
using Atlas.Modules.Expenses.Rates;
using Atlas.SharedKernel.Time;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Atlas.IntegrationTests;

/// <summary>Budgets and expenses (M8) on real PostgreSQL: who may do what, exact sums, currencies, repeats and races, privacy.</summary>
public sealed class ExpenseTests(AtlasApiFactory factory)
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

    private static async Task RefusedAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        response.StatusCode.Should().Be(status, await response.Content.ReadAsStringAsync(Ct));
        (await response.ErrorCodeAsync()).Should().Be(code);
    }

    private static async Task<Guid> TripAsync(Person owner, string currency = "INR") =>
        (await JsonAsync(await owner.Client.PostAsync("/api/v1/trips", new { title = "Goa together", startDate = D(Today.AddDays(-2)), endDate = D(Today.AddDays(2)), currency }), HttpStatusCode.Created)).GetProperty("id").GetGuid();

    private static async Task JoinAsync(Person owner, Guid trip, Person guest, string role = "Editor")
    {
        var id = (await JsonAsync(await owner.Client.PostAsync($"/api/v1/trips/{trip}/invitations", new { email = guest.Email, role }), HttpStatusCode.Created)).GetProperty("id").GetGuid();
        (await guest.Client.PostAsync($"/api/v1/trips/invitations/{id}/accept")).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    private static object Expense(decimal amount, Person paidBy, IEnumerable<Person> sharedBy, string currency = "INR", decimal? rate = null, uint? version = null, DateOnly? date = null, string description = "Dinner", string category = "food") => new
    {
        description, category, date = D(date ?? Today), amount, currency, rate, paidBy = paidBy.Id, method = "equal", shares = sharedBy.Select(p => new { userId = p.Id }), version,
    };

    private static async Task<Guid> AddAsync(Person by, Guid trip, object expense) =>
        (await JsonAsync(await by.Client.PostAsync($"/api/v1/trips/{trip}/expenses", expense), HttpStatusCode.Created)).GetProperty("id").GetGuid();

    private static Task<JsonElement> LedgerAsync(Person person, Guid trip) => person.Client.GetJsonAsync($"/api/v1/trips/{trip}/expenses");

    private static decimal Balance(JsonElement ledger, Person person) =>
        ledger.GetProperty("balances").EnumerateArray().Where(b => b.GetProperty("userId").GetGuid() == person.Id).Select(b => b.GetProperty("balance").GetDecimal()).SingleOrDefault();

    private async Task RatesAsync(DateOnly date, params (string Currency, decimal PerEuro)[] rates)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ExpensesDbContext>();
        foreach (var (currency, perEuro) in rates)
        {
            await db.Database.ExecuteSqlAsync($"INSERT INTO expenses.currency_rates (currency, rate_date, per_euro) VALUES ({currency}, {date}, {perEuro}) ON CONFLICT DO NOTHING", Ct);
        }
    }

    [Fact]
    public async Task Three_people_split_pay_and_settle()
    {
        var (asha, ravi, meera) = (await PersonAsync("Asha Rao"), await PersonAsync("Ravi Menon"), await PersonAsync("Meera Iyer"));
        var trip = await TripAsync(asha);
        await JoinAsync(asha, trip, ravi);
        await JoinAsync(asha, trip, meera);

        await AddAsync(asha, trip, Expense(100, asha, [asha, ravi, meera]));
        await AddAsync(ravi, trip, new
        {
            description = "Taxi", category = "transport", date = D(Today), amount = 90.5m, currency = "INR", paidBy = ravi.Id, method = "exact",
            shares = new[] { new { userId = asha.Id, weight = 60.25m }, new { userId = meera.Id, weight = 30.25m } },
        });

        var ledger = await LedgerAsync(meera, trip);
        ledger.GetProperty("spent").GetDecimal().Should().Be(190.5m);
        (Balance(ledger, asha), Balance(ledger, ravi), Balance(ledger, meera)).Should().Be((6.41m, 57.17m, -63.58m), "the odd paisa of the dinner is the payer's");
        ledger.GetProperty("byCategory").EnumerateArray().Select(c => c.GetProperty("category").GetString()).Should().Equal("food", "transport");
        var toSettle = ledger.GetProperty("toSettle").EnumerateArray().ToList();
        toSettle.Should().HaveCount(2).And.OnlyContain(t => t.GetProperty("from").GetGuid() == meera.Id);

        foreach (var t in toSettle)
        {
            await JsonAsync(await meera.Client.PostAsync($"/api/v1/trips/{trip}/settlements", new { from = t.GetProperty("from").GetGuid(), to = t.GetProperty("to").GetGuid(), amount = t.GetProperty("amount").GetDecimal(), date = D(Today) }), HttpStatusCode.Created);
        }

        ledger = await LedgerAsync(asha, trip);
        ledger.GetProperty("toSettle").GetArrayLength().Should().Be(0);
        ledger.GetProperty("balances").EnumerateArray().Should().OnlyContain(b => b.GetProperty("balance").GetDecimal() == 0);
        ledger.GetProperty("spent").GetDecimal().Should().Be(190.5m, "paying someone back is not spending");

        var overview = (await ravi.Client.GetJsonAsync("/api/v1/expenses")).EnumerateArray().Single();
        (overview.GetProperty("spent").GetDecimal(), overview.GetProperty("yourBalance").GetDecimal(), overview.GetProperty("expenses").GetInt32()).Should().Be((190.5m, 0m, 2));
    }

    [Fact]
    public async Task Each_role_can_do_exactly_what_it_should()
    {
        var (owner, editor, other, viewer, stranger) = (await PersonAsync("Owner"), await PersonAsync("Editor"), await PersonAsync("Other"), await PersonAsync("Viewer"), await PersonAsync("Stranger"));
        var trip = await TripAsync(owner);
        await JoinAsync(owner, trip, editor);
        await JoinAsync(owner, trip, other);
        await JoinAsync(owner, trip, viewer, "Viewer");
        var url = $"/api/v1/trips/{trip}";
        var expense = await AddAsync(editor, trip, Expense(100, editor, [editor, viewer]));
        var version = (await LedgerAsync(owner, trip)).GetProperty("expenses")[0].GetProperty("version").GetUInt32();

        foreach (var response in new[]
        {
            await stranger.Client.Http.GetAsync($"{url}/expenses", Ct), await stranger.Client.Http.GetAsync($"{url}/expenses/export.csv", Ct),
            await stranger.Client.PostAsync($"{url}/expenses", Expense(1, stranger, [stranger])), await stranger.Client.PutAsync($"{url}/expenses/{expense}", Expense(1, stranger, [stranger], version: version)),
            await stranger.Client.DeleteAsync($"{url}/expenses/{expense}"), await stranger.Client.PutAsync($"{url}/budget", new { total = 1m, version = 0 }),
            await stranger.Client.PostAsync($"{url}/settlements", new { from = stranger.Id, to = owner.Id, amount = 1m, date = D(Today) }),
        })
        {
            await RefusedAsync(response, HttpStatusCode.NotFound, "trips.not_found");
        }

        await RefusedAsync(await viewer.Client.PostAsync($"{url}/expenses", Expense(1, viewer, [viewer])), HttpStatusCode.Forbidden, "expenses.view_only");
        await RefusedAsync(await viewer.Client.DeleteAsync($"{url}/expenses/{expense}"), HttpStatusCode.Forbidden, "expenses.view_only");
        await RefusedAsync(await viewer.Client.PutAsync($"{url}/budget", new { total = 1m, version = 0 }), HttpStatusCode.Forbidden, "expenses.view_only");
        await RefusedAsync(await other.Client.PutAsync($"{url}/expenses/{expense}", Expense(1, other, [other], version: version)), HttpStatusCode.Forbidden, "expenses.not_yours");
        await RefusedAsync(await other.Client.DeleteAsync($"{url}/expenses/{expense}"), HttpStatusCode.Forbidden, "expenses.not_yours");
        await RefusedAsync(await other.Client.PostAsync($"{url}/settlements", new { from = viewer.Id, to = editor.Id, amount = 50m, date = D(Today) }), HttpStatusCode.Forbidden, "expenses.not_your_payment");

        // Nobody outside the trip can be pulled into it, and an expense can't be reached through another trip.
        (await editor.Client.PostAsync($"{url}/expenses", Expense(1, editor, [editor, stranger]))).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await editor.Client.PostAsync($"{url}/expenses", Expense(1, stranger, [editor]))).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var elsewhere = await TripAsync(stranger);
        await RefusedAsync(await stranger.Client.PutAsync($"/api/v1/trips/{elsewhere}/expenses/{expense}", Expense(1, stranger, [stranger], version: version)), HttpStatusCode.NotFound, "expenses.not_found");
        (await stranger.Client.DeleteAsync($"/api/v1/trips/{elsewhere}/expenses/{expense}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await LedgerAsync(owner, trip)).GetProperty("expenses").GetArrayLength().Should().Be(1, "a delete through another trip changes nothing");

        // Someone who only views can still say that they paid back their own share.
        var payment = (await JsonAsync(await viewer.Client.PostAsync($"{url}/settlements", new { from = viewer.Id, to = editor.Id, amount = 50m, date = D(Today) }), HttpStatusCode.Created)).GetProperty("id").GetGuid();
        await RefusedAsync(await other.Client.DeleteAsync($"{url}/settlements/{payment}"), HttpStatusCode.Forbidden, "expenses.not_your_payment");
        (await editor.Client.DeleteAsync($"{url}/settlements/{payment}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await owner.Client.DeleteAsync($"{url}/expenses/{expense}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await LedgerAsync(viewer, trip)).GetProperty("balances").GetArrayLength().Should().Be(0);
    }

    [Fact]
    public async Task Foreign_amounts_use_the_rate_of_the_day_and_keep_it()
    {
        var asha = await PersonAsync("Asha Rao");
        var trip = await TripAsync(asha);
        await RatesAsync(Today.AddDays(-3), ("USD", 1.10m), ("INR", 99m), ("JPY", 160m));
        await RatesAsync(Today.AddDays(-1), ("USD", 1.25m), ("INR", 100m)); // No yen that day.

        var rate = await asha.Client.GetJsonAsync($"/api/v1/exchange-rates?from=USD&to=INR&on={D(Today)}");
        (rate.GetProperty("rate").GetDecimal(), rate.GetProperty("date").GetString()).Should().Be((80m, D(Today.AddDays(-1))));
        (await asha.Client.GetJsonAsync($"/api/v1/exchange-rates?from=USD&to=INR&on={D(Today.AddDays(-2))}")).GetProperty("rate").GetDecimal().Should().Be(90m);
        (await asha.Client.GetJsonAsync($"/api/v1/exchange-rates?from=JPY&to=INR&on={D(Today)}")).GetProperty("date").GetString().Should().Be(D(Today.AddDays(-3)), "both rates come from the same day");
        (await asha.Client.GetJsonAsync($"/api/v1/exchange-rates?from=EUR&to=INR&on={D(Today)}")).GetProperty("rate").GetDecimal().Should().Be(100m);
        (await asha.Client.GetJsonAsync($"/api/v1/exchange-rates?from=NPR&to=INR&on={D(Today)}")).GetProperty("rate").ValueKind.Should().Be(JsonValueKind.Null);

        var id = await AddAsync(asha, trip, Expense(12.34m, asha, [asha], "USD"));
        var saved = (await LedgerAsync(asha, trip)).GetProperty("expenses")[0];
        (saved.GetProperty("amountInBase").GetDecimal(), saved.GetProperty("rateSource").GetString()).Should().Be((987.2m, "Ecb"));

        // A newer rate does not move an expense that is edited for another reason.
        await RatesAsync(Today, ("USD", 1.00m), ("INR", 100m));
        (await asha.Client.PutAsync($"/api/v1/trips/{trip}/expenses/{id}", Expense(12.34m, asha, [asha], "USD", version: saved.GetProperty("version").GetUInt32(), description: "Museum"))).StatusCode.Should().Be(HttpStatusCode.NoContent);
        saved = (await LedgerAsync(asha, trip)).GetProperty("expenses")[0];
        (saved.GetProperty("amountInBase").GetDecimal(), saved.GetProperty("description").GetString()).Should().Be((987.2m, "Museum"));

        // A currency without a reference rate needs a typed one.
        (await asha.Client.PostAsync($"/api/v1/trips/{trip}/expenses", Expense(500, asha, [asha], "NPR"))).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        await AddAsync(asha, trip, Expense(500, asha, [asha], "NPR", rate: 0.625m));
        (await asha.Client.PostAsync($"/api/v1/trips/{trip}/expenses", Expense(10.5m, asha, [asha], "JPY"))).StatusCode.Should().Be(HttpStatusCode.BadRequest, "yen have no decimals");
        (await LedgerAsync(asha, trip)).GetProperty("spent").GetDecimal().Should().Be(987.2m + 312.5m);

        // The trip can change its currency; its books keep the one they were started in.
        var detail = await asha.Client.GetJsonAsync($"/api/v1/trips/{trip}");
        (await asha.Client.PutAsync($"/api/v1/trips/{trip}", new { title = "Goa", startDate = D(Today.AddDays(-2)), endDate = D(Today.AddDays(2)), timeZone = "UTC", currency = "EUR", status = "Planning", version = detail.GetProperty("version").GetUInt32() })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await LedgerAsync(asha, trip)).GetProperty("currency").GetString().Should().Be("INR");
    }

    [Fact]
    public async Task An_unused_ledger_follows_the_trips_currency()
    {
        var asha = await PersonAsync("Asha Rao");
        var trip = await TripAsync(asha);
        var id = await AddAsync(asha, trip, Expense(10, asha, [asha]));
        (await asha.Client.DeleteAsync($"/api/v1/trips/{trip}/expenses/{id}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        var detail = await asha.Client.GetJsonAsync($"/api/v1/trips/{trip}");
        await asha.Client.PutAsync($"/api/v1/trips/{trip}", new { title = "Kyoto", startDate = D(Today.AddDays(-2)), endDate = D(Today.AddDays(2)), timeZone = "UTC", currency = "JPY", status = "Planning", version = detail.GetProperty("version").GetUInt32() });
        await AddAsync(asha, trip, Expense(1000, asha, [asha], "JPY"));
        var ledger = await LedgerAsync(asha, trip);
        (ledger.GetProperty("currency").GetString(), ledger.GetProperty("digits").GetInt32(), ledger.GetProperty("spent").GetDecimal()).Should().Be(("JPY", 0, 1000m));
    }

    [Fact]
    public async Task Repeated_and_simultaneous_requests_never_double_or_lose_anything()
    {
        var asha = await PersonAsync("Asha Rao");
        var ravi = await PersonAsync("Ravi Menon");
        var trip = await TripAsync(asha);
        await JoinAsync(asha, trip, ravi);
        var url = $"/api/v1/trips/{trip}";

        // The same request sent five times at once, as after a lost connection.
        var key = Guid.NewGuid().ToString();
        async Task<HttpResponseMessage> Send(string path, object body)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(body) };
            request.Headers.Add("Idempotency-Key", key);
            return await asha.Client.Http.SendAsync(request, Ct);
        }

        var sent = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => Send($"{url}/expenses", Expense(100, asha, [asha, ravi]))));
        var ids = new List<Guid>();
        foreach (var response in sent)
        {
            ids.Add((await JsonAsync(response, HttpStatusCode.Created)).GetProperty("id").GetGuid());
        }

        ids.Distinct().Should().ContainSingle();
        var paid = await Task.WhenAll(Enumerable.Range(0, 3).Select(_ => Send($"{url}/settlements", new { from = asha.Id, to = ravi.Id, amount = 1m, date = D(Today) })));
        paid.Should().OnlyContain(r => r.StatusCode == HttpStatusCode.Created);
        var ledger = await LedgerAsync(asha, trip);
        (ledger.GetProperty("expenses").GetArrayLength(), ledger.GetProperty("settlements").GetArrayLength()).Should().Be((1, 1));

        // Different people adding at the same moment: everything arrives and the sums hold.
        await Task.WhenAll(Enumerable.Range(0, 12).Select(i => AddAsync(i % 2 == 0 ? asha : ravi, trip, Expense(10.01m, i % 2 == 0 ? asha : ravi, [asha, ravi]))));
        ledger = await LedgerAsync(ravi, trip);
        ledger.GetProperty("spent").GetDecimal().Should().Be(100 + (12 * 10.01m));
        (Balance(ledger, asha) + Balance(ledger, ravi)).Should().Be(0);

        // Two edits of the same version: one wins, the other is told.
        var row = ledger.GetProperty("expenses").EnumerateArray().Single(e => e.GetProperty("id").GetGuid() == ids[0]);
        var version = row.GetProperty("version").GetUInt32();
        var edits = await Task.WhenAll(Enumerable.Range(1, 2).Select(i => asha.Client.PutAsync($"{url}/expenses/{ids[0]}", Expense(100 + i, asha, [asha, ravi], version: version))));
        edits.Select(e => e.StatusCode).Should().BeEquivalentTo([HttpStatusCode.NoContent, HttpStatusCode.Conflict]);

        // A change to the split alone also moves the version on.
        version = (await LedgerAsync(asha, trip)).GetProperty("expenses").EnumerateArray().Single(e => e.GetProperty("id").GetGuid() == ids[0]).GetProperty("version").GetUInt32();
        var amount = (await LedgerAsync(asha, trip)).GetProperty("expenses").EnumerateArray().Single(e => e.GetProperty("id").GetGuid() == ids[0]).GetProperty("amount").GetDecimal();
        (await asha.Client.PutAsync($"{url}/expenses/{ids[0]}", Expense(amount, asha, [ravi], version: version))).StatusCode.Should().Be(HttpStatusCode.NoContent);
        await RefusedAsync(await asha.Client.PutAsync($"{url}/expenses/{ids[0]}", Expense(amount, asha, [asha], version: version)), HttpStatusCode.Conflict, "expenses.changed");
    }

    [Fact]
    public async Task The_database_itself_refuses_shares_that_do_not_add_up()
    {
        var asha = await PersonAsync("Asha Rao");
        var trip = await TripAsync(asha);
        var id = await AddAsync(asha, trip, Expense(100, asha, [asha]));
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ExpensesDbContext>();
        foreach (var sql in new FormattableString[]
        {
            $"UPDATE expenses.expense_shares SET amount_in_base = 99.99 WHERE expense_id = {id}",
            $"DELETE FROM expenses.expense_shares WHERE expense_id = {id}",
            $"UPDATE expenses.expenses SET amount_in_base = 101 WHERE id = {id}",
        })
        {
            (await FluentActions.Awaiting(() => db.Database.ExecuteSqlAsync(sql, Ct)).Should().ThrowAsync<PostgresException>()).Which.SqlState.Should().Be("23514");
        }
    }

    [Fact]
    public async Task Budgets_warn_once_at_each_level()
    {
        var (asha, ravi) = (await PersonAsync("Asha Rao"), await PersonAsync("Ravi Menon"));
        var trip = await TripAsync(asha);
        await JoinAsync(asha, trip, ravi);
        var url = $"/api/v1/trips/{trip}";
        async Task<int> Warnings() => (await ravi.Client.GetJsonAsync("/api/v1/notifications")).GetProperty("items").EnumerateArray().Count(n => n.GetProperty("kind").GetString() == "expenses.budget");
        async Task Read() => await ravi.Client.PostAsync("/api/v1/notifications/read", new { upTo = DateTimeOffset.UtcNow.AddMinutes(1) });

        (await asha.Client.PutAsync($"{url}/budget", new { total = 1000m, limits = new { food = 600m, stay = 500m }, version = 0 })).StatusCode.Should().Be(HttpStatusCode.BadRequest, "the limits are more than the budget");
        (await asha.Client.PutAsync($"{url}/budget", new { total = 1000m, limits = new { food = 600m }, version = 0 })).StatusCode.Should().Be(HttpStatusCode.NoContent);
        await RefusedAsync(await ravi.Client.PutAsync($"{url}/budget", new { total = 5m, version = 0 }), HttpStatusCode.Conflict, "expenses.changed");

        await AddAsync(asha, trip, Expense(799, asha, [asha]));
        (await Warnings()).Should().Be(0);
        var second = await AddAsync(asha, trip, Expense(1, asha, [asha]));
        (await Warnings()).Should().Be(1);
        await Read();
        await AddAsync(asha, trip, Expense(50, asha, [asha]));
        (await Warnings()).Should().Be(1, "80% was already said");
        await AddAsync(asha, trip, Expense(150, asha, [asha]));
        (await Warnings()).Should().Be(2);

        var budget = (await LedgerAsync(ravi, trip)).GetProperty("budget");
        (budget.GetProperty("total").GetDecimal(), budget.GetProperty("limits").GetProperty("food").GetDecimal(), budget.GetProperty("version").GetInt32()).Should().Be((1000m, 600m, 1));
        second.Should().NotBeEmpty();
    }

    [Fact]
    public async Task Someone_who_leaves_stays_in_the_books_but_cannot_be_added_again()
    {
        var (asha, ravi) = (await PersonAsync("Asha Rao"), await PersonAsync("Ravi Menon"));
        var trip = await TripAsync(asha);
        await JoinAsync(asha, trip, ravi);
        var url = $"/api/v1/trips/{trip}";
        var id = await AddAsync(asha, trip, Expense(100, asha, [asha, ravi]));
        (await ravi.Client.DeleteAsync($"{url}/members/{ravi.Id}")).StatusCode.Should().Be(HttpStatusCode.NoContent);

        (await ravi.Client.Http.GetAsync($"{url}/expenses", Ct)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        var ledger = await LedgerAsync(asha, trip);
        Balance(ledger, ravi).Should().Be(-50);
        var person = ledger.GetProperty("people").EnumerateArray().Single(p => p.GetProperty("id").GetGuid() == ravi.Id);
        (person.GetProperty("name").GetString(), person.GetProperty("isMember").GetBoolean()).Should().Be(("Ravi Menon", false));

        (await asha.Client.PostAsync($"{url}/expenses", Expense(10, asha, [asha, ravi]))).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var version = ledger.GetProperty("expenses")[0].GetProperty("version").GetUInt32();
        (await asha.Client.PutAsync($"{url}/expenses/{id}", Expense(120, asha, [asha, ravi], version: version))).StatusCode.Should().Be(HttpStatusCode.NoContent);
        await JsonAsync(await asha.Client.PostAsync($"{url}/settlements", new { from = ravi.Id, to = asha.Id, amount = 60m, date = D(Today) }), HttpStatusCode.Created);
        Balance(await LedgerAsync(asha, trip), ravi).Should().Be(0);
    }

    [Fact]
    public async Task Exports_hold_ones_own_part_and_a_deleted_account_leaves_only_a_nameless_share()
    {
        var (asha, ravi) = (await PersonAsync("Asha Rao"), await PersonAsync("Ravi Menon"));
        var trips = new[] { await TripAsync(asha), await TripAsync(asha) };
        foreach (var trip in trips)
        {
            await JoinAsync(asha, trip, ravi);
            await AddAsync(ravi, trip, Expense(100, ravi, [asha, ravi]));
            await AddAsync(asha, trip, Expense(7, asha, [asha], description: "Asha’s own"));
            await JsonAsync(await asha.Client.PostAsync($"/api/v1/trips/{trip}/settlements", new { from = asha.Id, to = ravi.Id, amount = 20m, date = D(Today) }), HttpStatusCode.Created);
        }

        var raviTrip = await TripAsync(ravi);
        await AddAsync(ravi, raviTrip, Expense(5, ravi, [ravi]));

        var export = await ravi.Client.Http.GetStringAsync("/api/v1/me/export", Ct);
        using (var json = JsonDocument.Parse(export))
        {
            var mine = json.RootElement.GetProperty("savedInOtherAreas").GetProperty("expenses");
            mine.GetProperty("expenses").GetArrayLength().Should().Be(3);
            mine.GetProperty("payments").EnumerateArray().Should().OnlyContain(p => p.GetProperty("direction").GetString() == "received");
        }

        export.Should().NotContain("Asha’s own").And.NotContain("Asha\\u2019s own").And.NotContain(asha.Id.ToString());

        var csv = await asha.Client.Http.GetAsync($"/api/v1/trips/{trips[0]}/expenses/export.csv", Ct);
        csv.Content.Headers.ContentType!.MediaType.Should().Be("text/csv");
        csv.Headers.CacheControl!.NoStore.Should().BeTrue();
        var lines = Encoding.UTF8.GetString(await csv.Content.ReadAsByteArrayAsync(Ct)).Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        lines.Should().HaveCount(4);
        lines[0].Should().Contain("Share: Asha Rao").And.Contain("Share: Ravi Menon");
        lines.Should().Contain(l => l.StartsWith("Payment,", StringComparison.Ordinal) && l.Contains("Asha Rao,Ravi Menon,20.00,INR", StringComparison.Ordinal));

        (await ravi.Client.PostAsync("/api/v1/me/delete", new { password = TestUsers.Password })).StatusCode.Should().Be(HttpStatusCode.NoContent);

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ExpensesDbContext>();
        (await db.Shares.AnyAsync(s => s.UserId == ravi.Id, Ct) || await db.Expenses.AnyAsync(e => e.PaidBy == ravi.Id || e.AddedBy == ravi.Id, Ct)
            || await db.Settlements.AnyAsync(s => s.FromUser == ravi.Id || s.ToUser == ravi.Id || s.RecordedBy == ravi.Id, Ct)).Should().BeFalse();
        (await db.Ledgers.AnyAsync(l => l.TripId == raviTrip, Ct)).Should().BeFalse("their own trip is gone with its books");

        var strangers = new HashSet<Guid>();
        foreach (var trip in trips)
        {
            var ledger = await LedgerAsync(asha, trip);
            Balance(ledger, asha).Should().Be(-30, "the books still balance for everyone else");
            var gone = ledger.GetProperty("people").EnumerateArray().Single(p => !p.GetProperty("isMember").GetBoolean());
            gone.GetProperty("name").GetString().Should().Be("Former member");
            strangers.Add(gone.GetProperty("id").GetGuid());
        }

        strangers.Should().HaveCount(2, "the same person can't be recognised across trips");
    }

    [Fact]
    public async Task Deleting_a_trip_deletes_its_books()
    {
        var asha = await PersonAsync("Asha Rao");
        var trip = await TripAsync(asha);
        var id = await AddAsync(asha, trip, Expense(10, asha, [asha]));
        (await asha.Client.DeleteAsync($"/api/v1/trips/{trip}")).StatusCode.Should().Be(HttpStatusCode.NoContent);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ExpensesDbContext>();
        (await db.Ledgers.AnyAsync(l => l.TripId == trip, Ct) || await db.Expenses.AnyAsync(e => e.Id == id, Ct) || await db.Shares.AnyAsync(s => s.ExpenseId == id, Ct)).Should().BeFalse();
    }

    private sealed class Feed(string body) : HttpMessageHandler
    {
        public List<string> Asked { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Asked.Add(request.RequestUri!.AbsoluteUri);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) });
        }
    }

    [Fact]
    public async Task Rates_are_stored_once_however_often_they_are_fetched()
    {
        // Far in the past, so that no other test sees these days.
        const string Xml = """<E xmlns="http://www.ecb.int/vocabulary/2002-08-01/eurofxref"><Cube><Cube time="2001-05-02"><Cube currency="USD" rate="0.89"/></Cube><Cube time="2001-05-03"><Cube currency="USD" rate="0.90"/></Cube></Cube></E>""";
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ExpensesDbContext>();
        using var feed = new Feed(Xml);
        using var http = new HttpClient(feed) { BaseAddress = EcbRates.Home };
        var rates = new EcbRates(http, db, scope.ServiceProvider.GetRequiredService<IClock>());
        (await rates.UpdateAsync(Ct)).Should().Be(2);
        (await rates.UpdateAsync(Ct)).Should().Be(0);
        feed.Asked.Should().OnlyContain(u => u.StartsWith("https://www.ecb.europa.eu/stats/eurofxref/eurofxref-", StringComparison.Ordinal) && !u.Contains('?'));
        (await db.Rates.CountAsync(r => r.RateDate < new DateOnly(2002, 1, 1), Ct)).Should().Be(2);
    }
}
