using Atlas.Modules.Planner.Assistant;
using Atlas.Modules.Planner.Domain;
using Atlas.Modules.Planner.Features;
using Atlas.SharedKernel.Contracts;

namespace Atlas.UnitTests;

public sealed class AssistantRulesTests
{
    private static readonly DateOnly Day1 = new(2027, 1, 10);
    private static readonly TripSnapshotItem Walk = new(new(Guid.NewGuid(), 7), new(Day1, "City walk", "experience", new(10, 0), new(12, 0), "Old city", 300));
    private static readonly TripSnapshot Trip = new("Jaipur", Day1, Day1.AddDays(2), "INR", 1, true, [], [new(Day1, null, [Walk])]);
    private static readonly Dictionary<string, TripSnapshotItem> Items = new() { ["a1"] = Walk };

    private static SuggestedChange Change(string op, string? item = null, string? date = null, string? title = null, string? kind = null, string? start = null, string? end = null, decimal? cost = null) =>
        new(op, item, date, title, kind, start, end, null, cost);

    private static IReadOnlyList<CheckedChange> Check(params SuggestedChange[] changes) => TripAssistant.Check(Trip, Items, changes);

    [Fact]
    public void A_suggestion_must_name_a_day_and_an_item_of_the_trip()
    {
        Check(
            Change("add", date: "2027-01-09", title: "Too early"),
            Change("add", date: "tomorrow", title: "No date"),
            Change("add", date: "2027-01-11"),
            Change("update", "a9", title: "Unknown"),
            Change("update", "a1", date: "2027-02-01"),
            Change("remove", "a9"),
            Change("pay", "a1"),
            null!).Should().BeEmpty();
    }

    [Fact]
    public void A_change_keeps_what_was_not_mentioned_and_one_without_effect_is_dropped()
    {
        Check(Change("update", "a1", title: "City walk", start: "10:00")).Should().BeEmpty();
        var moved = Check(Change("update", "[a1]", date: "2027-01-11", start: "15:00"), Change("remove", "a1")).Should().ContainSingle("one change for each item").Which;
        moved.Item.Should().Be(Walk.Ref);
        moved.Before.Should().Be(Walk.Plan);
        moved.After.Should().Be(Walk.Plan with { Date = Day1.AddDays(1), StartTime = new(15, 0), EndTime = null }, "the old end was before the new start");
    }

    [Fact]
    public void New_items_are_cleaned_and_there_are_never_more_than_five()
    {
        var added = Check([.. Enumerable.Range(0, 9).Select(i => Change("add", date: "2027-01-11", title: $"Stop\n{i}", kind: "gambling", start: "25:00", end: "09:00", cost: -5))]);
        added.Should().HaveCount(TripAssistant.MaxChanges);
        added[0].Should().Be(new CheckedChange(null, null, new(Day1.AddDays(1), "Stop 0", "other", null, null, null, null)));
    }

    [Fact]
    public void Sights_close_together_share_an_area_and_liked_ones_come_first()
    {
        SightRef Sight(string name, string kind, double at) => new(name, kind, null, at, 0);
        var guide = new PlaceGuide(new("x", "X", "Y", 0, 0, null), "", [], [Sight("Tower", "landmark", 0), Sight("Lake", "nature", 50), Sight("Park", "nature", 51), Sight("Gate", "landmark", 2), Sight("Gate", "landmark", 2)]);
        SightAreas.Group(guide, ["nature"], (a, b) => Math.Abs(a.Latitude - b.Latitude)).Select(a => string.Join(',', a.Select(s => s.Name))).Should().Equal("Lake,Park", "Tower,Gate");
    }

    [Fact]
    public void The_check_finds_a_broken_budget_overlaps_and_second_visits()
    {
        var plan = new Plan(Guid.NewGuid()) { DestinationSlug = "x", DestinationName = "X", CountryName = "Y", Currency = "INR", Pace = "balanced", Budget = 1000 };
        PlanItem Item(string id, string title, int from, int to, decimal? cost) => new(id, title, "sight", new(from, 0), new(to, 0), null, cost, null, true);
        var good = new Itinerary("", [new(null, [Item("a1", "Fort", 9, 11, 600)]), new(null, [Item("a2", "Lake", 9, 11, 400)])], 3);
        PlanCheck.Problems(plan, good).Should().BeEmpty();
        var bad = new Itinerary("", [new(null, [Item("a1", "Fort", 9, 11, 600), Item("a2", "Lake", 10, 12, 400)]), new(null, [Item("a3", "fort", 9, 11, 1)])], 4);
        PlanCheck.Problems(plan, bad).Should().HaveCount(3);
    }
}
