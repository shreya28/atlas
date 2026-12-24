using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.Channels;
using Atlas.Infrastructure.Persistence.Platform;
using Atlas.SharedKernel.Email;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Atlas.Infrastructure.Email;

/// <summary>
/// Takes an email and returns at once, so that a request's timing never shows whether one was sent.
/// <see cref="EmailDeliveryService"/> stores it a moment later.
/// </summary>
internal sealed class EmailChannel : IEmailSender
{
    private readonly Channel<EmailMessage> _channel = Channel.CreateBounded<EmailMessage>(new BoundedChannelOptions(1000) { FullMode = BoundedChannelFullMode.Wait });

    public ChannelReader<EmailMessage> Reader => _channel.Reader;

    public ValueTask SendAsync(EmailMessage message, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);
        return _channel.Writer.WriteAsync(message, cancellationToken);
    }
}

/// <summary>
/// Stores each email in <c>platform.queued_emails</c>, sends it and deletes it (M13). An email that can't be sent is tried
/// again for about a day, also after a restart. Contents are encrypted, because they hold addresses and account links.
/// </summary>
internal sealed partial class EmailDeliveryService(EmailChannel channel, SmtpMailer mailer, IServiceScopeFactory scopes, IDataProtectionProvider protection, TimeProvider clock, ILogger<EmailDeliveryService> logger) : BackgroundService
{
    /// <summary>Waiting time after each failed try. After the last one the email is given up: its links have expired by then.</summary>
    internal static readonly TimeSpan[] RetryDelays =
    [
        TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(10), TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(30),
        TimeSpan.FromHours(2), TimeSpan.FromHours(6), TimeSpan.FromHours(12),
    ];

    /// <summary>How long a try may take. If the server stops in the middle, the email is due again after this.</summary>
    private static readonly TimeSpan Lease = TimeSpan.FromMinutes(2);

    private static readonly TimeSpan Pause = TimeSpan.FromSeconds(15);

    private readonly IDataProtector _protector = protection.CreateProtector("Atlas.QueuedEmails");
    private readonly SemaphoreSlim _stored = new(0);

    public override void Dispose()
    {
        _stored.Dispose();
        base.Dispose();
    }

    protected override Task ExecuteAsync(CancellationToken stoppingToken) => Task.WhenAll(StoreAsync(stoppingToken), DeliverAsync(stoppingToken));

    /// <summary>What was accepted just before the server stops is still stored.</summary>
    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await base.StopAsync(cancellationToken).ConfigureAwait(false);
        while (channel.Reader.TryRead(out var message))
        {
            try
            {
                await InsertAsync(message, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogLost(logger, ex, message.Subject);
            }
        }
    }

    private async Task StoreAsync(CancellationToken ct)
    {
        while (await channel.Reader.WaitToReadAsync(ct).ConfigureAwait(false))
        {
            // Taken out only once it is stored, so that stopping meanwhile leaves it for StopAsync.
            while (channel.Reader.TryPeek(out var message))
            {
                try
                {
                    await InsertAsync(message, ct).ConfigureAwait(false);
                    channel.Reader.TryRead(out _);
                    _stored.Release();
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    LogStoreFailed(logger, ex);
                    await Task.Delay(TimeSpan.FromSeconds(2), clock, ct).ConfigureAwait(false);
                }
            }
        }
    }

    private async Task InsertAsync(EmailMessage message, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        var now = clock.GetUtcNow();
        db.QueuedEmails.Add(new QueuedEmail { Id = Guid.CreateVersion7(now), Content = _protector.Protect(JsonSerializer.Serialize(message)), CreatedAt = now, NextAttemptAt = now });
        await db.SaveChangesAsync(ct).ConfigureAwait(false);
    }

    private async Task DeliverAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                while (await DeliverNextAsync(ct).ConfigureAwait(false))
                {
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogQueueFailed(logger, ex);
            }

            await _stored.WaitAsync(await NextPauseAsync(ct).ConfigureAwait(false), ct).ConfigureAwait(false);
        }
    }

    /// <summary>Tries the email that has been due longest. False if none is due.</summary>
    internal async Task<bool> DeliverNextAsync(CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PlatformDbContext>();
        var now = clock.GetUtcNow();
        var leased = now + Lease;
        // Taking it moves its time ahead in the same statement, so no second server can take it as well.
        var due = (await db.QueuedEmails.FromSql($"""
            UPDATE platform.queued_emails SET next_attempt_at = {leased}, attempts = attempts + 1
            WHERE id = (SELECT id FROM platform.queued_emails WHERE next_attempt_at <= {now} ORDER BY next_attempt_at, id LIMIT 1 FOR UPDATE SKIP LOCKED)
            RETURNING *
            """).AsNoTracking().ToListAsync(ct).ConfigureAwait(false)).SingleOrDefault();
        if (due is null)
        {
            return false;
        }

        var subject = "unreadable";
        try
        {
            var message = JsonSerializer.Deserialize<EmailMessage>(_protector.Unprotect(due.Content))!;
            subject = message.Subject;
            await mailer.SendAsync(message, ct).ConfigureAwait(false);
            LogSent(logger, subject);
        }
        catch (Exception ex) when (ex is not OperationCanceledException && ex is not CryptographicException && due.Attempts <= RetryDelays.Length)
        {
            LogRetry(logger, ex, due.Attempts);
            var next = clock.GetUtcNow() + RetryDelays[due.Attempts - 1];
            await db.QueuedEmails.Where(e => e.Id == due.Id).ExecuteUpdateAsync(s => s.SetProperty(e => e.NextAttemptAt, next), ct).ConfigureAwait(false);
            return true;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogFailed(logger, ex, subject);
        }

        // Sent, so it must go even if the server is stopping: otherwise it would be sent twice.
        await db.QueuedEmails.Where(e => e.Id == due.Id).ExecuteDeleteAsync(CancellationToken.None).ConfigureAwait(false);
        return true;
    }

    /// <summary>Until the next email is due, but never long, because another server may have left one.</summary>
    private async Task<TimeSpan> NextPauseAsync(CancellationToken ct)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var next = await scope.ServiceProvider.GetRequiredService<PlatformDbContext>().QueuedEmails.MinAsync(e => (DateTimeOffset?)e.NextAttemptAt, ct).ConfigureAwait(false);
            var wait = next - clock.GetUtcNow();
            return wait is null || wait > Pause ? Pause : wait > TimeSpan.Zero ? wait.Value : TimeSpan.Zero;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Pause;
        }
    }

    // Recipients are personal data, so only the subject is logged.
    [LoggerMessage(Level = LogLevel.Information, Message = "Email sent: {Subject}")]
    private static partial void LogSent(ILogger logger, string subject);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Email delivery attempt {Attempt} failed; it will be tried again")]
    private static partial void LogRetry(ILogger logger, Exception exception, int attempt);

    [LoggerMessage(Level = LogLevel.Error, Message = "Email could not be delivered: {Subject}")]
    private static partial void LogFailed(ILogger logger, Exception exception, string subject);

    [LoggerMessage(Level = LogLevel.Error, Message = "Email lost while stopping, because it could not be stored: {Subject}")]
    private static partial void LogLost(ILogger logger, Exception exception, string subject);

    [LoggerMessage(Level = LogLevel.Warning, Message = "An email could not be stored; trying again")]
    private static partial void LogStoreFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The email queue could not be read; trying again")]
    private static partial void LogQueueFailed(ILogger logger, Exception exception);
}
