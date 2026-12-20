using System.Collections.Frozen;

namespace Atlas.Modules.Identity.Domain;

/// <summary>Allowed values for profile and preference fields. One source of truth for validators and the API.</summary>
public static class ProfileRules
{
    public const int DisplayNameMax = 60;
    public const int BioMax = 280;
    public const int HomeCityMax = 100;
    public const string HandlePattern = "^[a-z0-9_]{3,30}$";

    /// <summary>The currencies the European Central Bank publishes reference rates for, so every one can be converted in M8.</summary>
    public static readonly FrozenSet<string> Currencies = FrozenSet.Create(StringComparer.Ordinal,
        "AUD", "BGN", "BRL", "CAD", "CHF", "CNY", "CZK", "DKK", "EUR", "GBP", "HKD", "HUF", "IDR", "ILS", "INR", "ISK",
        "JPY", "KRW", "MXN", "MYR", "NOK", "NZD", "PHP", "PLN", "RON", "SEK", "SGD", "THB", "TRY", "USD", "ZAR");

    public static readonly FrozenSet<string> TravelStyles = FrozenSet.Create(StringComparer.Ordinal,
        "beaches", "mountains", "cities", "culture", "food", "nature", "adventure", "wellness", "nightlife", "road-trips");

    /// <summary>Handles that would be confusing or impersonate the service.</summary>
    public static readonly FrozenSet<string> ReservedHandles = FrozenSet.Create(StringComparer.OrdinalIgnoreCase,
        "admin", "administrator", "atlas", "support", "help", "moderator", "staff", "official", "root", "system",
        "settings", "profile", "me", "api", "null", "undefined", "security", "privacy", "terms");
}
