using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Atlas.Infrastructure.Persistence.Platform;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Atlas.IntegrationTests;

public class FoundationTests(AtlasApiFactory factory)
{
    private readonly HttpClient _client = factory.CreateClient();
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Meta_reports_connected_database()
    {
        var meta = await _client.GetFromJsonAsync<JsonElement>("/api/v1/meta", Ct);
        meta.GetProperty("name").GetString().Should().Be("Atlas");
        meta.GetProperty("database").GetString().Should().Be("connected");
        meta.GetProperty("environment").GetString().Should().Be("Testing");
    }

    [Fact]
    public async Task Ready_health_check_passes_when_database_is_up()
    {
        var response = await _client.GetAsync("/health/ready", Ct);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Live_health_check_passes()
    {
        (await _client.GetAsync("/health/live", Ct)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Unknown_api_version_is_rejected_with_problem_details()
    {
        var response = await _client.GetAsync("/api/v9/meta", Ct);
        ((int)response.StatusCode).Should().BeOneOf(400, 404);
        response.Content.Headers.ContentType?.MediaType.Should().Be("application/problem+json");
    }

    [Fact]
    public async Task Api_responses_carry_security_headers()
    {
        var response = await _client.GetAsync("/api/v1/meta", Ct);
        response.Headers.GetValues("X-Content-Type-Options").Should().ContainSingle("nosniff");
        response.Headers.GetValues("X-Frame-Options").Should().ContainSingle("DENY");
        response.Headers.CacheControl!.NoStore.Should().BeTrue();
        response.Content.Headers.Should().NotBeNull();
        response.Headers.Contains("Content-Security-Policy").Should().BeTrue();
    }

    [Fact]
    public async Task Migrations_created_platform_tables_and_postgis_is_available()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();

        (await db.Database.GetPendingMigrationsAsync(Ct)).Should().BeEmpty();
        var tables = await db.Database
            .SqlQueryRaw<string>("SELECT table_name AS \"Value\" FROM information_schema.tables WHERE table_schema = 'platform'")
            .ToListAsync(Ct);
        tables.Should().Contain(["outbox_messages", "audit_logs", "idempotency_keys", "__ef_migrations_history"]);

        // PostGIS ships with the image; the extension is created in M3 when the first spatial column arrives.
        var available = await db.Database
            .SqlQueryRaw<string>("SELECT name AS \"Value\" FROM pg_available_extensions WHERE name = 'postgis'")
            .ToListAsync(Ct);
        available.Should().ContainSingle();
    }

    [Fact]
    public async Task Outbox_round_trips_jsonb_and_utc_timestamps()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        var id = Guid.CreateVersion7();
        var at = new DateTimeOffset(2026, 12, 20, 10, 30, 0, TimeSpan.Zero);
        db.OutboxMessages.Add(new OutboxMessage { Id = id, Type = "test.event", Payload = """{"a":1}""", OccurredAt = at });
        await db.SaveChangesAsync(Ct);

        db.ChangeTracker.Clear();
        var loaded = await db.OutboxMessages.SingleAsync(m => m.Id == id, Ct);
        loaded.OccurredAt.Should().Be(at);
        loaded.Payload.Should().Contain("\"a\": 1");
    }

    [Fact]
    public async Task OpenApi_document_lists_concrete_versioned_paths()
    {
        var doc = await _client.GetFromJsonAsync<JsonElement>("/openapi/v1.json", Ct);
        var paths = doc.GetProperty("paths").EnumerateObject().Select(p => p.Name).ToList();
        paths.Should().Contain("/api/v1/meta");
        paths.Should().NotContain(p => p.Contains("{version}", StringComparison.Ordinal));
    }
}
