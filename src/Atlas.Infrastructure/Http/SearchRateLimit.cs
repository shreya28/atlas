namespace Atlas.Infrastructure.Http;

public static class SearchRateLimit
{
    /// <summary>For endpoints that use the search index (RateLimiting:SearchPermitPerMinute).</summary>
    public const string Policy = "search";
}
