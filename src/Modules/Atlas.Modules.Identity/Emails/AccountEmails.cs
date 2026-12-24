using System.Text;
using System.Text.Encodings.Web;
using Atlas.SharedKernel.Email;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Options;

namespace Atlas.Modules.Identity.Emails;

public sealed class AppUrlOptions
{
    public const string Section = "App";

    /// <summary>Where people open Atlas, used to build links in emails (e.g. https://atlas.example).</summary>
    public string PublicUrl { get; set; } = string.Empty;
}

/// <summary>The account emails Atlas sends. Every one says why it was sent and what to do if it was unexpected.</summary>
internal sealed class AccountEmails(IEmailSender sender, IOptions<AppUrlOptions> urls)
{
    private string BaseUrl => urls.Value.PublicUrl.TrimEnd('/');

    public static string EncodeToken(string token) => WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(token));

    public static string? DecodeToken(string encoded)
    {
        try
        {
            return Encoding.UTF8.GetString(WebEncoders.Base64UrlDecode(encoded));
        }
        catch (FormatException)
        {
            return null;
        }
    }

    public ValueTask SendVerificationAsync(string to, string displayName, Guid userId, string token, CancellationToken ct)
    {
        // After the #, so that the code stays in the browser: servers and their logs never see it.
        var link = $"{BaseUrl}/verify-email#user={userId}&token={EncodeToken(token)}";
        return Send(to, "Confirm your email for Atlas", displayName,
            "Confirm your email address to finish setting up your Atlas account.",
            link, "Confirm email",
            "The link works for 24 hours. If you didn’t create an Atlas account, you can ignore this email.", ct);
    }

    public ValueTask SendAlreadyRegisteredAsync(string to, CancellationToken ct) =>
        Send(to, "Someone tried to sign up with your email", null,
            "Someone just tried to create an Atlas account with this email address, but you already have one.",
            $"{BaseUrl}/sign-in", "Sign in to Atlas",
            "If you’ve forgotten your password, choose “Forgot password” on the sign-in page. If this wasn’t you, no action is needed: your account hasn’t changed.", ct);

    public ValueTask SendPasswordResetAsync(string to, string displayName, Guid userId, string token, CancellationToken ct)
    {
        var link = $"{BaseUrl}/reset-password#user={userId}&token={EncodeToken(token)}";
        return Send(to, "Reset your Atlas password", displayName,
            "We received a request to reset the password for your Atlas account.",
            link, "Choose a new password",
            "The link works for 1 hour and only once. If you didn’t ask for this, ignore this email: your password stays the same.", ct);
    }

    public ValueTask SendPasswordChangedAsync(string to, string displayName, CancellationToken ct) =>
        Send(to, "Your Atlas password was changed", displayName,
            "The password for your Atlas account was just changed, and you’ve been signed out on your other devices.",
            $"{BaseUrl}/forgot-password", "Reset your password",
            "If this was you, there’s nothing more to do. If it wasn’t, reset your password now.", ct);

    private ValueTask Send(string to, string subject, string? name, string lead, string link, string action, string footnote, CancellationToken ct)
    {
        var greeting = name is null ? "Hello," : $"Hello {name},";
        var text = $"{greeting}\n\n{lead}\n\n{action}: {link}\n\n{footnote}\n\nAtlas";

        var h = HtmlEncoder.Default;
        var html = $"""
            <!doctype html><html><body style="margin:0;background:#f6f2e8;font-family:Georgia,serif;color:#22261f">
            <div style="max-width:520px;margin:0 auto;padding:40px 24px">
            <p style="font-size:22px;margin:0 0 24px">Atlas</p>
            <p style="font-family:Arial,sans-serif;font-size:15px;line-height:1.6">{h.Encode(greeting)}</p>
            <p style="font-family:Arial,sans-serif;font-size:15px;line-height:1.6">{h.Encode(lead)}</p>
            <p style="margin:28px 0"><a href="{h.Encode(link)}" style="display:inline-block;background:#1e4a38;color:#f6f2e8;text-decoration:none;padding:12px 20px;border-radius:6px;font-family:Arial,sans-serif;font-size:15px">{h.Encode(action)}</a></p>
            <p style="font-family:Arial,sans-serif;font-size:13px;line-height:1.6;color:#5c5448">{h.Encode(footnote)}</p>
            <p style="font-family:Arial,sans-serif;font-size:12px;line-height:1.6;color:#5c5448;word-break:break-all">If the button doesn’t work, paste this into your browser: {h.Encode(link)}</p>
            </div></body></html>
            """;
        return sender.SendAsync(new EmailMessage(to, subject, text, html), ct);
    }
}
