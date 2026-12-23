using System.Text.Json;
using Atlas.Modules.Planner.Assistant;
using Atlas.Modules.Planner.Persistence;
using Atlas.SharedKernel.Privacy;
using Microsoft.EntityFrameworkCore;

namespace Atlas.Modules.Planner.Features;

/// <summary>Plans, chat, AI consent and AI use in "download my data", and removed when the account is deleted.</summary>
internal sealed class PlannerPersonalData(PlannerDbContext db) : IPersonalDataContributor
{
    public string Section => "planner";

    public async Task<object> ExportAsync(Guid userId, CancellationToken cancellationToken)
    {
        var plans = await db.Plans.AsNoTracking().Where(p => p.UserId == userId).OrderBy(p => p.CreatedAt)
            .Select(p => new
            {
                Plan = p,
                Current = p.Revisions.Where(r => r.Number == p.CurrentRevision).Select(r => r.Payload).Single(),
                Messages = p.Messages.OrderBy(m => m.CreatedAt).ThenBy(m => m.Id).Select(m => new { m.FromPerson, m.Text, m.CreatedAt }).ToList(),
            })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return new
        {
            Plans = plans.Select(x => new
            {
                Place = x.Plan.DestinationName,
                Country = x.Plan.CountryName,
                x.Plan.StartDate,
                Days = x.Plan.DayCount,
                x.Plan.Travellers,
                x.Plan.Budget,
                x.Plan.Currency,
                x.Plan.Pace,
                x.Plan.Interests,
                x.Plan.Notes,
                x.Plan.CreatedAt,
                Itinerary = JsonSerializer.Deserialize<JsonElement>(x.Current),
                x.Messages,
            }).ToList(),
            TripAssistant = (await db.AssistantMessages.AsNoTracking().Where(m => m.UserId == userId).OrderBy(m => m.TripId).ThenBy(m => m.CreatedAt)
                .Select(m => new { m.TripId, m.FromPerson, m.Text, m.CreatedAt, Suggestions = m.Proposals.OrderBy(p => p.Position).Select(p => new { p.Before, p.After, p.Status }).ToList() })
                .ToListAsync(cancellationToken).ConfigureAwait(false))
                .Select(m => new { m.TripId, m.FromPerson, m.Text, m.CreatedAt, Suggestions = m.Suggestions.Select(p => new { Before = Conversations.Read(p.Before), After = Conversations.Read(p.After), p.Status }) }).ToList(),
            AiConsents = await db.Consents.AsNoTracking().Where(c => c.UserId == userId)
                .Select(c => new { c.Feature, c.NoticeVersion, c.AcceptedAt, c.WithdrawnAt }).ToListAsync(cancellationToken).ConfigureAwait(false),
            AiRequests = await db.AiUses.AsNoTracking().Where(u => u.UserId == userId).OrderBy(u => u.At)
                .Select(u => new { u.At, u.Task, u.Outcome, u.Provider, u.Model }).ToListAsync(cancellationToken).ConfigureAwait(false),
        };
    }

    public async Task EraseAsync(Guid userId, CancellationToken cancellationToken)
    {
        await db.Plans.Where(p => p.UserId == userId).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        await db.AssistantMessages.Where(m => m.UserId == userId).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        await db.AiUses.Where(u => u.UserId == userId).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        await db.Consents.Where(c => c.UserId == userId).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
    }
}
