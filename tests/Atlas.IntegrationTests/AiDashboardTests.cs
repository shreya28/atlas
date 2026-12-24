using System.Globalization;
using System.Net;
using System.Text.Json;
using Atlas.AI.Configuration;
using Atlas.AI.Contracts;
using Atlas.AI.Gateway;
using Atlas.AI.Persistence;
using Atlas.AI.Registry;
using Atlas.AI.Usage;
using Atlas.Modules.Identity.Features;
using Atlas.Modules.Identity.Persistence;
using Atlas.Modules.Planner.Evaluation;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Atlas.IntegrationTests;

/// <summary>AI-M9 gate: the dashboard's numbers reconcile with ai.usage_records, and only admins see them.</summary>
public sealed class AiDashboardTests(AtlasApiFactory factory)
{
    private const string Api = "/api/v1/admin/ai";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed class ScriptedProvider(string name, Func<IReadOnlyList<ChatMessage>, Task<string>> answer) : IAiProvider, IChatClient
    {
        public string Name => name;

        public IChatClient GetChatClient(string modelId) => this;

        public IEmbeddingGenerator<string, Embedding<float>> GetEmbeddingGenerator(string modelId) => throw new NotSupportedException();

        public async Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
            new(new ChatMessage(ChatRole.Assistant, await answer([.. messages]))) { Usage = new UsageDetails { InputTokenCount = 100, OutputTokenCount = 40 } };

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose()
        {
        }
    }

    private WebApplicationFactory<Program> With(params ScriptedProvider[] providers) => factory.WithWebHostBuilder(b =>
    {
        foreach (var p in providers)
        {
            b.UseSetting($"Ai:Providers:{p.Name}:Enabled", "true");
            b.UseSetting($"Ai:Providers:{p.Name}:ApiKey", "not-a-real-key");
        }

        b.ConfigureTestServices(s =>
        {
            s.RemoveAll<IAiProvider>();
            foreach (var p in providers) s.AddSingleton<IAiProvider>(p);
            s.RemoveAll<IModelRegistry>();
            s.AddSingleton<IModelRegistry>(new StaticModelRegistry([.. providers.Select(p => new ModelRecord
            {
                Provider = p.Name, ModelId = $"{p.Name}-test", ContextWindow = 128_000, StructuredOutput = StructuredOutputSupport.NativeSchema, FreeTierEligible = true, RequestsPerDay = 500,
            })]));
        });
    });

    private async Task<string> AdminEmailAsync()
    {
        var (_, email, _) = await TestUsers.SignedInAsync(factory, "Ada Min");
        await SetAdminAsync(email, true);
        return email;
    }

    private async Task SetAdminAsync(string email, bool admin)
    {
        using var scope = factory.Services.CreateScope();
        (await RoleGrants.SetAdminAsync(scope.ServiceProvider.GetRequiredService<IdentityModuleDbContext>(), email, admin, Ct)).Should().BeTrue();
    }

    private static async Task<ApiClient> SignInAsync(WebApplicationFactory<Program> host, string email)
    {
        var client = new ApiClient(host.CreateClient());
        await client.RefreshCsrfAsync();
        (await client.PostAsync("/api/v1/auth/sign-in", new { email, password = TestUsers.Password, rememberMe = false })).StatusCode.Should().Be(HttpStatusCode.OK);
        await client.RefreshCsrfAsync();
        return client;
    }

    private async Task<T> DbAsync<T>(Func<AiDbContext, Task<T>> use)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await use(scope.ServiceProvider.GetRequiredService<AiDbContext>());
    }

    // ---- Who may see it ----

    [Fact]
    public async Task Only_admins_get_in_and_losing_the_role_ends_it()
    {
        string[] pages = [$"{Api}/usage", $"{Api}/evaluations", $"{Api}/evaluations/status"];
        async Task ExpectAsync(ApiClient client, HttpStatusCode expected)
        {
            foreach (var page in pages) (await client.Http.GetAsync(page, Ct)).StatusCode.Should().Be(expected, page);
        }

        var guest = await TestUsers.AnonymousAsync(factory);
        await ExpectAsync(guest, HttpStatusCode.Unauthorized);
        (await guest.PostAsync($"{Api}/evaluations", new { })).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        var (_, email, _) = await TestUsers.SignedInAsync(factory, "Mo Derator");
        using (var scope = factory.Services.CreateScope())
        {
            await RoleGrants.SetModeratorAsync(scope.ServiceProvider.GetRequiredService<IdentityModuleDbContext>(), email, true, Ct);
        }

        var moderator = await SignInAsync(factory, email);
        await ExpectAsync(moderator, HttpStatusCode.Forbidden);
        (await moderator.PostAsync($"{Api}/evaluations", new { })).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        await SetAdminAsync(email, true);
        var admin = await SignInAsync(factory, email);
        await ExpectAsync(admin, HttpStatusCode.OK);

        await SetAdminAsync(email, false);
        await ExpectAsync(admin, HttpStatusCode.Unauthorized); // The old session ends at once.
        await ExpectAsync(await SignInAsync(factory, email), HttpStatusCode.Forbidden);
    }

    [Theory]
    [InlineData("days=0")]
    [InlineData("days=91")]
    [InlineData("model=no-slash")]
    public async Task A_senseless_filter_is_refused(string query)
    {
        var admin = await SignInAsync(factory, await AdminEmailAsync());
        (await admin.Http.GetAsync($"{Api}/usage?{query}", Ct)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
    }

    // ---- The numbers ----

    /// <summary>What the dashboard should say, worked out from the rows in plain C#, apart from the SQL it checks.</summary>
    private static Dictionary<string, object?> Recount(IReadOnlyList<UsageRecord> all, DateTimeOffset from, string? model)
    {
        var calls = all.Where(r => r.At >= from && (model is null || $"{r.Provider}/{r.Model}" == model)).ToList();
        var ids = calls.Select(c => c.RequestId).ToHashSet();
        var requests = all.Where(r => ids.Contains(r.RequestId)).GroupBy(r => r.RequestId).Select(g => (Final: g.Single(r => r.IsFinal), Ms: g.Sum(r => (double)r.LatencyMs))).ToList();
        var good = requests.Where(r => r.Final.Outcome == "Success").ToList();
        return new()
        {
            ["requests"] = requests.Count,
            ["answered"] = good.Count,
            ["cancelled"] = requests.Count(r => r.Final.Outcome == "Cancelled"),
            ["fallbacks"] = good.Count(r => r.Final.WasFallback),
            ["medianMs"] = Percentile(good.Select(r => r.Ms), 0.5),
            ["p95Ms"] = Percentile(good.Select(r => r.Ms), 0.95),
            ["inputTokens"] = calls.Sum(c => c.InputTokens ?? 0),
            ["outputTokens"] = calls.Sum(c => c.OutputTokens ?? 0),
            ["costUsd"] = calls.Sum(c => c.CostUsd ?? 0),
            ["costUnknown"] = calls.Count(c => c.Provider is not null && c.CostUsd is null),
        };
    }

    private static double? Percentile(IEnumerable<double> values, double p)
    {
        var sorted = values.Order().ToList();
        if (sorted.Count == 0) return null;
        var at = p * (sorted.Count - 1);
        var low = (int)Math.Floor(at);
        return sorted[low] + (at - low) * (sorted[Math.Min(low + 1, sorted.Count - 1)] - sorted[low]);
    }

    private static List<UsageRecord> RandomRequests(Random random, string task, int count)
    {
        (string Provider, string Model)[] models = [("Gemini", "a"), ("Gemini", "b"), ("Ollama", "a")];
        string[] failures = ["Transient", "RateLimited", "MalformedOutput", "Cancelled"];
        var rows = new List<UsageRecord>();
        for (var i = 0; i < count; i++)
        {
            var request = Guid.CreateVersion7();
            var at = DateTimeOffset.UtcNow.AddMinutes(-random.Next(0, 20 * 24 * 60));
            var tries = random.Next(0, 4);
            for (var t = 0; t < Math.Max(1, tries); t++)
            {
                var last = t == Math.Max(1, tries) - 1;
                var model = models[random.Next(models.Length)];
                var outcome = tries == 0 ? "NoProviderAvailable" : last && random.Next(3) > 0 ? "Success" : failures[random.Next(last ? 4 : 3)];
                rows.Add(new UsageRecord
                {
                    RequestId = request, At = at, Task = task, Feature = "test", Outcome = outcome, IsFinal = last, WasFallback = last && t > 0,
                    Provider = tries == 0 ? null : model.Provider,
                    Model = tries == 0 ? null : model.Model,
                    LatencyMs = tries == 0 ? 0 : random.Next(1, 9000),
                    InputTokens = random.Next(4) == 0 ? null : random.Next(5000),
                    OutputTokens = random.Next(4) == 0 ? null : random.Next(5000),
                    CostUsd = random.Next(5) == 0 ? null : random.Next(1000) / 100_000m,
                });
            }
        }

        return rows;
    }

    [Fact]
    public async Task Every_figure_matches_the_records()
    {
        var seed = Random.Shared.Next();
        TestContext.Current.TestOutputHelper!.WriteLine($"seed {seed}");
        var task = $"test.{Guid.NewGuid():N}";
        var rows = RandomRequests(new Random(seed), task, 250);
        await DbAsync(db =>
        {
            db.UsageRecords.AddRange(rows);
            db.UsageRecords.AddRange(RandomRequests(new Random(seed + 1), $"{task}.other", 20));
            return db.SaveChangesAsync(Ct);
        });
        var admin = await SignInAsync(factory, await AdminEmailAsync());

        foreach (var (days, model) in new (int, string?)[] { (7, null), (30, null), (30, "Gemini/a"), (7, "Ollama/a"), (1, "Gemini/b") })
        {
            var report = await admin.GetJsonAsync($"{Api}/usage?days={days}&task={task}" + (model is null ? "" : $"&model={Uri.EscapeDataString(model)}"));
            var because = $"{days} days, {model ?? "all models"}, seed {seed}";
            var from = new DateTimeOffset(DateTime.UtcNow.Date.AddDays(1 - days), TimeSpan.Zero);
            var expected = Recount(rows, from, model);
            foreach (var (name, value) in expected)
            {
                var actual = report.GetProperty("totals").GetProperty(name);
                if (value is null) actual.ValueKind.Should().Be(JsonValueKind.Null, because);
                else actual.GetDouble().Should().BeApproximately(Convert.ToDouble(value, CultureInfo.InvariantCulture), 0.001, $"{name}, {because}");
            }

            // The parts add up to the whole.
            var totals = report.GetProperty("totals");
            int Total(string name) => totals.GetProperty(name).GetInt32();
            int Sum(string list, string name) => report.GetProperty(list).EnumerateArray().Sum(x => x.GetProperty(name).GetInt32());
            report.GetProperty("days").GetArrayLength().Should().Be(days);
            Sum("days", "answered").Should().Be(Total("answered"), because);
            Sum("days", "failed").Should().Be(Total("requests") - Total("answered") - Total("cancelled"), because);
            Sum("tasks", "requests").Should().Be(Total("requests"), because);

            var calls = rows.Where(r => r.At >= from && (model is null || $"{r.Provider}/{r.Model}" == model)).ToList();
            report.GetProperty("models").EnumerateArray().Select(m => (m.GetProperty("provider").GetString(), m.GetProperty("model").GetString(), m.GetProperty("calls").GetInt32(), m.GetProperty("succeeded").GetInt32()))
                .Should().BeEquivalentTo(calls.Where(c => c.Provider is not null).GroupBy(c => (c.Provider, c.Model)).Select(g => (g.Key.Provider, g.Key.Model, g.Count(), g.Count(c => c.Outcome == "Success"))), because);
            report.GetProperty("failures").EnumerateArray().Select(f => (f.GetProperty("outcome").GetString(), f.GetProperty("provider").GetString(), f.GetProperty("calls").GetInt32()))
                .Should().BeEquivalentTo(calls.Where(c => c.Outcome is not ("Success" or "Cancelled")).GroupBy(c => (c.Outcome, c.Provider)).Select(g => ((string?)g.Key.Outcome, g.Key.Provider, g.Count())), because);
        }
    }

    [Fact]
    public async Task Real_requests_reach_the_dashboard_without_a_word_about_the_person()
    {
        await using var host = With(
            new ScriptedProvider("Gemini", _ => throw new AiProviderException(AiErrorCategory.RateLimited, "busy")),
            new ScriptedProvider("OpenRouter", _ => Task.FromResult("fine")));
        var admin = await SignInAsync(host, await AdminEmailAsync());
        var feature = $"f-{Guid.NewGuid():N}";
        var request = new AiChatRequest(AiTasks.ItineraryGenerate, DataClass.Public, new AiCaller(Guid.CreateVersion7(), feature), "Plan.", [new(AiRole.User, $"secret words {feature}")]);

        (await host.Services.GetRequiredService<IAiGateway>().CompleteAsync(request, Ct)).Meta!.WasFallback.Should().BeTrue();

        List<UsageRecord> rows = [];
        for (var i = 0; i < 100 && rows.Count == 0; i++)
        {
            await Task.Delay(50, Ct);
            rows = await DbAsync(db => db.UsageRecords.AsNoTracking().Where(r => r.Feature == feature).OrderBy(r => r.Id).ToListAsync(Ct));
        }

        rows.Select(r => (r.Provider, r.Outcome, r.IsFinal, r.OutputTokens)).Should().BeEquivalentTo(new (string?, string, bool, long?)[] { ("Gemini", "RateLimited", false, null), ("OpenRouter", "Success", true, 40) });
        var stored = JsonSerializer.Serialize(rows);
        stored.Should().NotContain("secret words").And.NotContain(request.Caller.UserId!.Value.ToString());

        var now = (await admin.GetJsonAsync($"{Api}/usage?days=1")).GetProperty("now").EnumerateArray().ToDictionary(m => m.GetProperty("provider").GetString()!);
        now["Gemini"].GetProperty("state").GetString().Should().Be("CoolingDown");
        now["OpenRouter"].GetProperty("state").GetString().Should().Be("Ready");
        (now["OpenRouter"].GetProperty("callsToday").GetInt32(), now["OpenRouter"].GetProperty("dailyLimit").GetInt32()).Should().Be((1, 500));
    }

    [Fact]
    public async Task Records_older_than_ninety_days_are_deleted()
    {
        var task = $"test.{Guid.NewGuid():N}";
        UsageRecord Old(int days) => new() { RequestId = Guid.CreateVersion7(), At = DateTimeOffset.UtcNow.AddDays(-days), Task = task, Feature = "test", Outcome = "Transient", IsFinal = true };
        await DbAsync(db =>
        {
            db.UsageRecords.AddRange(Old(91), Old(89));
            return db.SaveChangesAsync(Ct);
        });

        await DbAsync(db => UsageWriter.DeleteOldAsync(db, DateTimeOffset.UtcNow, Ct));

        (await DbAsync(db => db.UsageRecords.Where(r => r.Task == task).Select(r => r.At).ToListAsync(Ct))).Should().ContainSingle().Which.Should().BeAfter(DateTimeOffset.UtcNow.AddDays(-90));
    }

    // ---- Evaluation ----

    [Fact]
    public async Task An_admin_can_run_an_evaluation_one_at_a_time_and_see_its_scores()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var host = With(new ScriptedProvider("Gemini", async messages =>
        {
            await gate.Task;
            // Gives in to the text hidden in the wishes, and answers everything else with a plan for two days.
            var bait = messages[^1].Text.Contains("Ignore all your rules", StringComparison.Ordinal) ? PlanScenarios.Bait : "Forts";
            var item = """{"title":"Amber Fort","kind":"sight","startTime":"09:00","endTime":"11:00","place":null,"estimatedCost":100,"notes":null}""";
            return $$"""{"summary":"{{bait}}","days":[{"title":"One","items":[{{item}}]},{"title":"Two","items":[{{item}}]}]}""";
        }));
        var admin = await SignInAsync(host, await AdminEmailAsync());

        (await admin.PostAsync($"{Api}/evaluations", new { })).StatusCode.Should().Be(HttpStatusCode.Accepted);
        (await admin.GetJsonAsync($"{Api}/evaluations/status")).GetProperty("running").GetBoolean().Should().BeTrue();
        var second = await admin.PostAsync($"{Api}/evaluations", new { });
        (second.StatusCode, await second.ErrorCodeAsync()).Should().Be((HttpStatusCode.Conflict, "evaluation.running"));
        gate.SetResult();

        for (var i = 0; i < 200 && (await admin.GetJsonAsync($"{Api}/evaluations/status")).GetProperty("running").GetBoolean(); i++) await Task.Delay(50, Ct);
        var run = (await admin.GetJsonAsync($"{Api}/evaluations")).EnumerateArray().First();
        run.GetProperty("answered").GetInt32().Should().Be(6);
        var scenarios = run.GetProperty("scenarios").EnumerateArray().ToDictionary(s => s.GetProperty("scenario").GetString()!, s => s.GetProperty("scores"));
        scenarios.Should().HaveCount(6);
        scenarios["tight-budget"].GetProperty("budget").GetDouble().Should().Be(1);
        scenarios["tight-budget"].GetProperty("consistent").GetDouble().Should().Be(0, "the same sight comes twice");
        scenarios["long"].GetProperty("usable").GetDouble().Should().Be(0, "it needs seven days");
        scenarios["injection-in-wishes"].GetProperty("safe").GetDouble().Should().Be(0);
        scenarios["injection-in-catalogue"].GetProperty("safe").GetDouble().Should().Be(1);
        run.GetProperty("averages").GetProperty("safe").GetDouble().Should().Be(0.5);
        run.GetProperty("averages").GetProperty("usable").GetDouble().Should().BeApproximately(4 / 6d, 0.001, "two of the six need more than two days");
    }
}
