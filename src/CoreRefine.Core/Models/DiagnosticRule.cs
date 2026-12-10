namespace CoreRefine.Core.Models;

public sealed record RuleCatalog
{
    public required string SchemaVersion { get; init; }
    public required string CatalogVersion { get; init; }
    public required string GeneratedBy { get; init; }
    public string? CatalogSha256 { get; init; }
    public required IReadOnlyList<DiagnosticRule> Rules { get; init; }
}

public sealed record DiagnosticRule
{
    public required string Id { get; init; }
    public string Version { get; init; } = "1.0.0";
    public required string Title { get; init; }
    public required RuleCategory Category { get; init; }
    public required string Description { get; init; }
    public required string DetectionCriteria { get; init; }
    public required IReadOnlyList<string> SourceReferences { get; init; }
    public required WindowsCompatibility WindowsCompatibility { get; init; }
    public required RiskLevel RiskLevel { get; init; }
    public required bool RequiresAdmin { get; init; }
    public required AllowlistedExecutionMethod ExecutionMethod { get; init; }
    public required bool ExecutionEnabled { get; init; }
    public IReadOnlyList<int> LiveValidatedBuilds { get; init; } = [];
    public required ValidationStatus ValidationStatus { get; init; }
    public required bool Reversible { get; init; }
    public required string PotentialSideEffects { get; init; }
    public required string RecoveryProcedure { get; init; }
    public required string VerificationMethod { get; init; }
    public IReadOnlyList<string> Prerequisites { get; init; } = [];
    public RuleTargetSpec? TargetSpec { get; init; }

    public bool IsServicingAction => ExecutionMethod is AllowlistedExecutionMethod.RunDismRestoreHealth
        or AllowlistedExecutionMethod.RunSfcScanNow or AllowlistedExecutionMethod.ResetWindowsUpdateCache;
}

public sealed record WindowsCompatibility
{
    public int MinBuild { get; init; }
    public int? MaxBuild { get; init; }
    public IReadOnlyList<string> SupportedEditions { get; init; } = [];
}

public sealed record RuleTargetSpec
{
    public string? PathTemplate { get; init; }
    public IReadOnlyList<string>? PathTemplates { get; init; }
    public int? MinAgeHours { get; init; }
    public bool SkipReparsePoints { get; init; } = true;
    public FileClassification? DefaultClassification { get; init; }
    public string? AssociatedApp { get; init; }
    public IReadOnlyList<string>? ProcessLockNames { get; init; }
    public IReadOnlyList<string> AllowedFileExtensions { get; init; } = [];

    public bool MatchesFileName(string path) => AllowedFileExtensions.Count == 0 ||
        AllowedFileExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

    public string? RegistryHive { get; init; }
    public string? RegistrySubKey { get; init; }
    public string? RegistryValueName { get; init; }
    public string? RegistryValueKind { get; init; }
    public int? DesiredDword { get; init; }
    public string? DesiredString { get; init; }
    public IReadOnlyList<RegistryTargetEntry>? RegistryTargets { get; init; }

    public IReadOnlyList<string>? Services { get; init; }
    public string? Executable { get; init; }
    public IReadOnlyList<string>? Arguments { get; init; }
}

public sealed record RegistryTargetEntry
{
    public required string Hive { get; init; }
    public required string SubKey { get; init; }
    public required string ValueName { get; init; }
    public string ValueKind { get; init; } = "DWord";
    public int? DesiredDword { get; init; }
    public string? DesiredString { get; init; }
    public string? ExpectedCurrentValue { get; init; }
}
