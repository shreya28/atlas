namespace Atlas.SharedKernel.Contracts;

/// <summary>Display names of people who share something, such as a trip (implemented by Identity). Never emails or photos.</summary>
public interface IPeople
{
    /// <summary>Names by user id. Accounts that no longer exist are left out.</summary>
    Task<IReadOnlyDictionary<Guid, string>> NamesAsync(IReadOnlyCollection<Guid> userIds, CancellationToken cancellationToken);
}
