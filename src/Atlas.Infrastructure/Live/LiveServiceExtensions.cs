using Atlas.SharedKernel.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Atlas.Infrastructure.Live;

public static class LiveServiceExtensions
{
    public static IServiceCollection AddLiveUpdates(this IServiceCollection services)
    {
        // Tabs only ever send a trip id, so anything larger is refused.
        services.AddSignalR(o => o.MaximumReceiveMessageSize = 1024);
        services.AddSingleton<LivePresence>();
        services.AddSingleton<ILiveUpdates, SignalRLiveUpdates>();
        return services;
    }

    /// <summary>
    /// Browsers send cookies with WebSockets from any site and CORS does not stop them, so a page on another origin is
    /// refused here. The session cookie is SameSite=Lax as well; this also covers other sites on the same domain.
    /// </summary>
    public static IApplicationBuilder UseLiveOriginCheck(this IApplicationBuilder app, IReadOnlyCollection<string> allowedOrigins) =>
        app.Use(async (context, next) =>
        {
            if (context.Request.Path.StartsWithSegments("/hubs") && !IsAllowed(context.Request, allowedOrigins))
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                return;
            }

            await next(context).ConfigureAwait(false);
        });

    /// <summary>Ends the connection when the session cookie it was opened with expires.</summary>
    public static IEndpointConventionBuilder MapLiveUpdates(this IEndpointRouteBuilder app) =>
        app.MapHub<LiveHub>(LiveHub.Path, o => o.CloseOnAuthenticationExpiration = true);

    private static bool IsAllowed(HttpRequest request, IReadOnlyCollection<string> allowedOrigins)
    {
        var origin = request.Headers.Origin.ToString();
        return origin.Length == 0
            || allowedOrigins.Contains(origin, StringComparer.OrdinalIgnoreCase)
            || (Uri.TryCreate(origin, UriKind.Absolute, out var uri) && string.Equals(uri.Authority, request.Host.Value, StringComparison.OrdinalIgnoreCase));
    }
}
