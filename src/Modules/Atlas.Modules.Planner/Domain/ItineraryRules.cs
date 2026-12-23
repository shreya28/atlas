using System.Globalization;
using System.Text;
using Atlas.SharedKernel.Contracts;

namespace Atlas.Modules.Planner.Domain;

/// <summary>An itinerary as a model writes it: nothing here can be trusted until <see cref="ItineraryRules.Clean"/> has checked it.</summary>
internal sealed record DraftItinerary(string? Summary, IReadOnlyList<DraftDay>? Days);

internal sealed record DraftDay(string? Title, IReadOnlyList<DraftItem>? Items);

internal sealed record DraftItem(string? Title, string? Kind, string? StartTime, string? EndTime, string? Place, decimal? EstimatedCost, string? Notes);

/// <summary>Turns untrusted drafts and edits into plans that keep every rule: right number of days, sane times and costs, bounded text.</summary>
internal static class ItineraryRules
{
    /// <summary>Null when the draft is unusable: too few days, or a day with nothing on it.</summary>
    public static Itinerary? Clean(DraftItinerary draft, int days, PlaceGuide guide)
    {
        if (draft.Days is null || draft.Days.Count < days) return null;
        var next = 1;
        var result = new List<PlanDay>();
        foreach (var day in draft.Days.Take(days))
        {
            var items = (day?.Items ?? [])
                .Where(i => i is not null)
                .Select(i => Item("", i.Title, i.Kind, Time(i.StartTime), Time(i.EndTime), i.Place, i.EstimatedCost, i.Notes, guide))
                .OfType<PlanItem>()
                .Take(Itinerary.MaxItemsPerDay)
                .Select(i => i with { Id = NewId(next++) })
                .ToList();
            if (items.Count == 0) return null;
            result.Add(new PlanDay(Text(day!.Title, Itinerary.MaxTitle), Sorted(items)));
        }
        return new Itinerary(Text(draft.Summary, Itinerary.MaxSummary) ?? "", result, next);
    }

    /// <summary>Applies the edits that make sense and ignores the rest. Days and items nobody mentioned come back untouched.</summary>
    public static Itinerary Apply(Itinerary plan, IEnumerable<PlanOperation> operations, PlaceGuide guide)
    {
        var days = plan.Days.Select(d => (d.Title, Items: d.Items.ToList())).ToList();
        var next = plan.NextId;
        foreach (var op in operations)
        {
            if (op is null) continue;
            var day = op.Day is { } n && n >= 1 && n <= days.Count ? n - 1 : -1;
            var from = op.ItemId is null ? -1 : days.FindIndex(d => d.Items.Exists(i => i.Id == op.ItemId));
            var old = from < 0 ? null : days[from].Items.Find(i => i.Id == op.ItemId);
            switch (op.Op?.Trim().ToLowerInvariant())
            {
                case "add" when day >= 0 && days[day].Items.Count < Itinerary.MaxItemsPerDay:
                    if (Item(NewId(next), op.Title, op.Kind, Time(op.StartTime), Time(op.EndTime), op.Place, op.EstimatedCost, op.Notes, guide) is { } added)
                    {
                        next++;
                        Insert(days[day].Items, added);
                    }
                    break;
                case "update" when old is not null:
                    var start = Time(op.StartTime) ?? old.StartTime;
                    // A new start alone keeps the old end only if it still makes sense.
                    Put(Item(old.Id, Text(op.Title, Itinerary.MaxTitle) ?? old.Title, op.Kind ?? old.Kind, start, Time(op.EndTime) ?? old.EndTime,
                        op.Place ?? old.Place, op.EstimatedCost ?? old.EstimatedCost, op.Notes ?? old.Notes, guide));
                    break;
                case "replace" when old is not null:
                    var replacement = Item(old.Id, op.Title, op.Kind, Time(op.StartTime), Time(op.EndTime), op.Place, op.EstimatedCost, op.Notes, guide);
                    if (replacement is not null && day >= 0 && day != from && days[day].Items.Count < Itinerary.MaxItemsPerDay)
                    {
                        days[from].Items.Remove(old);
                        Insert(days[day].Items, replacement);
                    }
                    else
                    {
                        Put(replacement);
                    }
                    break;
                case "remove" when old is not null:
                    days[from].Items.Remove(old);
                    break;
                case "move" when old is not null && day >= 0 && day != from && days[day].Items.Count < Itinerary.MaxItemsPerDay:
                    days[from].Items.Remove(old);
                    Insert(days[day].Items, old);
                    break;
                case "title" when day >= 0:
                    days[day] = (Text(op.Title, Itinerary.MaxTitle), days[day].Items);
                    break;
            }

            void Put(PlanItem? item)
            {
                if (item is null) return;
                var list = days[from].Items;
                var at = list.IndexOf(old!);
                if (item.StartTime == old!.StartTime)
                {
                    list[at] = item;
                    return;
                }
                list.RemoveAt(at);
                Insert(list, item);
            }
        }
        return plan with { Days = [.. days.Select((d, i) => Same(plan.Days[i], d) ? plan.Days[i] : new PlanDay(d.Title, d.Items))], NextId = next };
    }

    public static IReadOnlyList<PlanChange> Compare(Itinerary before, Itinerary after)
    {
        var changes = new List<PlanChange>();
        var old = before.Days.SelectMany((d, i) => d.Items.Select(item => (Day: i + 1, Item: item))).ToDictionary(x => x.Item.Id);
        for (var i = 0; i < after.Days.Count; i++)
        {
            if (i < before.Days.Count && before.Days[i].Title != after.Days[i].Title)
                changes.Add(new("retitled", null, after.Days[i].Title ?? "", i + 1));
            foreach (var item in after.Days[i].Items)
            {
                if (!old.Remove(item.Id, out var was)) changes.Add(new("added", item.Id, item.Title, i + 1));
                else if (was.Item != item) changes.Add(new("changed", item.Id, item.Title, i + 1));
                else if (was.Day != i + 1) changes.Add(new("moved", item.Id, item.Title, i + 1));
            }
        }
        changes.AddRange(old.Values.Select(x => new PlanChange("removed", x.Item.Id, x.Item.Title, x.Day)));
        return changes;
    }

    public static string NewId(int number) => string.Create(CultureInfo.InvariantCulture, $"a{number}");

    /// <summary>"9:30", "09:30" or "09:30:00"; anything else is no time at all.</summary>
    public static TimeOnly? Time(string? value) =>
        TimeOnly.TryParseExact(value?.Trim(), ["H:mm", "HH:mm", "HH:mm:ss"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var time) ? time : null;

    /// <summary>One tidy line of text without control characters, or null.</summary>
    public static string? Text(string? value, int max)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var clean = string.Join(' ', new string([.. value.Select(c => char.IsControl(c) ? ' ' : c)]).Split(' ', StringSplitOptions.RemoveEmptyEntries));
        if (clean.Length <= max) return clean.Length == 0 ? null : clean;
        var cut = char.IsHighSurrogate(clean[max - 2]) ? max - 2 : max - 1;
        return clean[..cut].TrimEnd() + "…";
    }

    /// <summary>Whether the text names a sight in the catalogue, compared without accents, case or punctuation, as whole words.</summary>
    public static bool NamesASight(PlaceGuide guide, params string?[] texts)
    {
        var haystacks = texts.Where(t => t is not null).Select(t => Fold(t!)).ToList();
        return guide.Sights.Select(s => Fold(s.Name)).Any(name => name.Trim().Length >= 4 && haystacks.Exists(h => h.Contains(name, StringComparison.Ordinal)));
    }

    private static PlanItem? Item(string id, string? title, string? kind, TimeOnly? start, TimeOnly? end, string? place, decimal? cost, string? notes, PlaceGuide guide)
    {
        if (Text(title, Itinerary.MaxTitle) is not { } name) return null;
        var type = kind?.Trim().ToLowerInvariant();
        if (type is null || !Itinerary.Kinds.Contains(type)) type = "other";
        if (start is null || end <= start) end = null;
        decimal? money = cost is >= 0 and <= Itinerary.MaxCost ? decimal.Round(cost.Value, 2) : null;
        var where = Text(place, Itinerary.MaxPlace);
        // Lunch "at the City Palace" is not a catalogue sight: only a visit can be verified.
        var verified = type is "sight" or "experience" && NamesASight(guide, name, where);
        return new PlanItem(id, name, type, start, end, where, money, Text(notes, Itinerary.MaxNotes), verified);
    }

    private static bool Same(PlanDay before, (string? Title, List<PlanItem> Items) after) =>
        before.Title == after.Title && before.Items.SequenceEqual(after.Items);

    private static List<PlanItem> Sorted(List<PlanItem> items) =>
        items.TrueForAll(i => i.StartTime is not null) ? [.. items.OrderBy(i => i.StartTime)] : items;

    /// <summary>Puts an item before the first later one; without a time it goes last.</summary>
    private static void Insert(List<PlanItem> items, PlanItem item)
    {
        var at = item.StartTime is null ? -1 : items.FindIndex(i => i.StartTime > item.StartTime);
        items.Insert(at < 0 ? items.Count : at, item);
    }

    private static string Fold(string text)
    {
        var sb = new StringBuilder(" ");
        foreach (var c in text.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            if (char.IsLetterOrDigit(c)) sb.Append(char.ToLowerInvariant(c));
            else if (c is not ('\'' or '’') && sb[^1] != ' ') sb.Append(' ');
        }
        return sb.Append(sb[^1] == ' ' ? "" : " ").ToString();
    }
}
