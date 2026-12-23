using Atlas.SharedKernel.Contracts;

namespace Atlas.Modules.Planner.Domain;

/// <summary>
/// Builds a plan from the Atlas catalogue alone, with no AI: used when the person prefers it, or when no AI provider
/// can answer. The same request always gives the same plan. It has no prices, because the catalogue has none.
/// </summary>
internal static class CataloguePlanner
{
    private static readonly (TimeOnly Start, TimeOnly End)[][] Slots =
    [
        [(new(10, 0), new(12, 0)), (new(15, 0), new(17, 0))],
        [(new(9, 30), new(11, 30)), (new(13, 30), new(15, 30)), (new(16, 30), new(18, 0))],
        [(new(9, 0), new(10, 30)), (new(11, 0), new(12, 30)), (new(14, 0), new(15, 30)), (new(16, 30), new(18, 0))],
    ];

    public static Itinerary Build(PlaceGuide guide, int days, string pace, IReadOnlyList<string> interests)
    {
        var slots = Slots[pace switch { "relaxed" => 0, "full" => 2, _ => 1 }];
        var liked = LikedKinds(interests);
        // Kinds that suit the person's interests first, then the most notable; one visit each.
        var chosen = guide.Sights.DistinctBy(s => s.Name).OrderBy(s => liked.Count > 0 && !liked.Contains(s.Kind)).Take(slots.Length * days).ToList();
        var route = Route(chosen, guide.Place);

        var next = 1;
        var result = new List<PlanDay>();
        for (var day = 0; day < days; day++)
        {
            // Spread evenly: neighbours on the route share a day.
            var from = route.Count * day / days;
            var today = route.GetRange(from, (route.Count * (day + 1) / days) - from);
            List<PlanItem> items = today.Count == 0
                ? [new(ItineraryRules.NewId(next++), $"Free time in {guide.Place.Name}", "rest", null, null, guide.Place.Name, null, null, false)]
                : [.. today.Select((s, i) => new PlanItem(
                    ItineraryRules.NewId(next++),
                    ItineraryRules.Text(s.Name, Itinerary.MaxTitle)!,
                    "sight",
                    slots[i].Start,
                    slots[i].End,
                    ItineraryRules.Text(guide.Place.Name, Itinerary.MaxPlace),
                    null,
                    ItineraryRules.Text(s.Description, Itinerary.MaxNotes),
                    true))];
            result.Add(new PlanDay(null, items));
        }
        return new Itinerary(guide.Summary, result, next);
    }

    /// <summary>The kinds of sight that suit these interests; empty when they say nothing about sights.</summary>
    internal static HashSet<string> LikedKinds(IEnumerable<string> interests) => [.. interests.SelectMany(Kinds)];

    /// <summary>Always goes on to the nearest sight not yet visited, starting near the centre, so each day stays in one area.</summary>
    private static List<SightRef> Route(List<SightRef> sights, PlaceRef start)
    {
        var left = new List<SightRef>(sights);
        var route = new List<SightRef>();
        var (lat, lng) = (start.Latitude, start.Longitude);
        while (left.Count > 0)
        {
            var nearest = left.MinBy(s => Apart(s, lat, lng))!;
            left.Remove(nearest);
            route.Add(nearest);
            (lat, lng) = (nearest.Latitude, nearest.Longitude);
        }
        return route;
    }

    /// <summary>Good enough to compare distances within one place.</summary>
    private static double Apart(SightRef s, double lat, double lng)
    {
        var x = (s.Longitude - lng) * Math.Cos(lat * Math.PI / 180);
        var y = s.Latitude - lat;
        return (x * x) + (y * y);
    }

    private static string[] Kinds(string interest) => interest switch
    {
        "culture" => ["museum", "worship", "historic"],
        "cities" => ["landmark", "museum"],
        "nature" or "mountains" or "beaches" or "adventure" or "wellness" => ["nature"],
        _ => [],
    };
}
