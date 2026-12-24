using System.Diagnostics;

namespace Atlas.AI.Contracts;

/// <summary>What one run may use at most. A run that reaches a limit goes on with what it has; it never gets more.</summary>
public sealed record WorkflowLimits(int Steps, int ToolCalls, TimeSpan Time);

public enum StepOutcome
{
    Done,

    /// <summary>There was nothing to do, such as a forecast for a date too far ahead.</summary>
    Skipped,
    Failed,
    TimedOut,

    /// <summary>Not allowed: a tool that isn't on the list, or one more than the limit.</summary>
    Refused,
}

/// <summary>What a run did, for the person and for the records. Never holds what anyone wrote.</summary>
public sealed record WorkflowStep(string Name, StepOutcome Outcome, string? Detail, long Milliseconds);

public sealed record StepResult<T>(T? Value, StepOutcome Outcome, string? Detail)
    where T : class;

public static class StepResult
{
    public static StepResult<T> Done<T>(T value, string? detail = null)
        where T : class => new(value, StepOutcome.Done, detail);

    public static StepResult<T> Skipped<T>(string detail)
        where T : class => new(null, StepOutcome.Skipped, detail);

    public static StepResult<T> Failed<T>(string? detail = null)
        where T : class => new(null, StepOutcome.Failed, detail);
}

/// <summary>
/// One run of a fixed workflow (docs/AI_ARCHITECTURE.md §8). The code decides which steps there are; a model never does.
/// A step that fails or takes too long gives null and the run goes on without it. Steps may run at the same time, and
/// cannot start runs of their own. Only the caller giving up ends a run with an exception.
/// </summary>
public sealed class WorkflowRun : IDisposable
{
    private readonly WorkflowLimits _limits;
    private readonly CancellationToken _caller;
    private readonly CancellationTokenSource _budget;
    private readonly TimeProvider _time;
    private readonly long _started;
    private readonly List<WorkflowStep?> _steps = [];
    private int _toolCalls;

    public WorkflowRun(WorkflowLimits limits, CancellationToken caller, TimeProvider? time = null)
    {
        ArgumentNullException.ThrowIfNull(limits);
        _limits = limits;
        _caller = caller;
        _time = time ?? TimeProvider.System;
        _started = _time.GetTimestamp();
        _budget = new CancellationTokenSource(limits.Time, _time);
    }

    // The timer can end the run a moment before the clock says so, and then nothing may start any more.
    public TimeSpan TimeLeft => !_budget.IsCancellationRequested && _limits.Time - _time.GetElapsedTime(_started) is { Ticks: > 0 } left ? left : TimeSpan.Zero;

    public int ToolCallsLeft => Math.Max(0, _limits.ToolCalls - _toolCalls);

    /// <summary>In the order they started.</summary>
    public IReadOnlyList<WorkflowStep> Steps
    {
        get
        {
            lock (_steps) return [.. _steps.OfType<WorkflowStep>()];
        }
    }

    public async Task<T?> StepAsync<T>(string name, Func<CancellationToken, Task<StepResult<T>>> work, TimeSpan? atMost = null)
        where T : class
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentNullException.ThrowIfNull(work);
        _caller.ThrowIfCancellationRequested();
        int place;
        lock (_steps)
        {
            if (_steps.Count >= _limits.Steps) return null;
            place = _steps.Count;
            _steps.Add(null);
        }

        var from = _time.GetTimestamp();
        var result = new StepResult<T>(null, StepOutcome.TimedOut, null);
        if (TimeLeft > TimeSpan.Zero)
        {
            using var own = new CancellationTokenSource(atMost ?? Timeout.InfiniteTimeSpan, _time);
            using var all = CancellationTokenSource.CreateLinkedTokenSource(_caller, _budget.Token, own.Token);
            try
            {
                result = await work(all.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!_caller.IsCancellationRequested && all.IsCancellationRequested)
            {
                // Out of time: the outcome is already set.
            }
#pragma warning disable CA1031 // One step that breaks must not take the others with it. The kind of failure is kept, its text is not.
            catch (Exception ex) when (!_caller.IsCancellationRequested)
            {
                Activity.Current?.AddEvent(new("step.failed", tags: new() { ["step"] = name, ["error.type"] = ex.GetType().Name }));
                result = StepResult.Failed<T>();
            }
#pragma warning restore CA1031
        }

        lock (_steps) _steps[place] = new(name, result.Outcome, result.Detail, (long)_time.GetElapsedTime(from).TotalMilliseconds);
        return result.Value;
    }

    /// <summary>Counts a tool call that a model asked for. False: the limit is reached.</summary>
    internal bool TakeToolCall() => Interlocked.Increment(ref _toolCalls) <= _limits.ToolCalls;

    internal void Refuse(string name)
    {
        lock (_steps)
        {
            if (_steps.Count < _limits.Steps) _steps.Add(new(name, StepOutcome.Refused, null, 0));
        }
    }

    public void Dispose() => _budget.Dispose();
}

/// <summary>
/// The tools a model may ask for, by name. Anything else it names is refused, and so is every call over the run's limit.
/// Tools here only read. What a model wants to change goes to the person as a proposal, never through a tool.
/// </summary>
public sealed class ToolBox<TArguments>(WorkflowRun run, IReadOnlyDictionary<string, Func<TArguments, CancellationToken, Task<StepResult<string>>>> allowed)
{
    /// <summary>What the tool found, as text for the model, or null.</summary>
    public async Task<string?> CallAsync(string? name, TArguments arguments)
    {
        // The name is the model's own words, so it is recorded only once it is known to be ours.
        if (name is null || !allowed.TryGetValue(name, out var tool))
        {
            run.TakeToolCall();
            run.Refuse("unknown-tool");
            return null;
        }

        if (!run.TakeToolCall())
        {
            run.Refuse(name);
            return null;
        }

        return await run.StepAsync(name, ct => tool(arguments, ct)).ConfigureAwait(false);
    }
}
