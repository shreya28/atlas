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
    // Frequently breached passwords of 10+ characters (the shorter ones already fail the length rule).
    private static readonly FrozenSet<string> Common = FrozenSet.Create(StringComparer.OrdinalIgnoreCase,
        "1234567890", "12345678910", "0123456789", "0987654321", "1111111111", "1234512345", "1q2w3e4r5t",
        "1qaz2wsx3edc", "password123", "password1234", "passw0rd123", "qwertyuiop", "qwerty12345", "qwerty123456",
        "iloveyou123", "abcdefghij", "abc1234567", "letmein123", "welcome123", "football123", "baseball123",
        "princess123", "sunshine123", "starwars123", "superman123", "trustno1234", "changeme123", "administrator",
        "asdfghjkl1", "zxcvbnm123", "1q2w3e4r5t6y", "q1w2e3r4t5", "monkey12345", "dragon12345", "michael123",
        "password!", "password1!", "Password123!", "atlasatlas", "travel1234", "travel12345", "wanderlust",
        "wanderlust1", "passport123", "holiday123", "vacation123");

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

    private static IdentityResult Fail(string message) =>
        IdentityResult.Failed(new IdentityError { Code = "PasswordTooCommon", Description = message });
}
