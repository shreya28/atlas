using System.Threading.Channels;
using Atlas.AI.Contracts;
using Atlas.SharedKernel.Messaging;
using Atlas.SharedKernel.Results;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Atlas.Modules.Planner.Evaluation;

/// <summary>One evaluation at a time on this server.</summary>
internal sealed class EvaluationQueue
{
    private readonly Channel<bool> asked = Channel.CreateBounded<bool>(1);
    private int busy;

    /// <summary>False if one is waiting or running.</summary>
    public bool TryAsk() => Interlocked.CompareExchange(ref busy, 1, 0) == 0 && asked.Writer.TryWrite(true);

    public ChannelReader<bool> Asked => asked.Reader;

    public bool IsBusy => Volatile.Read(ref busy) == 1;

    public void Done() => Interlocked.Exchange(ref busy, 0);
}

/// <param name="NightlyHourUtc">Null: only when an admin asks.</param>
public sealed record EvaluationStatus(bool Running, int? NightlyHourUtc);

internal sealed record EvaluationStatusQuery : IRequest<EvaluationStatus>;

internal sealed class EvaluationStatusHandler(EvaluationQueue queue, IConfiguration configuration) : IRequestHandler<EvaluationStatusQuery, EvaluationStatus>
{
    public Task<Result<EvaluationStatus>> Handle(EvaluationStatusQuery request, CancellationToken cancellationToken) =>
        Task.FromResult(Result<EvaluationStatus>.Success(new(queue.IsBusy, configuration.GetValue<int?>("Planner:Evaluation:NightlyHourUtc"))));
}

internal sealed record StartEvaluationCommand : IRequest<Unit>;

internal sealed class StartEvaluationHandler(EvaluationQueue queue) : IRequestHandler<StartEvaluationCommand, Unit>
{
    public Task<Result<Unit>> Handle(StartEvaluationCommand request, CancellationToken cancellationToken) =>
        Task.FromResult<Result<Unit>>(queue.TryAsk() ? Unit.Value : Error.Conflict("evaluation.running", "An evaluation is already running."));
}

/// <summary>
/// Runs an evaluation when an admin asks, and every night at Planner:Evaluation:NightlyHourUtc if that is set. It is not set by
/// default, because each run uses six requests of the AI services' allowance.
/// </summary>
internal sealed partial class EvaluationWorker(IServiceScopeFactory scopes, EvaluationQueue queue, IConfiguration configuration, TimeProvider clock, ILogger<EvaluationWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var hour = configuration.GetValue<int?>("Planner:Evaluation:NightlyHourUtc");
        while (!stoppingToken.IsCancellationRequested)
        {
            using var check = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
            if (hour is not null) check.CancelAfter(TimeSpan.FromMinutes(10));
            try
            {
                await queue.Asked.ReadAsync(check.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                if (stoppingToken.IsCancellationRequested) return;
                if (await IsDueAsync(hour, stoppingToken).ConfigureAwait(false)) queue.TryAsk();
                continue;
            }

            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var results = await scope.ServiceProvider.GetRequiredService<PlanEvaluator>().RunAsync(stoppingToken).ConfigureAwait(false);
                var answered = results.Count(r => r.Outcome == "Success");
                LogDone(answered, results.Count);
            }
#pragma warning disable CA1031 // A failed evaluation must not stop the API.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                if (!stoppingToken.IsCancellationRequested) LogFailed(ex);
            }
            finally
            {
                queue.Done();
            }
        }
    }

    private async Task<bool> IsDueAsync(int? hour, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        if (now.Hour != hour) return false;
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var last = await scope.ServiceProvider.GetRequiredService<IEvaluationLog>().LastAsync(PlanEvaluator.Suite, cancellationToken).ConfigureAwait(false);
            return last is null || now - last > TimeSpan.FromHours(20);
        }
#pragma warning disable CA1031 // The next check tries again.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            if (!cancellationToken.IsCancellationRequested) LogFailed(ex);
            return false;
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "AI evaluation finished: {Answered} of {Scenarios} scenarios answered")]
    private partial void LogDone(int answered, int scenarios);

    [LoggerMessage(Level = LogLevel.Error, Message = "The AI evaluation failed")]
    private partial void LogFailed(Exception ex);
}
