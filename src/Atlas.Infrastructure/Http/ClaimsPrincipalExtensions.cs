using System.Security.Claims;

namespace Atlas.Infrastructure.Http;

public static class ClaimsPrincipalExtensions
{
    /// <summary>The signed-in user's id. Only call on endpoints that require authorization.</summary>
    public static Guid GetUserId(this ClaimsPrincipal principal)
    {
        ArgumentNullException.ThrowIfNull(principal);
        var value = principal.FindFirstValue(ClaimTypes.NameIdentifier);
        return Guid.TryParse(value, out var id) ? id : throw new InvalidOperationException("The request is not authenticated.");
    }

    /// <summary>The signed-in user's id, or null for an anonymous visitor.</summary>
    public static Guid? GetUserIdOrNull(this ClaimsPrincipal principal)
    {
        ArgumentNullException.ThrowIfNull(principal);
        return principal.Identity?.IsAuthenticated == true && Guid.TryParse(principal.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : null;
    }
}
