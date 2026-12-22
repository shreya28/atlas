using Atlas.AI.Configuration;
using Atlas.AI.Contracts;
using Atlas.AI.Gateway;
using Atlas.AI.Registry;
using Microsoft.Extensions.AI;

namespace Atlas.UnitTests.AI;

/// <summary>A provider adapter that answers from a script, so routing can be tested without any network.</summary>
internal sealed class FakeProvider(string name) : IAiProvider
{
    private readonly Queue<Func<string, string>> chat = new();

    public string Name { get; } = name;

    /// <summary>Every model this provider was asked to use, in order.</summary>
    public List<string> Calls { get; } = [];

    /// <summary>What the last chat call was sent, to check prompts and options.</summary>
    public (IReadOnlyList<ChatMessage> Messages, ChatOptions? Options)? LastChat { get; private set; }

    public int EmbeddingDimension { get; set; } = 768;

    public FakeProvider Answers(string text) => Then(_ => text);

    public FakeProvider Fails(AiErrorCategory category) => Then(_ => throw new AiProviderException(category, $"{Name} failed: {category}"));

    public FakeProvider Throws(Exception exception) => Then(_ => throw exception);

    public FakeProvider Hangs() => Then(_ => throw new HangMarker());

    public FakeProvider Then(Func<string, string> step)
    {
        chat.Enqueue(step);
        return this;
    }

    public IChatClient GetChatClient(string modelId) => new Client(this, modelId);

    public IEmbeddingGenerator<string, Embedding<float>> GetEmbeddingGenerator(string modelId) => new Embedder(this, modelId);

    private sealed class HangMarker : Exception;

    private sealed class Client(FakeProvider owner, string model) : IChatClient
    {
        public async Task<ChatResponse> GetResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
        {
            owner.Calls.Add(model);
            owner.LastChat = ([.. messages], options);
            var step = owner.chat.Count > 0 ? owner.chat.Dequeue() : _ => "ok";
            string text;
            try
            {
                text = step(model);
            }
            catch (HangMarker)
            {
                await Task.Delay(Timeout.Infinite, cancellationToken);
                throw;
            }
            if (text == "<filtered>")
                return new ChatResponse(new ChatMessage(ChatRole.Assistant, "")) { FinishReason = ChatFinishReason.ContentFilter };
            return new ChatResponse(new ChatMessage(ChatRole.Assistant, text)) { Usage = new UsageDetails { InputTokenCount = 10, OutputTokenCount = 5 } };
        }

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose()
        {
        }
    }

    private sealed class Embedder(FakeProvider owner, string model) : IEmbeddingGenerator<string, Embedding<float>>
    {
        public Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(IEnumerable<string> values, EmbeddingGenerationOptions? options = null, CancellationToken cancellationToken = default)
        {
            owner.Calls.Add(model);
            var list = values.Select(_ => new Embedding<float>(new float[owner.EmbeddingDimension])).ToList();
            return Task.FromResult(new GeneratedEmbeddings<Embedding<float>>(list));
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose()
        {
        }
    }
}

internal sealed class FixedConsent(AiConsent consent) : IAiConsentReader
{
    public List<(Guid User, string Feature)> Asked { get; } = [];

    public Task<AiConsent> GetAsync(Guid userId, string feature, CancellationToken cancellationToken)
    {
        Asked.Add((userId, feature));
        return Task.FromResult(consent);
    }
}

/// <summary>Model records for tests. These are made-up test models, not real provider facts.</summary>
internal static class TestModels
{
    public static ModelRecord Chat(string provider, string model, int context = 128_000, StructuredOutputSupport structured = StructuredOutputSupport.NativeSchema, bool free = true, ModelStatus status = ModelStatus.Active) =>
        new() { Provider = provider, ModelId = model, ContextWindow = context, StructuredOutput = structured, FreeTierEligible = free, Status = status };

    public static ModelRecord Embedding(string provider, string model, int dimension = 768) =>
        new() { Provider = provider, ModelId = model, EmbeddingDimension = dimension, FreeTierEligible = true, Status = ModelStatus.Active };
}
