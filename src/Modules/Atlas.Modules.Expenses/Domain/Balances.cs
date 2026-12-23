namespace Atlas.Modules.Expenses.Domain;

/// <summary>Where one person stands: positive means the others owe them, negative means they owe.</summary>
internal sealed record PersonBalance(Guid UserId, decimal Paid, decimal Share, decimal Sent, decimal Received)
{
    public decimal Balance => Paid - Share + Sent - Received;
}

internal sealed record Transfer(Guid From, Guid To, decimal Amount);

internal static class Balances
{
    /// <summary>Up to this many people the smallest number of payments is found exactly; above it, a good short list.</summary>
    public const int ExactUpTo = 14;

    public static IReadOnlyList<PersonBalance> Of(IEnumerable<Expense> expenses, IEnumerable<Settlement> settlements)
    {
        var people = new SortedDictionary<Guid, PersonBalance>();
        void Change(Guid id, Func<PersonBalance, PersonBalance> change) =>
            people[id] = change(people.GetValueOrDefault(id) ?? new(id, 0, 0, 0, 0));

        foreach (var expense in expenses)
        {
            Change(expense.PaidBy, p => p with { Paid = p.Paid + expense.AmountInBase });
            foreach (var share in expense.Shares)
            {
                Change(share.UserId, p => p with { Share = p.Share + share.AmountInBase });
            }
        }

        foreach (var payment in settlements)
        {
            Change(payment.FromUser, p => p with { Sent = p.Sent + payment.Amount });
            Change(payment.ToUser, p => p with { Received = p.Received + payment.Amount });
        }

        return [.. people.Values];
    }

    /// <summary>
    /// The payments that bring everyone to zero. A group whose balances cancel out among themselves needs one payment
    /// fewer than it has people, so the fewest payments come from splitting people into as many such groups as possible.
    /// </summary>
    public static IReadOnlyList<Transfer> Settle(IEnumerable<PersonBalance> balances)
    {
        var open = balances.Where(b => b.Balance != 0).Select(b => (Id: b.UserId, Left: b.Balance)).OrderBy(b => b.Id).ToArray();
        if (open.Sum(b => b.Left) != 0)
        {
            throw new InvalidOperationException("Balances must add up to zero.");
        }

        var groups = open.Length <= ExactUpTo ? ZeroSumGroups([.. open.Select(b => b.Left)]) : [[.. Enumerable.Range(0, open.Length)]];
        return [.. groups.SelectMany(g => PayWithin([.. g.Select(i => open[i])]))];
    }

    private static IEnumerable<Transfer> PayWithin((Guid Id, decimal Left)[] group)
    {
        // The largest debt pays the largest credit, until nobody owes anything. Each payment clears at least one person.
        while (true)
        {
            var from = Array.IndexOf(group, group.MinBy(b => b.Left));
            var to = Array.IndexOf(group, group.MaxBy(b => b.Left));
            var amount = Math.Min(-group[from].Left, group[to].Left);
            if (amount <= 0)
            {
                yield break;
            }

            group[from].Left += amount;
            group[to].Left -= amount;
            yield return new(group[from].Id, group[to].Id, amount);
        }
    }

    /// <summary>Splits indexes into the largest possible number of groups that each add up to zero.</summary>
    private static List<List<int>> ZeroSumGroups(decimal[] amounts)
    {
        var all = (1 << amounts.Length) - 1;
        var sum = new decimal[all + 1];
        var best = new int[all + 1]; // How many zero sums can be passed on the way to this set, adding one person at a time.
        var last = new int[all + 1];
        for (var set = 1; set <= all; set++)
        {
            var low = System.Numerics.BitOperations.TrailingZeroCount(set);
            sum[set] = sum[set & (set - 1)] + amounts[low];
            best[set] = -1;
            for (var i = 0; i < amounts.Length; i++)
            {
                if ((set & (1 << i)) != 0 && best[set ^ (1 << i)] > best[set])
                {
                    best[set] = best[set ^ (1 << i)];
                    last[set] = i;
                }
            }

            best[set] += sum[set] == 0 ? 1 : 0;
        }

        var groups = new List<List<int>>();
        for (var set = all; set != 0; set ^= 1 << last[set])
        {
            if (sum[set] == 0)
            {
                groups.Add([]);
            }

            groups[^1].Add(last[set]);
        }

        return groups;
    }
}
