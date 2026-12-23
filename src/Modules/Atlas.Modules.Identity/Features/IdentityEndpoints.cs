using System.Security.Claims;
using Atlas.Infrastructure.Http;
using Atlas.Modules.Identity.Avatars;
using Atlas.Modules.Identity.Features.Auth;
using Atlas.Modules.Identity.Features.Me;
using Atlas.Modules.Identity.Features.Profiles;
using Atlas.Modules.Identity.Security;
using Atlas.SharedKernel.Messaging;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Atlas.Modules.Identity.Features;

internal static class IdentityEndpoints
{
    public const string AuthRateLimitPolicy = "auth";

    public static RouteGroupBuilder MapAuthEndpoints(RouteGroupBuilder api)
    {
        var auth = api.MapGroup("/auth").WithTags("Account");

        auth.MapGet("/csrf", (HttpContext http, IAntiforgery antiforgery) =>
                TypedResults.Ok(new CsrfResponse(antiforgery.GetAndStoreTokens(http).RequestToken!)))
            .WithSummary("Issues the antiforgery token to send as X-XSRF-TOKEN on every POST, PUT, PATCH and DELETE. Fetch a new one after signing in or out.");

        auth.MapGet("/session", async (ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
            {
                if (user.Identity?.IsAuthenticated != true)
                {
                    return TypedResults.Ok(new SessionResponse(false, null));
                }

                var me = await sender.Send(new GetMeQuery(user.GetUserId()), ct).ConfigureAwait(false);
                return TypedResults.Ok(me.IsSuccess ? new SessionResponse(true, me.Value) : new SessionResponse(false, null));
            })
            .WithSummary("Who is signed in. Always 200, so anonymous visitors don't cause errors.");

        auth.MapPost("/register", async (RegisterRequest body, ISender sender, CancellationToken ct) =>
                (await sender.Send(new RegisterCommand(body.Email, body.Password, body.DisplayName, body.AcceptTerms), ct).ConfigureAwait(false))
                .ToHttpResult(r => TypedResults.Accepted((string?)null, r)))
            .RequireRateLimiting(AuthRateLimitPolicy)
            .WithSummary("Creates an account and emails a confirmation link. Same answer whether or not the address is already registered.");

        auth.MapPost("/verify-email", async (VerifyEmailRequest body, ISender sender, CancellationToken ct) =>
                (await sender.Send(new VerifyEmailCommand(body.UserId, body.Token ?? string.Empty), ct).ConfigureAwait(false))
                .ToHttpResult(_ => TypedResults.NoContent()))
            .RequireRateLimiting(AuthRateLimitPolicy);

        auth.MapPost("/resend-verification", async (EmailRequest body, ISender sender, CancellationToken ct) =>
                (await sender.Send(new ResendVerificationCommand(body.Email), ct).ConfigureAwait(false))
                .ToHttpResult(r => TypedResults.Accepted((string?)null, r)))
            .RequireRateLimiting(AuthRateLimitPolicy);

        auth.MapPost("/sign-in", async (SignInRequest body, ISender sender, CancellationToken ct) =>
                (await sender.Send(new SignInCommand(body.Email, body.Password, body.RememberMe), ct).ConfigureAwait(false)).ToHttpResult())
            .RequireRateLimiting(AuthRateLimitPolicy)
            .WithSummary("Signs in with email and password. Sets the HttpOnly session cookie.");

        auth.MapPost("/sign-out", async (ISender sender, CancellationToken ct) =>
            (await sender.Send(new SignOutCommand(), ct).ConfigureAwait(false)).ToHttpResult(_ => TypedResults.NoContent()));

        auth.MapPost("/sign-out-everywhere", async (ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
                (await sender.Send(new SignOutEverywhereCommand(user.GetUserId()), ct).ConfigureAwait(false)).ToHttpResult(_ => TypedResults.NoContent()))
            .RequireAuthorization()
            .WithSummary("Ends every session for this account, on every device.");

        auth.MapPost("/forgot-password", async (EmailRequest body, ISender sender, CancellationToken ct) =>
                (await sender.Send(new ForgotPasswordCommand(body.Email), ct).ConfigureAwait(false))
                .ToHttpResult(r => TypedResults.Accepted((string?)null, r)))
            .RequireRateLimiting(AuthRateLimitPolicy);

        auth.MapPost("/reset-password", async (ResetPasswordRequest body, ISender sender, CancellationToken ct) =>
                (await sender.Send(new ResetPasswordCommand(body.UserId, body.Token ?? string.Empty, body.NewPassword), ct).ConfigureAwait(false))
                .ToHttpResult(_ => TypedResults.NoContent()))
            .RequireRateLimiting(AuthRateLimitPolicy);

        auth.MapPost("/change-password", async (ChangePasswordRequest body, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
                (await sender.Send(new ChangePasswordCommand(user.GetUserId(), body.CurrentPassword, body.NewPassword), ct).ConfigureAwait(false))
                .ToHttpResult(_ => TypedResults.NoContent()))
            .RequireAuthorization()
            .RequireRateLimiting(AuthRateLimitPolicy);

        return api;
    }

    public static RouteGroupBuilder MapMeEndpoints(RouteGroupBuilder api)
    {
        var me = api.MapGroup("/me").WithTags("My account").RequireAuthorization();

        me.MapGet("/", async (ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
            (await sender.Send(new GetMeQuery(user.GetUserId()), ct).ConfigureAwait(false)).ToHttpResult());

        me.MapPut("/profile", async (UpdateProfileRequest body, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
            (await sender.Send(new UpdateProfileCommand(user.GetUserId(), body.DisplayName, body.Handle, body.Bio, body.HomeCity, body.Visibility, body.Discoverable), ct).ConfigureAwait(false)).ToHttpResult());

        me.MapPut("/preferences", async (UpdatePreferencesRequest body, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
            (await sender.Send(new UpdatePreferencesCommand(user.GetUserId(), body.Currency, body.DistanceUnit, body.TravelStyles ?? []), ct).ConfigureAwait(false)).ToHttpResult());

        me.MapPut("/avatar", async (IFormFile file, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
            {
                if (file.Length > AvatarProcessor.MaxUploadBytes)
                {
                    return ResultHttpExtensions.ToProblem(new SharedKernel.Results.Error("avatar.invalid", "The photo is larger than 5 MB.", SharedKernel.Results.ErrorKind.Validation));
                }

                using var buffer = new MemoryStream((int)file.Length);
                await file.CopyToAsync(buffer, ct).ConfigureAwait(false);
                return (await sender.Send(new SetAvatarCommand(user.GetUserId(), buffer.ToArray()), ct).ConfigureAwait(false)).ToHttpResult();
            })
            .DisableAntiforgery() // Checked by the API-wide header check instead (AntiforgeryValidation).
            .WithFormOptions(multipartBodyLengthLimit: AvatarProcessor.MaxUploadBytes + 64 * 1024)
            .WithSummary("Uploads a profile photo (JPEG, PNG or WebP, up to 5 MB). Stored as a 512 px WebP with all metadata removed.");

        me.MapDelete("/avatar", async (ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
            (await sender.Send(new RemoveAvatarCommand(user.GetUserId()), ct).ConfigureAwait(false)).ToHttpResult());

        me.MapGet("/avatar", async (ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
            (await sender.Send(new GetMyAvatarQuery(user.GetUserId()), ct).ConfigureAwait(false)).ToHttpResult(b => TypedResults.File(b, "image/webp")));

        me.MapGet("/export", async (ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
                (await sender.Send(new ExportMyDataQuery(user.GetUserId()), ct).ConfigureAwait(false))
                .ToHttpResult(data => TypedResults.File(
                    System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(data, ExportJson),
                    "application/json",
                    "atlas-my-data.json")))
            .WithSummary("Downloads everything Atlas stores about the signed-in account as JSON.");

        me.MapPost("/delete", async (DeleteAccountRequest body, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
                (await sender.Send(new DeleteAccountCommand(user.GetUserId(), body.Password), ct).ConfigureAwait(false)).ToHttpResult(_ => TypedResults.NoContent()))
            .RequireRateLimiting(AuthRateLimitPolicy)
            .WithSummary("Permanently deletes the account and its profile, preferences, consents and photo. Requires the password.");

        return api;
    }

    public static RouteGroupBuilder MapProfileEndpoints(RouteGroupBuilder api)
    {
        var profiles = api.MapGroup("/profiles").WithTags("Profiles");

        profiles.MapGet("/{handle}", async (string handle, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
            (await sender.Send(new GetPublicProfileQuery(handle, ViewerId(user)), ct).ConfigureAwait(false)).ToHttpResult());

        profiles.MapGet("/{handle}/avatar", async (string handle, ClaimsPrincipal user, ISender sender, CancellationToken ct) =>
            (await sender.Send(new GetPublicAvatarQuery(handle, ViewerId(user)), ct).ConfigureAwait(false)).ToHttpResult(b => TypedResults.File(b, "image/webp")));

        return api;
    }

    private static Guid? ViewerId(ClaimsPrincipal user) => user.Identity?.IsAuthenticated == true ? user.GetUserId() : null;

    private static readonly System.Text.Json.JsonSerializerOptions ExportJson = new(System.Text.Json.JsonSerializerDefaults.Web) { WriteIndented = true };
}
