using System.Text.Json;
using System.Text.Json.Nodes;
using Atlas.AI.Contracts;
using Atlas.AI.Gateway;
using Microsoft.Extensions.AI;

namespace Atlas.AI.Providers.Ollama;

/// <summary>One local embedding model. Vectors come back in the order of the texts, already unit length.</summary>
internal sealed class OllamaEmbeddingGenerator(OllamaProvider provider, string modelId) : IEmbeddingGenerator<string, Embedding<float>>
{
    /// <summary>Key in AdditionalProperties for the <see cref="EmbedPurpose"/> of the texts.</summary>
    public const string PurposeProperty = "atlas.embed.purpose";

    public async Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(IEnumerable<string> values, EmbeddingGenerationOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(values);
        var model = options?.ModelId ?? modelId;
        var purpose = options?.AdditionalProperties?.TryGetValue(PurposeProperty, out var p) == true && p is EmbedPurpose given ? given : EmbedPurpose.Document;
        var prefix = Prefix(model, purpose);
        var inputs = new JsonArray([.. values.Select(v => (JsonNode?)JsonValue.Create(prefix + v))]);
        await provider.EnsureLocalAsync(model, cancellationToken).ConfigureAwait(false);

        // truncate off: half an embedded text would look fine and quietly never be found.
        var body = new JsonObject { ["model"] = model, ["input"] = inputs, ["truncate"] = false };
        using var json = await provider.PostAsync("api/embed", body, cancellationToken).ConfigureAwait(false);
        return Parse(json.RootElement);
    }

    /// <summary>nomic-embed-text is trained with a task prefix on every text; without it, search quality drops.</summary>
    internal static string Prefix(string model, EmbedPurpose purpose) =>
        !model.StartsWith("nomic-embed-text", StringComparison.OrdinalIgnoreCase) ? ""
        : purpose == EmbedPurpose.Query ? "search_query: " : "search_document: ";

    internal static GeneratedEmbeddings<Embedding<float>> Parse(JsonElement root)
    {
        if (!root.TryGetProperty("embeddings", out var rows) || rows.ValueKind != JsonValueKind.Array) throw Malformed();
        var result = new GeneratedEmbeddings<Embedding<float>>();
        foreach (var row in rows.EnumerateArray())
        {
            if (row.ValueKind != JsonValueKind.Array) throw Malformed();
            var vector = new float[row.GetArrayLength()];
            var i = 0;
            foreach (var number in row.EnumerateArray())
            {
                if (number.ValueKind != JsonValueKind.Number || !number.TryGetSingle(out var value) || !float.IsFinite(value)) throw Malformed();
                vector[i++] = value;
            }
            result.Add(new Embedding<float>(vector));
        }
        if (root.TryGetProperty("prompt_eval_count", out var count) && count.ValueKind == JsonValueKind.Number && count.TryGetInt64(out var tokens))
            result.Usage = new UsageDetails { InputTokenCount = tokens, TotalTokenCount = tokens };
        return result;
    }

    private static AiProviderException Malformed() => new(AiErrorCategory.MalformedOutput, "Ollama returned malformed embeddings.");

    public object? GetService(Type serviceType, object? serviceKey = null) =>
        serviceKey is null && serviceType == typeof(EmbeddingGeneratorMetadata) ? new EmbeddingGeneratorMetadata(OllamaProvider.ProviderName, null, modelId)
        : serviceKey is null && serviceType.IsInstanceOfType(this) ? this
        : null;

    public void Dispose()
    {
        // The HttpClient belongs to OllamaProvider.
    }
}
