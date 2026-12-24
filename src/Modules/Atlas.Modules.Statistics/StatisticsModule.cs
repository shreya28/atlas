using Atlas.Modules.Statistics.Features;
using Microsoft.AspNetCore.Routing;

namespace Atlas.Modules.Statistics;

/// <summary>
/// Travel statistics and achievements (M12). It has no tables: everything is counted from the trips, places and memories
/// each time it is asked for, so a number can't disagree with them, and nothing is left when they are deleted.
/// </summary>
public static class StatisticsModule
{
    public static RouteGroupBuilder MapStatisticsEndpoints(this RouteGroupBuilder api)
    {
        ArgumentNullException.ThrowIfNull(api);
        StatisticsEndpoints.Map(api);
        return api;
    }
}
