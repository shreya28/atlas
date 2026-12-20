using System.Reflection;
using Atlas.Infrastructure.Http;
using Atlas.Infrastructure.Persistence.Platform;
using Atlas.SharedKernel.Messaging;
using Atlas.SharedKernel.Results;
using Atlas.SharedKernel.Time;

namespace Atlas.Api.Features.Meta;

public sealed record ServiceMetaResponse(string Name, string Version, string Environment, DateTimeOffset ServerTimeUtc, string Database);

internal sealed record GetServiceMetaQuery : IRequest<ServiceMetaResponse>;

internal sealed class GetServiceMetaHandler(PlatformDbContext db, IClock clock, IHostEnvironment env) : IRequestHandler<GetServiceMetaQuery, ServiceMetaResponse>
{
    private static readonly string Version =
        typeof(GetServiceMetaHandler).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "0.0.0";

    public async Task<Result<ServiceMetaResponse>> Handle(GetServiceMetaQuery request, CancellationToken cancellationToken)
    {
        bool connected;
        using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
        {
            timeout.CancelAfter(TimeSpan.FromSeconds(3));
            try
            {
                connected = await db.Database.CanConnectAsync(timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                connected = false;
            }
        }

        return new ServiceMetaResponse("Atlas", Version, env.EnvironmentName, clock.UtcNow, connected ? "connected" : "unavailable");
    }
}

internal static class MetaEndpoints
{
    public static RouteGroupBuilder MapMetaEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/meta", async (ISender sender, CancellationToken ct) => (await sender.Send(new GetServiceMetaQuery(), ct).ConfigureAwait(false)).ToHttpResult())
            .WithName("GetServiceMeta")
            .WithSummary("Service name, version and database connectivity.")
            .Produces<ServiceMetaResponse>()
            .AllowAnonymous();
        return api;
    }
}
