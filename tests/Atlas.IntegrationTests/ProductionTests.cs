using System.Net;
using System.Text.Json;
using Atlas.Api.Infrastructure;
using Atlas.Infrastructure.Email;
using Atlas.Infrastructure.Persistence;
using Atlas.Infrastructure.Persistence.Platform;
using Atlas.SharedKernel.Email;
using AwesomeAssertions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Npgsql;
using Xunit;

namespace Atlas.IntegrationTests;

/// <summary>What M13 added for running Atlas on a server.</summary>
public sealed class ProductionTests(AtlasApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("10.9.0.2", "203.0.113.7", "https")]
    [InlineData("198.51.100.9", "198.51.100.9", "http")]
    public async Task Only_the_proxy_is_believed_about_a_visitors_address(string sender, string address, string scheme)
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseTestServer();
        builder.Configuration["Proxy:Networks:0"] = "10.9.0.0/24";
        await using var app = builder.Build();
        app.UseReverseProxy(app.Configuration);
        app.Run(c => c.Response.WriteAsync($"{c.Connection.RemoteIpAddress} {c.Request.Scheme}"));
        await app.StartAsync(Ct);

        var response = await app.GetTestServer().SendAsync(c =>
        {
            c.Connection.RemoteIpAddress = IPAddress.Parse(sender);
            c.Request.Headers["X-Forwarded-For"] = "192.0.2.1, 203.0.113.7";
            c.Request.Headers["X-Forwarded-Proto"] = "https";
        }, Ct);

        using var reader = new StreamReader(response.Response.Body);
        (await reader.ReadToEndAsync(Ct)).Should().Be($"{address} {scheme}");
    }

    [Fact]
    public async Task An_email_left_by_a_stopped_server_is_sent()
    {
        var to = $"left-{Guid.NewGuid():N}@example.com";
        var id = await StoreAsync(to, DateTimeOffset.UtcNow);

        (await factory.Mail.WaitForAsync(to, "Left behind")).Should().NotBeNull();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        for (var i = 0; i < 50 && await db.QueuedEmails.AnyAsync(e => e.Id == id, Ct); i++)
        {
            await Task.Delay(100, Ct);
        }

        (await db.QueuedEmails.AnyAsync(e => e.Id == id, Ct)).Should().BeFalse();
    }

    [Fact]
    public async Task An_email_that_cant_be_sent_is_tried_again_and_given_up_after_a_day()
    {
        // A database of its own: this delivery moves the clock ahead and would take the other tests' emails too.
        var connection = new NpgsqlConnectionStringBuilder(factory.ConnectionString) { Database = "atlas_email_test", Timeout = 60 }.ConnectionString;
        await using var services = new ServiceCollection()
            .AddDbContext<PlatformDbContext>(o => o.UseAtlasPostgres(connection, PlatformDbContext.Schema))
            .BuildServiceProvider();
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        await db.Database.MigrateAsync(Ct);
        var clock = new Clock { Now = new DateTimeOffset(2030, 1, 1, 0, 0, 0, TimeSpan.Zero) };
        var start = clock.Now;
        var id = await StoreAsync(db, "nobody@example.com", clock.Now);
        using var delivery = new EmailDeliveryService(new EmailChannel(), new SmtpMailer(Options.Create(new EmailOptions { Host = "127.0.0.1", Port = 1 })),
            services.GetRequiredService<IServiceScopeFactory>(), factory.Services.GetRequiredService<IDataProtectionProvider>(), clock, NullLogger<EmailDeliveryService>.Instance);

        for (var attempt = 1; attempt <= EmailDeliveryService.RetryDelays.Length; attempt++)
        {
            (await delivery.DeliverNextAsync(Ct)).Should().BeTrue();
            var waiting = await db.QueuedEmails.AsNoTracking().SingleAsync(e => e.Id == id, Ct);
            waiting.Attempts.Should().Be(attempt);
            waiting.NextAttemptAt.Should().Be(clock.Now + EmailDeliveryService.RetryDelays[attempt - 1]);
            clock.Now = waiting.NextAttemptAt - TimeSpan.FromSeconds(1);
            (await delivery.DeliverNextAsync(Ct)).Should().BeFalse("it isn't due yet");
            clock.Now = waiting.NextAttemptAt;
        }

        (await delivery.DeliverNextAsync(Ct)).Should().BeTrue();
        (await db.QueuedEmails.AnyAsync(e => e.Id == id, Ct)).Should().BeFalse();
        (clock.Now - start).Should().BeGreaterThan(TimeSpan.FromHours(20)).And.BeLessThan(TimeSpan.FromHours(24));
    }

    [Fact]
    public async Task Queued_emails_are_unreadable_in_the_database()
    {
        var id = await StoreAsync("private@example.com", new DateTimeOffset(2200, 1, 1, 0, 0, 0, TimeSpan.Zero));
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        (await db.QueuedEmails.AsNoTracking().SingleAsync(e => e.Id == id, Ct)).Content.Should().NotContain("private").And.NotContain("Left behind");
        await db.QueuedEmails.Where(e => e.Id == id).ExecuteDeleteAsync(Ct);
    }

    [Fact]
    public async Task The_apis_database_account_can_change_rows_but_not_tables()
    {
        const string password = "it's a {tricky} \"password\"";
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var owner = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
            await AppAccount.ApplyAsync(owner, "atlas_test_app", password, [PlatformDbContext.Schema], Ct);
            await AppAccount.ApplyAsync(owner, "atlas_test_app", password, [PlatformDbContext.Schema], Ct);
        }

        var connection = new NpgsqlConnectionStringBuilder(factory.ConnectionString) { Username = "atlas_test_app", Password = password, Pooling = false };
        await using var source = NpgsqlDataSource.Create(connection);
        await using (var change = source.CreateCommand("DELETE FROM platform.idempotency_keys WHERE key = 'none'"))
        {
            await change.ExecuteNonQueryAsync(Ct);
        }

        foreach (var forbidden in new[] { "DROP TABLE platform.audit_logs", "CREATE TABLE platform.x (id int)", "CREATE ROLE x", "SELECT pg_read_file('/etc/passwd')", "SELECT 1 FROM identity.users" })
        {
            await using var command = source.CreateCommand(forbidden);
            (await FluentActions.Awaiting(() => command.ExecuteNonQueryAsync(Ct)).Should().ThrowAsync<PostgresException>()).Which.SqlState.Should().Be("42501", forbidden);
        }
    }

    private async Task<Guid> StoreAsync(string to, DateTimeOffset due)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await StoreAsync(scope.ServiceProvider.GetRequiredService<PlatformDbContext>(), to, due);
    }

    private async Task<Guid> StoreAsync(PlatformDbContext db, string to, DateTimeOffset due)
    {
        var protector = factory.Services.GetRequiredService<IDataProtectionProvider>().CreateProtector("Atlas.QueuedEmails");
        var email = new QueuedEmail
        {
            Id = Guid.CreateVersion7(), CreatedAt = due, NextAttemptAt = due,
            Content = protector.Protect(JsonSerializer.Serialize(new EmailMessage(to, "Left behind", "Text", "<p>Text</p>"))),
        };
        db.QueuedEmails.Add(email);
        await db.SaveChangesAsync(Ct);
        return email.Id;
    }

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; }

        public override DateTimeOffset GetUtcNow() => Now;
    }
}
