using System.Reflection;
using Atlas.Infrastructure.Persistence.Platform;
using Atlas.Modules.Destinations;
using Atlas.Modules.Identity;
using Atlas.SharedKernel.Results;
using NetArchTest.Rules;

namespace Atlas.ArchitectureTests;

/// <summary>Enforces the dependency rules in docs/ARCHITECTURE.md §2. Module rules are added as modules arrive.</summary>
public class LayeringTests
{
    private static readonly Assembly SharedKernel = typeof(Result<>).Assembly;
    private static readonly Assembly Infrastructure = typeof(PlatformDbContext).Assembly;
    private static readonly Assembly Api = typeof(Program).Assembly;

    /// <summary>Every module assembly. Add each new module here when its milestone starts.</summary>
    public static TheoryData<string> Modules => new() { typeof(IdentityModule).Assembly.GetName().Name!, typeof(Atlas.Modules.Destinations.DestinationsModule).Assembly.GetName().Name!, typeof(Atlas.Modules.Trips.TripsModule).Assembly.GetName().Name!, typeof(Atlas.Modules.Planner.PlannerModule).Assembly.GetName().Name!, typeof(Atlas.Modules.Notifications.NotificationsModule).Assembly.GetName().Name!, typeof(Atlas.Modules.Expenses.ExpensesModule).Assembly.GetName().Name!, typeof(Atlas.Modules.Memories.MemoriesModule).Assembly.GetName().Name!, typeof(Atlas.Modules.Community.CommunityModule).Assembly.GetName().Name!, typeof(Atlas.Modules.TravelIntelligence.TravelIntelligenceModule).Assembly.GetName().Name!, typeof(Atlas.Modules.Statistics.StatisticsModule).Assembly.GetName().Name! };

    private static Assembly Load(string name) => Assembly.Load(name);

    [Fact]
    public void SharedKernel_does_not_depend_on_persistence_or_hosts()
    {
        var result = Types.InAssembly(SharedKernel).ShouldNot()
            .HaveDependencyOnAny("Microsoft.EntityFrameworkCore", "Npgsql", "Atlas.Infrastructure", "Atlas.Api")
            .GetResult();
        result.IsSuccessful.Should().BeTrue(Describe(result));
    }

    [Fact]
    public void Infrastructure_does_not_depend_on_the_api()
    {
        var result = Types.InAssembly(Infrastructure).ShouldNot().HaveDependencyOn("Atlas.Api").GetResult();
        result.IsSuccessful.Should().BeTrue(Describe(result));
    }

    [Fact]
    public void Request_handlers_are_internal_and_sealed()
    {
        var result = Types.InAssembly(Api).That().HaveNameEndingWith("Handler")
            .Should().NotBePublic().And().BeSealed().GetResult();
        result.IsSuccessful.Should().BeTrue(Describe(result));
    }

    [Fact]
    public void Endpoints_do_not_use_DbContexts_directly()
    {
        var result = Types.InAssembly(Api).That().HaveNameEndingWith("Endpoints")
            .ShouldNot().HaveDependencyOn("Microsoft.EntityFrameworkCore").GetResult();
        result.IsSuccessful.Should().BeTrue(Describe(result));
    }

    [Fact]
    public void Modules_do_not_depend_on_each_other()
    {
        // Modules talk through SharedKernel contracts (for example IPersonalDataContributor), never directly.
        var names = Modules.Select(row => (string)row.Data).ToList();
        foreach (var module in names)
        {
            var others = names.Where(n => n != module).ToArray();
            var result = Types.InAssembly(Load(module)).ShouldNot().HaveDependencyOnAny(others).GetResult();
            result.IsSuccessful.Should().BeTrue(Describe(result));
        }
    }

    [Fact]
    public void Destinations_tables_all_live_in_the_destinations_schema()
    {
        using var db = new Atlas.Modules.Destinations.Persistence.DestinationsDbContext(
            new Microsoft.EntityFrameworkCore.DbContextOptionsBuilder<Atlas.Modules.Destinations.Persistence.DestinationsDbContext>()
                .UseDestinationsPostgres("Host=localhost").Options as Microsoft.EntityFrameworkCore.DbContextOptions<Atlas.Modules.Destinations.Persistence.DestinationsDbContext>
                ?? throw new InvalidOperationException());
        db.Model.GetEntityTypes().Select(t => Microsoft.EntityFrameworkCore.RelationalEntityTypeExtensions.GetSchema(t)).Should().OnlyContain(s => s == "destinations");
    }

    [Fact]
    public void Trips_tables_all_live_in_the_trips_schema()
    {
        var builder = new Microsoft.EntityFrameworkCore.DbContextOptionsBuilder<Atlas.Modules.Trips.Persistence.TripsDbContext>();
        Atlas.Modules.Trips.TripsModule.UseTripsPostgres(builder, "Host=localhost");
        using var db = new Atlas.Modules.Trips.Persistence.TripsDbContext(builder.Options);
        db.Model.GetEntityTypes().Select(t => Microsoft.EntityFrameworkCore.RelationalEntityTypeExtensions.GetSchema(t)).Should().OnlyContain(s => s == "trips");
    }

    [Fact]
    public void Planner_tables_all_live_in_the_planner_schema()
    {
        var builder = new Microsoft.EntityFrameworkCore.DbContextOptionsBuilder<Atlas.Modules.Planner.Persistence.PlannerDbContext>();
        Atlas.Modules.Planner.PlannerModule.UsePlannerPostgres(builder, "Host=localhost");
        using var db = new Atlas.Modules.Planner.Persistence.PlannerDbContext(builder.Options);
        db.Model.GetEntityTypes().Select(t => Microsoft.EntityFrameworkCore.RelationalEntityTypeExtensions.GetSchema(t)).Should().OnlyContain(s => s == "planner");
    }

    [Fact]
    public void Notifications_tables_all_live_in_the_notifications_schema()
    {
        var builder = new Microsoft.EntityFrameworkCore.DbContextOptionsBuilder<Atlas.Modules.Notifications.Persistence.NotificationsDbContext>();
        Atlas.Modules.Notifications.NotificationsModule.UseNotificationsPostgres(builder, "Host=localhost");
        using var db = new Atlas.Modules.Notifications.Persistence.NotificationsDbContext(builder.Options);
        db.Model.GetEntityTypes().Select(t => Microsoft.EntityFrameworkCore.RelationalEntityTypeExtensions.GetSchema(t)).Should().OnlyContain(s => s == "notifications");
    }

    [Fact]
    public void Expenses_tables_all_live_in_the_expenses_schema()
    {
        var builder = new Microsoft.EntityFrameworkCore.DbContextOptionsBuilder<Atlas.Modules.Expenses.Persistence.ExpensesDbContext>();
        Atlas.Modules.Expenses.ExpensesModule.UseExpensesPostgres(builder, "Host=localhost");
        using var db = new Atlas.Modules.Expenses.Persistence.ExpensesDbContext(builder.Options);
        db.Model.GetEntityTypes().Select(t => Microsoft.EntityFrameworkCore.RelationalEntityTypeExtensions.GetSchema(t)).Should().OnlyContain(s => s == "expenses");
    }

    [Fact]
    public void Memories_tables_all_live_in_the_memories_schema()
    {
        var builder = new Microsoft.EntityFrameworkCore.DbContextOptionsBuilder<Atlas.Modules.Memories.Persistence.MemoriesDbContext>();
        Atlas.Modules.Memories.MemoriesModule.UseMemoriesPostgres(builder, "Host=localhost");
        using var db = new Atlas.Modules.Memories.Persistence.MemoriesDbContext(builder.Options);
        db.Model.GetEntityTypes().Select(t => Microsoft.EntityFrameworkCore.RelationalEntityTypeExtensions.GetSchema(t)).Should().OnlyContain(s => s == "memories");
    }

    [Fact]
    public void Travel_intelligence_tables_all_live_in_the_intelligence_schema()
    {
        var builder = new Microsoft.EntityFrameworkCore.DbContextOptionsBuilder<Atlas.Modules.TravelIntelligence.Persistence.IntelligenceDbContext>();
        Atlas.Modules.TravelIntelligence.TravelIntelligenceModule.UseIntelligencePostgres(builder, "Host=localhost");
        using var db = new Atlas.Modules.TravelIntelligence.Persistence.IntelligenceDbContext(builder.Options);
        db.Model.GetEntityTypes().Select(t => Microsoft.EntityFrameworkCore.RelationalEntityTypeExtensions.GetSchema(t)).Should().OnlyContain(s => s == "intelligence");
    }

    [Fact]
    public void Community_tables_all_live_in_the_community_schema()
    {
        var builder = new Microsoft.EntityFrameworkCore.DbContextOptionsBuilder<Atlas.Modules.Community.Persistence.CommunityDbContext>();
        Atlas.Modules.Community.CommunityModule.UseCommunityPostgres(builder, "Host=localhost");
        using var db = new Atlas.Modules.Community.Persistence.CommunityDbContext(builder.Options);
        db.Model.GetEntityTypes().Select(t => Microsoft.EntityFrameworkCore.RelationalEntityTypeExtensions.GetSchema(t)).Should().OnlyContain(s => s == "community");
    }

    [Theory]
    [MemberData(nameof(Modules))]
    public void Modules_do_not_depend_on_the_api_host(string module)
    {
        var result = Types.InAssembly(Load(module)).ShouldNot().HaveDependencyOn("Atlas.Api").GetResult();
        result.IsSuccessful.Should().BeTrue(Describe(result));
    }

    [Theory]
    [MemberData(nameof(Modules))]
    public void Module_handlers_are_internal_and_sealed(string module)
    {
        var result = Types.InAssembly(Load(module)).That().HaveNameEndingWith("Handler")
            .Should().NotBePublic().And().BeSealed().GetResult();
        result.IsSuccessful.Should().BeTrue(Describe(result));
    }

    [Theory]
    [MemberData(nameof(Modules))]
    public void Module_endpoints_do_not_use_DbContexts_directly(string module)
    {
        var result = Types.InAssembly(Load(module)).That().HaveNameEndingWith("Endpoints")
            .ShouldNot().HaveDependencyOn("Microsoft.EntityFrameworkCore").GetResult();
        result.IsSuccessful.Should().BeTrue(Describe(result));
    }

    [Fact]
    public void Identity_tables_all_live_in_the_identity_schema()
    {
        // ADR-0003: one schema per module. Inspects the real EF model (no database needed).
        var options = new Microsoft.EntityFrameworkCore.DbContextOptionsBuilder<Atlas.Modules.Identity.Persistence.IdentityModuleDbContext>();
        Atlas.Infrastructure.Persistence.AtlasDbContextOptions.UseAtlasPostgres(options, "Host=localhost", "identity");
        using var db = new Atlas.Modules.Identity.Persistence.IdentityModuleDbContext(options.Options);
        db.Model.GetEntityTypes().Select(e => Microsoft.EntityFrameworkCore.RelationalEntityTypeExtensions.GetSchema(e)).Distinct()
            .Should().Equal("identity");
    }

    [Theory]
    [MemberData(nameof(Modules))]
    public void Modules_reach_AI_only_through_the_gateway_contracts(string module)
    {
        // ADR-0005: no module sees a provider, a model choice or a key. Only Atlas.AI.Contracts is allowed.
        var result = Types.InAssembly(Load(module)).ShouldNot()
            .HaveDependencyOnAny("Atlas.AI.Gateway", "Atlas.AI.Routing", "Atlas.AI.Registry", "Atlas.AI.Configuration", "Atlas.AI.Persistence", "Atlas.AI.Policy", "Microsoft.Extensions.AI", "OpenAI", "Google", "GenerativeAI", "OllamaSharp")
            .GetResult();
        result.IsSuccessful.Should().BeTrue(Describe(result));
    }

    [Fact]
    public void AI_contracts_depend_on_nothing_but_the_framework()
    {
        var contracts = typeof(Atlas.AI.Contracts.IAiGateway).Assembly;
        contracts.GetReferencedAssemblies().Select(a => a.Name)
            .Should().OnlyContain(n => n == "System.Runtime" || n == "System.Linq" || n == "System.Collections" || n == "netstandard" || (n != null && n.StartsWith("System.", StringComparison.Ordinal)));
    }

    [Fact]
    public void AI_gateway_does_not_depend_on_any_module_or_the_api()
    {
        var names = Modules.Select(row => (string)row.Data).Append("Atlas.Api").ToArray();
        var result = Types.InAssembly(typeof(Atlas.AI.AiGatewayModule).Assembly).ShouldNot().HaveDependencyOnAny(names).GetResult();
        result.IsSuccessful.Should().BeTrue(Describe(result));
    }

    [Fact]
    public void AI_tables_all_live_in_the_ai_schema()
    {
        var builder = new Microsoft.EntityFrameworkCore.DbContextOptionsBuilder<Atlas.AI.Persistence.AiDbContext>();
        Atlas.AI.AiGatewayModule.UseAiPostgres(builder, "Host=localhost");
        using var db = new Atlas.AI.Persistence.AiDbContext(builder.Options);
        db.Model.GetEntityTypes().Select(t => Microsoft.EntityFrameworkCore.RelationalEntityTypeExtensions.GetSchema(t)).Should().OnlyContain(s => s == "ai");
    }

    private static string Describe(NetArchTest.Rules.TestResult result) =>
        "violations: " + string.Join(", ", result.FailingTypeNames ?? []);
}
