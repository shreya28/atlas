using Atlas.AI.Contracts;
using Atlas.Modules.Planner.Domain;
using Atlas.Modules.Planner.Persistence;
using Atlas.SharedKernel.Messaging;
using Atlas.SharedKernel.Results;
using Atlas.SharedKernel.Time;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Atlas.Modules.Planner.Features;

/// <summary>Tells the AI gateway what a person agreed to. It never allows private data to leave for a cloud provider.</summary>
internal sealed class PlannerConsentReader(IServiceScopeFactory scopes) : IAiConsentReader
{
    public async Task<AiConsent> GetAsync(Guid userId, string feature, CancellationToken cancellationToken)
    {
        var scope = scopes.CreateAsyncScope();
        await using (scope.ConfigureAwait(false))
        {
            var record = await scope.ServiceProvider.GetRequiredService<PlannerDbContext>().Consents.AsNoTracking()
                .SingleOrDefaultAsync(c => c.UserId == userId && c.Feature == feature, cancellationToken).ConfigureAwait(false);
            return record is { IsCurrent: true } ? new AiConsent(true, false) : AiConsent.None;
        }
    }
}

internal sealed record PlannerStatusQuery(Guid UserId) : IRequest<PlannerStatusResponse>;

internal sealed class PlannerStatusHandler(PlannerAi ai) : IRequestHandler<PlannerStatusQuery, PlannerStatusResponse>
{
    public async Task<Result<PlannerStatusResponse>> Handle(PlannerStatusQuery request, CancellationToken cancellationToken) =>
        new PlannerStatusResponse(
            await ai.HasConsentAsync(request.UserId, cancellationToken).ConfigureAwait(false),
            AiConsentRecord.CurrentNotice,
            await ai.LeftTodayAsync(request.UserId, cancellationToken).ConfigureAwait(false),
            ai.PerDay);
}

/// <summary>The client sends the version it showed, so nobody agrees to a notice they did not see.</summary>
internal sealed record GiveConsentCommand(Guid UserId, ConsentRequest Body) : IRequest<Unit>;

internal sealed class GiveConsentValidator : AbstractValidator<GiveConsentCommand>
{
    public GiveConsentValidator()
    {
        RuleFor(x => x.Body.IsAdult).Equal(true).WithMessage("AI planning is only for people aged 18 or over.").OverridePropertyName("isAdult");
        RuleFor(x => x.Body.NoticeVersion).Equal(AiConsentRecord.CurrentNotice).WithMessage("The notice has changed. Reload the page and read it again.").OverridePropertyName("noticeVersion");
    }
}

internal sealed class GiveConsentHandler(PlannerDbContext db, IClock clock) : IRequestHandler<GiveConsentCommand, Unit>
{
    public async Task<Result<Unit>> Handle(GiveConsentCommand request, CancellationToken cancellationToken)
    {
        var record = await db.Consents.SingleOrDefaultAsync(c => c.UserId == request.UserId && c.Feature == AiConsentRecord.PlannerFeature, cancellationToken).ConfigureAwait(false);
        if (record is { IsCurrent: true }) return Unit.Value;
        if (record is null)
        {
            record = new AiConsentRecord { UserId = request.UserId, Feature = AiConsentRecord.PlannerFeature, NoticeVersion = AiConsentRecord.CurrentNotice };
            db.Consents.Add(record);
        }

        record.NoticeVersion = AiConsentRecord.CurrentNotice;
        record.AcceptedAt = clock.UtcNow;
        record.WithdrawnAt = null;
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return Unit.Value;
    }
}

internal sealed record WithdrawConsentCommand(Guid UserId) : IRequest<Unit>;

internal sealed class WithdrawConsentHandler(PlannerDbContext db, IClock clock) : IRequestHandler<WithdrawConsentCommand, Unit>
{
    public async Task<Result<Unit>> Handle(WithdrawConsentCommand request, CancellationToken cancellationToken)
    {
        var now = clock.UtcNow;
        await db.Consents.Where(c => c.UserId == request.UserId && c.WithdrawnAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.WithdrawnAt, now), cancellationToken).ConfigureAwait(false);
        return Unit.Value;
    }
}
