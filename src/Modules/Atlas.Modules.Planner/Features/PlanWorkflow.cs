using System.Globalization;
using System.Text;
using Atlas.AI.Contracts;
using Atlas.Modules.Planner.Domain;
using Atlas.SharedKernel.Contracts;
using Atlas.SharedKernel.Results;

namespace Atlas.Modules.Planner.Features;

/// <summary>A checked plan, or none if no AI gave a usable one, and what was done to get there.</summary>
internal sealed record PlanDraftResult(Itinerary? Itinerary, IReadOnlyList<WorkflowStep> Steps);

/// <summary>
/// How a plan is made (AI-M8): look up the weather, group the sights and work out the budget, all at once; let the AI write a
/// draft from that; check it; and at most once ask for repairs. The order is fixed here, and the AI is asked twice at the most.
/// </summary>
internal sealed class PlanWorkflow(PlannerAi ai, ITravelFacts facts)
{
    public static readonly WorkflowLimits Limits = new(Steps: 6, ToolCalls: 0, TimeSpan.FromSeconds(75));

    /// <summary>A repair is only started if it has a fair chance to finish.</summary>
    private static readonly TimeSpan RepairNeeds = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan LookUp = TimeSpan.FromSeconds(8);

    public async Task<Result<PlanDraftResult>> RunAsync(Plan plan, PlaceGuide guide, CancellationToken cancellationToken)
    {
        // Before anything is looked up for a request that can't go on.
        if (!await ai.HasConsentAsync(plan.UserId, cancellationToken).ConfigureAwait(false)) return PlannerErrors.ConsentNeeded;

        using var run = new WorkflowRun(Limits, cancellationToken);
        var weather = run.StepAsync("weather", ct => WeatherAsync(plan, guide, ct), LookUp);
        var sights = run.StepAsync("sights", _ => Task.FromResult(Sights(plan, guide, facts)));
        var budget = run.StepAsync("budget", _ => Task.FromResult(Budget(plan)));
        await Task.WhenAll(weather, sights, budget).ConfigureAwait(false);
        var context = string.Join("\n\n", new[] { await budget.ConfigureAwait(false), await weather.ConfigureAwait(false), await sights.ConfigureAwait(false) }.OfType<string>());

        Error? refused = null;
        var draft = await run.StepAsync("draft", async ct =>
        {
            var answer = await ai.GenerateAsync(plan, guide, context, ct).ConfigureAwait(false);
            if (!answer.IsSuccess) refused = answer.Error;
            return answer.IsSuccess && answer.Value is { } made ? StepResult.Done(made) : StepResult.Failed<Itinerary>();
        }).ConfigureAwait(false);
        if (refused is not null) return refused;
        if (draft is null) return new PlanDraftResult(null, run.Steps);

        var problems = PlanCheck.Problems(plan, draft);
        await run.StepAsync("check", _ => Task.FromResult(StepResult.Done(draft, Count(problems.Count)))).ConfigureAwait(false);
        if (problems.Count == 0 || run.TimeLeft < RepairNeeds || await ai.LeftTodayAsync(plan.UserId, cancellationToken).ConfigureAwait(false) == 0)
        {
            return new PlanDraftResult(draft, run.Steps);
        }

        var repaired = await run.StepAsync("repair", async ct =>
        {
            var answer = await ai.EditAsync(plan, draft, guide, [], $"Please repair these problems and change nothing else:\n- {string.Join("\n- ", problems)}", ct).ConfigureAwait(false);
            if (!answer.IsSuccess) return StepResult.Failed<Itinerary>();

            // A lower price for the same thing is not a repair.
            var operations = (answer.Value.Operations ?? []).Where(o => o is not null && !OnlyCheaper(o)).Take(PlannerAi.MaxOperations);
            var after = ItineraryRules.Apply(draft, operations, guide);
            var left = PlanCheck.Problems(plan, after).Count;
            return after.Days.All(d => d.Items.Count > 0) && left < problems.Count ? StepResult.Done(after, Count(left)) : StepResult.Failed<Itinerary>();
        }).ConfigureAwait(false);
        return new PlanDraftResult(repaired ?? draft, run.Steps);
    }

    private static string Count(int problems) => problems.ToString(CultureInfo.InvariantCulture);

    private static bool OnlyCheaper(PlanOperation o) =>
        o is { EstimatedCost: not null, Title: null, Kind: null, StartTime: null, EndTime: null, Place: null } && o.Op?.Trim().ToLowerInvariant() is "update" or "replace";

    private async Task<StepResult<string>> WeatherAsync(Plan plan, PlaceGuide guide, CancellationToken ct)
    {
        var (from, to) = (plan.StartDate, plan.StartDate.AddDays(plan.DayCount - 1));
        if (await facts.WeatherAsync(guide.Place, from, to, ct).ConfigureAwait(false) is not { } weather) return StepResult.Failed<string>();
        if (weather.Days.Count == 0) return StepResult.Skipped<string>("too-early");
        var sb = new StringBuilder("Forecast:");
        foreach (var d in weather.Days)
        {
            sb.Append(CultureInfo.InvariantCulture, $"\n- Day {d.Date.DayNumber - from.DayNumber + 1} ({d.Date:yyyy-MM-dd}): {d.Summary}, {d.MinC} to {d.MaxC} °C");
            if (d.RainChance is { } rain) sb.Append(CultureInfo.InvariantCulture, $", {rain}% chance of rain");
        }
        return StepResult.Done(UntrustedContent.Wrap("weather", sb.ToString()), Count(weather.Days.Count));
    }

    internal static StepResult<string> Sights(Plan plan, PlaceGuide guide, ITravelFacts facts)
    {
        if (guide.Sights.Count == 0) return StepResult.Skipped<string>("none");
        var areas = SightAreas.Group(guide, plan.Interests, (a, b) => facts.Between(a.Latitude, a.Longitude, b.Latitude, b.Longitude).Km);
        var sb = new StringBuilder("Sights, those that suit the interests first. Sights of one area are close together:");
        for (var i = 0; i < areas.Count; i++)
        {
            sb.Append(CultureInfo.InvariantCulture, $"\nArea {i + 1}:");
            foreach (var s in areas[i]) sb.Append(CultureInfo.InvariantCulture, $"\n- {s.Name} ({s.Kind})");
        }
        return StepResult.Done(UntrustedContent.Wrap("sights", sb.ToString()), Count(areas.Sum(a => a.Count)));
    }

    internal static StepResult<string> Budget(Plan plan)
    {
        if (plan.Budget is not { } budget) return StepResult.Skipped<string>("none");
        var day = budget / plan.DayCount;
        return StepResult.Done(string.Create(CultureInfo.InvariantCulture, $"The budget comes to about {day:0} {plan.Currency} a day for the group, or {day / plan.Travellers:0} for each person a day."));
    }
}

/// <summary>What is wrong with a plan, by plain rules. Written for the AI that should repair it.</summary>
internal static class PlanCheck
{
    public static IReadOnlyList<string> Problems(Plan plan, Itinerary itinerary, bool budget = true)
    {
        var problems = new List<string>();
        if (budget && plan.Budget is { } most && itinerary.EstimatedTotal > most)
        {
            problems.Add(string.Create(CultureInfo.InvariantCulture, $"The costs add up to {itinerary.EstimatedTotal:0.##} {plan.Currency}, but the budget is {most:0.##}. Replace or remove items."));
        }

        var seen = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < itinerary.Days.Count; i++)
        {
            PlanItem? before = null;
            foreach (var item in itinerary.Days[i].Items.Where(x => x.StartTime is not null).OrderBy(x => x.StartTime))
            {
                if (before?.EndTime > item.StartTime) problems.Add(string.Create(CultureInfo.InvariantCulture, $"On day {i + 1}, item {item.Id} starts before item {before.Id} ends."));
                before = item;
            }

            foreach (var item in itinerary.Days[i].Items.Where(x => x.Kind == "sight"))
            {
                if (!seen.TryAdd(item.Title, i + 1)) problems.Add(string.Create(CultureInfo.InvariantCulture, $"Item {item.Id} on day {i + 1} is a second visit to a sight that is already on day {seen[item.Title]}."));
            }
        }
        return problems;
    }
}
