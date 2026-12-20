using Atlas.Infrastructure.Http;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;

namespace Atlas.UnitTests;

public class UnhandledExceptionLoggerTests
{
    private static readonly UnhandledExceptionLogger Handler = new(NullLogger<UnhandledExceptionLogger>.Instance);

    [Fact]
    public async Task Real_failures_are_left_to_the_problem_details_writer_as_500()
    {
        var context = new DefaultHttpContext();
        var handled = await Handler.TryHandleAsync(context, new InvalidOperationException("boom"), TestContext.Current.CancellationToken);
        handled.Should().BeFalse();
    }

    [Fact]
    public async Task A_request_the_client_abandoned_is_recorded_as_499_not_as_a_server_error()
    {
        using var aborted = new CancellationTokenSource();
        await aborted.CancelAsync();
        var context = new DefaultHttpContext { RequestAborted = aborted.Token };

        var handled = await Handler.TryHandleAsync(context, new TaskCanceledException(), TestContext.Current.CancellationToken);

        handled.Should().BeTrue();
        context.Response.StatusCode.Should().Be(499);
    }

    [Fact]
    public async Task A_timeout_while_the_client_is_still_waiting_is_a_real_failure()
    {
        var context = new DefaultHttpContext();
        var handled = await Handler.TryHandleAsync(context, new TaskCanceledException(), TestContext.Current.CancellationToken);
        handled.Should().BeFalse();
    }
}
