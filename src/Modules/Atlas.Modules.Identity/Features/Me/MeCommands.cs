using System.Text.RegularExpressions;
using Atlas.Modules.Identity.Avatars;
using Atlas.Modules.Identity.Domain;
using Atlas.Modules.Identity.Persistence;
using Atlas.SharedKernel.Auditing;
using Atlas.SharedKernel.Messaging;
using Atlas.SharedKernel.Privacy;
using Atlas.SharedKernel.Results;
using Atlas.SharedKernel.Time;
using FluentValidation;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Atlas.Modules.Identity.Features.Me;

internal static class MeErrors
{
    public static readonly Error NotFound = Error.NotFound("me.not_found", "Your account could not be found. Sign in again.");
    public static readonly Error HandleTaken = Error.Conflict("profile.handle_taken", "That handle is taken. Try another.");
    public static readonly Error NoAvatar = Error.NotFound("avatar.not_found", "There is no profile photo.");
}

internal static partial class Text
{
    /// <summary>Trims, and turns blank optional text into null.</summary>
    public static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    [GeneratedRegex(ProfileRules.HandlePattern)]
    public static partial Regex Handle();
}

// ---------- Get ----------

internal sealed record GetMeQuery(Guid UserId) : IRequest<MeResponse>;

internal sealed class GetMeHandler(MeReader reader) : IRequestHandler<GetMeQuery, MeResponse>
{
    public async Task<Result<MeResponse>> Handle(GetMeQuery request, CancellationToken cancellationToken)
    {
        var me = await reader.ReadAsync(request.UserId, cancellationToken).ConfigureAwait(false);
        return me is null ? MeErrors.NotFound : me;
    }
}

// ---------- Profile ----------

internal sealed record UpdateProfileCommand(Guid UserId, string DisplayName, string? Handle, string? Bio, string? HomeCity, string Visibility, bool Discoverable = false) : IRequest<MeResponse>;

internal sealed class UpdateProfileValidator : AbstractValidator<UpdateProfileCommand>
{
    public UpdateProfileValidator()
    {
        RuleFor(x => x.DisplayName).Must(n => !string.IsNullOrWhiteSpace(n)).WithMessage("Enter the name you’d like to show.")
            .MaximumLength(ProfileRules.DisplayNameMax).WithMessage($"Use {ProfileRules.DisplayNameMax} characters or fewer.");
        RuleFor(x => Text.Clean(x.Handle)).Cascade(CascadeMode.Stop)
            .Must(h => h is null || Text.Handle().IsMatch(h)).WithMessage("Use 3–30 lowercase letters, numbers or underscores.")
            .Must(h => h is null || !ProfileRules.ReservedHandles.Contains(h)).WithMessage("That handle is reserved. Try another.")
            .OverridePropertyName("handle");
        RuleFor(x => x.Bio).MaximumLength(ProfileRules.BioMax).WithMessage($"Use {ProfileRules.BioMax} characters or fewer.");
        RuleFor(x => x.HomeCity).MaximumLength(ProfileRules.HomeCityMax).WithMessage($"Use {ProfileRules.HomeCityMax} characters or fewer.");
        RuleFor(x => x.Visibility).Must(v => v is "private" or "public").WithMessage("Choose private or public.");
        RuleFor(x => x.Handle).Must(h => !string.IsNullOrWhiteSpace(h)).When(x => x.Visibility == "public")
            .WithMessage("Choose a handle before making your profile public.");
    }
}

internal sealed class UpdateProfileHandler(IdentityModuleDbContext db, IClock clock, MeReader reader) : IRequestHandler<UpdateProfileCommand, MeResponse>
{
    public async Task<Result<MeResponse>> Handle(UpdateProfileCommand request, CancellationToken cancellationToken)
    {
        var profile = await db.Profiles.SingleOrDefaultAsync(p => p.UserId == request.UserId, cancellationToken).ConfigureAwait(false);
        if (profile is null)
        {
            return MeErrors.NotFound;
        }

        var handle = Text.Clean(request.Handle);
        // citext column: the comparison is case-insensitive in the database.
        if (handle is not null && await db.Profiles.AnyAsync(p => p.Handle == handle && p.UserId != request.UserId, cancellationToken).ConfigureAwait(false))
        {
            return MeErrors.HandleTaken;
        }

        profile.DisplayName = request.DisplayName.Trim();
        profile.Handle = handle;
        profile.Bio = Text.Clean(request.Bio);
        profile.HomeCity = Text.Clean(request.HomeCity);
        profile.Visibility = request.Visibility == "public" ? ProfileVisibility.Public : ProfileVisibility.Private;
        profile.Discoverable = request.Discoverable && profile.Visibility == ProfileVisibility.Public;
        profile.UpdatedAt = clock.UtcNow;

        try
        {
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            return MeErrors.HandleTaken; // Lost a race for the same handle.
        }

        return (await reader.ReadAsync(request.UserId, cancellationToken).ConfigureAwait(false))!;
    }
}

// ---------- Preferences ----------

internal sealed record UpdatePreferencesCommand(Guid UserId, string? Currency, string DistanceUnit, IReadOnlyList<string> TravelStyles) : IRequest<MeResponse>;

internal sealed class UpdatePreferencesValidator : AbstractValidator<UpdatePreferencesCommand>
{
    public UpdatePreferencesValidator()
    {
        RuleFor(x => x.Currency).Must(c => c is null || ProfileRules.Currencies.Contains(c)).WithMessage("Choose a currency from the list.");
        RuleFor(x => x.DistanceUnit).Must(u => u is "km" or "mi").WithMessage("Choose kilometres or miles.");
        RuleFor(x => x.TravelStyles).NotNull()
            .Must(s => s.Count <= ProfileRules.TravelStyles.Count && s.All(ProfileRules.TravelStyles.Contains)).WithMessage("Choose travel styles from the list.");
    }
}

internal sealed class UpdatePreferencesHandler(IdentityModuleDbContext db, IClock clock, MeReader reader) : IRequestHandler<UpdatePreferencesCommand, MeResponse>
{
    public async Task<Result<MeResponse>> Handle(UpdatePreferencesCommand request, CancellationToken cancellationToken)
    {
        var prefs = await db.Preferences.SingleOrDefaultAsync(p => p.UserId == request.UserId, cancellationToken).ConfigureAwait(false);
        if (prefs is null)
        {
            return MeErrors.NotFound;
        }

        prefs.Currency = request.Currency;
        prefs.DistanceUnit = request.DistanceUnit == "mi" ? DistanceUnit.Miles : DistanceUnit.Kilometres;
        prefs.TravelStyles = request.TravelStyles.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToList();
        prefs.UpdatedAt = clock.UtcNow;
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return (await reader.ReadAsync(request.UserId, cancellationToken).ConfigureAwait(false))!;
    }
}

// ---------- Avatar ----------

internal sealed record SetAvatarCommand(Guid UserId, byte[] Upload) : IRequest<MeResponse>;

internal sealed class SetAvatarHandler(IdentityModuleDbContext db, AvatarStore store, IClock clock, MeReader reader) : IRequestHandler<SetAvatarCommand, MeResponse>
{
    public async Task<Result<MeResponse>> Handle(SetAvatarCommand request, CancellationToken cancellationToken)
    {
        var processed = AvatarProcessor.Process(request.Upload);
        if (!processed.IsSuccess)
        {
            return processed.Error;
        }

        var profile = await db.Profiles.SingleOrDefaultAsync(p => p.UserId == request.UserId, cancellationToken).ConfigureAwait(false);
        if (profile is null)
        {
            return MeErrors.NotFound;
        }

        var previous = profile.AvatarBlobName;
        profile.AvatarBlobName = await store.SaveAsync(request.UserId, processed.Value, cancellationToken).ConfigureAwait(false);
        profile.AvatarUpdatedAt = clock.UtcNow;
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await store.DeleteAsync(previous, cancellationToken).ConfigureAwait(false);
        return (await reader.ReadAsync(request.UserId, cancellationToken).ConfigureAwait(false))!;
    }
}

internal sealed record RemoveAvatarCommand(Guid UserId) : IRequest<MeResponse>;

internal sealed class RemoveAvatarHandler(IdentityModuleDbContext db, AvatarStore store, MeReader reader) : IRequestHandler<RemoveAvatarCommand, MeResponse>
{
    public async Task<Result<MeResponse>> Handle(RemoveAvatarCommand request, CancellationToken cancellationToken)
    {
        var profile = await db.Profiles.SingleOrDefaultAsync(p => p.UserId == request.UserId, cancellationToken).ConfigureAwait(false);
        if (profile is null)
        {
            return MeErrors.NotFound;
        }

        var previous = profile.AvatarBlobName;
        profile.AvatarBlobName = null;
        profile.AvatarUpdatedAt = null;
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await store.DeleteAsync(previous, cancellationToken).ConfigureAwait(false);
        return (await reader.ReadAsync(request.UserId, cancellationToken).ConfigureAwait(false))!;
    }
}

internal sealed record GetMyAvatarQuery(Guid UserId) : IRequest<byte[]>;

internal sealed class GetMyAvatarHandler(IdentityModuleDbContext db, AvatarStore store) : IRequestHandler<GetMyAvatarQuery, byte[]>
{
    public async Task<Result<byte[]>> Handle(GetMyAvatarQuery request, CancellationToken cancellationToken)
    {
        var name = await db.Profiles.Where(p => p.UserId == request.UserId).Select(p => p.AvatarBlobName).SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        var bytes = name is null ? null : await store.ReadAsync(name, cancellationToken).ConfigureAwait(false);
        return bytes is null ? MeErrors.NoAvatar : bytes;
    }
}

// ---------- Data rights (DPDP Act 2023) ----------

public sealed record DataExport(
    DateTimeOffset ExportedAt,
    object Account,
    object Profile,
    object Preferences,
    IReadOnlyList<object> Consents,
    IReadOnlyList<string> Roles,
    IReadOnlyDictionary<string, object> SavedInOtherAreas,
    string Note);

internal sealed record ExportMyDataQuery(Guid UserId) : IRequest<DataExport>;

internal sealed class ExportMyDataHandler(IdentityModuleDbContext db, IClock clock, IAuditTrail audit, IEnumerable<IPersonalDataContributor> contributors) : IRequestHandler<ExportMyDataQuery, DataExport>
{
    public async Task<Result<DataExport>> Handle(ExportMyDataQuery request, CancellationToken cancellationToken)
    {
        var user = await db.Users.AsNoTracking()
            .Include(u => u.Profile).Include(u => u.Preferences).Include(u => u.Consents)
            .SingleOrDefaultAsync(u => u.Id == request.UserId, cancellationToken).ConfigureAwait(false);
        if (user is null)
        {
            return MeErrors.NotFound;
        }

        var roles = await (from ur in db.UserRoles join r in db.Roles on ur.RoleId equals r.Id where ur.UserId == user.Id select r.Name!)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        var other = new SortedDictionary<string, object>(StringComparer.Ordinal);
        foreach (var contributor in contributors)
        {
            other[contributor.Section] = await contributor.ExportAsync(user.Id, cancellationToken).ConfigureAwait(false);
        }

        await audit.RecordAsync("user.data_exported", user.Id, "user", user.Id.ToString(), cancellationToken: cancellationToken).ConfigureAwait(false);

        return new DataExport(
            clock.UtcNow,
            new { user.Id, user.Email, user.EmailConfirmed, MemberSince = user.CreatedAt, TwoFactorEnabled = user.TwoFactorEnabled },
            new { user.Profile.DisplayName, user.Profile.Handle, user.Profile.Bio, user.Profile.HomeCity, Visibility = user.Profile.Visibility.ToString(), user.Profile.Discoverable, HasPhoto = user.Profile.AvatarBlobName is not null },
            new { user.Preferences.Currency, DistanceUnit = user.Preferences.DistanceUnit.ToString(), user.Preferences.TravelStyles },
            user.Consents.OrderBy(c => c.GrantedAt).Select(c => (object)new { c.ConsentType, c.Version, c.GrantedAt, c.RevokedAt }).ToList(),
            roles,
            other,
            "This file contains everything Atlas stores about your account. Your profile photo can be downloaded from your profile page. Passwords are stored only as a one-way hash and are not included.");
    }
}

internal sealed record DeleteAccountCommand(Guid UserId, string Password) : IRequest<Unit>;

internal sealed class DeleteAccountValidator : AbstractValidator<DeleteAccountCommand>
{
    public DeleteAccountValidator() => RuleFor(x => x.Password).NotEmpty().WithMessage("Enter your password to confirm.");
}

internal sealed class DeleteAccountHandler(
    UserManager<AtlasUser> users,
    SignInManager<AtlasUser> signIn,
    IdentityModuleDbContext db,
    AvatarStore store,
    IAuditTrail audit,
    IEnumerable<IPersonalDataContributor> contributors) : IRequestHandler<DeleteAccountCommand, Unit>
{
    public async Task<Result<Unit>> Handle(DeleteAccountCommand request, CancellationToken cancellationToken)
    {
        var user = await users.FindByIdAsync(request.UserId.ToString()).ConfigureAwait(false);
        if (user is null)
        {
            return MeErrors.NotFound;
        }

        if (!await users.CheckPasswordAsync(user, request.Password).ConfigureAwait(false))
        {
            return Error.Validation(new Dictionary<string, string[]> { ["password"] = ["That isn’t your password."] });
        }

        // Other modules first: if the account row went first and an erase then failed, their data
        // would be left with no account to delete it from. Erasers are idempotent, so a retry is safe.
        foreach (var contributor in contributors)
        {
            await contributor.EraseAsync(user.Id, cancellationToken).ConfigureAwait(false);
        }

        var avatar = await db.Profiles.Where(p => p.UserId == user.Id).Select(p => p.AvatarBlobName).SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        var deleted = await users.DeleteAsync(user).ConfigureAwait(false); // Profile, preferences and consents cascade.
        if (!deleted.Succeeded)
        {
            return new Error("me.delete_failed", "Your account couldn’t be deleted. Try again.", ErrorKind.Failure);
        }

        await store.DeleteAsync(avatar, cancellationToken).ConfigureAwait(false);
        // The audit entry keeps only the former id: no name, email or other personal data survives.
        await audit.RecordAsync("user.deleted", null, "user", user.Id.ToString(), cancellationToken: cancellationToken).ConfigureAwait(false);
        await signIn.SignOutAsync().ConfigureAwait(false);
        return Unit.Value;
    }
}
