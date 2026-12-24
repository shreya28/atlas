using Atlas.Modules.Identity.Domain;
using Atlas.Modules.Identity.Emails;
using Atlas.Modules.Identity.Security;
using Atlas.SharedKernel.Auditing;
using Atlas.SharedKernel.Domain;
using Atlas.SharedKernel.Messaging;
using Atlas.SharedKernel.Results;
using Atlas.SharedKernel.Time;
using FluentValidation;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;

namespace Atlas.Modules.Identity.Features.Auth;

public sealed class ConsentOptions
{
    /// <summary>Version of the terms and privacy notice a new account agrees to. Bump it when either text changes.</summary>
    public string CurrentVersion { get; set; } = "2026-12-23";
}

internal static class AuthErrors
{
    public static readonly Error InvalidCredentials = new("auth.invalid_credentials", "That email and password don’t match an account.", ErrorKind.Unauthorized);
    public static readonly Error LockedOut = new("auth.locked_out", "Too many attempts. Try again in 15 minutes, or reset your password.", ErrorKind.Forbidden);
    public static readonly Error EmailNotVerified = new("auth.email_not_verified", "Confirm your email address first. We can send the link again.", ErrorKind.Forbidden);
    public static readonly Error InvalidLink = new("auth.invalid_link", "This link has expired or has already been used. Ask for a new one.", ErrorKind.Validation);

    public static Error Validation(string field, IEnumerable<string> messages) =>
        Error.Validation(new Dictionary<string, string[]> { [field] = messages.ToArray() });
}

internal static class AuthValidation
{
    public static IRuleBuilderOptions<T, string> ValidEmail<T>(this IRuleBuilder<T, string> rule) =>
        rule.NotEmpty().WithMessage("Enter your email address.")
            .MaximumLength(254)
            .EmailAddress().WithMessage("Enter a valid email address.");

    public static IRuleBuilderOptions<T, string> PasswordPresent<T>(this IRuleBuilder<T, string> rule) =>
        rule.NotEmpty().WithMessage("Enter a password.").MaximumLength(128).WithMessage("Use 128 characters or fewer.");
}

// ---------- Register ----------

internal sealed record RegisterCommand(string Email, string Password, string DisplayName, bool AcceptTerms) : IRequest<AcceptedResponse>;

internal sealed class RegisterValidator : AbstractValidator<RegisterCommand>
{
    public RegisterValidator()
    {
        RuleFor(x => x.Email).ValidEmail();
        RuleFor(x => x.Password).PasswordPresent();
        RuleFor(x => x.DisplayName).Must(n => !string.IsNullOrWhiteSpace(n)).WithMessage("Enter the name you’d like to show.")
            .MaximumLength(ProfileRules.DisplayNameMax).WithMessage($"Use {ProfileRules.DisplayNameMax} characters or fewer.");
        RuleFor(x => x.AcceptTerms).Equal(true).WithMessage("Agree to the terms and privacy notice to create an account.");
    }
}

internal sealed class RegisterHandler(
    UserManager<AtlasUser> users,
    AccountEmails emails,
    IClock clock,
    IAuditTrail audit,
    IOptions<ConsentOptions> consent) : IRequestHandler<RegisterCommand, AcceptedResponse>
{
    internal const string Accepted = "Check your inbox. We’ve sent a link to confirm your email address.";

    public async Task<Result<AcceptedResponse>> Handle(RegisterCommand request, CancellationToken cancellationToken)
    {
        var email = request.Email.Trim();

        // Password strength is checked before looking the address up, so the answer is the same
        // whether or not an account already exists (no account enumeration).
        var probe = new AtlasUser { Email = email, UserName = email };
        var passwordErrors = new List<string>();
        foreach (var validator in users.PasswordValidators)
        {
            var check = await validator.ValidateAsync(users, probe, request.Password).ConfigureAwait(false);
            passwordErrors.AddRange(check.Errors.Select(e => e.Description));
        }

        if (passwordErrors.Count > 0)
        {
            return AuthErrors.Validation("password", passwordErrors);
        }

        var existing = await users.FindByEmailAsync(email).ConfigureAwait(false);
        if (existing is not null)
        {
            if (existing.EmailConfirmed)
            {
                await emails.SendAlreadyRegisteredAsync(existing.Email!, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                var pending = await users.GenerateEmailConfirmationTokenAsync(existing).ConfigureAwait(false);
                await emails.SendVerificationAsync(existing.Email!, request.DisplayName.Trim(), existing.Id, pending, cancellationToken).ConfigureAwait(false);
            }

            return new AcceptedResponse(Accepted);
        }

        var now = clock.UtcNow;
        var user = new AtlasUser
        {
            Id = Ids.New(),
            Email = email,
            UserName = email,
            CreatedAt = now,
            Profile = new UserProfile { DisplayName = request.DisplayName.Trim(), UpdatedAt = now },
            Preferences = new UserPreferences { UpdatedAt = now },
        };
        user.Consents.Add(new UserConsent { Id = Ids.New(), ConsentType = ConsentTypes.Terms, Version = consent.Value.CurrentVersion, GrantedAt = now });
        user.Consents.Add(new UserConsent { Id = Ids.New(), ConsentType = ConsentTypes.Privacy, Version = consent.Value.CurrentVersion, GrantedAt = now });

        var created = await users.CreateAsync(user, request.Password).ConfigureAwait(false);
        if (!created.Succeeded)
        {
            // A concurrent sign-up with the same address lands here; answer exactly as for an existing account.
            if (created.Errors.Any(e => e.Code is "DuplicateEmail" or "DuplicateUserName"))
            {
                return new AcceptedResponse(Accepted);
            }

            return AuthErrors.Validation("email", created.Errors.Select(e => e.Description));
        }

        await users.AddToRoleAsync(user, AtlasRoles.User).ConfigureAwait(false);
        var token = await users.GenerateEmailConfirmationTokenAsync(user).ConfigureAwait(false);
        await emails.SendVerificationAsync(email, user.Profile.DisplayName, user.Id, token, cancellationToken).ConfigureAwait(false);
        await audit.RecordAsync("user.registered", user.Id, "user", user.Id.ToString(), cancellationToken: cancellationToken).ConfigureAwait(false);
        return new AcceptedResponse(Accepted);
    }
}

// ---------- Verify email ----------

internal sealed record VerifyEmailCommand(Guid UserId, string Token) : IRequest<Unit>;

internal sealed class VerifyEmailHandler(UserManager<AtlasUser> users, IAuditTrail audit) : IRequestHandler<VerifyEmailCommand, Unit>
{
    public async Task<Result<Unit>> Handle(VerifyEmailCommand request, CancellationToken cancellationToken)
    {
        var token = AccountEmails.DecodeToken(request.Token);
        var user = token is null ? null : await users.FindByIdAsync(request.UserId.ToString()).ConfigureAwait(false);
        if (user is null || token is null)
        {
            return AuthErrors.InvalidLink;
        }

        if (user.EmailConfirmed)
        {
            return Unit.Value; // Opening the link twice is fine.
        }

        var result = await users.ConfirmEmailAsync(user, token).ConfigureAwait(false);
        if (!result.Succeeded)
        {
            return AuthErrors.InvalidLink;
        }

        await audit.RecordAsync("user.email_verified", user.Id, "user", user.Id.ToString(), cancellationToken: cancellationToken).ConfigureAwait(false);
        return Unit.Value;
    }
}

// ---------- Resend verification ----------

internal sealed record ResendVerificationCommand(string Email) : IRequest<AcceptedResponse>;

internal sealed class ResendVerificationValidator : AbstractValidator<ResendVerificationCommand>
{
    public ResendVerificationValidator() => RuleFor(x => x.Email).ValidEmail();
}

internal sealed class ResendVerificationHandler(UserManager<AtlasUser> users, AccountEmails emails, Persistence.IdentityModuleDbContext db)
    : IRequestHandler<ResendVerificationCommand, AcceptedResponse>
{
    public async Task<Result<AcceptedResponse>> Handle(ResendVerificationCommand request, CancellationToken cancellationToken)
    {
        var user = await users.FindByEmailAsync(request.Email.Trim()).ConfigureAwait(false);
        if (user is { EmailConfirmed: false })
        {
            var profile = await db.Profiles.FindAsync([user.Id], cancellationToken).ConfigureAwait(false);
            var token = await users.GenerateEmailConfirmationTokenAsync(user).ConfigureAwait(false);
            await emails.SendVerificationAsync(user.Email!, profile?.DisplayName ?? "there", user.Id, token, cancellationToken).ConfigureAwait(false);
        }

        return new AcceptedResponse("If that address has an account waiting to be confirmed, we’ve sent a new link.");
    }
}

// ---------- Sign in / out ----------

internal sealed record SignInCommand(string Email, string Password, bool RememberMe) : IRequest<MeResponse>;

internal sealed class SignInValidator : AbstractValidator<SignInCommand>
{
    public SignInValidator()
    {
        RuleFor(x => x.Email).ValidEmail();
        RuleFor(x => x.Password).NotEmpty().WithMessage("Enter your password.").MaximumLength(128);
    }
}

internal sealed class SignInHandler(
    UserManager<AtlasUser> users,
    SignInManager<AtlasUser> signIn,
    MeReader reader,
    IAuditTrail audit) : IRequestHandler<SignInCommand, MeResponse>
{
    // Verifying against a fixed hash when the account doesn't exist keeps the response time the same either way.
    private static readonly PasswordHasher<AtlasUser> TimingHasher =
        new(Options.Create(new PasswordHasherOptions { IterationCount = PasswordHashing.Rounds }));
    private static readonly Lazy<string> DummyHash = new(() => TimingHasher.HashPassword(new AtlasUser(), "atlas-timing-equaliser"));

    public async Task<Result<MeResponse>> Handle(SignInCommand request, CancellationToken cancellationToken)
    {
        var user = await users.FindByEmailAsync(request.Email.Trim()).ConfigureAwait(false);
        if (user is null)
        {
            TimingHasher.VerifyHashedPassword(new AtlasUser(), DummyHash.Value, request.Password);
            return AuthErrors.InvalidCredentials;
        }

        if (await users.IsLockedOutAsync(user).ConfigureAwait(false))
        {
            return AuthErrors.LockedOut;
        }

        if (!await users.CheckPasswordAsync(user, request.Password).ConfigureAwait(false))
        {
            await users.AccessFailedAsync(user).ConfigureAwait(false);
            await audit.RecordAsync("user.sign_in_failed", user.Id, "user", user.Id.ToString(), cancellationToken: cancellationToken).ConfigureAwait(false);
            return await users.IsLockedOutAsync(user).ConfigureAwait(false) ? AuthErrors.LockedOut : AuthErrors.InvalidCredentials;
        }

        // Only revealed after the correct password, so it says nothing to someone guessing.
        if (!user.EmailConfirmed)
        {
            return AuthErrors.EmailNotVerified;
        }

        await users.ResetAccessFailedCountAsync(user).ConfigureAwait(false);
        await signIn.SignInAsync(user, isPersistent: request.RememberMe).ConfigureAwait(false);
        await audit.RecordAsync("user.signed_in", user.Id, "user", user.Id.ToString(), cancellationToken: cancellationToken).ConfigureAwait(false);
        var me = await reader.ReadAsync(user.Id, cancellationToken).ConfigureAwait(false);
        return me!;
    }
}

internal sealed record SignOutCommand : IRequest<Unit>;

internal sealed class SignOutHandler(SignInManager<AtlasUser> signIn) : IRequestHandler<SignOutCommand, Unit>
{
    public async Task<Result<Unit>> Handle(SignOutCommand request, CancellationToken cancellationToken)
    {
        await signIn.SignOutAsync().ConfigureAwait(false);
        return Unit.Value;
    }
}

internal sealed record SignOutEverywhereCommand(Guid UserId) : IRequest<Unit>;

internal sealed class SignOutEverywhereHandler(UserManager<AtlasUser> users, SignInManager<AtlasUser> signIn, IAuditTrail audit)
    : IRequestHandler<SignOutEverywhereCommand, Unit>
{
    public async Task<Result<Unit>> Handle(SignOutEverywhereCommand request, CancellationToken cancellationToken)
    {
        var user = await users.FindByIdAsync(request.UserId.ToString()).ConfigureAwait(false);
        if (user is not null)
        {
            // A new security stamp invalidates every existing session cookie at its next check.
            await users.UpdateSecurityStampAsync(user).ConfigureAwait(false);
            await audit.RecordAsync("user.signed_out_everywhere", user.Id, "user", user.Id.ToString(), cancellationToken: cancellationToken).ConfigureAwait(false);
        }

        await signIn.SignOutAsync().ConfigureAwait(false);
        return Unit.Value;
    }
}

// ---------- Passwords ----------

internal sealed record ForgotPasswordCommand(string Email) : IRequest<AcceptedResponse>;

internal sealed class ForgotPasswordValidator : AbstractValidator<ForgotPasswordCommand>
{
    public ForgotPasswordValidator() => RuleFor(x => x.Email).ValidEmail();
}

internal sealed class ForgotPasswordHandler(UserManager<AtlasUser> users, AccountEmails emails, Persistence.IdentityModuleDbContext db)
    : IRequestHandler<ForgotPasswordCommand, AcceptedResponse>
{
    public async Task<Result<AcceptedResponse>> Handle(ForgotPasswordCommand request, CancellationToken cancellationToken)
    {
        var user = await users.FindByEmailAsync(request.Email.Trim()).ConfigureAwait(false);
        if (user is not null)
        {
            var profile = await db.Profiles.FindAsync([user.Id], cancellationToken).ConfigureAwait(false);
            var token = await users.GeneratePasswordResetTokenAsync(user).ConfigureAwait(false);
            await emails.SendPasswordResetAsync(user.Email!, profile?.DisplayName ?? "there", user.Id, token, cancellationToken).ConfigureAwait(false);
        }

        return new AcceptedResponse("If that address has an Atlas account, we’ve sent a link to reset the password.");
    }
}

internal sealed record ResetPasswordCommand(Guid UserId, string Token, string NewPassword) : IRequest<Unit>;

internal sealed class ResetPasswordValidator : AbstractValidator<ResetPasswordCommand>
{
    public ResetPasswordValidator() => RuleFor(x => x.NewPassword).PasswordPresent();
}

internal sealed class ResetPasswordHandler(UserManager<AtlasUser> users, AccountEmails emails, Persistence.IdentityModuleDbContext db, IAuditTrail audit)
    : IRequestHandler<ResetPasswordCommand, Unit>
{
    public async Task<Result<Unit>> Handle(ResetPasswordCommand request, CancellationToken cancellationToken)
    {
        var token = AccountEmails.DecodeToken(request.Token);
        var user = token is null ? null : await users.FindByIdAsync(request.UserId.ToString()).ConfigureAwait(false);
        if (user is null || token is null)
        {
            return AuthErrors.InvalidLink;
        }

        var result = await users.ResetPasswordAsync(user, token, request.NewPassword).ConfigureAwait(false);
        if (!result.Succeeded)
        {
            return result.Errors.Any(e => e.Code == "InvalidToken")
                ? AuthErrors.InvalidLink
                : AuthErrors.Validation("newPassword", result.Errors.Select(e => e.Description));
        }

        // The link proved the person controls the inbox: confirm the address and lift any lockout.
        if (!user.EmailConfirmed)
        {
            user.EmailConfirmed = true;
            await users.UpdateAsync(user).ConfigureAwait(false);
        }

        await users.SetLockoutEndDateAsync(user, null).ConfigureAwait(false);
        await users.ResetAccessFailedCountAsync(user).ConfigureAwait(false);

        var profile = await db.Profiles.FindAsync([user.Id], cancellationToken).ConfigureAwait(false);
        await emails.SendPasswordChangedAsync(user.Email!, profile?.DisplayName ?? "there", cancellationToken).ConfigureAwait(false);
        await audit.RecordAsync("user.password_reset", user.Id, "user", user.Id.ToString(), cancellationToken: cancellationToken).ConfigureAwait(false);
        return Unit.Value;
    }
}

internal sealed record ChangePasswordCommand(Guid UserId, string CurrentPassword, string NewPassword) : IRequest<Unit>;

internal sealed class ChangePasswordValidator : AbstractValidator<ChangePasswordCommand>
{
    public ChangePasswordValidator()
    {
        RuleFor(x => x.CurrentPassword).NotEmpty().WithMessage("Enter your current password.");
        RuleFor(x => x.NewPassword).PasswordPresent();
    }
}

internal sealed class ChangePasswordHandler(
    UserManager<AtlasUser> users,
    SignInManager<AtlasUser> signIn,
    AccountEmails emails,
    Persistence.IdentityModuleDbContext db,
    IAuditTrail audit) : IRequestHandler<ChangePasswordCommand, Unit>
{
    public async Task<Result<Unit>> Handle(ChangePasswordCommand request, CancellationToken cancellationToken)
    {
        var user = await users.FindByIdAsync(request.UserId.ToString()).ConfigureAwait(false);
        if (user is null)
        {
            return new Error("auth.not_signed_in", "Sign in again to continue.", ErrorKind.Unauthorized);
        }

        if (!await users.CheckPasswordAsync(user, request.CurrentPassword).ConfigureAwait(false))
        {
            return AuthErrors.Validation("currentPassword", ["That isn’t your current password."]);
        }

        var result = await users.ChangePasswordAsync(user, request.CurrentPassword, request.NewPassword).ConfigureAwait(false);
        if (!result.Succeeded)
        {
            return AuthErrors.Validation("newPassword", result.Errors.Select(e => e.Description));
        }

        // The stamp changed, which signs out other devices; keep this one signed in.
        await signIn.RefreshSignInAsync(user).ConfigureAwait(false);
        var profile = await db.Profiles.FindAsync([user.Id], cancellationToken).ConfigureAwait(false);
        await emails.SendPasswordChangedAsync(user.Email!, profile?.DisplayName ?? "there", cancellationToken).ConfigureAwait(false);
        await audit.RecordAsync("user.password_changed", user.Id, "user", user.Id.ToString(), cancellationToken: cancellationToken).ConfigureAwait(false);
        return Unit.Value;
    }
}
