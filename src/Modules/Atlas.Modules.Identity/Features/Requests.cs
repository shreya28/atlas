namespace Atlas.Modules.Identity.Features;

// Request bodies. The signed-in user's id always comes from the session, never from the body.
public sealed record RegisterRequest(string Email, string Password, string DisplayName, bool AcceptTerms);

public sealed record VerifyEmailRequest(Guid UserId, string Token);

public sealed record EmailRequest(string Email);

public sealed record SignInRequest(string Email, string Password, bool RememberMe);

public sealed record ResetPasswordRequest(Guid UserId, string Token, string NewPassword);

public sealed record ChangePasswordRequest(string CurrentPassword, string NewPassword);

public sealed record UpdateProfileRequest(string DisplayName, string? Handle, string? Bio, string? HomeCity, string Visibility, bool Discoverable = false);

public sealed record UpdatePreferencesRequest(string? Currency, string DistanceUnit, IReadOnlyList<string> TravelStyles);

public sealed record DeleteAccountRequest(string Password);
