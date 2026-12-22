namespace Atlas.SharedKernel.Contracts;

/// <summary>How to reach a person: only for messages they asked for, such as their own trip reminders.</summary>
public sealed record UserContact(string Email, string DisplayName);

/// <summary>Read-only contact lookup for other modules (implemented by Identity). Unconfirmed or deleted accounts return null.</summary>
public interface IUserContacts
{
    Task<UserContact?> FindAsync(Guid userId, CancellationToken cancellationToken);
}
