using Atlas.Modules.Identity.Persistence;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Atlas.Modules.Identity.Security;

/// <summary>A session that was signed out. Only a random id: it says nothing about whose it was.</summary>
public sealed class EndedSession
{
    public Guid Id { get; set; }

    public DateTimeOffset EndedAt { get; set; }
}

/// <summary>
/// The session cookie carries everything needed to accept it, so removing it from the browser doesn't stop a copy.
/// Every session therefore gets an id, and the ids of those that were signed out are remembered until any copy has expired.
/// </summary>
internal sealed class EndedSessions(IServiceScopeFactory scopes, IMemoryCache cache, TimeProvider clock, IOptions<SecurityStampValidatorOptions> options)
{
    private const string Key = "atlas.session";

    // Longer than the 14 days a cookie lasts. An ended session is refused, so its cookie is never renewed.
    private static readonly TimeSpan Keep = TimeSpan.FromDays(15);

    /// <summary>Gives a new session its id, and ends the one it replaces in this browser.</summary>
    public async Task StartAsync(CookieSigningInContext context)
    {
        var before = await CurrentAsync(context.HttpContext).ConfigureAwait(false);
        // Refreshing a session, such as after a password change, keeps its id.
        if (IdOf(context.Properties) is not { } id)
        {
            id = Guid.NewGuid();
            context.Properties.Items[Key] = id.ToString("N");
        }

        if (before is { } old && old != id)
        {
            await EndAsync(old, context.HttpContext.RequestAborted).ConfigureAwait(false);
        }
    }

    public async Task EndCurrentAsync(HttpContext http)
    {
        if (await CurrentAsync(http).ConfigureAwait(false) is { } id)
        {
            // Not cancelled when the person closes the page: they asked to be signed out.
            await EndAsync(id, CancellationToken.None).ConfigureAwait(false);
        }
    }

    /// <summary>Known at once where the sign-out happened. Other servers, if there are any, ask again after the revalidation interval.</summary>
    public async Task<bool> HasEndedAsync(CookieValidatePrincipalContext context)
    {
        if (IdOf(context.Properties) is not { } id)
        {
            return true;
        }

        context.HttpContext.Items[Key] = id;
        var ct = context.HttpContext.RequestAborted;

        if (cache.TryGetValue((Key, id), out bool ended))
        {
            return ended;
        }

        var scope = scopes.CreateAsyncScope();
        await using var _ = scope.ConfigureAwait(false);
        var db = scope.ServiceProvider.GetRequiredService<IdentityModuleDbContext>();
        ended = await db.EndedSessions.AnyAsync(s => s.Id == id, ct).ConfigureAwait(false);
        // A sign-out may have finished while the question was on its way.
        if (!cache.TryGetValue((Key, id), out bool _) && options.Value.ValidationInterval > TimeSpan.Zero)
        {
            cache.Set((Key, id), ended, options.Value.ValidationInterval);
        }

        return ended;
    }

    private async Task EndAsync(Guid id, CancellationToken ct)
    {
        var scope = scopes.CreateAsyncScope();
        await using var _ = scope.ConfigureAwait(false);
        var db = scope.ServiceProvider.GetRequiredService<IdentityModuleDbContext>();
        var now = clock.GetUtcNow();
        await db.Database.ExecuteSqlAsync($"INSERT INTO identity.ended_sessions (id, ended_at) VALUES ({id}, {now}) ON CONFLICT DO NOTHING", ct).ConfigureAwait(false);
        cache.Set((Key, id), true, TimeSpan.FromHours(1));
        var old = now - Keep;
        await db.EndedSessions.Where(s => s.EndedAt < old).ExecuteDeleteAsync(ct).ConfigureAwait(false);
    }

    private static async Task<Guid?> CurrentAsync(HttpContext http)
    {
        // Checking a cookie can itself sign the person out, such as after "sign out everywhere".
        // Asking for the result of that check here would then wait for itself for ever, so its id is noted beforehand.
        if (http.Items.TryGetValue(Key, out var noted) && noted is Guid known)
        {
            return known;
        }

        var current = await http.AuthenticateAsync(IdentityConstants.ApplicationScheme).ConfigureAwait(false);
        return current.Succeeded ? IdOf(current.Properties) : null;
    }

    private static Guid? IdOf(AuthenticationProperties? properties) =>
        properties?.Items.TryGetValue(Key, out var text) == true && Guid.TryParse(text, out var id) ? id : null;
}
