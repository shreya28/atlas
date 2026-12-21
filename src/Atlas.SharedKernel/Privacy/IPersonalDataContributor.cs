namespace Atlas.SharedKernel.Privacy;

/// <summary>
/// A module that stores personal data outside the identity schema registers one of these, so that
/// "download my data" and "delete my account" (DPDP Act 2023) cover every module without the
/// identity module knowing their tables.
/// </summary>
public interface IPersonalDataContributor
{
    /// <summary>Name of this module's section in the export file, for example <c>destinations</c>.</summary>
    string Section { get; }

    /// <summary>Everything this module stores about the person, ready to serialise as JSON.</summary>
    Task<object> ExportAsync(Guid userId, CancellationToken cancellationToken);

    /// <summary>Permanently removes everything this module stores about the person. Must be idempotent.</summary>
    Task EraseAsync(Guid userId, CancellationToken cancellationToken);
}
