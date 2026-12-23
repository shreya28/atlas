using Atlas.SharedKernel.Contracts;

namespace Atlas.Modules.Planner.Domain;

/// <summary>Picks the sights that suit someone and puts those close together into areas, so that a day needn't cross the city.</summary>
internal static class SightAreas
{
    public const int MaxSights = 40;
    public const double ReachKm = 3;

    public static IReadOnlyList<IReadOnlyList<SightRef>> Group(PlaceGuide guide, IReadOnlyList<string> interests, Func<SightRef, SightRef, double> distanceKm)
    {
        var liked = CataloguePlanner.LikedKinds(interests);
        var areas = new List<List<SightRef>>();
        // The sort keeps the most notable first within each half. The first sight of an area is its centre.
        foreach (var sight in guide.Sights.DistinctBy(s => s.Name).OrderBy(s => liked.Count > 0 && !liked.Contains(s.Kind)).Take(MaxSights))
        {
            var near = areas.Where(a => distanceKm(a[0], sight) <= ReachKm).MinBy(a => distanceKm(a[0], sight));
            if (near is null) areas.Add([sight]);
            else near.Add(sight);
        }
        return areas;
    }
}
