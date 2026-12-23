using Atlas.Modules.Planner.Domain;
using Atlas.Modules.Planner.Features;
using Atlas.SharedKernel.Contracts;

namespace Atlas.UnitTests;

public class PlannerRulesTests
{
    private static readonly PlaceGuide Madurai = new(
        new PlaceRef("madurai", "Madurai", "India", 9.92, 78.12, "INR"),
        "A temple city.",
        [1, 2, 12],
        [
            new SightRef("Meenakshi Temple", "worship", "Hindu temple", 9.9195, 78.1193),
            new SightRef("Thirumalai Nayakkar Mahal", "historic", "17th-century palace", 9.9149, 78.1240),
            new SightRef("Gandhi Memorial Museum", "museum", null, 9.9299, 78.1383),
            new SightRef("Vaigai Dam", "nature", null, 10.0536, 77.5897),
            new SightRef("Alagar Koyil", "worship", null, 10.0740, 78.2140),
        ]);

    private static DraftItem Draft(string? title, string? start = null, string? end = null, string? kind = "sight", decimal? cost = null, string? place = null) =>
        new(title, kind, start, end, place, cost, null);

    private static Itinerary Plan() => ItineraryRules.Clean(
        new DraftItinerary("Two days.", [
            new DraftDay("Temples", [Draft("Meenakshi Temple", "09:00", "11:00", cost: 50), Draft("Lunch", "13:00", "14:00", "food", 600)]),
            new DraftDay("Palaces", [Draft("Thirumalai Nayakkar Mahal", "10:00", "12:00")]),
        ]), 2, Madurai)!;

    // ---- Cleaning what a model wrote ----

    [Fact]
    public void Clean_gives_every_item_its_own_id_and_adds_up_the_costs()
    {
        var plan = Plan();
        plan.Days.SelectMany(d => d.Items).Select(i => i.Id).Should().Equal("a1", "a2", "a3");
        plan.NextId.Should().Be(4);
        plan.EstimatedTotal.Should().Be(650);
    }

    [Fact]
    public void Clean_refuses_a_plan_with_missing_or_empty_days()
    {
        var day = new DraftDay("One", [Draft("Walk")]);
        ItineraryRules.Clean(new DraftItinerary("", [day]), 2, Madurai).Should().BeNull();
        ItineraryRules.Clean(new DraftItinerary("", [day, new DraftDay("Two", [])]), 2, Madurai).Should().BeNull();
        ItineraryRules.Clean(new DraftItinerary("", [day, new DraftDay("Two", [Draft("  ")])]), 2, Madurai).Should().BeNull();
        ItineraryRules.Clean(new DraftItinerary("", null), 1, Madurai).Should().BeNull();
        ItineraryRules.Clean(new DraftItinerary("", [null!]), 1, Madurai).Should().BeNull();
    }

    [Fact]
    public void Clean_drops_extra_days()
    {
        var day = new DraftDay("One", [Draft("Walk")]);
        ItineraryRules.Clean(new DraftItinerary("", [day, day, day]), 2, Madurai)!.Days.Should().HaveCount(2);
    }

    [Fact]
    public void Clean_corrects_bad_kinds_times_and_costs_instead_of_trusting_them()
    {
        var items = ItineraryRules.Clean(new DraftItinerary("", [new DraftDay(null, [
            Draft("A", "25:99", "11:00", "casino", -5),
            Draft("B", "10:00", "09:00", "FOOD", 99_999_999_999m),
        ])]), 1, Madurai)!.Days[0].Items;

        items[0].Should().Match<PlanItem>(i => i.Kind == "other" && i.StartTime == null && i.EndTime == null && i.EstimatedCost == null);
        items[1].Should().Match<PlanItem>(i => i.Kind == "food" && i.StartTime == new TimeOnly(10, 0) && i.EndTime == null && i.EstimatedCost == null);
    }

    [Fact]
    public void Clean_limits_the_items_in_a_day_and_the_length_of_text()
    {
        var plan = ItineraryRules.Clean(new DraftItinerary(new string('s', 5000), [new DraftDay(new string('t', 500), [.. Enumerable.Range(0, 50).Select(i => Draft(new string('x', 500)))])]), 1, Madurai)!;
        plan.Summary.Should().HaveLength(Itinerary.MaxSummary);
        plan.Days[0].Title.Should().HaveLength(Itinerary.MaxTitle);
        plan.Days[0].Items.Should().HaveCount(Itinerary.MaxItemsPerDay).And.OnlyContain(i => i.Title.Length == Itinerary.MaxTitle);
    }

    [Theory]
    [InlineData("Morning at MEENAKSHI temple", true)]
    [InlineData("Meenakshi  Temple.", true)]
    [InlineData("Meenakshi Templeton Hotel", false)]
    [InlineData("Golden Lotus Café", false)]
    public void Only_items_that_name_a_catalogue_sight_are_verified(string title, bool verified) =>
        ItineraryRules.NamesASight(Madurai, title).Should().Be(verified);

    [Fact]
    public void Text_is_one_line_without_control_characters_and_never_splits_an_emoji()
    {
        ItineraryRules.Text(" a\n\tb\u0000 c ", 50).Should().Be("a b c");
        ItineraryRules.Text("\u0001", 50).Should().BeNull();
        ItineraryRules.Text("abc🏛def", 5).Should().Be("abc…");
    }

    // ---- Edits ----

    [Fact]
    public void An_edit_leaves_the_other_days_exactly_as_they_were()
    {
        var before = Plan();
        var after = ItineraryRules.Apply(before, [new PlanOperation("add", Day: 1, Title: "Evening market", Kind: "experience", StartTime: "18:00")], Madurai);
        after.Days[1].Should().BeSameAs(before.Days[1]);
        after.Days[0].Items.Select(i => i.Id).Should().Equal("a1", "a2", "a4");
        ItineraryRules.Compare(before, after).Should().ContainSingle().Which.Should().Be(new PlanChange("added", "a4", "Evening market", 1));
    }

    [Fact]
    public void Update_changes_only_the_fields_given()
    {
        var before = Plan();
        var after = ItineraryRules.Apply(before, [new PlanOperation("update", "a2", EstimatedCost: 400)], Madurai);
        after.Days[0].Items[1].Should().Be(before.Days[0].Items[1] with { EstimatedCost = 400 });
    }

    [Fact]
    public void Replace_clears_the_fields_left_empty()
    {
        var after = ItineraryRules.Apply(Plan(), [new PlanOperation("replace", "a2", Title: "Late lunch", Kind: "food")], Madurai);
        after.Days[0].Items[1].Should().Be(new PlanItem("a2", "Late lunch", "food", null, null, null, null, null, false));
    }

    [Fact]
    public void Replace_can_put_the_item_on_another_day()
    {
        var after = ItineraryRules.Apply(Plan(), [new PlanOperation("replace", "a2", 2, "Early lunch", "food", "09:00")], Madurai);
        after.Days[0].Items.Select(i => i.Id).Should().Equal("a1");
        after.Days[1].Items.Select(i => i.Id).Should().Equal("a2", "a3");
    }

    [Fact]
    public void A_new_time_moves_the_item_to_its_place_in_the_day()
    {
        var after = ItineraryRules.Apply(Plan(), [new PlanOperation("update", "a2", StartTime: "08:00", EndTime: "08:45")], Madurai);
        after.Days[0].Items.Select(i => i.Id).Should().Equal("a2", "a1");
    }

    [Fact]
    public void Move_and_remove_are_reported_as_such()
    {
        var before = Plan();
        var after = ItineraryRules.Apply(before, [new PlanOperation("move", "a1", 2), new PlanOperation("remove", "a3"), new PlanOperation("title", Day: 2, Title: "Mixed")], Madurai);
        after.Days[1].Items.Should().ContainSingle().Which.Id.Should().Be("a1");
        ItineraryRules.Compare(before, after).Should().BeEquivalentTo([
            new PlanChange("retitled", null, "Mixed", 2),
            new PlanChange("moved", "a1", "Meenakshi Temple", 2),
            new PlanChange("removed", "a3", "Thirumalai Nayakkar Mahal", 2),
        ]);
    }

    [Fact]
    public void Edits_that_make_no_sense_change_nothing()
    {
        var before = Plan();
        var after = ItineraryRules.Apply(before, [
            new PlanOperation("remove", "a99"),
            new PlanOperation("add", Day: 9, Title: "Nowhere"),
            new PlanOperation("add", Day: 0, Title: "Nowhere"),
            new PlanOperation("add", Day: 1),
            new PlanOperation("move", "a1"),
            new PlanOperation("move", "a1", 1),
            new PlanOperation("book", "a1"),
            new PlanOperation(null!),
            null!,
        ], Madurai);
        ItineraryRules.Compare(before, after).Should().BeEmpty();
        after.Should().BeEquivalentTo(before);
    }

    [Fact]
    public void A_full_day_takes_no_more()
    {
        var plan = Plan();
        for (var i = 0; i < 30; i++) plan = ItineraryRules.Apply(plan, [new PlanOperation("add", Day: 2, Title: $"Stop {i}")], Madurai);
        plan.Days[1].Items.Should().HaveCount(Itinerary.MaxItemsPerDay);
        ItineraryRules.Apply(plan, [new PlanOperation("move", "a1", 2)], Madurai).Days[0].Items.Should().HaveCount(2);
    }

    [Fact]
    public void An_edit_cannot_mark_a_place_as_verified()
    {
        var after = ItineraryRules.Apply(Plan(), [new PlanOperation("update", "a1", Title: "Secret rooftop bar")], Madurai);
        after.Days[0].Items[0].Verified.Should().BeFalse();
    }

    [Fact]
    public void A_meal_near_a_sight_is_not_a_verified_sight()
    {
        var items = ItineraryRules.Clean(new DraftItinerary("", [new DraftDay(null, [Draft("Lunch", kind: "food", place: "Meenakshi Temple"), Draft("Morning visit", place: "Meenakshi Temple")])]), 1, Madurai)!.Days[0].Items;
        items.Select(i => i.Verified).Should().Equal(false, true);
    }

    // ---- Undo ----

    [Fact]
    public void Repeated_undos_go_further_back_instead_of_swapping_two_states()
    {
        // r1, r2, r3, then r4 undoes to r2, r5 is an edit, r6 undoes to r4.
        var restored = new Dictionary<int, int> { [4] = 2 };
        PlanStore.Previous(3, new Dictionary<int, int>()).Should().Be(2);
        PlanStore.Previous(4, restored).Should().Be(1);
        PlanStore.Previous(5, restored).Should().Be(4);
        restored[6] = 4;
        PlanStore.Previous(6, restored).Should().Be(1);
        restored[7] = 1;
        PlanStore.Previous(7, restored).Should().BeNull();
        PlanStore.Previous(1, restored).Should().BeNull();
    }

    // ---- Plans without AI ----

    [Theory]
    [InlineData(1, "relaxed")]
    [InlineData(2, "balanced")]
    [InlineData(7, "full")]
    [InlineData(14, "full")]
    public void A_catalogue_plan_fills_every_day_with_verified_sights_or_free_time(int days, string pace)
    {
        var plan = CataloguePlanner.Build(Madurai, days, pace, []);
        plan.Days.Should().HaveCount(days).And.OnlyContain(d => d.Items.Count > 0);
        var items = plan.Days.SelectMany(d => d.Items).ToList();
        items.Select(i => i.Id).Should().OnlyHaveUniqueItems();
        items.Where(i => i.Kind == "sight").Select(i => i.Title).Should().OnlyHaveUniqueItems();
        items.Should().OnlyContain(i => i.Verified == (i.Kind == "sight") && i.EstimatedCost == null);
    }

    [Fact]
    public void A_catalogue_plan_puts_matching_interests_first_and_is_repeatable()
    {
        var plan = CataloguePlanner.Build(Madurai, 1, "relaxed", ["nature"]);
        plan.Days[0].Items.Select(i => i.Title).Should().Contain("Vaigai Dam");
        CataloguePlanner.Build(Madurai, 1, "relaxed", ["nature"]).Should().BeEquivalentTo(plan);
    }

    [Fact]
    public void A_place_without_sights_still_gives_an_honest_plan()
    {
        var plan = CataloguePlanner.Build(Madurai with { Sights = [] }, 3, "balanced", []);
        plan.Days.Should().OnlyContain(d => d.Items.Count == 1 && d.Items[0].Kind == "rest" && !d.Items[0].Verified);
    }
}
