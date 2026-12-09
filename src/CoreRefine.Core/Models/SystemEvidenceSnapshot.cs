namespace CoreRefine.Core.Models;

public sealed record SystemEvidenceSnapshot
{
    public required DateTimeOffset CapturedAtUtc { get; init; }
    public required OsEnvironmentInfo Os { get; init; }
    public required HardwareSummary Hardware { get; init; }
    public required IReadOnlyList<DriveSummary> Drives { get; init; }
    public required IReadOnlyList<ServiceDiagnostic> Services { get; init; }
    public required IReadOnlyList<FileScanSummary> FileScans { get; init; }
    public required IReadOnlyList<RegistryProbeResult> RegistryProbes { get; init; }
}

public sealed record OsEnvironmentInfo
{
    public required string Edition { get; init; }
    public required int BuildNumber { get; init; }
    public required string VersionString { get; init; }
    public required string Architecture { get; init; }
    public required bool IsElevated { get; init; }
    public required bool IsDomainJoined { get; init; }
    public required bool IsMdmEnrolled { get; init; }
    public required bool HasWindowsUpdatePolicyOverride { get; init; }
    public bool IsManagedDevice => IsDomainJoined || IsMdmEnrolled;
}

public sealed record HardwareSummary
{
    public required string MachineName { get; init; }
    public required string CpuName { get; init; }
    public required int LogicalProcessors { get; init; }
    public required long TotalMemoryBytes { get; init; }
    public required long AvailableMemoryBytes { get; init; }
    public required TimeSpan SystemUptime { get; init; }
}

public sealed record DriveSummary
{
    public required string RootPath { get; init; }
    public required string VolumeLabel { get; init; }
    public required string FileSystem { get; init; }
    public required long TotalBytes { get; init; }
    public required long FreeBytes { get; init; }
}

public sealed record ServiceDiagnostic
{
    public required string ServiceName { get; init; }
    public required string DisplayName { get; init; }
    public required string Status { get; init; }
    public required string StartMode { get; init; }
    public required bool Exists { get; init; }
    public bool IsProtectedSecurityOrMedicService { get; init; }
}

public sealed record FileScanSummary
{
    public required string RuleId { get; init; }
    public required string Label { get; init; }
    public required string ResolvedPath { get; init; }
    public required bool DirectoryExists { get; init; }
    public required bool AccessDenied { get; init; }
    public required int TotalFilesInspected { get; init; }
    public required int EligibleFilesCount { get; init; }
    public required long EligibleBytes { get; init; }
    public long RecommendedBytes { get; init; }
    public long OptionalBytes { get; init; }
    public FileClassification DefaultClassification { get; init; } = FileClassification.OptionalCleanup;
    public required int RecentFilesSkippedCount { get; init; }
    public required int ReparsePointsSkippedCount { get; init; }
    public string? Notes { get; init; }
}

public sealed record RegistryProbeResult
{
    public required string RuleId { get; init; }
    public required string Hive { get; init; }
    public required string SubKey { get; init; }
    public required string ValueName { get; init; }
    public required bool Exists { get; init; }
    public string? ValueKind { get; init; }
    public string? CurrentValue { get; init; }
    public string? PolicyManagedNote { get; init; }
}
