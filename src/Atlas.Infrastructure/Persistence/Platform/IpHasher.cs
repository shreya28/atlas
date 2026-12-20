using System.Net;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

namespace Atlas.Infrastructure.Persistence.Platform;

/// <summary>
/// Keyed hash of a client IP so audit entries can be correlated (same address, same hash)
/// without storing the address itself. The key lives outside the database (Audit:IpHashKey).
/// </summary>
internal sealed class IpHasher(IConfiguration configuration, IHostEnvironment environment)
{
    private readonly byte[] _key = Encoding.UTF8.GetBytes(configuration["Audit:IpHashKey"]
        ?? (environment.IsDevelopment() || environment.IsEnvironment("Testing")
            ? "atlas-local-development-only"
            : throw new InvalidOperationException("Audit:IpHashKey must be set outside Development (store it in Key Vault or user-secrets).")));

    public string? Hash(IPAddress? address) =>
        address is null ? null : Convert.ToHexStringLower(HMACSHA256.HashData(_key, address.GetAddressBytes()));
}
