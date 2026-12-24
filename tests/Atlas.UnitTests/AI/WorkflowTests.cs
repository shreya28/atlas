using Atlas.AI.Contracts;

namespace Atlas.UnitTests.AI;

public sealed class WorkflowTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Task<StepResult<string>> Text(string value) => Task.FromResult(StepResult.Done(value));

    private static WorkflowRun Run(int steps = 5, int tools = 3, int ms = 30_000) => new(new WorkflowLimits(steps, tools, TimeSpan.FromMilliseconds(ms)), Ct);

    [Fact]
    public async Task No_step_starts_beyond_the_limit()
    {
        using var run = Run(steps: 2);
        var started = 0;
        for (var i = 0; i < 5; i++)
        {
            await run.StepAsync("work", _ =>
            {
                started++;
                return Text("x");
            });
        }

        started.Should().Be(2);
        run.Steps.Should().HaveCount(2);
    }

    [Fact]
    public async Task Steps_run_side_by_side_and_are_listed_in_the_order_they_started()
    {
        using var run = Run();
        var gate = new TaskCompletionSource();
        // The first can only finish because the second runs at the same time.
        var first = run.StepAsync("first", async ct =>
        {
            await gate.Task.WaitAsync(ct);
            return StepResult.Done("1");
        });
        var second = run.StepAsync("second", _ =>
        {
            gate.SetResult();
            return Text("2");
        });
        (await Task.WhenAll(first, second)).Should().Equal("1", "2");
        run.Steps.Select(s => s.Name).Should().Equal("first", "second");
    }

    [Fact]
    public async Task A_step_that_breaks_or_takes_too_long_does_not_stop_the_others()
    {
        using var run = Run();
        (await run.StepAsync<string>("broken", _ => throw new InvalidOperationException("secret words"))).Should().BeNull();
        (await run.StepAsync("slow", Forever, TimeSpan.FromMilliseconds(30))).Should().BeNull();
        (await run.StepAsync("fine", _ => Text("ok"))).Should().Be("ok");
        run.Steps.Select(s => s.Outcome).Should().Equal(StepOutcome.Failed, StepOutcome.TimedOut, StepOutcome.Done);
        run.Steps.Should().OnlyContain(s => s.Detail == null, "a failure is recorded without its text");
    }

    [Fact]
    public async Task When_the_time_is_up_nothing_more_starts()
    {
        using var run = Run(ms: 60);
        (await run.StepAsync("slow", Forever)).Should().BeNull();
        var started = false;
        await run.StepAsync("late", _ =>
        {
            started = true;
            return Text("x");
        });
        started.Should().BeFalse();
        run.Steps.Select(s => s.Outcome).Should().Equal(StepOutcome.TimedOut, StepOutcome.TimedOut);
        run.TimeLeft.Should().Be(TimeSpan.Zero);
    }

    [Fact]
    public async Task Nothing_starts_after_the_timer_even_when_the_clock_lags_behind_it()
    {
        using var run = new WorkflowRun(new WorkflowLimits(5, 0, TimeSpan.FromMilliseconds(30)), CancellationToken.None, new StoppedClock());
        (await run.StepAsync("slow", Forever)).Should().BeNull();
        var started = false;
        await run.StepAsync("late", _ =>
        {
            started = true;
            return Text("x");
        });
        started.Should().BeFalse();
        run.TimeLeft.Should().Be(TimeSpan.Zero);
    }

    /// <summary>Its timers run, its time stands still.</summary>
    private sealed class StoppedClock : TimeProvider
    {
        public override long GetTimestamp() => 0;
    }

    [Fact]
    public async Task Only_the_caller_giving_up_ends_the_run()
    {
        using var caller = new CancellationTokenSource();
        using var run = new WorkflowRun(new WorkflowLimits(5, 0, TimeSpan.FromSeconds(30)), caller.Token);
        var step = run.StepAsync("slow", Forever);
        await caller.CancelAsync();
        await ((Func<Task>)(() => step)).Should().ThrowAsync<OperationCanceledException>();
        await ((Func<Task>)(() => run.StepAsync("next", _ => Text("x")))).Should().ThrowAsync<OperationCanceledException>();
    }

    [Fact]
    public async Task Only_listed_tools_run_and_only_as_often_as_allowed()
    {
        using var run = Run(steps: 10, tools: 3);
        var calls = 0;
        var tools = new ToolBox<string>(run, new Dictionary<string, Func<string, CancellationToken, Task<StepResult<string>>>>
        {
            ["forecast"] = (place, _) =>
            {
                calls++;
                return Text($"sun in {place}");
            },
        });
        (await tools.CallAsync("forecast", "Kyoto")).Should().Be("sun in Kyoto");
        (await tools.CallAsync("delete_trip my secret", "Kyoto")).Should().BeNull();
        (await tools.CallAsync("forecast", "Kyoto")).Should().NotBeNull();
        run.ToolCallsLeft.Should().Be(0, "a refused call counts too, or a model could go on asking");
        (await tools.CallAsync("forecast", "Kyoto")).Should().BeNull();
        calls.Should().Be(2);
        run.Steps.Select(s => (s.Name, s.Outcome)).Should().Equal(
            ("forecast", StepOutcome.Done), ("unknown-tool", StepOutcome.Refused), ("forecast", StepOutcome.Done), ("forecast", StepOutcome.Refused));
    }

    private static async Task<StepResult<string>> Forever(CancellationToken ct)
    {
        await Task.Delay(Timeout.Infinite, ct);
        return StepResult.Done("never");
    }
}
