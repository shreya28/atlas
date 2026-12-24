using System.Data.Common;
using Atlas.SharedKernel.Email;
using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Configuration;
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

    /// <summary>Encrypts the connection (TLS from the start on port 465). Only a local mail catcher may do without.</summary>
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

internal sealed class SmtpMailer(IOptions<EmailOptions> options)
{
    public async Task SendAsync(EmailMessage message, CancellationToken ct)
    {
        var o = options.Value;
        var host = o.Host ?? throw new InvalidOperationException("SMTP host is not configured.");
        var mime = new MimeMessage();
        mime.From.Add(MailboxAddress.Parse(o.From));
        mime.To.Add(MailboxAddress.Parse(message.To));
        mime.Subject = message.Subject;
        mime.Body = new BodyBuilder { TextBody = message.TextBody, HtmlBody = message.HtmlBody }.ToMessageBody();

        using var client = new SmtpClient { Timeout = 15_000 };
        await client.ConnectAsync(host, o.Port, SecurityFor(o), ct).ConfigureAwait(false);
        if (!string.IsNullOrEmpty(o.Username))
        {
            await client.AuthenticateAsync(o.Username, o.Password ?? string.Empty, ct).ConfigureAwait(false);
        }

        await client.SendAsync(FormatOptions.Default, new SendRequest(mime), ct).ConfigureAwait(false);
        await client.DisconnectAsync(true, ct).ConfigureAwait(false);
    }

    /// <summary>With TLS on, a server that offers none is refused: account links and the password must not travel in the open.</summary>
    internal static SecureSocketOptions SecurityFor(EmailOptions o) =>
        !o.UseStartTls ? SecureSocketOptions.None : o.Port == 465 ? SecureSocketOptions.SslOnConnect : SecureSocketOptions.StartTls;
}
