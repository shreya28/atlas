namespace Atlas.Infrastructure.Http;

/// <summary>Shared names for what only admins may do.</summary>
public static class AdminRules
{
    /// <summary>Authorisation policy: the Admin role. Moderators don't have it.</summary>
    public const string Policy = "admins";
}
