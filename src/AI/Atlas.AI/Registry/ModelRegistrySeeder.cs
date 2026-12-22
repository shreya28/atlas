using Atlas.AI.Configuration;
using Atlas.AI.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Atlas.AI.Registry;

/// <summary>
/// Brings ai.model_registry in line with Ai:Models: adds new models and updates changed ones. Rows that are no
/// longer configured are marked Deprecated rather than deleted, so history stays readable. Running it twice
/// changes nothing.
/// </summary>
public sealed class ModelRegistrySeeder(AiDbContext db, IOptions<AiOptions> options, TimeProvider clock)
{
    public async Task<(int Added, int Updated, int Deprecated)> SeedAsync(CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var seeds = options.Value.Models;
        var rows = await db.Models.ToListAsync(cancellationToken).ConfigureAwait(false);
        int added = 0, updated = 0, deprecated = 0;

        foreach (var seed in seeds)
        {
            var row = rows.FirstOrDefault(r => string.Equals(r.Provider, seed.Provider, StringComparison.OrdinalIgnoreCase) && r.ModelId == seed.ModelId);
            if (row is null)
            {
                row = new ModelRecord { Provider = seed.Provider, ModelId = seed.ModelId };
                row.CopyFrom(seed, now);
                db.Models.Add(row);
                added++;
            }
            else if (!row.SameAs(seed))
            {
                row.CopyFrom(seed, now);
                updated++;
            }
        }

        foreach (var orphan in rows.Where(r => r.Status != ModelStatus.Deprecated
            && !seeds.Any(s => string.Equals(s.Provider, r.Provider, StringComparison.OrdinalIgnoreCase) && s.ModelId == r.ModelId)))
        {
            orphan.Status = ModelStatus.Deprecated;
            orphan.UpdatedAt = now;
            deprecated++;
        }

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return (added, updated, deprecated);
    }
}
