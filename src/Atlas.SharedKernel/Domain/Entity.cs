namespace Atlas.SharedKernel.Domain;

/// <summary>Base for entities with an identity. Ids are UUID v7 (time-ordered) unless a natural key is used.</summary>
public abstract class Entity<TId>
    where TId : notnull
{
    protected Entity(TId id) => Id = id;

    public TId Id { get; protected init; }
}

/// <summary>Tracks creation and modification time; set by the persistence layer, always UTC.</summary>
public interface IAuditable
{
    DateTimeOffset CreatedAt { get; set; }

    DateTimeOffset UpdatedAt { get; set; }
}

public static class Ids
{
    public static Guid New() => Guid.CreateVersion7();
}
