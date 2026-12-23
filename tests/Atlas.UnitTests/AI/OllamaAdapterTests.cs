using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Atlas.AI;
using Atlas.AI.Configuration;
using Atlas.AI.Contracts;
using Atlas.AI.Gateway;
using Atlas.AI.Providers;
using Atlas.AI.Providers.Ollama;
using Atlas.AI.Registry;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Atlas.UnitTests.AI;

/// <summary>
/// The Ollama adapter against canned HTTP responses. Error bodies are the ones Ollama 0.40.25 returned on
/// 2026-12-23. No test here touches the network; OllamaServerTests covers a real server.
/// </summary>
public sealed class OllamaAdapterTests
{
    private const string Chat = "granite4.1:3b";
    private const string Embed = "nomic-embed-text:v1.5";
    private const string Local = """{"capabilities":["completion"],"model_info":{}}""";
    private const string Ok = """
        {"model":"granite4.1:3b","message":{"role":"assistant","content":"A quiet day in Madurai.","thinking":"secret thoughts"},
         "done":true,"done_reason":"stop","prompt_eval_count":21,"eval_count":8}
        """;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed class Handler(Func<string, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<(string Path, string Body)> Seen { get; } = [];
        public Uri? LastUri { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastUri = request.RequestUri;
            var path = request.RequestUri!.AbsolutePath;
            Seen.Add((path, await request.Content!.ReadAsStringAsync(cancellationToken)));
            return respond(path);
        }
    }

    private sealed class Monitor(AiOptions value) : IOptionsMonitor<AiOptions>
    {
        public AiOptions CurrentValue => value;
        public AiOptions Get(string? name) => value;
        public IDisposable? OnChange(Action<AiOptions, string?> listener) => null;
    }

    private static HttpResponseMessage Json(HttpStatusCode status, string json) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    /// <summary>Answers /api/show as a local model, and everything else with the given reply.</summary>
    private static (OllamaProvider Provider, Handler Handler) Build(string body, HttpStatusCode status = HttpStatusCode.OK, string show = Local)
    {
        var options = new AiOptions();
        options.Providers["Ollama"] = new AiProviderOptions { Enabled = true, IsLocal = true };
        options.Models.Add(new AiModelSeed { Provider = "Ollama", ModelId = Chat, ContextWindow = 6000 });
        var handler = new Handler(path => path == "/api/show" ? Json(HttpStatusCode.OK, show) : Json(status, body));
        return (new OllamaProvider(new Monitor(options), handler), handler);
    }

    private static List<ChatMessage> Messages() =>
        [new(ChatRole.System, "You summarise."), new(ChatRole.User, "My journal"), new(ChatRole.Assistant, "Which day?"), new(ChatRole.User, "Monday")];

    private static async Task<AiErrorCategory> CategoryOf(Func<Task> act) =>
        (await act.Should().ThrowAsync<AiProviderException>()).Which.Category;

    [Fact]
    public async Task A_chat_request_sets_its_context_window_and_refuses_silent_truncation()
    {
        var (provider, handler) = Build(Ok);

        await provider.GetChatClient(Chat).GetResponseAsync(Messages(), new ChatOptions { MaxOutputTokens = 300, Temperature = 0.2f }, Ct);

        handler.LastUri!.ToString().Should().Be("http://127.0.0.1:11434/api/chat");
        var body = JsonNode.Parse(handler.Seen[^1].Body)!;
        body["model"]!.GetValue<string>().Should().Be(Chat);
        body["stream"]!.GetValue<bool>().Should().BeFalse();
        body["truncate"]!.GetValue<bool>().Should().BeFalse();
        body["shift"]!.GetValue<bool>().Should().BeFalse();
        body["options"]!["num_ctx"]!.GetValue<int>().Should().Be(6000, "the window comes from Ai:Models");
        body["options"]!["num_predict"]!.GetValue<int>().Should().Be(300);
        body["options"]!["temperature"]!.GetValue<float>().Should().BeApproximately(0.2f, 0.0001f);
        body["messages"]!.AsArray().Select(m => m!["role"]!.GetValue<string>()).Should().Equal("system", "user", "assistant", "user");
        body.AsObject().ContainsKey("format").Should().BeFalse();
        provider.ContextWindow("not-listed:1b").Should().Be(OllamaProvider.DefaultContextWindow);
    }

    private sealed record Plan(string City, int Days);

    [Fact]
    public async Task Structured_requests_send_the_schema_itself_and_json_mode_sends_json()
    {
        var (provider, handler) = Build(Ok);
        var client = provider.GetChatClient(Chat);

        await client.GetResponseAsync(Messages(), new ChatOptions { ResponseFormat = ChatResponseFormat.ForJsonSchema(AIJsonUtilities.CreateJsonSchema(typeof(Plan)), "Plan") }, Ct);
        JsonNode.Parse(handler.Seen[^1].Body)!["format"]!["properties"]!.AsObject().Should().ContainKey("city");

        await client.GetResponseAsync(Messages(), new ChatOptions { ResponseFormat = ChatResponseFormat.Json }, Ct);
        JsonNode.Parse(handler.Seen[^1].Body)!["format"]!.GetValue<string>().Should().Be("json");
    }

    [Fact]
    public async Task The_answer_carries_usage_but_not_the_reasoning()
    {
        var (provider, _) = Build(Ok);
        var response = await provider.GetChatClient(Chat).GetResponseAsync(Messages(), null, Ct);
        response.Text.Should().Be("A quiet day in Madurai.");
        response.FinishReason.Should().Be(ChatFinishReason.Stop);
        response.Usage!.InputTokenCount.Should().Be(21);
        response.Usage.OutputTokenCount.Should().Be(8);

        var (cut, _) = Build("""{"message":{"content":"half"},"done":true,"done_reason":"length"}""");
        (await cut.GetChatClient(Chat).GetResponseAsync(Messages(), null, Ct)).FinishReason.Should().Be(ChatFinishReason.Length);
    }

    [Theory]
    [InlineData("gemma4:cloud")]
    [InlineData("gpt-oss:120b-cloud")]
    [InlineData("Gemma4:CLOUD")]
    public async Task A_cloud_model_is_refused_by_name_before_anything_is_sent(string model)
    {
        var (provider, handler) = Build(Ok);
        (await CategoryOf(() => provider.GetChatClient(model).GetResponseAsync(Messages(), null, Ct))).Should().Be(AiErrorCategory.Auth);
        (await CategoryOf(() => provider.GetChatClient(Chat).GetResponseAsync(Messages(), new ChatOptions { ModelId = model }, Ct))).Should().Be(AiErrorCategory.Auth);
        (await CategoryOf(() => provider.GetEmbeddingGenerator(model).GenerateAsync(["private"], null, Ct))).Should().Be(AiErrorCategory.Auth);
        handler.Seen.Should().BeEmpty();
    }

    [Theory]
    [InlineData("""{"remote_host":"https://ollama.com:443","remote_model":"gemma4"}""")]
    [InlineData("""{"remote_model":"gemma4"}""")]
    public async Task A_cloud_model_hidden_behind_a_local_name_never_receives_the_text(string show)
    {
        var (provider, handler) = Build(Ok, show: show);
        (await CategoryOf(() => provider.GetChatClient(Chat).GetResponseAsync(Messages(), null, Ct))).Should().Be(AiErrorCategory.Auth);
        (await CategoryOf(() => provider.GetEmbeddingGenerator(Embed).GenerateAsync(["private words"], null, Ct))).Should().Be(AiErrorCategory.Auth);
        handler.Seen.Should().OnlyContain(s => s.Path == "/api/show" && !s.Body.Contains("journal") && !s.Body.Contains("private words"));
    }

    [Fact]
    public void Adapters_never_follow_redirects_and_the_local_one_never_uses_a_proxy()
    {
        using var cloud = ProviderHttp.CreateHandler();
        using var local = ProviderHttp.CreateHandler(useProxy: false);
        cloud.AllowAutoRedirect.Should().BeFalse();
        local.AllowAutoRedirect.Should().BeFalse();
        local.UseProxy.Should().BeFalse();
    }

    [Theory]
    [InlineData(EmbedPurpose.Document, "search_document: temple")]
    [InlineData(EmbedPurpose.Query, "search_query: temple")]
    public async Task Embedding_adds_the_prefix_for_its_purpose_and_refuses_truncation(EmbedPurpose purpose, string expected)
    {
        var (provider, handler) = Build("""{"embeddings":[[0.6,0.8]],"prompt_eval_count":4}""");
        var options = new EmbeddingGenerationOptions { AdditionalProperties = new() { [OllamaEmbeddingGenerator.PurposeProperty] = purpose } };

        var result = await provider.GetEmbeddingGenerator(Embed).GenerateAsync(["temple"], options, Ct);

        result.Single().Vector.ToArray().Should().Equal(0.6f, 0.8f);
        result.Usage!.InputTokenCount.Should().Be(4);
        var body = JsonNode.Parse(handler.Seen[^1].Body)!;
        handler.Seen[^1].Path.Should().Be("/api/embed");
        body["input"]!.AsArray().Single()!.GetValue<string>().Should().Be(expected);
        body["truncate"]!.GetValue<bool>().Should().BeFalse();
        OllamaEmbeddingGenerator.Prefix("other-model", purpose).Should().BeEmpty();
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"embeddings":[["x"]]}""")]
    [InlineData("""{"embeddings":["x"]}""")]
    [InlineData("""{"embeddings":[[1e99]]}""")]
    [InlineData("not json")]
    public async Task Malformed_embeddings_are_malformed_output(string body)
    {
        var (provider, _) = Build(body);
        (await CategoryOf(() => provider.GetEmbeddingGenerator(Embed).GenerateAsync(["x"], null, Ct))).Should().Be(AiErrorCategory.MalformedOutput);
    }

    [Theory]
    [InlineData("""{"message":{"content":"half"},"done":false}""", AiErrorCategory.MalformedOutput)]
    [InlineData("[]", AiErrorCategory.MalformedOutput)]
    [InlineData("not json", AiErrorCategory.MalformedOutput)]
    [InlineData("""{"error":"an error was encountered while running the model"}""", AiErrorCategory.Transient)]
    public async Task Odd_200_answers_are_classified(string body, AiErrorCategory expected)
    {
        var (provider, _) = Build(body);
        (await CategoryOf(() => provider.GetChatClient(Chat).GetResponseAsync(Messages(), null, Ct))).Should().Be(expected);
    }

    [Theory]
    [InlineData(307, AiErrorCategory.Auth)]
    [InlineData(400, AiErrorCategory.InvalidRequest)]
    [InlineData(401, AiErrorCategory.Auth)]
    [InlineData(402, AiErrorCategory.Auth)]
    [InlineData(403, AiErrorCategory.Auth)]
    [InlineData(404, AiErrorCategory.Transient)]
    [InlineData(413, AiErrorCategory.InvalidRequest)]
    [InlineData(429, AiErrorCategory.RateLimited)]
    [InlineData(500, AiErrorCategory.Transient)]
    [InlineData(503, AiErrorCategory.Transient)]
    public async Task Ollama_errors_map_onto_the_gateway_taxonomy(int status, AiErrorCategory expected)
    {
        var (provider, _) = Build("""{"error":"echo of My journal"}""", (HttpStatusCode)status);
        var act = () => provider.GetChatClient(Chat).GetResponseAsync(Messages(), null, Ct);
        var ex = (await act.Should().ThrowAsync<AiProviderException>()).Which;
        ex.Category.Should().Be(expected);
        ex.Message.Should().StartWith($"Ollama {status}").And.NotContain("journal");
    }

    [Fact]
    public async Task A_stopped_server_is_transient()
    {
        var provider = new OllamaProvider(new Monitor(new AiOptions()), new Handler(_ => throw new HttpRequestException("refused")));
        (await CategoryOf(() => provider.GetChatClient(Chat).GetResponseAsync(Messages(), null, Ct))).Should().Be(AiErrorCategory.Transient);
    }

    [Fact]
    public async Task Through_the_gateway_private_text_reaches_only_ollama_and_the_embed_purpose_is_passed_on()
    {
        var vector = string.Join(',', Enumerable.Repeat("0.1", 768));
        var options = new AiOptions();
        var handler = new Handler(path => Json(HttpStatusCode.OK, path switch
        {
            "/api/show" => Local,
            "/api/embed" => $$"""{"embeddings":[[{{vector}}]]}""",
            _ => Ok,
        }));
        var cloud = new FakeProvider("Gemini");
        var settings = new Dictionary<string, string?>
        {
            ["Ai:Providers:Gemini:Enabled"] = "true", ["Ai:Providers:Gemini:ApiKey"] = "test-key-not-real",
            ["Ai:Providers:Ollama:Enabled"] = "true", ["Ai:Providers:Ollama:IsLocal"] = "true", ["Ai:Providers:Ollama:Endpoint"] = "http://127.0.0.1:11434",
            ["Ai:Routing:summarise.private:0"] = "Gemini", ["Ai:Routing:summarise.private:1"] = "Ollama", ["Ai:Routing:embed:0"] = "Ollama",
        };
        var services = new ServiceCollection().AddLogging();
        services.AddAiOptions(new ConfigurationBuilder().AddInMemoryCollection(settings).Build());
        services.AddSingleton<IModelRegistry>(new StaticModelRegistry(
            [TestModels.Chat("Gemini", "cloud"), TestModels.Chat("Ollama", Chat, context: 8192), TestModels.Embedding("Ollama", Embed)]));
        services.AddSingleton<IAiProvider>(cloud);
        services.AddSingleton<IAiProvider>(new OllamaProvider(new Monitor(options), handler));
        services.AddAiGatewayCore();
        var gateway = services.BuildServiceProvider().GetRequiredService<IAiGateway>();
        var caller = new AiCaller(null, "test");

        var summary = await gateway.CompleteAsync(new AiChatRequest(AiTasks.SummarisePrivate, DataClass.UserContentPrivate, caller, "Summarise.", [new(AiRole.User, "My journal")]), Ct);
        var embedded = await gateway.EmbedAsync(new AiEmbedRequest(AiTasks.Embed, DataClass.UserContentPrivate, caller, ["temple"], EmbedPurpose.Query), Ct);

        summary.Meta!.Provider.Should().Be("Ollama");
        cloud.Calls.Should().BeEmpty("private text may not go to a cloud provider without consent");
        embedded.Value!.Single().Length.Should().Be(768);
        handler.Seen[^1].Body.Should().Contain("search_query: temple");
    }
}
