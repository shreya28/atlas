using Microsoft.AspNetCore.HttpOverrides;

namespace Atlas.Api.Infrastructure;

/// <summary>
/// Behind a proxy every request comes from the proxy's address over plain HTTP. The proxy says who really asked, and how, in
/// headers. They are believed only from the networks in <c>Proxy:Networks</c>, because anybody can send such headers.
/// </summary>
internal static class ReverseProxy
{
    public static IApplicationBuilder UseReverseProxy(this IApplicationBuilder app, IConfiguration configuration)
    {
        var networks = configuration.GetSection("Proxy:Networks").Get<string[]>() ?? [];
        if (networks.Length == 0)
        {
            return app;
        }

        var options = new ForwardedHeadersOptions { ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto, ForwardLimit = 1 };
        options.KnownIPNetworks.Clear();
        options.KnownProxies.Clear();
        foreach (var network in networks)
        {
            options.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(network));
        }

        return app.UseForwardedHeaders(options);
    }
}
