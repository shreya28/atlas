using System.Data.Common;
using System.Threading.Channels;
using Atlas.SharedKernel.Email;
using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MimeKit;

namespace Atlas.Infrastructure.Email;

public sealed class EmailOptions
{
    public const string Section = "Email";

    /// <summary>Sender shown to recipients.</summary>
    public string From { get; set; } = "Atlas <no-reply@atlas.local>";

    public string? Host { get; set; }

    public int Port { get; set; } = 587;

    public string? Username { get; set; }

    public string? Password { get; set; }

    /// <summary>StartTLS when the server offers it. Production SMTP must use TLS.</summary>
    public bool UseStartTls { get; set; } = true;

    /// <summary>
    /// Reads <c>Email:*</c>, then lets an Aspire-style connection string named <c>mailpit</c>
    /// (<c>Endpoint=smtp://host:port</c>) supply the host and port in local development.
    /// </summary>
    internal static void Bind(EmailOptions options, IConfiguration configuration)
    {
        configuration.GetSection(Section).Bind(options);
        var cs = configuration.GetConnectionString("mailpit");
        if (string.IsNullOrWhiteSpace(options.Host) && !string.IsNullOrWhiteSpace(cs))
        {
            var builder = new DbConnectionStringBuilder { ConnectionString = cs };
            if (builder.TryGetValue("Endpoint", out var endpoint) && Uri.TryCreate(endpoint?.ToString(), UriKind.Absolute, out var uri))
            {
                options.Host = uri.Host;
                options.Port = uri.Port;
                options.UseStartTls = false; // Mailpit is a local catcher with no TLS.
            }
        }
    }
}

/// <summary>In-process queue drained by <see cref="EmailDeliveryService"/>. Not durable across a crash; durable delivery via the outbox arrives in M13.</summary>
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

internal sealed partial class EmailDeliveryService(EmailChannel queue, IOptions<EmailOptions> options, ILogger<EmailDeliveryService> logger) : BackgroundService
{
    private static readonly TimeSpan[] RetryDelays = [TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(20)];

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var message in queue.Reader.ReadAllAsync(stoppingToken).ConfigureAwait(false))
        {
            for (var attempt = 0; ; attempt++)
            {
                try
                {
                    await SendAsync(message, stoppingToken).ConfigureAwait(false);
                    LogSent(logger, message.Subject);
                    break;
                }
                catch (Exception ex) when (ex is not OperationCanceledException && attempt < RetryDelays.Length)
                {
                    LogRetry(logger, ex, attempt + 1);
                    await Task.Delay(RetryDelays[attempt], stoppingToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    LogFailed(logger, ex, message.Subject);
                    break;
                }
            }
        }
    }

    private async Task SendAsync(EmailMessage message, CancellationToken ct)
    {
        var o = options.Value;
        var host = o.Host ?? throw new InvalidOperationException("SMTP host is not configured.");
        var mime = new MimeMessage();
        mime.From.Add(MailboxAddress.Parse(o.From));
        mime.To.Add(MailboxAddress.Parse(message.To));
        mime.Subject = message.Subject;
        mime.Body = new BodyBuilder { TextBody = message.TextBody, HtmlBody = message.HtmlBody }.ToMessageBody();

        using var client = new SmtpClient { Timeout = 15_000 };
        await client.ConnectAsync(host, o.Port, o.UseStartTls ? SecureSocketOptions.StartTlsWhenAvailable : SecureSocketOptions.None, ct).ConfigureAwait(false);
        if (!string.IsNullOrEmpty(o.Username))
        {
            await client.AuthenticateAsync(o.Username, o.Password ?? string.Empty, ct).ConfigureAwait(false);
        }

        await client.SendAsync(FormatOptions.Default, new SendRequest(mime), ct).ConfigureAwait(false);
        await client.DisconnectAsync(true, ct).ConfigureAwait(false);
    }

    // Recipients are personal data, so only the subject is logged.
    [LoggerMessage(Level = LogLevel.Information, Message = "Email sent: {Subject}")]
    private static partial void LogSent(ILogger logger, string subject);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Email delivery attempt {Attempt} failed; retrying")]
    private static partial void LogRetry(ILogger logger, Exception exception, int attempt);

    [LoggerMessage(Level = LogLevel.Error, Message = "Email could not be delivered: {Subject}")]
    private static partial void LogFailed(ILogger logger, Exception exception, string subject);
}
