using System.Collections.Frozen;
using Atlas.Modules.Identity.Domain;
using Microsoft.AspNetCore.Identity;

namespace Atlas.Modules.Identity.Security;

/// <summary>
/// NIST SP 800-63B style checks on top of the length rule: reject passwords that are well known,
/// a single repeated character, or built from the person's own email address. No composition rules.
/// </summary>
internal sealed class CommonPasswordValidator : IPasswordValidator<AtlasUser>
{
    // The 10,000 most used passwords of 10+ characters (shorter ones already fail the length rule), from SecLists'
    // "xato-net-10-million-passwords" list, MIT licence, © Daniel Miessler. Below: more that people often pick, some for a site like this.
    private static readonly FrozenSet<string> Common = Read().Concat(["1111111111", "atlasatlas", "changeme123", "dragon12345", "holiday123", "monkey12345", "passport123",
        "passw0rd123", "password!", "password123!", "sunshine123", "travel1234", "travel12345", "trustno1234",
        "vacation123", "wanderlust1"])
        .ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    public Task<IdentityResult> ValidateAsync(UserManager<AtlasUser> manager, AtlasUser user, string? password)
    {
        if (string.IsNullOrEmpty(password))
        {
            return Task.FromResult(IdentityResult.Success);
        }

        if (Common.Contains(password) || password.Distinct().Count() == 1)
        {
            return Task.FromResult(Fail("This password is too common. Choose something less predictable."));
        }

        var local = user?.Email?.Split('@')[0];
        if (local is { Length: >= 4 } && password.Contains(local, StringComparison.OrdinalIgnoreCase))
        {
            return Task.FromResult(Fail("Don’t use your email address in your password."));
        }

        return Task.FromResult(IdentityResult.Success);
    }

    private static string[] Read()
    {
        using var reader = new StreamReader(typeof(CommonPasswordValidator).Assembly.GetManifestResourceStream("common-passwords.txt")!);
        return reader.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }

    private static IdentityResult Fail(string message) =>
        IdentityResult.Failed(new IdentityError { Code = "PasswordTooCommon", Description = message });
}
