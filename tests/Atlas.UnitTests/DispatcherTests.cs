using Atlas.SharedKernel.Messaging;
using Atlas.SharedKernel.Results;
using FluentValidation;
using Microsoft.Extensions.DependencyInjection;

namespace Atlas.UnitTests;

public sealed record Echo(string Text) : IRequest<string>;

public sealed class EchoHandler : IRequestHandler<Echo, string>
{
    private static int _calls;

    public static int Calls => Volatile.Read(ref _calls);

    public Task<Result<string>> Handle(Echo request, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _calls);
        return Task.FromResult<Result<string>>(request.Text.ToUpperInvariant());
    }
}

public sealed class EchoValidator : AbstractValidator<Echo>
{
    public EchoValidator() => RuleFor(x => x.Text).NotEmpty().MaximumLength(10);
}

public class DispatcherTests
{
    private static ISender BuildSender()
    {
        var services = new ServiceCollection().AddAtlasMessaging(typeof(DispatcherTests).Assembly).BuildServiceProvider();
        return services.CreateScope().ServiceProvider.GetRequiredService<ISender>();
    }

    [Fact]
    public async Task Valid_request_reaches_its_handler()
    {
        var result = await BuildSender().Send(new Echo("hello"), TestContext.Current.CancellationToken);
        result.IsSuccess.Should().BeTrue();
        result.Value.Should().Be("HELLO");
    }

    [Fact]
    public async Task Invalid_request_returns_validation_error_without_calling_handler()
    {
        var before = EchoHandler.Calls;
        var result = await BuildSender().Send(new Echo(""), TestContext.Current.CancellationToken);

        result.IsSuccess.Should().BeFalse();
        result.Error!.Kind.Should().Be(ErrorKind.Validation);
        result.Error.Details.Should().ContainKey("text", "error keys match the camelCase JSON field names");
        EchoHandler.Calls.Should().Be(before);
    }
}
