using Atlas.AI.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Atlas.AI.Registry;

/// <summary>The models the router may choose from.</summary>
public interface IModelRegistry
{
    Task<IReadOnlyList<ModelRecord>> GetModelsAsync(CancellationToken cancellationToken);
}

/// <summary>
/// Reads ai.model_registry and keeps it for a minute, so routing does not query the database on every call and a
/// status change (for example marking a model Disabled) takes effect within a minute.
/// </summary>
internal sealed class DatabaseModelRegistry(IServiceScopeFactory scopes, TimeProvider clock) : IModelRegistry, IDisposable
{
    internal static readonly TimeSpan CacheFor = TimeSpan.FromMinutes(1);

    private readonly SemaphoreSlim gate = new(1, 1);
    private IReadOnlyList<ModelRecord>? cached;
    private DateTimeOffset loadedAt;

    public async Task<IReadOnlyList<ModelRecord>> GetModelsAsync(CancellationToken cancellationToken)
    {
        if (cached is { } fresh && clock.GetUtcNow() - loadedAt < CacheFor) return fresh;

        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (cached is { } again && clock.GetUtcNow() - loadedAt < CacheFor) return again;
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<AiDbContext>();
            cached = await db.Models.AsNoTracking().ToListAsync(cancellationToken).ConfigureAwait(false);
            loadedAt = clock.GetUtcNow();
            return cached;
        }
        finally
        {
            gate.Release();
        }
    }

    public void Dispose() => gate.Dispose();
}

/// <summary>A fixed list, for tests and for running without a database.</summary>
public sealed class StaticModelRegistry(IReadOnlyList<ModelRecord> models) : IModelRegistry
{
    public Task<IReadOnlyList<ModelRecord>> GetModelsAsync(CancellationToken cancellationToken) => Task.FromResult(models);
}
