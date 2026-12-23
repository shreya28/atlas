namespace Atlas.Modules.Trips.Features;

// ---- Requests ----

public sealed record CreateTripRequest(string Title, DateOnly StartDate, DateOnly EndDate, string? TimeZone, string? Currency, string? Notes, IReadOnlyList<string>? Places);

public sealed record UpdateTripRequest(string Title, DateOnly StartDate, DateOnly EndDate, string TimeZone, string Currency, string Status, string? Notes, uint Version);

public sealed record StopRequest(string? Slug, string? Name, DateOnly? ArriveOn, DateOnly? DepartOn);

public sealed record DayRequest(string? Title, string? Notes, uint? Version = null);

public sealed record ActivityRequest(
    DateOnly Date,
    string Title,
    string Kind,
    TimeOnly? StartTime,
    TimeOnly? EndTime,
    string? Place,
    decimal? EstimatedCost,
    string? BookingReference,
    string? Notes,
    uint? Version);

public sealed record ReorderRequest(IReadOnlyList<Guid> Ids);

public sealed record StayRequest(string Name, string? Address, DateOnly CheckIn, DateOnly CheckOut, string? BookingReference, string? Notes, uint? Version = null);

public sealed record TransportRequest(
    string Mode,
    string FromPlace,
    string ToPlace,
    DateTime DepartLocal,
    DateTime? ArriveLocal,
    string? Carrier,
    string? BookingReference,
    string? Notes,
    uint? Version = null);

public sealed record PackingRequest(string Text, string? Category, bool? IsPacked);

public sealed record ReminderRequest(DateTimeOffset RemindAt, string Text);

// ---- Responses ----

public sealed record TripSummaryResponse(
    Guid Id,
    string Title,
    DateOnly StartDate,
    DateOnly EndDate,
    string Status,
    string Phase,
    int DayCount,
    IReadOnlyList<string> Places,
    int ActivityCount,
    string Role,
    int People);

public sealed record TripStopResponse(Guid Id, string? Slug, string Name, string? Country, double? Latitude, double? Longitude, DateOnly? ArriveOn, DateOnly? DepartOn);

public sealed record ActivityResponse(
    Guid Id,
    string Title,
    string Kind,
    TimeOnly? StartTime,
    TimeOnly? EndTime,
    string? Place,
    decimal? EstimatedCost,
    string? BookingReference,
    string? Notes,
    uint Version);

public sealed record DayResponse(Guid Id, DateOnly Date, int Number, string? Title, string? Notes, uint Version, IReadOnlyList<ActivityResponse> Activities);

public sealed record StayResponse(Guid Id, string Name, string? Address, DateOnly CheckIn, DateOnly CheckOut, int Nights, string? BookingReference, string? Notes, uint Version);

public sealed record TransportResponse(
    Guid Id,
    string Mode,
    string FromPlace,
    string ToPlace,
    DateTime DepartLocal,
    DateTime? ArriveLocal,
    string? Carrier,
    string? BookingReference,
    string? Notes,
    uint Version);

/// <summary>Documents the person can open, and their own reminders.</summary>
public sealed record TripCounts(int Documents, int PackingItems, int Packed, int Reminders);

public sealed record TripDetailResponse(
    Guid Id,
    string Title,
    DateOnly StartDate,
    DateOnly EndDate,
    string TimeZone,
    string Currency,
    string Status,
    string Phase,
    string? Notes,
    uint Version,
    string Role,
    decimal EstimatedTotal,
    IReadOnlyList<TripStopResponse> Stops,
    IReadOnlyList<DayResponse> Days,
    IReadOnlyList<StayResponse> Stays,
    IReadOnlyList<TransportResponse> Transport,
    TripCounts Counts,
    int People);

public sealed record CreatedResponse(Guid Id);

public sealed record DocumentResponse(Guid Id, string FileName, string ContentType, long SizeBytes, string Kind, DateTimeOffset CreatedAt, bool IsShared, bool IsMine, string AddedBy);

public sealed record ShareDocumentRequest(bool IsShared);

public sealed record DocumentListResponse(IReadOnlyList<DocumentResponse> Documents, long UsedBytes, long QuotaBytes);

public sealed record PackingItemResponse(Guid Id, string Text, string Category, bool IsPacked);

public sealed record ReminderResponse(Guid Id, DateTimeOffset RemindAt, string Text, DateTimeOffset? SentAt);
