namespace Atlas.SharedKernel.Email;

/// <summary>A transactional email. Bodies are written by the sending module; both parts are always sent.</summary>
public sealed record EmailMessage(string To, string Subject, string TextBody, string HtmlBody);

/// <summary>
/// Hands an email to background delivery and returns at once (it does not wait for SMTP). Callers never wait on SMTP, so a request's timing
/// does not reveal whether an email was sent (account-enumeration defence) and a slow mail server
/// cannot slow the API down.
/// </summary>
public interface IEmailSender
{
    ValueTask SendAsync(EmailMessage message, CancellationToken cancellationToken = default);
}
