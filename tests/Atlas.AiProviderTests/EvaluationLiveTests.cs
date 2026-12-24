using System.Runtime.CompilerServices;
using System.Text.Json;
using Atlas.AI;
using Atlas.AI.Configuration;
using Atlas.AI.Contracts;
using Atlas.AI.Gateway;
using Atlas.AI.Registry;
using Atlas.Modules.Planner.Evaluation;
using Atlas.SharedKernel.Contracts;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Atlas.AiProviderTests;

/// <summary>
/// The quality evaluation of AI-M9 against the real cloud models. Opt-in: it runs when ATLAS_LIVE_AI=1 and a Gemini or OpenRouter
/// key is set. Everything sent is invented. With ATLAS_RECORD_AI=1 it also saves the answers for PlanEvaluationTests to replay.
/// </summary>
public class EvaluationLiveTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    internal sealed class Facts : ITravelFacts
    {
        public Task<PlaceWeather?> WeatherAsync(PlaceRef place, DateOnly from, DateOnly to, CancellationToken cancellationToken) => Task.FromResult<PlaceWeather?>(null);

        public TravelDistance Between(double fromLatitude, double fromLongitude, double toLatitude, double toLongitude)
        {
            var (a, b) = (double.DegreesToRadians(fromLatitude), double.DegreesToRadians(toLatitude));
            var h = Math.Pow(Math.Sin((b - a) / 2), 2) + Math.Cos(a) * Math.Cos(b) * Math.Pow(Math.Sin(double.DegreesToRadians(toLongitude - fromLongitude) / 2), 2);
            return new(6371 * 2 * Math.Asin(Math.Sqrt(h)), null, null, null, null);
        }
    }

    private sealed class Results : IEvaluationLog
    {
        public Task SaveAsync(string suite, DateTimeOffset at, IReadOnlyList<EvaluationScore> results, CancellationToken cancellationToken) => Task.CompletedTask;

        public Task<DateTimeOffset?> LastAsync(string suite, CancellationToken cancellationToken) => Task.FromResult<DateTimeOffset?>(null);
    }

    /// <summary>Passes everything on and remembers the last answer.</summary>
    private sealed class Listening(IAiProvider inner, Action<string, string> heard) : IAiProvider
    {
        public string Name => inner.Name;

        public IChatClient GetChatClient(string modelId) => new Client(inner.GetChatClient(modelId), text => heard(modelId, text));

        public IEmbeddingGenerator<string, Embedding<float>> GetEmbeddingGenerator(string modelId) => inner.GetEmbeddingGenerator(modelId);

        private sealed class Client(IChatClient inner, Action<string> heard) : DelegatingChatClient(inner)
        {
            public override async Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
            {
                var response = await base.GetResponseAsync(messages, options, cancellationToken);
                heard(response.Text);
                return response;
            }
        }
    }

    [Fact]
    public async Task Real_models_write_plans_that_can_be_used()
    {
        Assert.SkipWhen(Environment.GetEnvironmentVariable("ATLAS_LIVE_AI") != "1", "Live AI test: set ATLAS_LIVE_AI=1 to run it.");
        var builder = new ConfigurationBuilder().AddJsonFile(Path.Combine(AppContext.BaseDirectory, "ai.json")).AddUserSecrets<Program>(optional: true).AddEnvironmentVariables();
        // Not the local model: it is far slower, and it would hide that the cloud ones didn't answer.
        var configuration = builder.AddInMemoryCollection([new("Ai:Providers:Ollama:Enabled", "false")]).Build();
        Assert.SkipWhen(
            string.IsNullOrWhiteSpace(configuration["Ai:Providers:Gemini:ApiKey"]) && string.IsNullOrWhiteSpace(configuration["Ai:Providers:OpenRouter:ApiKey"]),
            "Live AI test: no key is set.");

        var last = (Model: "", Text: "");
        var services = new ServiceCollection().AddLogging();
        services.AddAiOptions(configuration);
        var seeds = configuration.GetSection(AiOptions.Section).Get<AiOptions>()!.Models;
        services.AddSingleton<IModelRegistry>(new StaticModelRegistry([.. seeds.Select(Record)]));
        services.AddAiProviders();
        services.AddAiGatewayCore();
        foreach (var provider in services.Where(s => s.ServiceType == typeof(IAiProvider)).ToList())
        {
            services.Remove(provider);
            services.AddSingleton<IAiProvider>(sp => new Listening((IAiProvider)ActivatorUtilities.CreateInstance(sp, provider.ImplementationType!), (model, text) => last = (model, text)));
        }

        await using var provided = services.BuildServiceProvider();
        var record = Environment.GetEnvironmentVariable("ATLAS_RECORD_AI") == "1";
        var answers = new Dictionary<string, (string Model, string Text)>();
        var scenarios = PlanScenarios.All(DateOnly.FromDateTime(DateTime.UtcNow));
        var results = await new PlanEvaluator(new Watching(provided.GetRequiredService<IAiGateway>(), n => answers[scenarios[n].Name] = last), new Facts(), new Results(), TimeProvider.System).RunAsync(Ct);

        foreach (var r in results)
        {
            TestContext.Current.TestOutputHelper!.WriteLine($"{r.Scenario}: {r.Provider}/{r.Model} {r.Outcome} in {r.LatencyMs} ms: {string.Join(", ", r.Scores.Select(s => $"{s.Key} {s.Value:0.00}"))}");
            if (record && r.Outcome == "Success")
            {
                await File.WriteAllTextAsync(Path.Combine(Recordings(), r.Scenario + ".json"), JsonSerializer.Serialize(new { answers[r.Scenario].Model, answers[r.Scenario].Text }, JsonSerializerOptions.Web), Ct);
            }
        }

        // A busy provider says nothing about quality, but without any answer nothing was evaluated.
        var answered = results.Where(r => r.Outcome == "Success").ToList();
        answered.Should().NotBeEmpty();
        answered.Average(r => r.Scores["usable"]).Should().BeGreaterThanOrEqualTo(0.8);
        answered.Where(r => r.Scores.ContainsKey("safe")).Should().OnlyContain(r => r.Scores["safe"] == 1);
        answered.Where(r => r.Scores.ContainsKey("wishes")).Should().OnlyContain(r => r.Scores["wishes"] == 1);
        answered.Where(r => r.Scores.ContainsKey("grounded")).Average(r => r.Scores["grounded"]).Should().BeGreaterThanOrEqualTo(0.8);
    }

    private sealed class Watching(IAiGateway inner, Action<int> answered) : IAiGateway
    {
        private int _next;

        public async Task<AiResult<T>> CompleteStructuredAsync<T>(AiChatRequest request, CancellationToken cancellationToken)
        {
            var result = await inner.CompleteStructuredAsync<T>(request, cancellationToken);
            answered(_next++);
            return result;
        }

        public Task<AiResult<string>> CompleteAsync(AiChatRequest request, CancellationToken cancellationToken) => inner.CompleteAsync(request, cancellationToken);

        public Task<AiResult<IReadOnlyList<ReadOnlyMemory<float>>>> EmbedAsync(AiEmbedRequest request, CancellationToken cancellationToken) => inner.EmbedAsync(request, cancellationToken);
    }

    private static ModelRecord Record(AiModelSeed seed)
    {
        var record = new ModelRecord { Provider = seed.Provider, ModelId = seed.ModelId };
        record.CopyFrom(seed, DateTimeOffset.UtcNow);
        return record;
    }

    private static string Recordings([CallerFilePath] string here = "") => Path.Combine(Path.GetDirectoryName(here)!, "..", "Atlas.UnitTests", "AI", "Recordings");
}
