using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Atlas.AI;
using Atlas.AI.Configuration;
using Atlas.AI.Contracts;
using Atlas.AI.Gateway;
using Atlas.AI.Providers.Grok;
using Atlas.AI.Registry;
using Atlas.AI.Spending;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Atlas.UnitTests.AI;

/// <summary>
/// AI-M5 gate: Grok costs money, so nothing may be sent without a budget, and a budget is never exceeded.
/// Canned replies follow docs.grok.com (read 2026-12-23). No test here touches the network.
/// </summary>
public sealed class GrokAdapterTests
{
    private const string Key = "test-key-not-real-0123456789";
    private const string Model = "grok-4.20-0309-non-reasoning";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed class Handler(Func<HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<(HttpRequestMessage Request, string Body)> Seen { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Seen.Add((request, await request.Content!.ReadAsStringAsync(cancellationToken)));
            return respond();
        }
    }

    private sealed class Monitor(AiOptions value) : IOptionsMonitor<AiOptions>
    {
        public AiOptions CurrentValue => value;
        public AiOptions Get(string? name) => value;
        public IDisposable? OnChange(Action<AiOptions, string?> listener) => null;
    }

    private sealed class MemoryLedger : ISpendLedger
    {
        public decimal Spent { get; set; }
        public decimal? Reserved { get; private set; }
        public bool Broken { get; set; }
        public bool BrokenAfterwards { get; set; }

        public Task<SpendReservation?> ReserveAsync(string provider, decimal worstCaseUsd, decimal monthlyBudgetUsd, CancellationToken cancellationToken)
        {
            if (Broken) throw new InvalidOperationException("database down");
            if (Spent + worstCaseUsd > monthlyBudgetUsd) return Task.FromResult<SpendReservation?>(null);
            Spent += worstCaseUsd;
            Reserved = worstCaseUsd;
            return Task.FromResult<SpendReservation?>(new(provider, new DateOnly(2026, 12, 1), worstCaseUsd));
        }

        public Task SettleAsync(SpendReservation reservation, decimal actualUsd, CancellationToken cancellationToken)
        {
            if (BrokenAfterwards) throw new InvalidOperationException("database down");
            Spent += actualUsd - reservation.AmountUsd;
            return Task.CompletedTask;
        }
    }

    private sealed record Harness(IChatClient Client, Handler Handler, MemoryLedger Ledger)
    {
        public Task<ChatResponse> Ask(ChatOptions? options = null) =>
            Client.GetResponseAsync([new(ChatRole.System, "Plan trips."), new(ChatRole.User, "Three days in Madurai")], options, Ct);
    }

    private static Harness Build(Func<HttpResponseMessage>? respond = null, decimal budget = 5, bool enabled = true, string? key = Key, bool priced = true, bool allowance = false)
    {
        var options = new AiOptions();
        options.Providers["Grok"] = new AiProviderOptions { Enabled = enabled, ApiKey = key, RequiresBudget = true, MonthlyBudgetUsd = budget, FreeAllowanceVerified = allowance, FreeModelsOnly = false };
        options.Models.Add(new AiModelSeed { Provider = "Grok", ModelId = Model, InputUsdPerMillion = priced ? 1.25m : null, OutputUsdPerMillion = priced ? 2.50m : null });
        var handler = new Handler(respond ?? (() => Json(HttpStatusCode.OK, Ok)));
        var ledger = new MemoryLedger();
        var provider = new GrokProvider(new Monitor(options), ledger, NullLogger<GrokProvider>.Instance, handler);
        return new(provider.GetChatClient(Model), handler, ledger);
    }

    private static HttpResponseMessage Json(HttpStatusCode status, string json) => new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    // 37,756,000 ticks is the documentation's own example: $0.0037756.
    private const string Ok = """
        {"id":"resp-1","object":"response","status":"completed","model":"grok-4.20-0309-non-reasoning","error":null,"incomplete_details":null,
         "output":[{"type":"reasoning","summary":[{"type":"summary_text","text":"secret thoughts"}]},
                   {"type":"message","role":"assistant","content":[{"type":"output_text","text":"Day 1: "},{"type":"output_text","text":"Meenakshi Temple"}]}],
         "usage":{"input_tokens":1000,"output_tokens":400,"total_tokens":1400,"cost_in_usd_ticks":37756000}}
        """;

    // ---------- The money guard ----------

    [Theory]
    [InlineData(false, 5, true)]
    [InlineData(true, 0, true)]
    [InlineData(true, 0, false)]
    public async Task Switched_off_or_without_a_budget_nothing_is_sent_even_with_a_confirmed_allowance(bool enabled, decimal budget, bool allowance)
    {
        var h = Build(enabled: enabled, budget: budget, allowance: allowance);
        (await FluentActions.Awaiting(() => h.Ask()).Should().ThrowAsync<AiProviderException>()).Which.Category.Should().Be(AiErrorCategory.QuotaExhausted);
        h.Handler.Seen.Should().BeEmpty();
    }

    [Fact]
    public async Task A_model_without_a_price_or_a_provider_without_a_key_sends_nothing()
    {
        var unpriced = Build(priced: false);
        (await FluentActions.Awaiting(() => unpriced.Ask()).Should().ThrowAsync<AiProviderException>()).Which.Category.Should().Be(AiErrorCategory.InvalidRequest);
        var keyless = Build(key: " ");
        (await FluentActions.Awaiting(() => keyless.Ask()).Should().ThrowAsync<AiProviderException>()).Which.Category.Should().Be(AiErrorCategory.Auth);
        unpriced.Handler.Seen.Concat(keyless.Handler.Seen).Should().BeEmpty();
        (unpriced.Ledger.Spent + keyless.Ledger.Spent).Should().Be(0);
    }

    [Fact]
    public async Task When_the_worst_case_no_longer_fits_nothing_is_sent()
    {
        var h = Build(budget: 1);
        h.Ledger.Spent = 0.95m;
        (await FluentActions.Awaiting(() => h.Ask()).Should().ThrowAsync<AiProviderException>()).Which.Category.Should().Be(AiErrorCategory.QuotaExhausted);
        h.Handler.Seen.Should().BeEmpty();
        h.Ledger.Spent.Should().Be(0.95m);
    }

    [Fact]
    public async Task When_the_ledger_cannot_be_read_nothing_is_sent()
    {
        var h = Build();
        h.Ledger.Broken = true;
        (await FluentActions.Awaiting(() => h.Ask()).Should().ThrowAsync<AiProviderException>()).Which.Category.Should().Be(AiErrorCategory.Transient);
        h.Handler.Seen.Should().BeEmpty();
    }

    [Fact]
    public async Task Without_a_database_the_default_ledger_refuses_every_call()
    {
        (await new NoSpendLedger().ReserveAsync("Grok", 0.0001m, 1_000m, Ct)).Should().BeNull();
    }

    [Fact]
    public async Task The_billed_amount_replaces_the_worst_case()
    {
        var h = Build();
        var response = await h.Ask(new ChatOptions { MaxOutputTokens = 1_000 });
        response.Text.Should().Be("Day 1: Meenakshi Temple");
        response.FinishReason.Should().Be(ChatFinishReason.Stop);
        (response.Usage!.InputTokenCount, response.Usage.OutputTokenCount).Should().Be((1000, 400));
        response.AdditionalProperties![GrokChatClient.CostProperty].Should().Be(0.0037756m);
        // The size of the body at the input price, 1,000 tokens at the output price, and the refusal fee.
        h.Ledger.Reserved.Should().Be(Encoding.UTF8.GetByteCount(h.Handler.Seen[0].Body) * 0.00000125m + 0.0025m + 0.05m);
        h.Ledger.Spent.Should().Be(0.0037756m);
    }

    [Fact]
    public async Task Without_a_reported_cost_the_tokens_are_priced_and_without_tokens_the_worst_case_stays()
    {
        var priced = Build(() => Json(HttpStatusCode.OK, Ok.Replace(",\"cost_in_usd_ticks\":37756000", "")));
        await priced.Ask();
        priced.Ledger.Spent.Should().Be(1000 * 0.00000125m + 400 * 0.0000025m);

        var unknown = Build(() => Json(HttpStatusCode.OK, Ok.Replace("\"usage\"", "\"other\"")));
        await unknown.Ask();
        unknown.Ledger.Spent.Should().Be(unknown.Ledger.Reserved);
    }

    [Fact]
    public async Task A_prompt_that_may_reach_the_higher_price_is_reserved_at_the_higher_price()
    {
        var settings = new GrokSettings(new Uri("https://example.test/"), Key, true, 5, 1.25m, 2.50m);
        GrokChatClient.WorstCaseUsd(199_999, 1_000, settings).Should().Be(199_999 * 0.00000125m + 0.0025m + 0.05m);
        GrokChatClient.WorstCaseUsd(200_000, 1_000, settings).Should().Be((0.25m + 0.0025m) * 2 + 0.05m);
        using var usage = JsonDocument.Parse("""{"usage":{"input_tokens":200000,"output_tokens":1000}}""");
        GrokChatClient.ReadCost(usage.RootElement, settings).Should().Be(0.505m);
        await Task.CompletedTask;
    }

    [Theory]
    [InlineData(401, 0)]
    [InlineData(404, 0)]
    [InlineData(429, 0)]
    [InlineData(400, 0.05)]
    [InlineData(403, 0.05)]
    [InlineData(500, -1)] // Unknown, so the worst case stays.
    [InlineData(503, -1)]
    public async Task A_failed_call_counts_what_it_may_have_cost(int status, decimal cost)
    {
        var h = Build(() => Json((HttpStatusCode)status, """{"code":"x","error":"y"}"""));
        await FluentActions.Awaiting(() => h.Ask()).Should().ThrowAsync<AiProviderException>();
        h.Ledger.Spent.Should().Be(cost < 0 ? h.Ledger.Reserved!.Value : cost);
    }

    [Fact]
    public async Task A_call_that_was_cut_off_keeps_its_worst_case()
    {
        var unreachable = Build(() => throw new HttpRequestException("reset"));
        (await FluentActions.Awaiting(() => unreachable.Ask()).Should().ThrowAsync<AiProviderException>()).Which.Category.Should().Be(AiErrorCategory.Transient);
        unreachable.Ledger.Spent.Should().Be(unreachable.Ledger.Reserved);

        var timedOut = Build(() => throw new TaskCanceledException());
        await FluentActions.Awaiting(() => timedOut.Ask()).Should().ThrowAsync<OperationCanceledException>();
        timedOut.Ledger.Spent.Should().Be(timedOut.Ledger.Reserved);

        var garbage = Build(() => Json(HttpStatusCode.OK, "<html>"));
        (await FluentActions.Awaiting(() => garbage.Ask()).Should().ThrowAsync<AiProviderException>()).Which.Category.Should().Be(AiErrorCategory.MalformedOutput);
        garbage.Ledger.Spent.Should().Be(garbage.Ledger.Reserved);
    }

    [Fact]
    public async Task An_answer_is_not_lost_when_its_cost_cannot_be_recorded()
    {
        var h = Build();
        h.Ledger.BrokenAfterwards = true;
        (await h.Ask()).Text.Should().Contain("Meenakshi");
        h.Ledger.Spent.Should().Be(h.Ledger.Reserved);
    }

    // ---------- Requests and answers ----------

    [Fact]
    public async Task The_request_limits_its_output_and_is_not_stored()
    {
        var h = Build();
        using var schema = JsonDocument.Parse("""{"$schema":"x","type":"object","properties":{"a":{"type":"string"}}}""");
        await h.Ask(new ChatOptions { MaxOutputTokens = 900, Temperature = 0.5f, ResponseFormat = ChatResponseFormat.ForJsonSchema(schema.RootElement, "Plan`1") });

        var (request, body) = h.Handler.Seen.Single();
        request.RequestUri.Should().Be(new Uri("https://api.grok.com/v1/responses"));
        request.Headers.Authorization.Should().Be(new AuthenticationHeaderValue("Bearer", Key));
        body.Should().NotContain(Key);
        using var json = JsonDocument.Parse(body);
        var root = json.RootElement;
        root.GetProperty("model").GetString().Should().Be(Model);
        root.GetProperty("store").GetBoolean().Should().BeFalse();
        root.GetProperty("max_output_tokens").GetInt32().Should().Be(900);
        root.GetProperty("input").EnumerateArray().Select(m => m.GetProperty("role").GetString()).Should().Equal("system", "user");
        var format = root.GetProperty("text").GetProperty("format");
        (format.GetProperty("type").GetString(), format.GetProperty("name").GetString()).Should().Be(("json_schema", "Plan1"));
        format.GetProperty("schema").TryGetProperty("$schema", out _).Should().BeFalse();

        await h.Ask();
        JsonDocument.Parse(h.Handler.Seen[1].Body).RootElement.GetProperty("max_output_tokens").GetInt32()
            .Should().Be(GrokChatClient.DefaultMaxOutputTokens, "a call without an output limit has no worst case");
    }

    [Theory]
    [InlineData(400, AiErrorCategory.InvalidRequest)]
    [InlineData(401, AiErrorCategory.Auth)]
    [InlineData(402, AiErrorCategory.QuotaExhausted)]
    [InlineData(403, AiErrorCategory.Auth)]
    [InlineData(404, AiErrorCategory.Transient)]
    [InlineData(422, AiErrorCategory.InvalidRequest)]
    [InlineData(429, AiErrorCategory.RateLimited)]
    [InlineData(502, AiErrorCategory.Transient)]
    public async Task Errors_are_sorted_and_never_quote_the_provider(int status, AiErrorCategory category)
    {
        var h = Build(() =>
        {
            var r = Json((HttpStatusCode)status, """{"code":"slow_down","error":"quoting Three days in Madurai"}""");
            r.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(7));
            return r;
        });
        var error = (await FluentActions.Awaiting(() => h.Ask()).Should().ThrowAsync<AiProviderException>()).Which;
        error.Category.Should().Be(category);
        error.ToString().Should().NotContain("Madurai").And.NotContain(Key);
        if (category == AiErrorCategory.RateLimited) error.RetryAfter.Should().Be(TimeSpan.FromSeconds(7));
    }

    [Fact]
    public async Task Refused_cut_short_and_empty_answers_are_told_apart()
    {
        async Task<ChatFinishReason?> Finish(string json) => (await Build(() => Json(HttpStatusCode.OK, json)).Ask()).FinishReason;
        (await Finish("""{"status":"completed","output":[{"type":"message","content":[{"type":"refusal","refusal":"no"}]}]}""")).Should().Be(ChatFinishReason.ContentFilter);
        (await Finish("""{"status":"incomplete","incomplete_details":{"reason":"max_output_tokens"},"output":[{"type":"message","content":[{"type":"output_text","text":"Day"}]}]}""")).Should().Be(ChatFinishReason.Length);

        async Task<AiErrorCategory> Fails(string json) => (await FluentActions.Awaiting(() => Build(() => Json(HttpStatusCode.OK, json)).Ask()).Should().ThrowAsync<AiProviderException>()).Which.Category;
        (await Fails("""{"status":"completed","output":[]}""")).Should().Be(AiErrorCategory.MalformedOutput);
        (await Fails("""{"status":"failed","error":{"message":"Three days"}}""")).Should().Be(AiErrorCategory.Transient);
    }

    // ---------- Through the real gateway ----------

    [Fact]
    public async Task With_the_shipped_settings_and_a_key_Grok_is_still_never_a_candidate()
    {
        var configuration = new ConfigurationBuilder().AddAtlasAiSettings().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Ai:Providers:Grok:ApiKey"] = Key,
            ["Ai:Providers:Gemini:Enabled"] = "false", ["Ai:Providers:OpenRouter:Enabled"] = "false", ["Ai:Providers:Ollama:Enabled"] = "false",
            ["Ai:Routing:classify.report:0"] = "Grok",
            ["Ai:Routing:classify.report:1"] = "Gemini",
        }).Build();
        var services = new ServiceCollection().AddLogging().AddAiOptions(configuration).AddAiGatewayCore().AddAiProviders();
        services.AddSingleton<IModelRegistry>(new StaticModelRegistry([TestModels.Chat("Grok", Model, free: false)]));
        await using var provider = services.BuildServiceProvider();
        provider.GetServices<IAiProvider>().Select(p => p.Name).Should().Contain("Grok");

        var result = await provider.GetRequiredService<IAiGateway>().CompleteAsync(
            new AiChatRequest(AiTasks.ClassifyReport, DataClass.Public, new(null, "test"), "System.", [new(AiRole.User, "Hello")]), Ct);
        result.Failure!.Category.Should().Be(AiErrorCategory.NoProviderAvailable);
        result.Attempts.Should().BeEmpty();
    }
}
