using Atlas.SharedKernel.Domain;

namespace Atlas.Modules.Trips.Domain;

/// <summary>What the owner says about the trip. Whether it is upcoming, under way or over comes from its dates (<see cref="TripPhase"/>).</summary>
public enum TripStatus
{
    Planning,
    Booked,
    Cancelled,
}

/// <summary>Where a trip sits in time, worked out from its dates in the trip's own time zone.</summary>
public enum TripPhase
{
    Upcoming,
    Ongoing,
    Past,
}

public enum TripRole
{
    Owner,
    Editor,
    Viewer,
}

/// <summary>A trip and everything planned for it. Every child row belongs to exactly one trip and is deleted with it.</summary>
public sealed class Trip : Entity<Guid>, IAuditable
{
    public const int MaxDays = 90;
    public const int MaxPerUser = 200;
    public const int MaxTitle = 120;
    public const int MaxNotes = 4000;

    public Trip(Guid id)
        : base(id)
    {
    }

    public Guid OwnerId { get; set; }

    public required string Title { get; set; }

    public DateOnly StartDate { get; set; }

    public DateOnly EndDate { get; set; }

    /// <summary>IANA time zone the dates are read in, such as <c>Asia/Kolkata</c>.</summary>
    public required string TimeZone { get; set; }

    /// <summary>ISO 4217 code used for cost estimates.</summary>
    public required string Currency { get; set; }

    public TripStatus Status { get; set; } = TripStatus.Planning;

    public string? Notes { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    /// <summary>Postgres <c>xmin</c>: detects two edits of the same trip racing each other.</summary>
    public uint Version { get; set; }

    public List<TripMember> Members { get; } = [];

    public List<TripStop> Stops { get; } = [];

    public List<ItineraryDay> Days { get; } = [];

    public List<Stay> Stays { get; } = [];

    public List<TransportLeg> Transport { get; } = [];

    public List<TripDocument> Documents { get; } = [];

    public List<PackingItem> Packing { get; } = [];

    public List<Reminder> Reminders { get; } = [];

    public int DayCount => EndDate.DayNumber - StartDate.DayNumber + 1;

    public TripPhase PhaseOn(DateOnly today) =>
        today < StartDate ? TripPhase.Upcoming : today > EndDate ? TripPhase.Past : TripPhase.Ongoing;
}

/// <summary>Who may open a trip: its one owner, and the editors and viewers who accepted an invitation.</summary>
public sealed class TripMember
{
    public Guid TripId { get; set; }

    public Guid UserId { get; set; }

    public TripRole Role { get; set; }

    public DateTimeOffset JoinedAt { get; set; }
}

/// <summary>A place on the route: a catalogue place (by slug, with its name and position copied) or a place typed by hand.</summary>
public sealed class TripStop : Entity<Guid>
{
    public const int MaxPerTrip = 30;

    public TripStop(Guid id)
        : base(id)
    {
    }

    public Guid TripId { get; set; }

    public string? DestinationSlug { get; set; }

    public required string Name { get; set; }

    public string? Country { get; set; }

    public double? Latitude { get; set; }

    public double? Longitude { get; set; }

    public DateOnly? ArriveOn { get; set; }

    public DateOnly? DepartOn { get; set; }

    public int Position { get; set; }
}

/// <summary>One calendar day of the trip. Days are created and removed with the trip's dates; people only add a title and notes.</summary>
public sealed class ItineraryDay : Entity<Guid>
{
    public const int MaxTitle = 120;

    public ItineraryDay(Guid id)
        : base(id)
    {
    }

    public Guid TripId { get; set; }

    public DateOnly Date { get; set; }

    public string? Title { get; set; }

    public string? Notes { get; set; }

    public List<Activity> Activities { get; } = [];

    /// <summary>Postgres <c>xmin</c>: detects two people changing this at once.</summary>
    public uint Version { get; set; }
}

public static class ActivityKinds
{
    public const string Sight = "sight";
    public const string Food = "food";
    public const string Experience = "experience";
    public const string Travel = "travel";
    public const string Rest = "rest";
    public const string Other = "other";

    public static readonly IReadOnlyList<string> All = [Sight, Food, Experience, Travel, Rest, Other];
}

/// <summary>Something planned on a day. Times are local wall-clock times at the place.</summary>
public sealed class Activity : Entity<Guid>
{
    public const int MaxPerDay = 40;
    public const int MaxTitle = 120;

    public Activity(Guid id)
        : base(id)
    {
    }

    public Guid TripId { get; set; }

    public Guid DayId { get; set; }

    public ItineraryDay Day { get; set; } = null!;

    public required string Title { get; set; }

    public required string Kind { get; set; }

    public TimeOnly? StartTime { get; set; }

    public TimeOnly? EndTime { get; set; }

    public string? Place { get; set; }

    public decimal? EstimatedCost { get; set; }

    public string? BookingReference { get; set; }

    public string? Notes { get; set; }

    public int Position { get; set; }

    public uint Version { get; set; }
}

/// <summary>Where the traveller sleeps. Booking reference only: never payment details.</summary>
public sealed class Stay : Entity<Guid>
{
    public const int MaxPerTrip = 60;

    public Stay(Guid id)
        : base(id)
    {
    }

    public Guid TripId { get; set; }

    public required string Name { get; set; }

    public string? Address { get; set; }

    public DateOnly CheckIn { get; set; }

    public DateOnly CheckOut { get; set; }

    public string? BookingReference { get; set; }

    public string? Notes { get; set; }

    /// <summary>Postgres <c>xmin</c>: detects two people changing this at once.</summary>
    public uint Version { get; set; }
}

public static class TransportModes
{
    public static readonly IReadOnlyList<string> All = ["flight", "train", "bus", "car", "ferry", "other"];
}

/// <summary>A journey between two places. Times are local at each end, so arrival may read earlier than departure across time zones.</summary>
public sealed class TransportLeg : Entity<Guid>
{
    public const int MaxPerTrip = 60;

    public TransportLeg(Guid id)
        : base(id)
    {
    }

    public Guid TripId { get; set; }

    public required string Mode { get; set; }

    public required string FromPlace { get; set; }

    public required string ToPlace { get; set; }

    public DateTime DepartLocal { get; set; }

    public DateTime? ArriveLocal { get; set; }

    public string? Carrier { get; set; }

    public string? BookingReference { get; set; }

    public string? Notes { get; set; }

    /// <summary>Postgres <c>xmin</c>: detects two people changing this at once.</summary>
    public uint Version { get; set; }
}

public static class DocumentKinds
{
    public static readonly IReadOnlyList<string> All = ["ticket", "booking", "insurance", "visa", "identity", "other"];
}

/// <summary>
/// A private file kept with a trip (tickets, bookings). Only the person who added it can open it, unless they share it
/// with the trip. The bytes live in a private blob container.
/// </summary>
public sealed class TripDocument : Entity<Guid>
{
    public const int MaxPerTrip = 50;
    public const long MaxBytes = 10 * 1024 * 1024;
    public const long QuotaBytesPerUser = 200L * 1024 * 1024;

    public TripDocument(Guid id)
        : base(id)
    {
    }

    public Guid TripId { get; set; }

    public Guid UploadedBy { get; set; }

    public bool IsShared { get; set; }

    public required string BlobName { get; set; }

    public required string FileName { get; set; }

    public required string ContentType { get; set; }

    public long SizeBytes { get; set; }

    public required string Kind { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}

public sealed class PackingItem : Entity<Guid>
{
    public const int MaxPerTrip = 300;

    public PackingItem(Guid id)
        : base(id)
    {
    }

    public Guid TripId { get; set; }

    public required string Text { get; set; }

    public required string Category { get; set; }

    public bool IsPacked { get; set; }

    public int Position { get; set; }
}

/// <summary>An email the traveller asked to be sent to themself at a set time.</summary>
public sealed class Reminder : Entity<Guid>
{
    public const int MaxPerTrip = 50;

    public Reminder(Guid id)
        : base(id)
    {
    }

    public Guid TripId { get; set; }

    public Guid UserId { get; set; }

    public DateTimeOffset RemindAt { get; set; }

    public required string Text { get; set; }

    public DateTimeOffset? SentAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
