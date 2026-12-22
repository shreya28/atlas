using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Atlas.AI;
using Atlas.AI.Configuration;
using Atlas.AI.Contracts;
using Atlas.AI.Gateway;
using Atlas.AI.Providers.OpenRouter;
using Atlas.AI.Registry;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Atlas.UnitTests.AI;

/// <summary>
/// The OpenRouter adapter against canned HTTP responses shaped like openrouter.ai/docs/api-reference/errors and
/// /overview (read 2026-12-22). No test here touches the network.
/// </summary>
public sealed class OpenRouterAdapterTests
{
    private const string Key = "test-key-not-real-0123456789";
    private const string FreeModel = "nvidia/nemotron-3.5-super-vl:free";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<(HttpRequestMessage Request, string Body)> Seen { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken);
            Seen.Add((request, body));
            return respond(request);
        }
    }

    private sealed class Monitor(AiOptions value) : IOptionsMonitor<AiOptions>
    {
        public AiOptions CurrentValue { get; set; } = value;
        public AiOptions Get(string? name) => CurrentValue;
        public IDisposable? OnChange(Action<AiOptions, string?> listener) => null;
    }

    private static AiOptions Options(string? key = Key, bool freeOnly = true)
    {
        var o = new AiOptions();
        o.Providers["OpenRouter"] = new AiProviderOptions { Enabled = true, ApiKey = key, FreeModelsOnly = freeOnly };
        return o;
    }

    private static HttpResponseMessage Json(HttpStatusCode status, string json) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private static string Error(int code, string message, object? metadata = null) =>
        JsonSerializer.Serialize(new { error = new { code, message, metadata } });

    private const string Ok = """
        {"id":"gen-1","object":"chat.completion","model":"nvidia/nemotron-3.5-super-vl:free","provider":"Nvidia",
         "choices":[{"index":0,"finish_reason":"stop","native_finish_reason":"stop",
                     "message":{"role":"assistant","content":"Day 1: Meenakshi Temple","reasoning":"secret thoughts"}}],
         "usage":{"prompt_tokens":14,"completion_tokens":9,"total_tokens":23,"cost":0}}
        """;

    private static (IChatClient Client, Handler Handler) Build(Func<HttpRequestMessage, HttpResponseMessage> respond, AiOptions? options = null, string model = FreeModel)
    {
        var handler = new Handler(respond);
        var provider = new OpenRouterProvider(new Monitor(options ?? Options()), handler);
        return (provider.GetChatClient(model), handler);
    }

    private static List<ChatMessage> Messages() =>
    [
        new(ChatRole.System, "You plan trips."),
        new(ChatRole.User, "Three days in Madurai"),
        new(ChatRole.Assistant, "Which month?"),
        new(ChatRole.User, "January"),
    ];

    [Fact]
    public async Task The_request_goes_to_chat_completions_with_a_bearer_key_and_no_referer()
    {
        var (client, handler) = Build(_ => Json(HttpStatusCode.OK, Ok));

        await client.GetResponseAsync(Messages(), new ChatOptions { MaxOutputTokens = 2048 }, Ct);

        var (request, _) = handler.Seen.Single();
        request.Method.Should().Be(HttpMethod.Post);
        request.RequestUri!.ToString().Should().Be("https://openrouter.ai/api/v1/chat/completions");
        request.RequestUri.Query.Should().BeEmpty();
        request.Headers.Authorization!.Scheme.Should().Be("Bearer");
        request.Headers.Authorization.Parameter.Should().Be(Key);
        request.Headers.Contains("HTTP-Referer").Should().BeFalse("a new referer creates a public app listing on OpenRouter");
    }

    [Fact]
    public async Task Every_request_is_capped_at_a_zero_price_and_refuses_providers_that_keep_data()
    {
        var (client, handler) = Build(_ => Json(HttpStatusCode.OK, Ok));

        await client.GetResponseAsync(Messages(), new ChatOptions { MaxOutputTokens = 2048 }, Ct);

        var body = JsonNode.Parse(handler.Seen.Single().Body)!;
        body["model"]!.GetValue<string>().Should().Be(FreeModel);
        body["stream"]!.GetValue<bool>().Should().BeFalse();
        var provider = body["provider"]!;
        provider["max_price"]!["prompt"]!.GetValue<int>().Should().Be(0);
        provider["max_price"]!["completion"]!.GetValue<int>().Should().Be(0);
        provider["max_price"]!["request"]!.GetValue<int>().Should().Be(0);
        provider["data_collection"]!.GetValue<string>().Should().Be("deny");
        provider.AsObject().ContainsKey("require_parameters").Should().BeFalse("only structured requests need it");
        body["messages"]!.AsArray().Select(m => m!["role"]!.GetValue<string>()).Should().Equal("system", "user", "assistant", "user");
        body["max_tokens"]!.GetValue<int>().Should().Be(2048);
        body.AsObject().ContainsKey("temperature").Should().BeFalse();
    }

    private sealed record Plan(string City, int Days);

    [Fact]
    public async Task Structured_requests_send_a_strict_json_schema_and_require_providers_that_honour_it()
    {
        var (client, handler) = Build(_ => Json(HttpStatusCode.OK, Ok));
        var schema = JsonNode.Parse(AIJsonUtilities.CreateJsonSchema(typeof(Plan)).GetRawText())!.AsObject();
        schema["$schema"] = "https://json-schema.org/draft/2020-12/schema";

        await client.GetResponseAsync(Messages(), new ChatOptions { ResponseFormat = ChatResponseFormat.ForJsonSchema(JsonSerializer.SerializeToElement(schema), "Trip plan!"), Temperature = 0.3f }, Ct);

        var body = JsonNode.Parse(handler.Seen.Single().Body)!;
        var format = body["response_format"]!;
        format["type"]!.GetValue<string>().Should().Be("json_schema");
        format["json_schema"]!["name"]!.GetValue<string>().Should().Be("Tripplan");
        format["json_schema"]!["strict"]!.GetValue<bool>().Should().BeTrue();
        format["json_schema"]!["schema"]!.AsObject().ContainsKey("$schema").Should().BeFalse();
        format["json_schema"]!["schema"]!["properties"]!.AsObject().Should().ContainKey("city");
        body["provider"]!["require_parameters"]!.GetValue<bool>().Should().BeTrue();
        body["temperature"]!.GetValue<float>().Should().BeApproximately(0.3f, 0.0001f);
    }

    [Fact]
    public async Task Json_mode_without_a_schema_asks_for_a_json_object()
    {
        var (client, handler) = Build(_ => Json(HttpStatusCode.OK, Ok));
        await client.GetResponseAsync(Messages(), new ChatOptions { ResponseFormat = ChatResponseFormat.Json }, Ct);
        var body = JsonNode.Parse(handler.Seen.Single().Body)!;
        body["response_format"]!["type"]!.GetValue<string>().Should().Be("json_object");
        body["provider"]!["require_parameters"]!.GetValue<bool>().Should().BeTrue();
    }

    [Theory]
    [InlineData("nvidia/nemotron-3.5-super-vl")]
    [InlineData("openai/gpt-5")]
    [InlineData("vendor/model:free-trial")]
    public async Task A_model_without_the_free_suffix_is_never_sent(string paidModel)
    {
        var (client, handler) = Build(_ => Json(HttpStatusCode.OK, Ok), model: paidModel);

        var act = () => client.GetResponseAsync(Messages(), null, Ct);

        (await act.Should().ThrowAsync<AiProviderException>()).Which.Category.Should().Be(AiErrorCategory.InvalidRequest);
        handler.Seen.Should().BeEmpty();
    }

    [Fact]
    public async Task A_paid_model_named_per_request_is_also_refused()
    {
        var (client, handler) = Build(_ => Json(HttpStatusCode.OK, Ok));
        var act = () => client.GetResponseAsync(Messages(), new ChatOptions { ModelId = "openai/gpt-5" }, Ct);
        (await act.Should().ThrowAsync<AiProviderException>()).Which.Category.Should().Be(AiErrorCategory.InvalidRequest);
        handler.Seen.Should().BeEmpty();
    }

    [Fact]
    public async Task The_answer_is_the_message_content_with_usage_and_cost_but_not_the_reasoning()
    {
        var (client, _) = Build(_ => Json(HttpStatusCode.OK, Ok));

        var response = await client.GetResponseAsync(Messages(), null, Ct);

        response.Text.Should().Be("Day 1: Meenakshi Temple");
        response.FinishReason.Should().Be(ChatFinishReason.Stop);
        response.ModelId.Should().Be(FreeModel);
        response.ResponseId.Should().Be("gen-1");
        response.Usage!.InputTokenCount.Should().Be(14);
        response.Usage.OutputTokenCount.Should().Be(9);
        response.AdditionalProperties![OpenRouterChatClient.CostProperty].Should().Be(0m);
    }

    [Fact]
    public async Task A_content_filter_stop_is_reported_and_length_keeps_the_partial_answer()
    {
        var (filtered, _) = Build(_ => Json(HttpStatusCode.OK, """{"choices":[{"finish_reason":"content_filter","message":{"content":""}}]}"""));
        (await filtered.GetResponseAsync(Messages(), null, Ct)).FinishReason.Should().Be(ChatFinishReason.ContentFilter);

        var (cut, _) = Build(_ => Json(HttpStatusCode.OK, """{"choices":[{"finish_reason":"length","message":{"content":null}}]}"""));
        var response = await cut.GetResponseAsync(Messages(), null, Ct);
        response.FinishReason.Should().Be(ChatFinishReason.Length);
        response.Text.Should().BeEmpty();
    }

    [Theory]
    [InlineData("""{"choices":[]}""", AiErrorCategory.MalformedOutput)]
    [InlineData("""{"choices":[{"finish_reason":"stop","message":{"content":""}}]}""", AiErrorCategory.MalformedOutput)]
    [InlineData("not json at all", AiErrorCategory.MalformedOutput)]
    [InlineData("""{"choices":[{"finish_reason":"error","message":{"content":"half"}}]}""", AiErrorCategory.Transient)]
    [InlineData("""{"error":{"code":429,"message":"Rate limit exceeded: free-models-per-min.","metadata":{"error_type":"rate_limit_exceeded"}}}""", AiErrorCategory.RateLimited)]
    [InlineData("""{"error":{"code":502,"message":"Provider returned error","metadata":{"error_type":"provider_unavailable","raw":"upstream echo of the prompt"}}}""", AiErrorCategory.Transient)]
    [InlineData("""{"choices":[{"finish_reason":"error","error":{"code":503,"message":"overloaded"},"message":{"content":""}}]}""", AiErrorCategory.Transient)]
    public async Task Odd_200_answers_are_classified(string body, AiErrorCategory expected)
    {
        var (client, _) = Build(_ => Json(HttpStatusCode.OK, body));
        var act = () => client.GetResponseAsync(Messages(), null, Ct);
        var ex = (await act.Should().ThrowAsync<AiProviderException>()).Which;
        ex.Category.Should().Be(expected);
        ex.Message.Should().NotContain("upstream echo");
    }

    public static TheoryData<int, string, AiErrorCategory> ErrorCases() => new()
    {
        { 400, Error(400, "Invalid model ID"), AiErrorCategory.InvalidRequest },
        { 401, Error(401, "No auth credentials found"), AiErrorCategory.Auth },
        { 402, Error(402, "Insufficient credits. Your balance is negative."), AiErrorCategory.QuotaExhausted },
        { 403, Error(403, "Input was flagged", new { reasons = new[] { "violence" }, flagged_input = "the user's own words", provider_name = "Moderator", model_slug = FreeModel }), AiErrorCategory.ContentFiltered },
        { 403, Error(403, "Blocked by guardrail", new { patterns = new[] { "secret" } }), AiErrorCategory.ContentFiltered },
        { 403, Error(403, "Key limit reached", new { limit_source = "openrouter_key_limit", limit_usd = 0, spend_usd = 0 }), AiErrorCategory.QuotaExhausted },
        { 403, Error(403, "Forbidden"), AiErrorCategory.Auth },
        { 404, Error(404, "No endpoints found for this model"), AiErrorCategory.Transient },
        { 408, Error(408, "Request timed out"), AiErrorCategory.Transient },
        { 413, Error(413, "Prompt too long"), AiErrorCategory.InvalidRequest },
        { 429, Error(429, "Rate limit exceeded", new { error_type = "rate_limit_exceeded" }), AiErrorCategory.RateLimited },
        { 500, Error(500, "Internal Server Error", new { error_type = "server" }), AiErrorCategory.Transient },
        { 502, Error(502, "Provider returned error", new { provider_name = "Nvidia", raw = "upstream echo of the prompt" }), AiErrorCategory.Transient },
        { 503, Error(503, "No endpoints found matching your data policy and price limits"), AiErrorCategory.Transient },
        { 504, "<html>Gateway Timeout</html>", AiErrorCategory.Transient },
        { 418, "", AiErrorCategory.InvalidRequest },
    };

    [Theory]
    [MemberData(nameof(ErrorCases))]
    public async Task OpenRouter_errors_map_onto_the_gateway_taxonomy(int status, string body, AiErrorCategory expected)
    {
        var (client, _) = Build(_ => Json((HttpStatusCode)status, body));

        var act = () => client.GetResponseAsync(Messages(), null, Ct);

        var ex = (await act.Should().ThrowAsync<AiProviderException>()).Which;
        ex.Category.Should().Be(expected);
        ex.Message.Should().StartWith($"OpenRouter {status}");
        ex.Message.Should().NotContain("the user's own words").And.NotContain("upstream echo").And.NotContain("balance is negative", "OpenRouter's message text is never passed on");
    }

    [Fact]
    public async Task A_rate_limit_carries_retry_after()
    {
        var (client, _) = Build(_ =>
        {
            var r = Json(HttpStatusCode.TooManyRequests, Error(429, "Rate limited"));
            r.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromSeconds(12));
            return r;
        });
        var ex = (await ((Func<Task>)(() => client.GetResponseAsync(Messages(), null, Ct))).Should().ThrowAsync<AiProviderException>()).Which;
        ex.Category.Should().Be(AiErrorCategory.RateLimited);
        ex.RetryAfter.Should().Be(TimeSpan.FromSeconds(12));
    }

    [Fact]
    public async Task A_free_limit_resetting_within_minutes_is_a_rate_limit_but_one_resetting_tomorrow_is_the_daily_quota()
    {
        static HttpResponseMessage Reset(TimeSpan inFuture)
        {
            var r = Json(HttpStatusCode.TooManyRequests, Error(429, "Rate limit exceeded: free-models-per-day"));
            r.Headers.TryAddWithoutValidation("X-RateLimit-Reset", DateTimeOffset.UtcNow.Add(inFuture).ToUnixTimeMilliseconds().ToString(System.Globalization.CultureInfo.InvariantCulture));
            return r;
        }

        var (soon, _) = Build(_ => Reset(TimeSpan.FromSeconds(40)));
        var minute = (await ((Func<Task>)(() => soon.GetResponseAsync(Messages(), null, Ct))).Should().ThrowAsync<AiProviderException>()).Which;
        minute.Category.Should().Be(AiErrorCategory.RateLimited);
        minute.RetryAfter.Should().BeCloseTo(TimeSpan.FromSeconds(40), TimeSpan.FromSeconds(5));

        var (later, _) = Build(_ => Reset(TimeSpan.FromHours(9)));
        var daily = (await ((Func<Task>)(() => later.GetResponseAsync(Messages(), null, Ct))).Should().ThrowAsync<AiProviderException>()).Which;
        daily.Category.Should().Be(AiErrorCategory.QuotaExhausted);
        daily.RetryAfter.Should().BeCloseTo(TimeSpan.FromHours(9), TimeSpan.FromMinutes(1));
    }

    [Fact]
    public async Task A_network_failure_is_transient()
    {
        var (client, _) = Build(_ => throw new HttpRequestException("connection reset"));
        var act = () => client.GetResponseAsync(Messages(), null, Ct);
        (await act.Should().ThrowAsync<AiProviderException>()).Which.Category.Should().Be(AiErrorCategory.Transient);
    }

    [Fact]
    public async Task Without_a_key_nothing_is_sent()
    {
        var (client, handler) = Build(_ => Json(HttpStatusCode.OK, Ok), Options(key: null));
        var act = () => client.GetResponseAsync(Messages(), null, Ct);
        (await act.Should().ThrowAsync<AiProviderException>()).Which.Category.Should().Be(AiErrorCategory.Auth);
        handler.Seen.Should().BeEmpty();
    }

    [Fact]
    public async Task A_new_key_is_used_without_a_restart()
    {
        var handler = new Handler(_ => Json(HttpStatusCode.OK, Ok));
        var monitor = new Monitor(Options("first-key"));
        var client = new OpenRouterProvider(monitor, handler).GetChatClient(FreeModel);

        await client.GetResponseAsync(Messages(), null, Ct);
        monitor.CurrentValue = Options("second-key");
        await client.GetResponseAsync(Messages(), null, Ct);

        handler.Seen.Select(s => s.Request.Headers.Authorization!.Parameter).Should().Equal("first-key", "second-key");
    }

    [Fact]
    public void OpenRouter_embeddings_are_not_offered()
    {
        var provider = new OpenRouterProvider(new Monitor(Options()), new Handler(_ => Json(HttpStatusCode.OK, Ok)));
        var act = () => provider.GetEmbeddingGenerator("any");
        act.Should().Throw<NotSupportedException>();
    }

    [Fact]
    public async Task Through_the_gateway_an_openrouter_outage_falls_back_to_the_next_provider()
    {
        var openRouter = new OpenRouterProvider(new Monitor(Options()), new Handler(_ => Json(HttpStatusCode.ServiceUnavailable, Error(503, "No endpoints found"))));
        var local = new FakeProvider("Ollama").Answers("local plan");
        var settings = new Dictionary<string, string?>
        {
            ["Ai:Providers:OpenRouter:Enabled"] = "true", ["Ai:Providers:OpenRouter:ApiKey"] = Key,
            ["Ai:Providers:Ollama:Enabled"] = "true", ["Ai:Providers:Ollama:IsLocal"] = "true", ["Ai:Providers:Ollama:Endpoint"] = "http://localhost:11434",
            ["Ai:Routing:itinerary.generate:0"] = "OpenRouter", ["Ai:Routing:itinerary.generate:1"] = "Ollama",
        };
        var services = new ServiceCollection().AddLogging();
        services.AddAiOptions(new ConfigurationBuilder().AddInMemoryCollection(settings).Build());
        services.AddSingleton<IModelRegistry>(new StaticModelRegistry(
            [TestModels.Chat("OpenRouter", FreeModel), TestModels.Chat("Ollama", "local", context: 32_768, structured: StructuredOutputSupport.JsonMode)]));
        services.AddSingleton<IAiProvider>(openRouter);
        services.AddSingleton<IAiProvider>(local);
        services.AddAiGatewayCore();
        var gateway = services.BuildServiceProvider().GetRequiredService<IAiGateway>();

        var result = await gateway.CompleteAsync(new AiChatRequest(AiTasks.ItineraryGenerate, DataClass.Public, new AiCaller(null, "test"), "You plan trips.", [new(AiRole.User, "Madurai")]), Ct);

        result.Meta!.Provider.Should().Be("Ollama");
        result.Meta.WasFallback.Should().BeTrue();
        (result.Attempts[0].Provider, result.Attempts[0].Outcome).Should().Be(("OpenRouter", AiErrorCategory.Transient));
    }
}
