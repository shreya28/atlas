namespace Atlas.Modules.Identity.Features;

/// <summary>The signed-in person's own account, as the web client sees it.</summary>
public sealed record MeResponse(
    Guid Id,
    string Email,
    DateTimeOffset MemberSince,
    ProfileResponse Profile,
    PreferencesResponse Preferences,
    IReadOnlyList<string> Roles);

public sealed record ProfileResponse(
    string DisplayName,
    string? Handle,
    string? Bio,
    string? HomeCity,
    string Visibility,
    bool Discoverable,
    string? AvatarUrl);

public sealed record PreferencesResponse(string? Currency, string DistanceUnit, IReadOnlyList<string> TravelStyles);

/// <summary>What anyone may see of a public profile.</summary>
public sealed record PublicProfileResponse(string DisplayName, string Handle, string? Bio, string? HomeCity, string? AvatarUrl);

/// <summary>Answer to "who is signed in?". Always 200 so the client never logs an error for anonymous visitors.</summary>
public sealed record SessionResponse(bool Authenticated, MeResponse? User);

public sealed record AcceptedResponse(string Message);

public sealed record CsrfResponse(string Token);
