using Atlas.Infrastructure.Http;
using Atlas.SharedKernel.Contracts;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging;

namespace Atlas.Infrastructure.Live;

/// <summary>
/// The one live connection of a signed-in tab. It carries hints ("this trip changed") and who else is looking at a
/// trip. There are no SignalR groups to join: every message goes to the people who are members at that moment, so
/// someone who was removed stops hearing about a trip at once.
/// </summary>
[Authorize]
public sealed class LiveHub(LivePresence presence, ITripAudience audience) : Hub
{
    public const string Path = "/hubs/live";
    public const string PresenceEvent = "presence";

    public override Task OnConnectedAsync()
    {
        if (!presence.Add(Context.ConnectionId, Context.User!.GetUserId()))
        {
            Context.Abort();
        }

        return base.OnConnectedAsync();
    }

    /// <summary>The tab now shows this trip. Ignored for a trip the person cannot open; the answer does not say so.</summary>
    public async Task Watch(Guid tripId)
    {
        var members = await audience.MembersAsync(tripId, Context.ConnectionAborted).ConfigureAwait(false);
        if (!members.Contains(Context.User!.GetUserId()))
        {
            return;
        }

        var before = presence.Watch(Context.ConnectionId, tripId);
        if (before is { } left && left != tripId)
        {
            await AnnounceAsync(left).ConfigureAwait(false);
        }

        await AnnounceAsync(tripId, members).ConfigureAwait(false);
    }

    public async Task Unwatch()
    {
        if (presence.Watch(Context.ConnectionId, null) is { } left)
        {
            await AnnounceAsync(left).ConfigureAwait(false);
        }
    }

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        if (presence.Remove(Context.ConnectionId) is { } left)
        {
            await AnnounceAsync(left).ConfigureAwait(false);
        }

        await base.OnDisconnectedAsync(exception).ConfigureAwait(false);
    }

    private async Task AnnounceAsync(Guid tripId, IReadOnlyList<Guid>? members = null)
    {
        // Not the connection's own token: when a tab closes, the others still need to hear it.
        members ??= await audience.MembersAsync(tripId, CancellationToken.None).ConfigureAwait(false);
        var here = presence.Watching(tripId).Where(w => members.Contains(w.UserId)).ToList();
        await Clients.Clients(here.Select(w => w.ConnectionId)).SendAsync(PresenceEvent, new { tripId, userIds = here.Select(w => w.UserId).Distinct() }, CancellationToken.None).ConfigureAwait(false);
    }
}

internal sealed partial class SignalRLiveUpdates(IHubContext<LiveHub> hub, ILogger<SignalRLiveUpdates> logger) : ILiveUpdates
{
    public async Task SendAsync(IReadOnlyCollection<Guid> userIds, string name, object payload)
    {
        if (userIds.Count == 0)
        {
            return;
        }

        try
        {
            await hub.Clients.Users(userIds.Select(id => id.ToString())).SendAsync(name, payload).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            LogFailed(ex);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "A live update could not be sent")]
    private partial void LogFailed(Exception ex);
}
