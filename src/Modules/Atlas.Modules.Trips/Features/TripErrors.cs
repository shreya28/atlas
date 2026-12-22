using Atlas.Modules.Trips.Domain;
using Atlas.SharedKernel.Results;

namespace Atlas.Modules.Trips.Features;

internal static class TripErrors
{
    // Someone else's trip answers exactly like a missing one, so trip ids can't be probed.
    public static readonly Error NotFound = Error.NotFound("trips.not_found", "We couldn’t find that trip.");

    public static readonly Error ItemNotFound = Error.NotFound("trips.item_not_found", "That item is no longer on this trip.");

    public static readonly Error UnknownPlace = Error.NotFound("destinations.not_found", "We couldn’t find that place.");

    public static readonly Error Changed = Error.Conflict("trips.changed", "This was changed somewhere else, perhaps in another tab. Reload to see the latest version, then try again.");

    public static readonly Error TooManyTrips = Error.Conflict("trips.limit", $"You can keep up to {Trip.MaxPerUser} trips. Delete an old one to add another.");

    public static readonly Error StopsFull = Error.Conflict("trips.stops_full", $"A trip can have up to {TripStop.MaxPerTrip} places.");

    public static readonly Error DayFull = Error.Conflict("trips.day_full", $"A day can hold up to {Activity.MaxPerDay} activities.");

    public static readonly Error StaysFull = Error.Conflict("trips.stays_full", $"A trip can have up to {Stay.MaxPerTrip} stays.");

    public static readonly Error TransportFull = Error.Conflict("trips.transport_full", $"A trip can have up to {TransportLeg.MaxPerTrip} journeys.");

    public static readonly Error DocumentsFull = Error.Conflict("trips.documents_full", $"A trip can hold up to {TripDocument.MaxPerTrip} documents.");

    public static readonly Error StorageFull = Error.Conflict("trips.storage_full", "Your documents use all 200 MB of your space. Delete some to upload more.");

    public static readonly Error PackingFull = Error.Conflict("trips.packing_full", $"A packing list holds up to {PackingItem.MaxPerTrip} items.");

    public static readonly Error RemindersFull = Error.Conflict("trips.reminders_full", $"A trip can have up to {Reminder.MaxPerTrip} reminders.");

    public static readonly Error ReorderMismatch = Error.Conflict("trips.reorder_mismatch", "The list changed while you were reordering it. Reload and try again.");

    public static Error DaysInUse(IEnumerable<DateOnly> dates) => Error.Conflict(
        "trips.days_in_use",
        $"These days have plans on them: {string.Join(", ", dates.Select(d => d.ToString("d MMM", System.Globalization.CultureInfo.InvariantCulture)))}. Move or delete those plans first, or keep the trip the same length to move everything together.");

    public static Error Invalid(string field, string message) =>
        Error.Validation(new Dictionary<string, string[]> { [field] = [message] });
}
