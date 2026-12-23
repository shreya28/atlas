using Atlas.AI.Persistence;
using Atlas.AI.Spending;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Atlas.IntegrationTests;

/// <summary>The spend ledger on real PostgreSQL. Each test uses its own provider name, so no other test shares its row.</summary>
public class AiSpendLedgerTests(AtlasApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private ISpendLedger Ledger => factory.Services.GetRequiredService<ISpendLedger>();

    private static string Name() => "test-" + Guid.NewGuid().ToString("N")[..12];

    private async Task<decimal> Spent(string provider)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<AiDbContext>().Spend.Where(s => s.Provider == provider).SumAsync(s => s.SpentUsd, Ct);
    }

    [Fact]
    public async Task Calls_at_the_same_time_cannot_overspend_together()
    {
        var name = Name();
        var results = await Task.WhenAll(Enumerable.Range(0, 25).Select(_ => Task.Run(() => Ledger.ReserveAsync(name, 0.1m, 1m, Ct))));
        results.Count(r => r is not null).Should().Be(10);
        (await Spent(name)).Should().Be(1m);
    }

    [Fact]
    public async Task A_settled_call_frees_what_it_did_not_use_and_the_limit_is_exact()
    {
        var name = Name();
        (await Ledger.ReserveAsync(name, 1.01m, 1m, Ct)).Should().BeNull("the first call must fit too");
        (await Spent(name)).Should().Be(0);

        var first = await Ledger.ReserveAsync(name, 0.8m, 1m, Ct);
        (await Ledger.ReserveAsync(name, 0.3m, 1m, Ct)).Should().BeNull();
        await Ledger.SettleAsync(first!, 0.0037756m, Ct);
        (await Spent(name)).Should().Be(0.0037756m);
        (await Ledger.ReserveAsync(name, 0.9962245m, 1m, Ct)).Should().BeNull();
        (await Ledger.ReserveAsync(name, 0.9962244m, 1m, Ct)).Should().NotBeNull();
        (await Spent(name)).Should().Be(1m);
    }

    [Fact]
    public async Task Settling_corrects_the_month_the_call_was_made_in()
    {
        var name = Name();
        var reservation = (await Ledger.ReserveAsync(name, 0.5m, 1m, Ct))!;
        reservation.Month.Day.Should().Be(1);
        await Ledger.SettleAsync(reservation with { Month = reservation.Month.AddMonths(-1) }, 0, Ct);
        (await Spent(name)).Should().Be(0.5m, "another month's row is not touched");
        await Ledger.SettleAsync(reservation, 0, Ct);
        (await Spent(name)).Should().Be(0);
    }
}
