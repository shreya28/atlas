namespace Atlas.AI.Contracts;

/// <summary>
/// How sensitive the data in a request is. The policy step uses it to decide which providers may see it
/// (docs/AI_ARCHITECTURE.md §6).
/// </summary>
public enum DataClass
{
    /// <summary>Catalogue and other published content. Any enabled provider.</summary>
    Public,

    /// <summary>Trip preferences, dates, budget, place names. Cloud providers only after the AI processing notice.</summary>
    UserContentLow,

    /// <summary>Journal text, documents, photos, other people's data. Local models only, unless the person consents to cloud processing for the feature.</summary>
    UserContentPrivate,
}

/// <summary>The task names the gateway knows. Each has capability requirements and a configured provider order.</summary>
public static class AiTasks
{
    public const string ItineraryGenerate = "itinerary.generate";
    public const string ItineraryEdit = "itinerary.edit";
    public const string TripAssist = "trip.assist";
    public const string SummarisePrivate = "summarise.private";
    public const string ClassifyReport = "classify.report";
    public const string Embed = "embed";
}

/// <summary>Who is asking, and from which feature (consent is given per feature). A null user is a guest.</summary>
public sealed record AiCaller(Guid? UserId, string Feature);

public enum AiRole
{
    User,
    Assistant,
}

public sealed record AiMessage(AiRole Role, string Text);

/// <summary>A chat completion. The system prompt is written by Atlas; anything a person or a document wrote goes in messages, wrapped with <see cref="UntrustedContent"/>.</summary>
public sealed record AiChatRequest(
    string Task,
    DataClass DataClass,
    AiCaller Caller,
    string SystemPrompt,
    IReadOnlyList<AiMessage> Messages,
    int? MaxOutputTokens = null,
    float? Temperature = null);

/// <summary>What the texts are for. Search models embed stored texts and search queries differently, so the caller must say which.</summary>
public enum EmbedPurpose
{
    /// <summary>Text that is stored and searched later.</summary>
    Document,

    /// <summary>What a person is searching for.</summary>
    Query,
}

/// <param name="Model">"Provider/model" when only that one will do, because the vectors are compared with others it made. Null lets the gateway choose.</param>
public sealed record AiEmbedRequest(string Task, DataClass DataClass, AiCaller Caller, IReadOnlyList<string> Inputs, EmbedPurpose Purpose, string? Model = null);

/// <summary>A person's AI choices for one feature, as recorded by the product (M6 records them; until then nobody has consented).</summary>
public sealed record AiConsent(bool ProcessingNoticeAcknowledged, bool CloudForPrivateData)
{
    public static AiConsent None { get; } = new(false, false);
}

/// <summary>Reads consent. The gateway asks for it on every request that carries user data.</summary>
public interface IAiConsentReader
{
    Task<AiConsent> GetAsync(Guid userId, string feature, CancellationToken cancellationToken);
}
