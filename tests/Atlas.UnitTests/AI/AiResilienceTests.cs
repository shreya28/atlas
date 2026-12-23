using Atlas.AI;
using Atlas.AI.Configuration;
using Atlas.AI.Contracts;
using Atlas.AI.Gateway;
using Atlas.AI.Registry;
using Atlas.AI.Resilience;
using Atlas.AI.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Atlas.UnitTests.AI;

/// <summary>AI-M6 gate: faults are injected into fake providers, and the gateway has to fall back, wait or give up correctly.</summary>
public sealed class AiResilienceTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly AiCaller Guest = new(null, "planner");

    /// <summary>The date and time stand still until a test moves them. Timeouts still use real time.</summary>
    private sealed class ManualClock : TimeProvider
    {
        private DateTimeOffset now = new(2026, 12, 23, 10, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => now;
        public void Advance(TimeSpan by) => now += by;

        /// <summary>Below 1, timers fire early. Real ones do too, by a fraction of a millisecond.</summary>
        public double TimerScale { get; set; } = 1;
        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) =>
            base.CreateTimer(callback, state, dueTime > TimeSpan.Zero ? dueTime * TimerScale : dueTime, period);
    }

    private sealed record Harness(IAiGateway Gateway, ProviderHealth Health, ManualClock Clock, FakeProvider Gemini, FakeProvider OpenRouter, FakeProvider Ollama)
    {
        public Task<AiResult<string>> Ask(string prompt = "Three days in Madurai", DataClass data = DataClass.Public, AiCaller? caller = null, CancellationToken? ct = null) =>
            Gateway.CompleteAsync(new AiChatRequest(AiTasks.ClassifyReport, data, caller ?? Guest, "System.", [new(AiRole.User, prompt)]), ct ?? Ct);
    }

    private static Harness Build(Dictionary<string, string?>? overrides = null, IReadOnlyList<ModelRecord>? models = null)
    {
        var settings = new Dictionary<string, string?>
        {
            ["Ai:Providers:Gemini:Enabled"] = "true",
            ["Ai:Providers:Gemini:ApiKey"] = "test-key-not-real",
            ["Ai:Providers:OpenRouter:Enabled"] = "true",
            ["Ai:Providers:OpenRouter:ApiKey"] = "test-key-not-real",
            ["Ai:Providers:Ollama:Enabled"] = "true",
            ["Ai:Providers:Ollama:IsLocal"] = "true",
            ["Ai:Providers:Ollama:Endpoint"] = "http://127.0.0.1:11434",
            ["Ai:Routing:classify.report:0"] = "Gemini",
            ["Ai:Routing:classify.report:1"] = "OpenRouter",
            ["Ai:Routing:classify.report:2"] = "Ollama",
            ["Ai:Timeouts:ChatSeconds"] = "1",
        };
        foreach (var (key, value) in overrides ?? []) settings[key] = value;
        FakeProvider gemini = new("Gemini"), openRouter = new("OpenRouter"), ollama = new("Ollama");
        var clock = new ManualClock();
        var services = new ServiceCollection().AddLogging();
        services.AddAiOptions(new ConfigurationBuilder().AddInMemoryCollection(settings).Build());
        services.AddSingleton<TimeProvider>(clock);
        services.AddSingleton<IModelRegistry>(new StaticModelRegistry(models ?? [TestModels.Chat("Gemini", "g"), TestModels.Chat("OpenRouter", "o:free"), TestModels.Chat("Ollama", "l")]));
        foreach (var fake in new[] { gemini, openRouter, ollama }) services.AddSingleton<IAiProvider>(fake);
        services.AddAiGatewayCore();
        var provider = services.BuildServiceProvider();
        return new(provider.GetRequiredService<IAiGateway>(), provider.GetRequiredService<ProviderHealth>(), clock, gemini, openRouter, ollama);
    }

    /// <summary>Only Gemini is routed, so it is the last candidate.</summary>
    private static Dictionary<string, string?> OnlyGemini => new() { ["Ai:Providers:OpenRouter:Enabled"] = "false", ["Ai:Providers:Ollama:Enabled"] = "false" };

    private static async Task Outage(Harness h)
    {
        for (var i = 0; i < ProviderHealth.FailuresToOpen; i++)
        {
            h.Gemini.Fails(AiErrorCategory.Transient);
            await h.Ask();
        }
        h.Gemini.Calls.Clear();
    }

    // ---------- Circuit breaker ----------

    [Fact]
    public async Task A_provider_that_keeps_failing_is_left_alone_then_tried_again_and_used_once_it_recovers()
    {
        var h = Build();
        await Outage(h);

        var during = await h.Ask();
        during.Meta!.Provider.Should().Be("OpenRouter");
        during.Meta.WasFallback.Should().BeTrue("the first choice was skipped because it is unwell");
        h.Gemini.Calls.Should().BeEmpty("an open circuit costs no call and no wait");

        h.Clock.Advance(ProviderHealth.OpenFor);
        var trial = await h.Ask();
        trial.Meta!.Provider.Should().Be("Gemini");
        trial.Meta.WasFallback.Should().BeFalse();

        // Fully closed: it takes another five failures to open.
        h.Gemini.Fails(AiErrorCategory.Transient);
        await h.Ask();
        (await h.Ask()).Meta!.Provider.Should().Be("Gemini");
    }

    [Fact]
    public async Task A_failed_trial_opens_the_circuit_again_at_once()
    {
        var h = Build();
        await Outage(h);
        h.Clock.Advance(ProviderHealth.OpenFor);
        h.Gemini.Fails(AiErrorCategory.Transient);
        await h.Ask();
        h.Gemini.Calls.Should().HaveCount(1);

        await h.Ask();

        h.Gemini.Calls.Should().HaveCount(1);
    }

    [Fact]
    public void Only_one_trial_runs_at_a_time_and_an_abandoned_one_frees_the_place()
    {
        var h = Build();
        var model = TestModels.Chat("Gemini", "g");
        for (var i = 0; i < ProviderHealth.FailuresToOpen; i++)
        {
            h.Health.TryStart("Gemini", model).Should().BeNull();
            h.Health.Report("Gemini", "g", AiErrorCategory.Transient);
        }
        h.Health.TryStart("Gemini", model).Should().Be(ExclusionReason.CircuitOpen);
        h.Clock.Advance(ProviderHealth.OpenFor);

        h.Health.TryStart("Gemini", model).Should().BeNull();
        h.Health.TryStart("Gemini", model).Should().Be(ExclusionReason.CircuitOpen);
        h.Health.Abandon("Gemini", "g");
        h.Health.TryStart("Gemini", model).Should().BeNull();
    }

    [Fact]
    public async Task Failures_far_apart_or_broken_by_a_success_do_not_open_the_circuit()
    {
        var h = Build();
        for (var i = 0; i < 8; i++)
        {
            h.Gemini.Fails(AiErrorCategory.Transient);
            await h.Ask();
            h.Clock.Advance(TimeSpan.FromSeconds(20));
        }
        for (var i = 0; i < 8; i++)
        {
            h.Gemini.Fails(AiErrorCategory.Transient).Answers("ok");
            await h.Ask();
            await h.Ask();
        }
        h.Gemini.Calls.Should().HaveCount(24);
    }

    [Theory]
    [InlineData(AiErrorCategory.InvalidRequest)]
    [InlineData(AiErrorCategory.ContentFiltered)]
    [InlineData(AiErrorCategory.MalformedOutput)]
    [InlineData(AiErrorCategory.Auth)]
    public async Task Failures_that_do_not_mean_the_service_is_down_never_open_the_circuit(AiErrorCategory category)
    {
        var h = Build();
        for (var i = 0; i < 8; i++)
        {
            h.Gemini.Fails(category);
            await h.Ask();
        }
        h.Gemini.Calls.Should().HaveCount(8);
    }

    [Fact]
    public async Task Callers_who_leave_do_not_count_against_the_provider()
    {
        var h = Build();
        for (var i = 0; i < 6; i++)
        {
            h.Gemini.Hangs();
            using var leave = new CancellationTokenSource();
            var asked = h.Ask($"prompt {i}", ct: leave.Token);
            await WaitFor(() => h.Gemini.Calls.Count == i + 1);
            await leave.CancelAsync();
            var act = () => asked;
            await act.Should().ThrowAsync<OperationCanceledException>();
        }
        (await h.Ask()).Meta!.Provider.Should().Be("Gemini");
    }

    // ---------- Rate limits and quotas ----------

    [Fact]
    public async Task A_rate_limited_model_is_left_alone_for_as_long_as_it_asked()
    {
        var h = Build();
        h.Gemini.Throws(new AiProviderException(AiErrorCategory.RateLimited, "429", TimeSpan.FromSeconds(90)));
        (await h.Ask()).Meta!.Provider.Should().Be("OpenRouter");

        h.Clock.Advance(TimeSpan.FromSeconds(89));
        (await h.Ask()).Meta!.Provider.Should().Be("OpenRouter");
        h.Gemini.Calls.Should().HaveCount(1);

        h.Clock.Advance(TimeSpan.FromSeconds(1));
        (await h.Ask()).Meta!.Provider.Should().Be("Gemini");
    }

    [Fact]
    public async Task An_absurd_wait_is_capped()
    {
        var h = Build();
        h.Gemini.Throws(new AiProviderException(AiErrorCategory.QuotaExhausted, "429", TimeSpan.FromDays(4000)));
        await h.Ask();
        h.Clock.Advance(ProviderHealth.MaxQuotaCooldown);
        (await h.Ask()).Meta!.Provider.Should().Be("Gemini");
    }

    [Theory]
    [InlineData("true", 1)]
    [InlineData("false", 2)]
    public async Task A_used_up_quota_stops_every_model_only_where_they_share_it(string shared, int openRouterCalls)
    {
        ModelRecord[] models = [TestModels.Chat("OpenRouter", "a:free"), TestModels.Chat("OpenRouter", "b:free"), TestModels.Chat("Ollama", "l")];
        var h = Build(new() { ["Ai:Providers:OpenRouter:SharedQuota"] = shared }, models);
        h.OpenRouter.Fails(AiErrorCategory.QuotaExhausted).Answers("from b");

        var result = await h.Ask();

        h.OpenRouter.Calls.Should().HaveCount(openRouterCalls);
        result.Meta!.Provider.Should().Be(openRouterCalls == 1 ? "Ollama" : "OpenRouter");
        result.Meta.WasFallback.Should().BeTrue();
    }

    [Fact]
    public async Task Known_limits_are_respected_before_the_provider_has_to_refuse()
    {
        var h = Build(new() { ["Ai:Providers:Gemini:RequestsPerMinute"] = "2", ["Ai:Providers:Gemini:RequestsPerDay"] = "3" });
        async Task<string> Who() => (await h.Ask()).Meta!.Provider;

        (await Who()).Should().Be("Gemini");
        (await Who()).Should().Be("Gemini");
        (await Who()).Should().Be("OpenRouter", "the minute is full");
        h.Clock.Advance(TimeSpan.FromMinutes(1));
        (await Who()).Should().Be("Gemini");
        h.Clock.Advance(TimeSpan.FromMinutes(5));
        (await Who()).Should().Be("OpenRouter", "the day is full");
        h.Clock.Advance(TimeSpan.FromHours(14));
        (await Who()).Should().Be("Gemini", "a new day has begun");
    }

    [Fact]
    public void Many_requests_at_once_cannot_go_over_a_limit()
    {
        var h = Build();
        var model = TestModels.Chat("Gemini", "g");
        model.RequestsPerDay = 10;
        var started = 0;
        Parallel.For(0, 200, _ =>
        {
            if (h.Health.TryStart("Gemini", model) is null) Interlocked.Increment(ref started);
        });
        started.Should().Be(10);
    }

    // ---------- Retries ----------

    [Theory]
    [InlineData(AiErrorCategory.Transient)]
    [InlineData(AiErrorCategory.MalformedOutput)]
    public async Task With_nobody_else_to_ask_a_passing_fault_is_retried_once(AiErrorCategory category)
    {
        var h = Build(OnlyGemini);
        h.Gemini.Fails(category).Answers("second try");
        var result = await h.Ask();
        result.Value.Should().Be("second try");
        result.Meta!.WasFallback.Should().BeFalse("the same model answered");

        h.Gemini.Calls.Clear();
        h.Gemini.Fails(category).Fails(category).Answers("never asked for");
        (await h.Ask()).Failure!.Category.Should().Be(category);
        h.Gemini.Calls.Should().HaveCount(2);
    }

    [Theory]
    [InlineData(AiErrorCategory.InvalidRequest)]
    [InlineData(AiErrorCategory.Auth)]
    [InlineData(AiErrorCategory.ContentFiltered)]
    [InlineData(AiErrorCategory.RateLimited)]
    [InlineData(AiErrorCategory.QuotaExhausted)]
    public async Task Faults_that_a_retry_cannot_fix_are_not_retried(AiErrorCategory category)
    {
        var h = Build(OnlyGemini);
        h.Gemini.Fails(category);
        (await h.Ask()).Failure!.Category.Should().Be(category);
        h.Gemini.Calls.Should().HaveCount(1);
    }

    // ---------- Time ----------

    [Fact]
    public async Task The_whole_request_has_a_time_limit_and_the_provider_cut_off_by_it_is_not_blamed()
    {
        var h = Build(new() { ["Ai:Timeouts:OverallSeconds"] = "2", ["Ai:Providers:OpenRouter:ChatTimeoutSeconds"] = "5" });
        h.Gemini.Hangs();
        h.OpenRouter.Hangs();

        var result = await h.Ask();

        result.Failure!.Category.Should().Be(AiErrorCategory.Transient);
        result.Failure.Message.Should().Contain("too long");
        result.Attempts.Sum(a => a.LatencyMs).Should().BeInRange(1_800, 3_500);
        h.Ollama.Calls.Should().BeEmpty();
        // Gemini's own timeout counted as a failure, so four more open its circuit; OpenRouter's cut-off did not.
        for (var i = 1; i < ProviderHealth.FailuresToOpen; i++)
        {
            h.Health.Report("Gemini", "g", AiErrorCategory.Transient);
            h.Health.Report("OpenRouter", "o:free", AiErrorCategory.Transient);
        }
        h.Health.Unavailable("Gemini", TestModels.Chat("Gemini", "g")).Should().Be(ExclusionReason.CircuitOpen);
        h.Health.Unavailable("OpenRouter", TestModels.Chat("OpenRouter", "o:free")).Should().BeNull();
    }

    [Fact]
    public async Task A_time_limit_that_fires_a_little_early_does_not_start_another_provider()
    {
        var h = Build(new() { ["Ai:Timeouts:OverallSeconds"] = "2", ["Ai:Providers:OpenRouter:ChatTimeoutSeconds"] = "5" });
        h.Clock.TimerScale = 0.8;
        h.Gemini.Hangs();
        h.OpenRouter.Hangs();

        var result = await h.Ask();

        result.Failure!.Message.Should().Contain("too long");
        h.Ollama.Calls.Should().BeEmpty();
    }

    [Fact]
    public async Task A_slow_local_model_may_use_its_own_longer_timeout()
    {
        var h = Build(new()
        {
            ["Ai:Timeouts:OverallSeconds"] = "1", ["Ai:Providers:Gemini:Enabled"] = "false", ["Ai:Providers:OpenRouter:Enabled"] = "false",
            ["Ai:Providers:Ollama:ChatTimeoutSeconds"] = "20",
        });
        h.Ollama.Then(_ =>
        {
            Thread.Sleep(1_300);
            return "slow but fine";
        });
        (await h.Ask()).Value.Should().Be("slow but fine");
    }

    // ---------- Total outage ----------

    [Fact]
    public async Task A_total_outage_gives_a_clear_failure_and_then_costs_no_calls()
    {
        var h = Build();
        foreach (var p in new[] { h.Gemini, h.OpenRouter, h.Ollama })
            for (var i = 0; i < 20; i++) p.Fails(AiErrorCategory.Transient);
        for (var i = 0; i < ProviderHealth.FailuresToOpen; i++) (await h.Ask()).Succeeded.Should().BeFalse();
        foreach (var p in new[] { h.Gemini, h.OpenRouter, h.Ollama }) p.Calls.Clear();

        var result = await h.Ask();

        result.Failure!.Category.Should().Be(AiErrorCategory.NoProviderAvailable);
        new[] { h.Gemini, h.OpenRouter, h.Ollama }.Should().OnlyContain(p => p.Calls.Count == 0);
    }

    [Fact]
    public async Task Private_data_is_never_sent_to_the_cloud_because_the_local_model_is_down()
    {
        var h = Build();
        for (var i = 0; i < 3; i++)
        {
            h.Ollama.Fails(AiErrorCategory.Transient).Fails(AiErrorCategory.Transient);
            await h.Ask(data: DataClass.UserContentPrivate);
        }

        var result = await h.Ask(data: DataClass.UserContentPrivate);

        result.Failure!.Category.Should().Be(AiErrorCategory.NoProviderAvailable, "the local model is only down for now, so this is not a policy refusal");
        h.Gemini.Calls.Should().BeEmpty();
        h.OpenRouter.Calls.Should().BeEmpty();
    }

    // ---------- Sharing identical requests ----------

    [Theory]
    [InlineData(DataClass.Public, false, false, 1)]
    [InlineData(DataClass.UserContentPrivate, false, false, 1)]
    [InlineData(DataClass.UserContentPrivate, true, false, 2)]
    [InlineData(DataClass.Public, true, false, 1)]
    [InlineData(DataClass.Public, false, true, 2)]
    public async Task Identical_requests_at_the_same_time_share_one_call_but_never_across_peoples_own_data(DataClass data, bool otherPerson, bool otherPrompt, int calls)
    {
        var h = Build(new() { ["Ai:Providers:Gemini:Enabled"] = "false", ["Ai:Providers:OpenRouter:Enabled"] = "false", ["Ai:Timeouts:ChatSeconds"] = "20" });
        var user = new AiCaller(Guid.CreateVersion7(), "planner");
        using var open = new ManualResetEventSlim();
        for (var i = 0; i < 2; i++)
        {
            h.Ollama.Then(_ =>
            {
                open.Wait(TimeSpan.FromSeconds(15));
                return "answer";
            });
        }

        var first = h.Ask("same", data, user);
        await WaitFor(() => h.Ollama.Calls.Count == 1);
        var second = h.Ask(otherPrompt ? "different" : "same", data, otherPerson ? new AiCaller(Guid.CreateVersion7(), "planner") : user);
        if (calls == 2) await WaitFor(() => h.Ollama.Calls.Count == 2);
        open.Set();

        (await first).Value.Should().Be("answer");
        (await second).Value.Should().Be("answer");
        h.Ollama.Calls.Should().HaveCount(calls);
        await h.Ask("same", data, user);
        h.Ollama.Calls.Should().HaveCount(calls + 1, "finished answers are not kept");
    }

    [Fact]
    public async Task Guests_private_requests_are_never_shared()
    {
        var h = Build(new() { ["Ai:Timeouts:ChatSeconds"] = "20" });
        using var open = new ManualResetEventSlim();
        for (var i = 0; i < 2; i++) h.Ollama.Then(_ => open.Wait(TimeSpan.FromSeconds(15)) ? "answer" : "late");

        var tasks = Enumerable.Range(0, 2).Select(_ => Task.Run(() => h.Ask("same", DataClass.UserContentPrivate), Ct)).ToArray();
        await WaitFor(() => h.Ollama.Calls.Count == 2);
        open.Set();
        await Task.WhenAll(tasks);
    }

    [Fact]
    public async Task One_caller_leaving_does_not_disturb_another_and_the_work_stops_when_all_have_left()
    {
        var shared = new InFlightRequests();
        var stopped = new TaskCompletionSource();
        var release = new TaskCompletionSource<string>();
        var runs = 0;
        async Task<string> Work(CancellationToken ct)
        {
            Interlocked.Increment(ref runs);
            try
            {
                return await release.Task.WaitAsync(ct);
            }
            catch (OperationCanceledException)
            {
                stopped.TrySetResult();
                throw;
            }
        }
        using var leaves = new CancellationTokenSource();

        var leaver = shared.RunAsync("k", Work, leaves.Token);
        var stayer = shared.RunAsync("k", Work, Ct);
        await leaves.CancelAsync();
        var act = () => leaver;
        await act.Should().ThrowAsync<OperationCanceledException>();
        stopped.Task.IsCompleted.Should().BeFalse();
        release.SetResult("done");
        (await stayer).Should().Be("done");
        runs.Should().Be(1);

        release = new TaskCompletionSource<string>();
        using var bothLeave = new CancellationTokenSource();
        Task<string>[] pair = [shared.RunAsync("k", Work, bothLeave.Token), shared.RunAsync("k", Work, bothLeave.Token)];
        await WaitFor(() => Volatile.Read(ref runs) == 2);
        await bothLeave.CancelAsync();
        await stopped.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);
        foreach (var task in pair) await ((Func<Task>)(() => task)).Should().ThrowAsync<OperationCanceledException>();
    }

    private static async Task WaitFor(Func<bool> condition)
    {
        for (var i = 0; i < 1_000 && !condition(); i++) await Task.Delay(10, Ct);
        condition().Should().BeTrue();
    }
}
