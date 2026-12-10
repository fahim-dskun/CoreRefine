namespace CoreRefine.Core;

public enum RuleCategory
{
    Cleaner,
    Debloat,
    Optimize,
    Gaming,
    SystemRepair,
    WindowsUpdate,
    Registry
}

public enum RiskLevel
{
    Low,
    Moderate,
    High
}

public enum ValidationStatus
{
    DocumentedCandidate,
    CommunitySupportedCandidate,
    ExperimentallyValidated,
    ProductionReady
}

/// <summary>
/// Strictly allowlisted execution handlers. Declarative JSON rules may only reference
/// values defined here; arbitrary scripts or remote commands are prohibited.
/// </summary>
public enum AllowlistedExecutionMethod
{
    ReadOnlyInspection,
    CleanAllowlistedTempDirectory,
    QuarantineClassifiedFiles,
    SetRegistryDword,
    SetRegistryString,
    DeleteRegistryValue,
    RestoreRegistrySnapshot,
    ConfigurePowerScheme,
    SetServiceStartMode,
    ConfigureStartupEntry,
    ResetWindowsUpdateCache,
    RunDismAnalyzeComponentStore,
    RunDismRestoreHealth,
    RunSfcScanNow,
    FlushDnsCache,
    ResetWinsockCatalog,
    ResetMicrosoftStoreCache,
    ReRegisterAppXPackage,
    CreateSystemRestorePoint,
    RunChkdskReadOnly
}

public enum SafetyOutcome
{
    Allowed,
    BlockedRequiresElevation,
    BlockedUnsupportedOs,
    BlockedManagedDevice,
    BlockedNotProductionReady,
    BlockedExecutionDisabled,
    BlockedProtectedTarget,
    BlockedReparsePoint,
    BlockedInvalidTargetPath,
    BlockedMissingPrerequisite,
    BlockedUnvalidatedBuild
}

public enum OperationMode
{
    DryRun,
    Live
}

public enum ScanMode
{
    Quick,
    Deep,
    Custom
}

public enum FileClassification
{
    VerifiedDisposable,
    RegenerableCache,
    OptionalCleanup,
    PotentialLeftover,
    PotentiallyValuable,
    Unknown,
    ProtectedOrActive
}

public enum AppKind
{
    Win32,
    MicrosoftStore,
    GamingLauncher,
    DeveloperTool,
    Portable
}

public enum AppReviewCategory
{
    DependenciesUnknown,
    OptionalApp,
    ProtectedComponent
}

public enum AppInstallScope
{
    Unknown,
    CurrentUser,
    AllUsers,
    ProvisionedAllUsers
}

public enum OperationStatus
{
    Planned,
    InProgress,
    Completed,
    PartialFailure,
    Interrupted,
    RolledBack,
    Skipped
}
