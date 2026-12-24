using System.Threading.RateLimiting;
using Atlas.Infrastructure.Http;
using Atlas.Infrastructure.Persistence;
using Atlas.Modules.Identity.Avatars;
using Atlas.Modules.Identity.Domain;
using Atlas.Modules.Identity.Emails;
using Atlas.Modules.Identity.Features;
using Atlas.Modules.Identity.Features.Auth;
using Atlas.Modules.Identity.Persistence;
using Atlas.Modules.Identity.Security;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Atlas.Modules.Identity;

/// <summary>Accounts, sessions, profiles and preferences (Milestone 2). See ADR-0008 and docs/SYSTEM_DESIGN.md §3.</summary>
public static class IdentityModule
{
    public static IServiceCollection AddIdentityModule(this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment, string connectionString)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(environment);

        // Local development and tests run over plain http://localhost; everywhere else cookies are Secure-only.
        var local = environment.IsDevelopment() || environment.IsEnvironment("Testing");
        var securePolicy = local ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;

        services.AddDbContext<IdentityModuleDbContext>(o => o.UseAtlasPostgres(connectionString, IdentityModuleDbContext.Schema, typeof(IdentityModuleDbContext).Assembly));

        services.AddIdentityCore<AtlasUser>(o =>
            {
                o.User.RequireUniqueEmail = true;
                // NIST SP 800-63B: length over composition rules; common passwords are refused separately.
                o.Password.RequiredLength = 10;
                o.Password.RequireDigit = false;
                o.Password.RequireLowercase = false;
                o.Password.RequireUppercase = false;
                o.Password.RequireNonAlphanumeric = false;
                o.Password.RequiredUniqueChars = 4;
                o.Lockout.AllowedForNewUsers = true;
                o.Lockout.MaxFailedAccessAttempts = 5;
                o.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
                o.SignIn.RequireConfirmedEmail = true;
                o.Tokens.EmailConfirmationTokenProvider = EmailConfirmationTokenProvider<AtlasUser>.ProviderName;
            })
            .AddRoles<IdentityRole<Guid>>()
            .AddEntityFrameworkStores<IdentityModuleDbContext>()
            .AddSignInManager()
            .AddDefaultTokenProviders()
            .AddTokenProvider<EmailConfirmationTokenProvider<AtlasUser>>(EmailConfirmationTokenProvider<AtlasUser>.ProviderName)
            .AddPasswordValidator<CommonPasswordValidator>();
        services.Configure<PasswordHasherOptions>(o => o.IterationCount = PasswordHashing.Rounds);
        services.Configure<DataProtectionTokenProviderOptions>(o => o.TokenLifespan = TimeSpan.FromHours(1));
        services.AddOptions<EmailConfirmationTokenProviderOptions>();

        services.AddAuthentication(IdentityConstants.ApplicationScheme).AddIdentityCookies();
        services.ConfigureApplicationCookie(o =>
        {
            o.Cookie.Name = local ? "atlas_session" : "__Host-atlas_session";
            o.Cookie.HttpOnly = true;
            o.Cookie.SameSite = SameSiteMode.Lax;
            o.Cookie.SecurePolicy = securePolicy;
            o.Cookie.Path = "/";
            o.ExpireTimeSpan = TimeSpan.FromDays(14);
            o.SlidingExpiration = true;
            o.Events.OnSigningIn = ctx => ctx.HttpContext.RequestServices.GetRequiredService<EndedSessions>().StartAsync(ctx);
            o.Events.OnSigningOut = ctx => ctx.HttpContext.RequestServices.GetRequiredService<EndedSessions>().EndCurrentAsync(ctx.HttpContext);
            o.Events.OnValidatePrincipal = async ctx =>
            {
                var sessions = ctx.HttpContext.RequestServices.GetRequiredService<EndedSessions>();
                if (await sessions.HasEndedAsync(ctx).ConfigureAwait(false))
                {
                    ctx.RejectPrincipal();
                    return;
                }

                await SecurityStampValidator.ValidatePrincipalAsync(ctx).ConfigureAwait(false);
            };
            // An API answers 401/403; it never redirects to a login page.
            o.Events.OnRedirectToLogin = ctx => WriteProblem(ctx.HttpContext, StatusCodes.Status401Unauthorized, "auth.required", "Sign in to continue.");
            o.Events.OnRedirectToAccessDenied = ctx => WriteProblem(ctx.HttpContext, StatusCodes.Status403Forbidden, "auth.forbidden", "You don’t have access to this.");
        });
        // How quickly "sign out everywhere", a password change or a deleted account ends other sessions.
        services.Configure<SecurityStampValidatorOptions>(o =>
            o.ValidationInterval = configuration.GetValue("Auth:SessionRevalidationInterval", TimeSpan.FromMinutes(1)));
        services.AddAuthorizationBuilder()
            .AddPolicy(CommunityRules.ModeratorsPolicy, p => p.RequireRole(AtlasRoles.Moderator, AtlasRoles.Admin))
            .AddPolicy(AdminRules.Policy, p => p.RequireRole(AtlasRoles.Admin));

        services.AddAntiforgery(o =>
        {
            o.HeaderName = AntiforgeryValidation.HeaderName;
            o.Cookie.Name = local ? "atlas_af" : "__Host-atlas_af";
            o.Cookie.HttpOnly = true;
            o.Cookie.SameSite = SameSiteMode.Strict;
            o.Cookie.SecurePolicy = securePolicy;
            o.SuppressXFrameOptionsHeader = true; // SecurityHeadersMiddleware already sends DENY.
        });

        var authPermits = configuration.GetValue("RateLimiting:AuthPermitPerMinute", 10);
        services.Configure<RateLimiterOptions>(o => o.AddPolicy(IdentityEndpoints.AuthRateLimitPolicy, ctx =>
            RateLimitPartition.GetFixedWindowLimiter(
                ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                _ => new FixedWindowRateLimiterOptions { PermitLimit = authPermits, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 })));

        services.AddOptions<AppUrlOptions>().Bind(configuration.GetSection(AppUrlOptions.Section))
            .Validate(o => Uri.TryCreate(o.PublicUrl, UriKind.Absolute, out _), "App:PublicUrl must be the absolute URL where people open Atlas (used in email links).")
            .ValidateOnStart();
        services.AddOptions<ConsentOptions>().Bind(configuration.GetSection("Consent"));

        services.AddMemoryCache();
        services.AddSingleton<EndedSessions>();
        services.AddScoped<AccountEmails>();
        services.AddScoped<AvatarStore>();
        services.AddScoped<MeReader>();
        services.AddScoped<Atlas.SharedKernel.Contracts.IUserContacts, UserContacts>();
        services.AddScoped<Atlas.SharedKernel.Contracts.IPeople, People>();
        services.AddScoped<Atlas.SharedKernel.Contracts.IPublicProfiles, Features.Profiles.PublicProfiles>();
        return services;
    }

    /// <summary>Rejects state-changing API requests that lack a valid antiforgery token. Place after authentication.</summary>
    public static IApplicationBuilder UseAtlasAntiforgery(this IApplicationBuilder app) => app.UseMiddleware<AntiforgeryValidation>();

    public static RouteGroupBuilder MapIdentityEndpoints(this RouteGroupBuilder api)
    {
        IdentityEndpoints.MapAuthEndpoints(api);
        IdentityEndpoints.MapMeEndpoints(api);
        IdentityEndpoints.MapProfileEndpoints(api);
        return api;
    }

    internal static Task WriteProblem(HttpContext http, int status, string code, string detail)
    {
        var result = Atlas.Infrastructure.Http.ResultHttpExtensions.ToProblem(new SharedKernel.Results.Error(code, detail,
            status == StatusCodes.Status401Unauthorized ? SharedKernel.Results.ErrorKind.Unauthorized : SharedKernel.Results.ErrorKind.Forbidden));
        return result.ExecuteAsync(http);
    }
}

/// <summary>
/// Antiforgery for the SPA (ADR-0008): every POST, PUT, PATCH and DELETE under /api must carry the token from
/// GET /api/v1/auth/csrf in the X-XSRF-TOKEN header. Defence in depth on top of the SameSite session cookie.
/// </summary>
internal sealed class AntiforgeryValidation(RequestDelegate next)
{
    public const string HeaderName = "X-XSRF-TOKEN";

    public async Task InvokeAsync(HttpContext context, IAntiforgery antiforgery)
    {
        var method = context.Request.Method;
        var unsafeMethod = HttpMethods.IsPost(method) || HttpMethods.IsPut(method) || HttpMethods.IsPatch(method) || HttpMethods.IsDelete(method);
        if (unsafeMethod && context.Request.Path.StartsWithSegments("/api") && !await antiforgery.IsRequestValidAsync(context).ConfigureAwait(false))
        {
            await Atlas.Infrastructure.Http.ResultHttpExtensions.ToProblem(new SharedKernel.Results.Error(
                    "auth.antiforgery", "Your session token is missing or out of date. Refresh the page and try again.", SharedKernel.Results.ErrorKind.Validation))
                .ExecuteAsync(context).ConfigureAwait(false);
            return;
        }

        await next(context).ConfigureAwait(false);
    }
}
