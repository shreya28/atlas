using Atlas.AI.Configuration;
using Atlas.AI.Contracts;
using Atlas.AI.Providers.OpenRouter;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Options;

namespace Atlas.IntegrationTests;

/// <summary>
/// Calls the real OpenRouter API, free (:free) models only. Opt-in only: it runs when ATLAS_LIVE_AI=1 and a key is set (environment or the
/// API's user secrets), so CI and everyday runs never spend quota or send anything to OpenRouter. It sends only a
/// made-up public question, never user data.
/// </summary>
public class OpenRouterLiveTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string? LiveKey()
    {
        if (Environment.GetEnvironmentVariable("ATLAS_LIVE_AI") != "1") return null;
        var configuration = new ConfigurationBuilder().AddUserSecrets<Program>(optional: true).AddEnvironmentVariables().Build();
        return configuration["Ai:Providers:OpenRouter:ApiKey"];
    }

    private sealed class Fixed(AiOptions value) : IOptionsMonitor<AiOptions>
    {
        public AiOptions CurrentValue => value;
        public AiOptions Get(string? name) => value;
        public IDisposable? OnChange(Action<AiOptions, string?> listener) => null;
    }

    private static readonly System.Text.Json.JsonSerializerOptions Web = new(System.Text.Json.JsonSerializerDefaults.Web);

    private sealed record Sights(string City, List<string> Places);

    [Theory]
    [InlineData("nvidia/nemotron-3.5-super-vl:free")]
    [InlineData("z-ai/glm-5.3:free")]
    [InlineData("google/gemma-4-31b-it:free")]
    public async Task A_real_structured_request_is_answered(string model)
    {
        var key = LiveKey();
        Assert.SkipWhen(string.IsNullOrWhiteSpace(key), "Live AI test: set ATLAS_LIVE_AI=1 and an OpenRouter key to run it.");

        var options = new AiOptions();
        options.Providers["OpenRouter"] = new AiProviderOptions { Enabled = true, ApiKey = key };
        using var provider = new OpenRouterProvider(new Fixed(options));
        var schema = AIJsonUtilities.CreateJsonSchema(typeof(Sights), serializerOptions: Web);

        var response = await provider.GetChatClient(model).GetResponseAsync(
            [new(ChatRole.System, "Answer in JSON only."), new(ChatRole.User, "Name three well-known sights in Madurai, India.")],
            new ChatOptions { MaxOutputTokens = 4096, ResponseFormat = ChatResponseFormat.ForJsonSchema(schema, "Sights") },
            Ct);

        var sights = System.Text.Json.JsonSerializer.Deserialize<Sights>(response.Text, Web);
        sights!.Places.Should().NotBeEmpty();
        response.Usage!.InputTokenCount.Should().BeGreaterThan(0);
        if (response.AdditionalProperties?.TryGetValue(OpenRouterChatClient.CostProperty, out var cost) == true)
            cost.Should().Be(0m, "a free model must not cost anything");
        TestContext.Current.SendDiagnosticMessage($"{model}: answered by {response.ModelId}, {response.Usage.InputTokenCount} in / {response.Usage.OutputTokenCount} out, finish {response.FinishReason}");
    }
}
