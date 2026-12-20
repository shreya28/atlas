using System.Reflection;
using Atlas.Infrastructure.Persistence.Platform;
using Atlas.SharedKernel.Results;
using NetArchTest.Rules;

namespace Atlas.ArchitectureTests;

/// <summary>Enforces the dependency rules in docs/ARCHITECTURE.md §2. Module rules are added as modules arrive.</summary>
public class LayeringTests
{
    private static readonly Assembly SharedKernel = typeof(Result<>).Assembly;
    private static readonly Assembly Infrastructure = typeof(PlatformDbContext).Assembly;
    private static readonly Assembly Api = typeof(Program).Assembly;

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

    private static string Describe(NetArchTest.Rules.TestResult result) =>
        "violations: " + string.Join(", ", result.FailingTypeNames ?? []);
}
