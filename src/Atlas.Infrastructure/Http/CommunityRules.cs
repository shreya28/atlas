namespace Atlas.Infrastructure.Http;

public static class CommunityRules
{
    /// <summary>Rate limit for posting, commenting, following and reporting, by person (RateLimiting:CommunityPermitPerMinute).</summary>
    public const string RateLimitPolicy = "community";

    /// <summary>Authorisation policy for the moderation queue.</summary>
    public const string ModeratorsPolicy = "moderators";
}
