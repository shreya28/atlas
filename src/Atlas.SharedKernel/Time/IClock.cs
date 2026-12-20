namespace Atlas.SharedKernel.Time;

/// <summary>Single source of "now". Always UTC. Never call DateTime.Now in application code.</summary>
public interface IClock
{
    DateTimeOffset UtcNow { get; }
}

public sealed class SystemClock(TimeProvider timeProvider) : IClock
{
    public DateTimeOffset UtcNow => timeProvider.GetUtcNow();
}
