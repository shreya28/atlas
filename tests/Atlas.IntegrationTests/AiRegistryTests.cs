using Atlas.AI.Configuration;
using Atlas.AI.Persistence;
using Atlas.AI.Registry;
using Atlas.AI.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Atlas.IntegrationTests;

public class AiRegistryTests(AtlasApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static AiOptions With(params AiModelSeed[] models)
    {
        var options = new AiOptions();
        foreach (var name in new[] { "Ollama", "Gemini" }) options.Providers[name] = new AiProviderOptions { Enabled = true };
        options.Models.AddRange(models);
        return options;
    }

    [Fact]
    public async Task The_registry_follows_configuration_and_never_deletes_history()
    {
        var suffix = Guid.NewGuid().ToString("N")[..8];
        var first = new AiModelSeed { Provider = "Ollama", ModelId = $"test-a-{suffix}", ContextWindow = 32_000, StructuredOutput = StructuredOutputSupport.JsonMode, FreeTierEligible = true, LastVerified = new DateOnly(2026, 12, 22) };
        var second = new AiModelSeed { Provider = "Ollama", ModelId = $"test-b-{suffix}", EmbeddingDimension = 768, FreeTierEligible = true };

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AiDbContext>();
        var clock = scope.ServiceProvider.GetRequiredService<TimeProvider>();
        // Other tests' rows are not this test's business: compare only the rows it owns.
        async Task<List<ModelRecord>> Mine() => await db.Models.AsNoTracking().Where(m => m.ModelId.EndsWith(suffix)).OrderBy(m => m.ModelId).ToListAsync(Ct);

        await new ModelRegistrySeeder(db, Options.Create(With(first, second)), clock).SeedAsync(Ct);
        (await Mine()).Select(m => (m.ModelId, m.Status)).Should().Equal(($"test-a-{suffix}", ModelStatus.Active), ($"test-b-{suffix}", ModelStatus.Active));

        // Running it again changes nothing.
        db.ChangeTracker.Clear();
        var again = await new ModelRegistrySeeder(db, Options.Create(With(first, second)), clock).SeedAsync(Ct);
        (again.Added, again.Updated).Should().Be((0, 0));

        // A changed model is updated; a removed one is kept but marked Deprecated, so the router stops using it.
        db.ChangeTracker.Clear();
        var changed = new AiModelSeed { Provider = "Ollama", ModelId = first.ModelId, ContextWindow = 64_000, StructuredOutput = StructuredOutputSupport.JsonMode, FreeTierEligible = true, Status = ModelStatus.Degraded };
        await new ModelRegistrySeeder(db, Options.Create(With(changed)), clock).SeedAsync(Ct);
        var rows = await Mine();
        rows[0].ContextWindow.Should().Be(64_000);
        rows[0].Status.Should().Be(ModelStatus.Degraded);
        rows[1].Status.Should().Be(ModelStatus.Deprecated);
    }

    [Fact]
    public async Task The_database_refuses_impossible_rows()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AiDbContext>();
        db.Models.Add(new ModelRecord { Provider = "Ollama", ModelId = $"bad-{Guid.NewGuid():N}", ContextWindow = -1 });
        var act = () => db.SaveChangesAsync(Ct);
        await act.Should().ThrowAsync<DbUpdateException>();
    }

    [Fact]
    public async Task With_no_adapters_yet_the_api_gateway_answers_no_provider_rather_than_failing()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var gateway = scope.ServiceProvider.GetRequiredService<IAiGateway>();

        var result = await gateway.CompleteAsync(new AiChatRequest(AiTasks.ItineraryGenerate, DataClass.Public, new AiCaller(null, "test"), "system", [new(AiRole.User, "hi")]), Ct);

        result.Succeeded.Should().BeFalse();
        result.Failure!.Category.Should().Be(AiErrorCategory.NoProviderAvailable);
    }
}
