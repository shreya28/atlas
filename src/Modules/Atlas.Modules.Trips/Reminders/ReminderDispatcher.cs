using System.Globalization;
using System.Text.Encodings.Web;
using Atlas.Modules.Trips.Persistence;
using Atlas.SharedKernel.Contracts;
using Atlas.SharedKernel.Email;
using Atlas.SharedKernel.Time;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Npgsql;

namespace Atlas.Modules.Trips.Reminders;

/// <summary>
/// Sends the reminders that are due. Each one is claimed (marked sent) in the same statement that selects it, with
/// <c>SKIP LOCKED</c>, so two API instances never send the same reminder twice. The trade-off: if the mail queue
/// loses a message after the claim, that reminder is not retried.
/// </summary>
internal sealed class ReminderDispatcher(TripsDbContext db, IUserContacts contacts, IEmailSender email, IClock clock, IConfiguration configuration)
{
    public const int BatchSize = 50;

    private const string ClaimSql = """
        UPDATE trips.reminders r SET sent_at = @now
        FROM trips.trips t
        WHERE r.trip_id = t.id AND r.id IN (
            SELECT id FROM trips.reminders
            WHERE sent_at IS NULL AND remind_at <= @now
            ORDER BY remind_at
            LIMIT @batch
            FOR UPDATE SKIP LOCKED)
        RETURNING r.user_id, r.trip_id, r.text, t.title, t.start_date
        """;

    private string BaseUrl => (configuration["App:PublicUrl"] ?? string.Empty).TrimEnd('/');

    /// <summary>Sends up to one batch and returns how many reminders were claimed.</summary>
    public async Task<int> SendDueAsync(CancellationToken ct)
    {
        var due = new List<DueReminder>();
        var connection = (NpgsqlConnection)db.Database.GetDbConnection();
        if (connection.State != System.Data.ConnectionState.Open)
        {
            await db.Database.OpenConnectionAsync(ct).ConfigureAwait(false);
        }

        await using (var command = new NpgsqlCommand(ClaimSql, connection))
        {
            command.Parameters.AddWithValue("now", clock.UtcNow);
            command.Parameters.AddWithValue("batch", BatchSize);
            await using var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await reader.ReadAsync(ct).ConfigureAwait(false))
            {
                due.Add(new DueReminder(reader.GetGuid(0), reader.GetGuid(1), reader.GetString(2), reader.GetString(3), reader.GetFieldValue<DateOnly>(4)));
            }
        }

        foreach (var reminder in due)
        {
            // Only to a confirmed address, and only ever to the person who set the reminder.
            var contact = await contacts.FindAsync(reminder.UserId, ct).ConfigureAwait(false);
            if (contact is not null)
            {
                await email.SendAsync(Compose(contact, reminder), ct).ConfigureAwait(false);
            }
        }

        return due.Count;
    }

    private EmailMessage Compose(UserContact to, DueReminder reminder)
    {
        var oneLine = reminder.Text.ReplaceLineEndings(" ");
        var subject = $"Reminder: {(oneLine.Length > 80 ? oneLine[..80] + "…" : oneLine)}";
        var link = $"{BaseUrl}/trips/{reminder.TripId}";
        var starts = reminder.StartDate.ToString("d MMMM yyyy", CultureInfo.InvariantCulture);
        var text = $"Hello {to.DisplayName},\n\nYou asked Atlas to remind you:\n\n{reminder.Text}\n\nTrip: {reminder.TripTitle} (starts {starts})\nOpen the trip: {link}\n\nYou set this reminder yourself. Delete it on the trip's Reminders tab to stop it.\n\nAtlas";

        var h = HtmlEncoder.Default;
        var html = $"""
            <!doctype html><html><body style="margin:0;background:#f6f2e8;font-family:Georgia,serif;color:#22261f">
            <div style="max-width:520px;margin:0 auto;padding:40px 24px">
            <p style="font-size:22px;margin:0 0 24px">Atlas</p>
            <p style="font-family:Arial,sans-serif;font-size:15px;line-height:1.6">Hello {h.Encode(to.DisplayName)},</p>
            <p style="font-family:Arial,sans-serif;font-size:15px;line-height:1.6">You asked Atlas to remind you:</p>
            <p style="font-size:18px;line-height:1.5;white-space:pre-line;border-left:3px solid #1e4a38;padding-left:14px">{h.Encode(reminder.Text)}</p>
            <p style="font-family:Arial,sans-serif;font-size:15px;line-height:1.6">Trip: {h.Encode(reminder.TripTitle)} (starts {h.Encode(starts)})</p>
            <p style="margin:28px 0"><a href="{h.Encode(link)}" style="display:inline-block;background:#1e4a38;color:#f6f2e8;text-decoration:none;padding:12px 20px;border-radius:6px;font-family:Arial,sans-serif;font-size:15px">Open the trip</a></p>
            <p style="font-family:Arial,sans-serif;font-size:13px;line-height:1.6;color:#5c5448">You set this reminder yourself. Delete it on the trip’s Reminders tab to stop it.</p>
            </div></body></html>
            """;
        return new EmailMessage(to.Email, subject, text, html);
    }
}

internal sealed record DueReminder(Guid UserId, Guid TripId, string Text, string TripTitle, DateOnly StartDate);
