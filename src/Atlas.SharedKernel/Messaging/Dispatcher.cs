using Atlas.SharedKernel.Results;
using Microsoft.Extensions.DependencyInjection;

namespace Atlas.SharedKernel.Messaging;

/// <summary>A use-case request (command or query) producing <typeparamref name="TResponse"/>. See ADR-0004.</summary>
#pragma warning disable CA1040 // marker interface carries the response type
public interface IRequest<TResponse>;
#pragma warning restore CA1040

public interface IRequestHandler<in TRequest, TResponse>
    where TRequest : IRequest<TResponse>
{
    Task<Result<TResponse>> Handle(TRequest request, CancellationToken cancellationToken);
}

public delegate Task<Result<TResponse>> RequestContinuation<TResponse>();

/// <summary>Cross-cutting step around every handler (logging, validation, authorization, transactions).</summary>
public interface IPipelineBehavior<in TRequest, TResponse>
    where TRequest : IRequest<TResponse>
{
    Task<Result<TResponse>> Handle(TRequest request, RequestContinuation<TResponse> next, CancellationToken cancellationToken);
}

public interface ISender
{
    Task<Result<TResponse>> Send<TResponse>(IRequest<TResponse> request, CancellationToken cancellationToken = default);
}

internal sealed class Sender(IServiceProvider services) : ISender
{
    public Task<Result<TResponse>> Send<TResponse>(IRequest<TResponse> request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var invokerType = typeof(Invoker<,>).MakeGenericType(request.GetType(), typeof(TResponse));
        var invoker = (IInvoker<TResponse>)Activator.CreateInstance(invokerType)!;
        return invoker.Invoke(request, services, cancellationToken);
    }

    private interface IInvoker<TResponse>
    {
        Task<Result<TResponse>> Invoke(IRequest<TResponse> request, IServiceProvider services, CancellationToken ct);
    }

    private sealed class Invoker<TRequest, TResponse> : IInvoker<TResponse>
        where TRequest : IRequest<TResponse>
    {
        public Task<Result<TResponse>> Invoke(IRequest<TResponse> request, IServiceProvider services, CancellationToken ct)
        {
            var typed = (TRequest)request;
            var handler = services.GetRequiredService<IRequestHandler<TRequest, TResponse>>();
            RequestContinuation<TResponse> next = () => handler.Handle(typed, ct);

            // Registration order = outermost first, so wrap in reverse.
            foreach (var behavior in services.GetServices<IPipelineBehavior<TRequest, TResponse>>().Reverse())
            {
                var inner = next;
                next = () => behavior.Handle(typed, inner, ct);
            }

            return next();
        }
    }
}
