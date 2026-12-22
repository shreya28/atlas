using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Atlas.AI.Configuration;
using Atlas.AI.Contracts;
using Atlas.AI.Gateway;
using Atlas.AI.Providers.Gemini;
using Atlas.AI;
using Atlas.AI.Registry;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Atlas.UnitTests.AI;

/// <summary>
/// The Gemini adapter against canned HTTP responses. Error bodies follow Google's documented shape
/// (aistudio.google.com/docs/api-errors); the 401 ACCESS_TOKEN_TYPE_UNSUPPORTED case is the status and reason a
/// real AI Studio key returned on 2026-12-22. No test here touches the network.
/// </summary>
public sealed class GeminiAdapterTests
{
    private const string Key = "test-key-not-real-0123456789";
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

    private static AiOptions Options(string? key = Key)
    {
        var o = new AiOptions();
        o.Providers["Gemini"] = new AiProviderOptions { Enabled = true, ApiKey = key };
        return o;
    }

    private static HttpResponseMessage Json(HttpStatusCode status, string json) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private static string Error(int code, string status, string message, params object[] details) =>
        JsonSerializer.Serialize(new { error = new { code, message, status, details } });

    private static Dictionary<string, object> Info(string reason) => new Dictionary<string, object> { ["@type"] = "type.googleapis.com/google.rpc.ErrorInfo", ["reason"] = reason, ["domain"] = "googleapis.com" };

    private const string Ok = """
        {"candidates":[{"content":{"role":"model","parts":[{"text":"thinking about Madurai","thought":true},{"text":"Day 1: "},{"text":"Meenakshi Temple"}]},"finishReason":"STOP"}],
         "usageMetadata":{"promptTokenCount":12,"candidatesTokenCount":7,"thoughtsTokenCount":30,"totalTokenCount":49},
         "modelVersion":"gemini-3.8-flash","responseId":"r-1"}
        """;

    private static (IChatClient Client, Handler Handler) Build(Func<HttpRequestMessage, HttpResponseMessage> respond, AiOptions? options = null)
    {
        var handler = new Handler(respond);
        var provider = new GeminiProvider(new Monitor(options ?? Options()), handler);
        return (provider.GetChatClient("gemini-3.8-flash"), handler);
    }

    private static List<ChatMessage> Messages() =>
    [
        new(ChatRole.System, "You plan trips."),
        new(ChatRole.User, "Three days in Madurai"),
        new(ChatRole.Assistant, "Which month?"),
        new(ChatRole.User, "January"),
    ];

    [Fact]
    public async Task The_request_goes_to_generateContent_with_the_key_in_a_header_and_never_in_the_address()
    {
        var (client, handler) = Build(_ => Json(HttpStatusCode.OK, Ok));

        await client.GetResponseAsync(Messages(), new ChatOptions { MaxOutputTokens = 2048 }, Ct);

        var (request, _) = handler.Seen.Single();
        request.Method.Should().Be(HttpMethod.Post);
        request.RequestUri!.ToString().Should().Be("https://generativelanguage.googleapis.com/v1beta/models/gemini-3.8-flash:generateContent");
        request.RequestUri.Query.Should().BeEmpty();
        request.Headers.GetValues("x-goog-api-key").Should().Equal(Key);
        request.Headers.Authorization.Should().BeNull();
    }

    [Fact]
    public async Task The_system_prompt_becomes_systemInstruction_and_roles_map_to_user_and_model()
    {
        var (client, handler) = Build(_ => Json(HttpStatusCode.OK, Ok));

        await client.GetResponseAsync(Messages(), new ChatOptions { MaxOutputTokens = 2048 }, Ct);

        var body = JsonNode.Parse(handler.Seen.Single().Body)!;
        body["systemInstruction"]!["parts"]![0]!["text"]!.GetValue<string>().Should().Be("You plan trips.");
        body["contents"]!.AsArray().Select(c => c!["role"]!.GetValue<string>()).Should().Equal("user", "model", "user");
        body["contents"]![1]!["parts"]![0]!["text"]!.GetValue<string>().Should().Be("Which month?");
        body["generationConfig"]!["maxOutputTokens"]!.GetValue<int>().Should().Be(2048);
        body["generationConfig"]!.AsObject().ContainsKey("temperature").Should().BeFalse("temperature is sent only when asked for");
    }

    private sealed record Plan(string City, int Days);

    [Fact]
    public async Task Structured_requests_send_a_json_schema_without_the_meta_schema_marker()
    {
        var (client, handler) = Build(_ => Json(HttpStatusCode.OK, Ok));
        var schema = AIJsonUtilities.CreateJsonSchema(typeof(Plan));
        var withMarker = JsonNode.Parse(schema.GetRawText())!.AsObject();
        withMarker["$schema"] = "https://json-schema.org/draft/2020-12/schema";

        await client.GetResponseAsync(Messages(), new ChatOptions { ResponseFormat = ChatResponseFormat.ForJsonSchema(JsonSerializer.SerializeToElement(withMarker), "Plan"), Temperature = 0.2f }, Ct);

        var config = JsonNode.Parse(handler.Seen.Single().Body)!["generationConfig"]!;
        config["responseMimeType"]!.GetValue<string>().Should().Be("application/json");
        config["responseJsonSchema"]!.AsObject().ContainsKey("$schema").Should().BeFalse();
        config["responseJsonSchema"]!["properties"]!.AsObject().Should().ContainKey("city");
        config["temperature"]!.GetValue<float>().Should().BeApproximately(0.2f, 0.0001f);
    }

    [Fact]
    public async Task Json_mode_without_a_schema_sets_only_the_mime_type()
    {
        var (client, handler) = Build(_ => Json(HttpStatusCode.OK, Ok));
        await client.GetResponseAsync(Messages(), new ChatOptions { ResponseFormat = ChatResponseFormat.Json }, Ct);
        var config = JsonNode.Parse(handler.Seen.Single().Body)!["generationConfig"]!.AsObject();
        config["responseMimeType"]!.GetValue<string>().Should().Be("application/json");
        config.ContainsKey("responseJsonSchema").Should().BeFalse();
    }

    [Fact]
    public async Task The_answer_skips_thought_parts_and_counts_thinking_as_output()
    {
        var (client, _) = Build(_ => Json(HttpStatusCode.OK, Ok));

        var response = await client.GetResponseAsync(Messages(), null, Ct);

        response.Text.Should().Be("Day 1: Meenakshi Temple");
        response.FinishReason.Should().Be(ChatFinishReason.Stop);
        response.ModelId.Should().Be("gemini-3.8-flash");
        response.Usage!.InputTokenCount.Should().Be(12);
        response.Usage.OutputTokenCount.Should().Be(37);
        response.Usage.TotalTokenCount.Should().Be(49);
    }

    [Theory]
    [InlineData("SAFETY")]
    [InlineData("PROHIBITED_CONTENT")]
    [InlineData("BLOCKLIST")]
    [InlineData("SPII")]
    [InlineData("RECITATION")]
    public async Task Safety_stops_are_reported_as_content_filtered(string finish)
    {
        var (client, _) = Build(_ => Json(HttpStatusCode.OK, $$"""{"candidates":[{"content":{"parts":[]},"finishReason":"{{finish}}"}]}"""));
        (await client.GetResponseAsync(Messages(), null, Ct)).FinishReason.Should().Be(ChatFinishReason.ContentFilter);
    }

    [Fact]
    public async Task A_blocked_prompt_is_content_filtered()
    {
        var (client, _) = Build(_ => Json(HttpStatusCode.OK, """{"promptFeedback":{"blockReason":"PROHIBITED_CONTENT"}}"""));
        var act = () => client.GetResponseAsync(Messages(), null, Ct);
        (await act.Should().ThrowAsync<AiProviderException>()).Which.Category.Should().Be(AiErrorCategory.ContentFiltered);
    }

    [Theory]
    [InlineData("""{"candidates":[]}""")]
    [InlineData("""{"candidates":[{"content":{"parts":[{"text":"x"}]},"finishReason":"MALFORMED_RESPONSE"}]}""")]
    [InlineData("not json at all")]
    public async Task Empty_or_malformed_answers_are_malformed_output(string body)
    {
        var (client, _) = Build(_ => Json(HttpStatusCode.OK, body));
        var act = () => client.GetResponseAsync(Messages(), null, Ct);
        (await act.Should().ThrowAsync<AiProviderException>()).Which.Category.Should().Be(AiErrorCategory.MalformedOutput);
    }

    public static TheoryData<int, string, AiErrorCategory> ErrorCases()
    {
        var data = new TheoryData<int, string, AiErrorCategory>
        {
            { 400, Error(400, "INVALID_ARGUMENT", "API key not valid. Please pass a valid API key.", Info("API_KEY_INVALID")), AiErrorCategory.Auth },
            { 401, Error(401, "UNAUTHENTICATED", "API key not valid. Please pass a valid API key.", Info("ACCESS_TOKEN_TYPE_UNSUPPORTED")), AiErrorCategory.Auth },
            { 403, Error(403, "PERMISSION_DENIED", "Your API key was reported as leaked."), AiErrorCategory.Auth },
            { 400, Error(400, "FAILED_PRECONDITION", "User location is not supported for the API use without a billing account linked."), AiErrorCategory.Auth },
            { 400, Error(400, "INVALID_ARGUMENT", "Invalid JSON payload received."), AiErrorCategory.InvalidRequest },
            { 402, Error(402, "RESOURCE_EXHAUSTED", "Prepayment credits are depleted."), AiErrorCategory.QuotaExhausted },
            { 404, Error(404, "NOT_FOUND", "models/gemini-old is not found."), AiErrorCategory.Transient },
            { 429, Error(429, "RESOURCE_EXHAUSTED", "Resource has been exhausted."), AiErrorCategory.RateLimited },
            { 429, Error(429, "RESOURCE_EXHAUSTED", "Quota exceeded.", new Dictionary<string, object> { ["@type"] = "type.googleapis.com/google.rpc.QuotaFailure", ["violations"] = new[] { new { quotaMetric = "generativelanguage.googleapis.com/generate_content_free_tier_requests", quotaId = "GenerateRequestsPerDayPerProjectPerModel-FreeTier" } } }), AiErrorCategory.QuotaExhausted },
            { 500, Error(500, "INTERNAL", "An internal error has occurred."), AiErrorCategory.Transient },
            { 503, Error(503, "UNAVAILABLE", "The model is overloaded."), AiErrorCategory.Transient },
            { 504, Error(504, "DEADLINE_EXCEEDED", "Deadline exceeded."), AiErrorCategory.Transient },
            { 502, "<html>Bad gateway</html>", AiErrorCategory.Transient },
            { 418, "", AiErrorCategory.InvalidRequest },
        };
        return data;
    }

    [Theory]
    [MemberData(nameof(ErrorCases))]
    public async Task Gemini_errors_map_onto_the_gateway_taxonomy(int status, string body, AiErrorCategory expected)
    {
        var (client, _) = Build(_ => Json((HttpStatusCode)status, body));

        var act = () => client.GetResponseAsync(Messages(), null, Ct);

        var ex = (await act.Should().ThrowAsync<AiProviderException>()).Which;
        ex.Category.Should().Be(expected);
        ex.Message.Should().StartWith($"Gemini {status}");
        ex.Message.Should().NotContain("leaked").And.NotContain("location").And.NotContain("models/gemini-old", "Google's message text is never passed on");
    }

    [Fact]
    public async Task A_rate_limit_carries_the_retry_delay_google_asks_for()
    {
        var body = Error(429, "RESOURCE_EXHAUSTED", "Rate limited.", new Dictionary<string, object> { ["@type"] = "type.googleapis.com/google.rpc.RetryInfo", ["retryDelay"] = "17s" });
        var (client, _) = Build(_ => Json(HttpStatusCode.TooManyRequests, body));
        var act = () => client.GetResponseAsync(Messages(), null, Ct);
        (await act.Should().ThrowAsync<AiProviderException>()).Which.RetryAfter.Should().Be(TimeSpan.FromSeconds(17));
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
        var client = new GeminiProvider(monitor, handler).GetChatClient("gemini-3.8-flash");

        await client.GetResponseAsync(Messages(), null, Ct);
        monitor.CurrentValue = Options("second-key");
        await client.GetResponseAsync(Messages(), null, Ct);

        handler.Seen.Select(s => s.Request.Headers.GetValues("x-goog-api-key").Single()).Should().Equal("first-key", "second-key");
    }

    [Fact]
    public void Gemini_embeddings_are_not_offered()
    {
        var provider = new GeminiProvider(new Monitor(Options()), new Handler(_ => Json(HttpStatusCode.OK, Ok)));
        var act = () => provider.GetEmbeddingGenerator("gemini-embedding-2");
        act.Should().Throw<NotSupportedException>();
    }

    [Fact]
    public async Task Through_the_gateway_a_gemini_rate_limit_falls_back_to_the_next_provider()
    {
        // Gemini (real adapter, canned 429) then a scripted local model: the router and adapter together.
        var gemini = new GeminiProvider(new Monitor(Options()), new Handler(_ => Json(HttpStatusCode.TooManyRequests, Error(429, "RESOURCE_EXHAUSTED", "Rate limited."))));
        var local = new FakeProvider("Ollama").Answers("local plan");
        var settings = new Dictionary<string, string?>
        {
            ["Ai:Providers:Gemini:Enabled"] = "true", ["Ai:Providers:Gemini:ApiKey"] = Key,
            ["Ai:Providers:Ollama:Enabled"] = "true", ["Ai:Providers:Ollama:IsLocal"] = "true", ["Ai:Providers:Ollama:Endpoint"] = "http://localhost:11434",
            ["Ai:Routing:itinerary.generate:0"] = "Gemini", ["Ai:Routing:itinerary.generate:1"] = "Ollama",
        };
        var services = new ServiceCollection().AddLogging();
        services.AddAiOptions(new ConfigurationBuilder().AddInMemoryCollection(settings).Build());
        services.AddSingleton<IModelRegistry>(new StaticModelRegistry(
            [TestModels.Chat("Gemini", "gemini-3.8-flash"), TestModels.Chat("Ollama", "local", context: 32_768, structured: StructuredOutputSupport.JsonMode)]));
        services.AddSingleton<IAiProvider>(gemini);
        services.AddSingleton<IAiProvider>(local);
        services.AddAiGatewayCore();
        var gateway = services.BuildServiceProvider().GetRequiredService<IAiGateway>();

        var result = await gateway.CompleteAsync(new AiChatRequest(AiTasks.ItineraryGenerate, DataClass.Public, new AiCaller(null, "test"), "You plan trips.", [new(AiRole.User, "Madurai")]), Ct);

        result.Meta!.Provider.Should().Be("Ollama");
        result.Meta.WasFallback.Should().BeTrue();
        (result.Attempts[0].Provider, result.Attempts[0].Outcome).Should().Be(("Gemini", AiErrorCategory.RateLimited));
    }
}
