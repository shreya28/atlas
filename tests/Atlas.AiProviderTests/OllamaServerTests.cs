using Atlas.AI;
using Atlas.AI.Configuration;
using Atlas.AI.Contracts;
using Atlas.AI.Gateway;
using Atlas.AI.Providers.Ollama;
using Atlas.AI.Registry;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Atlas.AiProviderTests;

/// <summary>
/// A real Ollama server. ATLAS_OLLAMA chooses it: "container" starts one and downloads the shipped models (about
/// 6 GB with the image; the Ollama workflow in CI does this), and an address such as http://127.0.0.1:11434 uses
/// a server that is already running. Unset, these tests skip.
/// </summary>
public sealed class OllamaServer : IAsyncLifetime
{
    public const string Version = "0.40.25";
    private IContainer? container;

    public Uri? Endpoint { get; private set; }

    public async ValueTask InitializeAsync()
    {
        var where = Environment.GetEnvironmentVariable("ATLAS_OLLAMA");
        if (string.IsNullOrWhiteSpace(where)) return;
        if (where != "container")
        {
            Endpoint = new Uri(where);
            return;
        }
        container = new ContainerBuilder($"ollama/ollama:{Version}")
            .WithPortBinding(11434, assignRandomHostPort: true)
            .WithEnvironment("OLLAMA_NO_CLOUD", "1")
            .WithWaitStrategy(Wait.ForUnixContainer().UntilHttpRequestIsSucceeded(r => r.ForPort(11434).ForPath("/api/version")))
            .Build();
        await container.StartAsync();
        foreach (var model in new[] { "nomic-embed-text:v1.5", "granite4.1:3b" })
        {
            var pulled = await container.ExecAsync(["ollama", "pull", model]);
            pulled.ExitCode.Should().Be(0, $"{model} must download: {pulled.Stderr}");
        }
        Endpoint = new Uri($"http://127.0.0.1:{container.GetMappedPublicPort(11434)}");
    }

    public async ValueTask DisposeAsync()
    {
        if (container is not null) await container.DisposeAsync();
    }
}

public sealed class OllamaServerTests(OllamaServer server) : IClassFixture<OllamaServer>
{
    private static readonly AiCaller Caller = new(null, "test");
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>The real gateway with the shipped ai.json, so the shipped models, routing and timeouts are what is tested.</summary>
    private ServiceProvider Services()
    {
        Assert.SkipWhen(server.Endpoint is null, "Set ATLAS_OLLAMA to \"container\" or a server address to run this.");
        var services = new ServiceCollection().AddLogging();
        services.AddAiOptions(new ConfigurationBuilder().AddAtlasAiSettings()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Ai:Providers:Ollama:Endpoint"] = server.Endpoint!.ToString() }).Build());
        services.AddSingleton<IModelRegistry>(new StaticModelRegistry(
        [
            new() { Provider = "Ollama", ModelId = "nomic-embed-text:v1.5", EmbeddingDimension = 768, FreeTierEligible = true },
            new() { Provider = "Ollama", ModelId = "granite4.1:3b", ContextWindow = 8192, StructuredOutput = StructuredOutputSupport.NativeSchema, FreeTierEligible = true },
        ]));
        services.AddSingleton<IAiProvider, OllamaProvider>();
        services.AddAiGatewayCore();
        return services.BuildServiceProvider();
    }

    private static float Similarity(ReadOnlyMemory<float> a, ReadOnlyMemory<float> b)
    {
        var sum = 0f;
        for (var i = 0; i < a.Length; i++) sum += a.Span[i] * b.Span[i];
        return sum;
    }

    [Fact]
    public async Task Private_text_is_embedded_locally_and_a_question_finds_the_right_text()
    {
        await using var services = Services();
        var gateway = services.GetRequiredService<IAiGateway>();

        var documents = await gateway.EmbedAsync(new AiEmbedRequest(AiTasks.Embed, DataClass.UserContentPrivate, Caller,
            ["The Meenakshi Amman Temple in Madurai has tall carved towers.", "Pack sunscreen and swimwear for the beach in Goa.", "The night train to Delhi leaves at nine."], EmbedPurpose.Document), Ct);
        var query = await gateway.EmbedAsync(new AiEmbedRequest(AiTasks.Embed, DataClass.UserContentPrivate, Caller,
            ["Which old temple can I visit?"], EmbedPurpose.Query), Ct);

        documents.Failure.Should().BeNull();
        documents.Value!.Should().HaveCount(3).And.OnlyContain(v => v.Length == 768);
        var scores = documents.Value!.Select(d => Similarity(d, query.Value![0])).ToList();
        scores.IndexOf(scores.Max()).Should().Be(0);
        Similarity(documents.Value![0], documents.Value![0]).Should().BeApproximately(1f, 0.001f, "vectors are unit length");
    }

    [Fact]
    public async Task Text_longer_than_the_model_allows_is_refused_not_cut()
    {
        await using var services = Services();
        var result = await services.GetRequiredService<IAiGateway>().EmbedAsync(new AiEmbedRequest(AiTasks.Embed, DataClass.Public, Caller,
            [string.Concat(Enumerable.Repeat("temple ", 9000))], EmbedPurpose.Document), Ct);
        result.Failure!.Category.Should().Be(AiErrorCategory.InvalidRequest);
    }

    [Fact]
    public async Task A_model_that_is_not_installed_is_transient()
    {
        await using var services = Services();
        var provider = services.GetServices<IAiProvider>().Single();
        var act = () => provider.GetChatClient("atlas-no-such-model:1b").GetResponseAsync([new(Microsoft.Extensions.AI.ChatRole.User, "x")], null, Ct);
        (await act.Should().ThrowAsync<AiProviderException>()).Which.Category.Should().Be(AiErrorCategory.Transient);
    }

    private sealed record Sorted(string City, bool MentionsFood);

    // The chat model needs about 3 GB of free memory, so it runs only where the test starts its own server.
    private static void NeedsChatModel() =>
        Assert.SkipWhen(Environment.GetEnvironmentVariable("ATLAS_OLLAMA") != "container", "Runs the 2.1 GB chat model; set ATLAS_OLLAMA=container.");

    [Fact]
    public async Task The_chat_model_answers_private_and_structured_requests()
    {
        NeedsChatModel();
        await using var services = Services();
        var gateway = services.GetRequiredService<IAiGateway>();

        var summary = await gateway.CompleteAsync(new AiChatRequest(AiTasks.SummarisePrivate, DataClass.UserContentPrivate, Caller,
            "Summarise the journal entry in one short sentence.", [new(AiRole.User, "We walked through the Madurai flower market, then ate jigarthanda by the temple.")], MaxOutputTokens: 80), Ct);
        summary.Failure.Should().BeNull();
        summary.Meta!.Provider.Should().Be("Ollama");
        TestContext.Current.SendDiagnosticMessage($"summary: {summary.Meta.LatencyMs} ms, {summary.Meta.InputTokens} in, {summary.Meta.OutputTokens} out");

        var sorted = await gateway.CompleteStructuredAsync<Sorted>(new AiChatRequest(AiTasks.ClassifyReport, DataClass.UserContentPrivate, Caller,
            "Read the note. Give the city it is about and whether it mentions food.", [new(AiRole.User, "Great dosa in Madurai today.")], MaxOutputTokens: 80, Temperature: 0), Ct);
        sorted.Failure.Should().BeNull();
        sorted.Value!.City.Should().Contain("Madurai");
        sorted.Value.MentionsFood.Should().BeTrue();
    }

    [Fact]
    public async Task A_chat_longer_than_the_context_window_is_refused_not_cut()
    {
        NeedsChatModel();
        await using var services = Services();
        var result = await services.GetRequiredService<IAiGateway>().CompleteAsync(new AiChatRequest(AiTasks.SummarisePrivate, DataClass.Public, Caller,
            "Summarise.", [new(AiRole.User, string.Concat(Enumerable.Repeat("temple ", 20_000)))], MaxOutputTokens: 20), Ct);
        result.Failure!.Category.Should().Be(AiErrorCategory.InvalidRequest);
    }
}
