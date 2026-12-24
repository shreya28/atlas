namespace Atlas.Modules.Identity.Security;

internal static class PasswordHashing
{
    /// <summary>OWASP's advice for PBKDF2 with SHA-512. Older hashes are renewed when their owner signs in.</summary>
    public const int Rounds = 210_000;
}
