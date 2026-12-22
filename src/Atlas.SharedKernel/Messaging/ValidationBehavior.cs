using System.Text.Json;
using Atlas.SharedKernel.Results;
using FluentValidation;

namespace Atlas.SharedKernel.Messaging;

/// <summary>Runs every FluentValidation validator for the request; returns a validation Error instead of calling the handler.</summary>
public sealed class ValidationBehavior<TRequest, TResponse>(IEnumerable<IValidator<TRequest>> validators) : IPipelineBehavior<TRequest, TResponse>
    where TRequest : IRequest<TResponse>
{
    public async Task<Result<TResponse>> Handle(TRequest request, RequestContinuation<TResponse> next, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(next);
        var failures = new List<FluentValidation.Results.ValidationFailure>();
        foreach (var validator in validators)
        {
            var result = await validator.ValidateAsync(request, cancellationToken).ConfigureAwait(false);
            failures.AddRange(result.Errors);
        }

        if (failures.Count == 0)
        {
            return await next().ConfigureAwait(false);
        }

        var details = failures
            .GroupBy(f => FieldName(f.PropertyName)) // keys match the JSON field names
            .ToDictionary(g => g.Key, g => g.Select(f => f.ErrorMessage).Distinct().ToArray());
        return Error.Validation(details);
    }

    /// <summary>Commands that carry the request body as <c>Body</c> report <c>Body.Title</c> as <c>title</c>, as the client sent it.</summary>
    private static string FieldName(string propertyName) =>
        JsonNamingPolicy.CamelCase.ConvertName(propertyName.StartsWith("Body.", StringComparison.Ordinal) ? propertyName[5..] : propertyName);
}
