namespace CoreRefine.Core.Models;

public sealed record ScanRequest
{
    public ScanMode Mode { get; init; } = ScanMode.Quick;
    public IReadOnlyList<string> CustomPaths { get; init; } = [];
    public IReadOnlyList<string> ExcludedPaths { get; init; } = [];
    public IReadOnlySet<RuleCategory>? IncludedCategories { get; init; }
    public bool IncludeDuplicateAnalysis { get; init; }
    public long LargeFileThresholdBytes { get; init; } = 100L * 1024 * 1024;
    public int MaxConcurrency { get; init; } = 4;
}

public sealed record ScanProgressUpdate
{
    public required string Stage { get; init; }
    public required string CurrentLocation { get; init; }
    public int PercentComplete { get; init; }
    public int FilesInspected { get; init; }
    public long EstimatedReclaimableBytes { get; init; }
    public int AppsDetected { get; init; }
    public TimeSpan Elapsed { get; init; }
}

public sealed record ClassifiedFileItem
{
    public required string RuleId { get; init; }
    public required string FullPath { get; init; }
    public required long SizeBytes { get; init; }
    public required DateTimeOffset LastModifiedUtc { get; init; }
    public required FileClassification Classification { get; init; }
    public required string DetectionReason { get; init; }
    public required string AssociatedApp { get; init; }
    public required string Consequence { get; init; }
    public required bool Recoverable { get; init; }
    public required bool IsSelectedByDefault { get; init; }
    public bool IsLockedByRunningProcess { get; init; }
    public bool IsHardLinked { get; init; }
    public bool IsCloudPlaceholder { get; init; }
}

public sealed record InstalledApplicationInfo
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string Publisher { get; init; }
    public required string Version { get; init; }
    public required AppKind Kind { get; init; }
    public AppInstallScope InstallScope { get; init; } = AppInstallScope.Unknown;
    public AppReviewCategory ReviewCategory { get; init; }
    public string ScopeLabel => InstallScope switch
    {
        AppInstallScope.CurrentUser => "Current user",
        AppInstallScope.AllUsers => "All users (machine)",
        AppInstallScope.ProvisionedAllUsers => "Provisioned (all users)",
        _ => "Scope unknown"
    };
    public string ScopeDetail => InstallScope switch
    {
        AppInstallScope.CurrentUser => "Installed or registered for the current Windows user account.",
        AppInstallScope.AllUsers => "Installed machine-wide for all users on this PC.",
        AppInstallScope.ProvisionedAllUsers => "Provisioned in the Windows image for all users and new accounts; removing it for one user does not unprovision it.",
        _ => "Install scope could not be confirmed from available inventory metadata."
    };
    public string DependencyBadge => ReviewCategory switch
    {
        AppReviewCategory.ProtectedComponent => "Protected component",
        AppReviewCategory.OptionalApp => "Known optional (dependencies unverified)",
        _ => "Dependencies unknown"
    };
    public string DependencyDetail => ReviewCategory switch
    {
        AppReviewCategory.ProtectedComponent => "Marked as a protected Windows or runtime component. Other apps or system features may depend on it.",
        AppReviewCategory.OptionalApp => "Matches a known optional Store app, but reverse dependencies and reinstall paths are not verified automatically.",
        _ => "Reverse dependencies, framework links, and reinstall paths cannot be determined from inventory alone."
    };
    public string RemovalPolicySummary => ReviewCategory == AppReviewCategory.ProtectedComponent
        ? "Removal is blocked for protected components."
        : "In-app removal is gated (read-only) until authoritative dependency and reinstall metadata are verified. Use Windows Settings to review or uninstall.";
    public string ReviewStatus => ReviewCategory switch
    {
        AppReviewCategory.ProtectedComponent => "Keep. Windows or other apps may rely on this component.",
        AppReviewCategory.OptionalApp when IsRunning => "Optional app. It appears to be running.",
        AppReviewCategory.OptionalApp => "Optional app. Review available choices in Windows Settings.",
        _ when IsRunning => "Appears to be running. Dependencies are unknown.",
        _ => "Dependencies are unknown. Review before making changes."
    };
    public string? InstallLocation { get; init; }
    public DateOnly? InstallerReportedDate { get; init; }
    public long? InstallerEstimatedBytes { get; init; }
    public string? PackageFamilyName { get; init; }
    public string? UninstallString { get; init; }
    public IReadOnlyList<string> AssociatedCachePaths { get; init; } = [];
    public bool IsRunning { get; init; }
}

public sealed record StartupEntryInfo
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string Publisher { get; init; }
    public required string Command { get; init; }
    public string? ExecutablePath { get; init; }
    public required string SourceLocation { get; init; }
    public required string Scope { get; init; }
    public required bool IsEnabled { get; init; }
    public string ImpactNote { get; init; } = "Unknown";
}

public sealed record DuplicateGroup
{
    public required long FileSizeBytes { get; init; }
    public required string Sha256Hash { get; init; }
    public required IReadOnlyList<DuplicateFileEntry> Files { get; init; }
    public long PotentialSavingsBytes => Files.Count > 1 ? FileSizeBytes * (Files.Count - 1) : 0;
}

public sealed record DuplicateFileEntry
{
    public required string FullPath { get; init; }
    public required DateTimeOffset LastModifiedUtc { get; init; }
    public int CandidateIndex { get; init; }
    public bool IsSelectedForRemoval { get; init; }
}

public sealed record BrokenShortcutInfo
{
    public required string ShortcutPath { get; init; }
    public required string TargetPath { get; init; }
    public required string Scope { get; init; }
}

public sealed record OptionalFeatureInfo
{
    public required string Name { get; init; }
    public required string Caption { get; init; }
    public required string State { get; init; }
}

public sealed record ApplicationLeftoverCandidate
{
    public required string FolderPath { get; init; }
    public required string FolderName { get; init; }
    public required string RootCategory { get; init; }
    public required long EstimatedBytes { get; init; }
    public required int FileCount { get; init; }
    public required DateTimeOffset LastModifiedUtc { get; init; }
    public required string ReviewNote { get; init; }
}

public sealed record AppStorageEntry
{
    public string? ApplicationId { get; init; }
    public required string ApplicationName { get; init; }
    public required string Kind { get; init; }
    public required long InstallBytes { get; init; }
    public required long CacheBytes { get; init; }
    public long TotalBytes => InstallBytes + CacheBytes;
}

public sealed record DirectorySizeEntry
{
    public required string FullPath { get; init; }
    public required long TotalBytes { get; init; }
    public required int FileCount { get; init; }
    public double PercentOfTotal { get; init; }
    public IReadOnlyList<DirectorySizeEntry> Children { get; init; } = [];
}

public sealed record FileTypeDistributionEntry
{
    public required string ExtensionGroup { get; init; }
    public required int FileCount { get; init; }
    public required long TotalBytes { get; init; }
}

public sealed record LargeFileEntry
{
    public required string FullPath { get; init; }
    public required long SizeBytes { get; init; }
    public required DateTimeOffset LastModifiedUtc { get; init; }
    public string AssociatedApp { get; init; } = "User / Unclassified";
}

public sealed record StorageAnalysisResult
{
    public required DateTimeOffset AnalyzedAtUtc { get; init; }
    public required TimeSpan Elapsed { get; init; }
    public required IReadOnlyList<DriveSummary> Drives { get; init; }
    public required IReadOnlyList<DirectorySizeEntry> TopDirectories { get; init; }
    public required IReadOnlyList<LargeFileEntry> LargestFiles { get; init; }
    public required IReadOnlyList<FileTypeDistributionEntry> FileTypeDistribution { get; init; }
    public required IReadOnlyList<DuplicateGroup> DuplicateGroups { get; init; }
    public IReadOnlyList<AppStorageEntry> ApplicationStorage { get; init; } = [];
    public long TotalRecommendedRecoverableBytes { get; init; }
    public long TotalOptionalRecoverableBytes { get; init; }
}

public sealed record AdvancedScanResult
{
    public required Guid ScanId { get; init; }
    public required ScanMode Mode { get; init; }
    public required DateTimeOffset StartedAtUtc { get; init; }
    public required DateTimeOffset CompletedAtUtc { get; init; }
    public required TimeSpan Duration { get; init; }
    public required bool WasCancelled { get; init; }
    public required IReadOnlyList<FileScanSummary> FolderSummaries { get; init; }
    public required IReadOnlyList<ClassifiedFileItem> ClassifiedFiles { get; init; }
    public required IReadOnlyList<InstalledApplicationInfo> Applications { get; init; }
    public required IReadOnlyList<StartupEntryInfo> StartupEntries { get; init; }
    public IReadOnlyList<BrokenShortcutInfo> BrokenShortcuts { get; init; } = [];
    public IReadOnlyList<OptionalFeatureInfo> OptionalFeatures { get; init; } = [];
    public IReadOnlyList<ApplicationLeftoverCandidate> PotentialLeftovers { get; init; } = [];
    public StorageAnalysisResult? StorageAnalysis { get; init; }
}

public enum QuarantineTransferState
{
    Complete,
    QuarantinePending,
    RestorePending
}

public sealed record QuarantineManifestEntry
{
    public required Guid Id { get; init; }
    public required Guid OperationId { get; init; }
    public required string RuleId { get; init; }
    public required string OriginalPath { get; init; }
    public required string QuarantinePath { get; init; }
    public required string VolumeRoot { get; init; }
    public required long SizeBytes { get; init; }
    public required DateTimeOffset QuarantinedAtUtc { get; init; }
    public required bool SameVolumeAsOriginal { get; init; }
    public bool Restored { get; init; }
    public DateTimeOffset? RestoredAtUtc { get; init; }
    public QuarantineTransferState TransferState { get; init; }
    public bool CanRestore => !Restored && TransferState == QuarantineTransferState.Complete;
    public string RecoveryStatus => TransferState switch
    {
        QuarantineTransferState.Complete => Restored ? "Restored" : "Quarantined",
        QuarantineTransferState.QuarantinePending => "Quarantine pending • review both paths",
        QuarantineTransferState.RestorePending => "Restore pending • review both paths",
        _ => "Unknown transfer state • review both paths"
    };
}

public sealed record QuarantineReconciliationOutcome(
    bool Resolved,
    bool HasCollision,
    string Summary);

public sealed record ScanHistoryRecord
{
    public required Guid Id { get; init; }
    public required DateTimeOffset TimestampUtc { get; init; }
    public required ScanMode Mode { get; init; }
    public required TimeSpan Duration { get; init; }
    public required int FilesInspected { get; init; }
    public required long EstimatedRecoverableBytes { get; init; }
    public required int AppsDetected { get; init; }
}
