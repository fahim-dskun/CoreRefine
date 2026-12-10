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
    public bool IsFrameworkPackage { get; init; }
    public bool IsResourcePackage { get; init; }
    public bool IsNonRemovable { get; init; }
    public bool IsInboxApp { get; init; }
    public bool HasManifestMetadata { get; init; }
    public IReadOnlyList<string> DeclaredDependencies { get; init; } = [];
    public IReadOnlyList<string> DependentPackages { get; init; } = [];
    public string? ModifyPath { get; init; }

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
    public string PackageAttributesSummary
    {
        get
        {
            var flags = new List<string>();
            if (IsFrameworkPackage) flags.Add("Framework");
            if (IsResourcePackage) flags.Add("Resource");
            if (IsInboxApp) flags.Add("Windows inbox");
            if (IsNonRemovable) flags.Add("Non-removable");
            if (HasManifestMetadata) flags.Add("AppxManifest verified");
            return flags.Count > 0 ? string.Join(" | ", flags) : "Standard inventory entry";
        }
    }
    public string DependencyBadge
    {
        get
        {
            if (DependentPackages.Count > 0)
                return $"Required by {DependentPackages.Count} {(DependentPackages.Count == 1 ? "app" : "apps")}";
            if (IsFrameworkPackage)
                return "Framework package";
            if (IsResourcePackage)
                return "Resource package";
            if (IsNonRemovable || ReviewCategory == AppReviewCategory.ProtectedComponent)
                return "Protected / non-removable";
            if (ReviewCategory == AppReviewCategory.OptionalApp)
                return HasManifestMetadata ? "Optional (0 AppX dependents)" : "Known optional (dependencies unverified)";
            if (HasManifestMetadata && Kind == AppKind.MicrosoftStore)
                return "0 AppX dependents (unverified)";
            return "Dependencies unknown";
        }
    }
    public string DependencyDetail
    {
        get
        {
            if (DependentPackages.Count > 0)
            {
                var sample = string.Join(", ", DependentPackages.Take(5));
                var more = DependentPackages.Count > 5 ? $" (+{DependentPackages.Count - 5} more)" : string.Empty;
                return $"AppxManifest.xml shows {DependentPackages.Count} installed {(DependentPackages.Count == 1 ? "package depends" : "packages depend")} on this package: {sample}{more}.";
            }
            if (IsFrameworkPackage)
                return "Declared as a Windows AppX framework package in AppxManifest.xml. Keep installed so dependent apps continue working.";
            if (IsResourcePackage)
                return "Declared as a Windows AppX resource package in AppxManifest.xml (language or scale assets for a parent app).";
            if (IsNonRemovable || ReviewCategory == AppReviewCategory.ProtectedComponent)
                return "Marked as a protected, system, or non-removable Windows component. Removal is blocked.";
            if (HasManifestMetadata && Kind == AppKind.MicrosoftStore)
            {
                var forward = DeclaredDependencies.Count > 0
                    ? $" Declares {DeclaredDependencies.Count} package dependencies ({string.Join(", ", DeclaredDependencies.Take(4))}{(DeclaredDependencies.Count > 4 ? ", ..." : "")})."
                    : string.Empty;
                return $"No installed AppX manifest declares a dependency on this package.{forward} Non-AppX or unindexed dependents cannot be ruled out from inventory alone.";
            }
            return "Reverse dependencies, framework links, and reinstall paths cannot be determined from inventory alone.";
        }
    }
    public string ReinstallPathSummary
    {
        get
        {
            if (Kind == AppKind.MicrosoftStore)
            {
                if (IsNonRemovable)
                    return "System or non-removable package; maintained by Windows servicing.";
                if (HasManifestMetadata && !string.IsNullOrWhiteSpace(PackageFamilyName))
                    return "Local AppxManifest.xml present for repair/re-registration; Microsoft Store and Windows Settings reinstall path available.";
                if (!string.IsNullOrWhiteSpace(PackageFamilyName))
                    return "Package family ID available for Windows Settings / Microsoft Store lookup; local manifest not accessible.";
                return "No verified reinstall path recorded.";
            }

            if (!string.IsNullOrWhiteSpace(ModifyPath))
                return "Installer modify/repair command is recorded; verify external installer media before removal.";
            if (!string.IsNullOrWhiteSpace(UninstallString))
                return "Uninstall command is recorded, but no verified reinstall source is tracked.";
            return "No installer repair or reinstall metadata recorded.";
        }
    }
    public string RemovalPolicySummary =>
        IsNonRemovable || IsFrameworkPackage || IsResourcePackage || DependentPackages.Count > 0 || ReviewCategory == AppReviewCategory.ProtectedComponent
            ? "Removal is blocked for protected, framework, resource, non-removable, or depended-upon components."
            : "In-app removal remains gated (read-only) until isolated VM removal and reinstall validation passes. Use Windows Settings to review or uninstall.";
    public string ReviewStatus => ReviewCategory switch
    {
        AppReviewCategory.ProtectedComponent => "Keep. Windows or other apps may rely on this component.",
        AppReviewCategory.OptionalApp when IsRunning => "Optional app. It appears to be running.",
        AppReviewCategory.OptionalApp => "Optional app. Review available choices in Windows Settings.",
        _ when IsRunning => "Appears to be running. Dependencies are unknown.",
        _ => "Dependencies are unknown. Review before making changes."
    };
    public string? InstallLocation { get; init; }
    /// <summary>File that holds the app's icon: an .exe/.dll/.ico (with <see cref="IconIndex"/>) or a Store logo image.</summary>
    public string? IconPath { get; init; }
    public int IconIndex { get; init; }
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
    RestorePending,
    PurgePending,
    Purged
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
    public bool CanReconcile => TransferState is QuarantineTransferState.QuarantinePending
        or QuarantineTransferState.RestorePending or QuarantineTransferState.PurgePending;
    public string RecoveryStatus => TransferState switch
    {
        QuarantineTransferState.Complete => Restored ? "Restored" : "Quarantined",
        QuarantineTransferState.QuarantinePending => "Quarantine pending • review both paths",
        QuarantineTransferState.RestorePending => "Restore pending • review both paths",
        QuarantineTransferState.PurgePending => "Deletion interrupted • review quarantine",
        QuarantineTransferState.Purged => "Deleted",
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
