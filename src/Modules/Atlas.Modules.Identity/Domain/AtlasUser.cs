using Microsoft.AspNetCore.Identity;

namespace Atlas.Modules.Identity.Domain;

/// <summary>An Atlas account. Email is the sign-in name; everything else a person sees lives on <see cref="Profile"/>.</summary>
public sealed class AtlasUser : IdentityUser<Guid>
{
    public DateTimeOffset CreatedAt { get; set; }

    public UserProfile Profile { get; set; } = null!;

    public UserPreferences Preferences { get; set; } = null!;

    public List<UserConsent> Consents { get; } = [];
}

public enum ProfileVisibility
{
    /// <summary>Only the owner can see the profile. The default: nothing is public until the person chooses.</summary>
    Private,
    Public,
}

public sealed class UserProfile
{
    public Guid UserId { get; set; }

    public required string DisplayName { get; set; }

    /// <summary>Unique, case-insensitive public name (citext). Optional until the person makes the profile public.</summary>
    public string? Handle { get; set; }

    public string? Bio { get; set; }

    /// <summary>Free text for now; becomes a reference to the destinations catalogue in M3.</summary>
    public string? HomeCity { get; set; }

    public ProfileVisibility Visibility { get; set; } = ProfileVisibility.Private;

    /// <summary>Whether a public profile is also listed under Travellers, with its travel styles. Only when asked for.</summary>
    public bool Discoverable { get; set; }

    public string? AvatarBlobName { get; set; }

    public DateTimeOffset? AvatarUpdatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
}

public enum DistanceUnit
{
    Kilometres,
    Miles,
}

public sealed class UserPreferences
{
    public Guid UserId { get; set; }

    /// <summary>ISO 4217 home currency, or null until the person picks one.</summary>
    public string? Currency { get; set; }

    public DistanceUnit DistanceUnit { get; set; } = DistanceUnit.Kilometres;

    public List<string> TravelStyles { get; set; } = [];

    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>A record of what the person agreed to and when (DPDP Act 2023: consent must be demonstrable).</summary>
public sealed class UserConsent
{
    public Guid Id { get; set; }

    public Guid UserId { get; set; }

    public required string ConsentType { get; set; }

    public required string Version { get; set; }

    public DateTimeOffset GrantedAt { get; set; }

    public DateTimeOffset? RevokedAt { get; set; }
}

public static class ConsentTypes
{
    public const string Terms = "terms";
    public const string Privacy = "privacy";
}

public static class AtlasRoles
{
    public const string User = "User";
    public const string Moderator = "Moderator";
    public const string Admin = "Admin";
}
