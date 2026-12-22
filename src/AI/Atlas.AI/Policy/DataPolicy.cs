using Atlas.AI.Contracts;

namespace Atlas.AI.Policy;

public sealed record PolicyDecision(bool Allowed, string Reason);

/// <summary>
/// Which providers may see which data (docs/AI_ARCHITECTURE.md §6). Free cloud tiers may keep prompts to improve
/// their products and let people review them, so anything a person wrote stays on local models unless they agreed.
/// </summary>
public static class DataPolicy
{
    public static PolicyDecision Decide(DataClass dataClass, AiConsent consent, bool providerIsLocal)
    {
        ArgumentNullException.ThrowIfNull(consent);
        if (providerIsLocal) return new(true, "Local model: data stays on Atlas infrastructure.");

        return dataClass switch
        {
            DataClass.Public => new(true, "Public data may go to any enabled provider."),
            DataClass.UserContentLow when consent.ProcessingNoticeAcknowledged => new(true, "The person has seen the AI processing notice."),
            DataClass.UserContentLow => new(false, "Cloud providers need the AI processing notice to have been shown first."),
            DataClass.UserContentPrivate when consent.CloudForPrivateData => new(true, "The person agreed to cloud processing for this feature."),
            DataClass.UserContentPrivate => new(false, "Private data stays on local models without the person's consent."),
            _ => new(false, "Unknown data class."),
        };
    }
}
