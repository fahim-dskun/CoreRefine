using CoreRefine.Core.Models;

namespace CoreRefine.Core.Interfaces;

public interface IRuleCatalogProvider
{
    Task<RuleCatalog> LoadCatalogAsync(CancellationToken cancellationToken = default);
}

public interface ISystemEvidenceCollector
{
    Task<SystemEvidenceSnapshot> CollectAsync(
        IReadOnlyList<DiagnosticRule> rules,
        CancellationToken cancellationToken = default);
}

public interface IIssueDetector
{
    IReadOnlyList<DetectedIssue> IdentifyIssues(
        IReadOnlyList<DiagnosticRule> rules,
        SystemEvidenceSnapshot evidence);
}

public interface ISafetyValidator
{
    SafetyCheckResult Validate(
        DiagnosticRule rule,
        OsEnvironmentInfo os,
        Func<string, string>? pathExpander = null,
        Func<string, bool>? reparsePointChecker = null);
}

public interface IBackupCoordinator
{
    Task<RecoverySnapshot> PrepareRecoveryAsync(
        Guid operationId,
        DiagnosticRule rule,
        OperationMode mode,
        CancellationToken cancellationToken = default);
}

public interface IRuleExecutor
{
    Task<ExecutionStepResult> ExecuteAsync(
        DiagnosticRule rule,
        OperationMode mode,
        SafetyCheckResult safety,
        RecoverySnapshot recovery,
        CancellationToken cancellationToken = default,
        IProgress<MaintenanceProgress>? progress = null);

    Task<(bool Passed, string Message)> VerifyAsync(
        DiagnosticRule rule,
        OperationMode mode,
        CancellationToken cancellationToken = default);
}

public interface IOperationHistoryStore
{
    Task InitializeAsync(CancellationToken cancellationToken = default);
    Task RecordOperationAsync(OperationHistoryRecord record, CancellationToken cancellationToken = default);
    Task UpdateOperationStatusAsync(Guid operationId, OperationStatus status, bool succeeded, string summary, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<OperationHistoryRecord>> GetRecentOperationsAsync(int limit = 100, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<OperationHistoryRecord>> GetInterruptedOperationsAsync(CancellationToken cancellationToken = default);
    Task RecordScanAsync(ScanHistoryRecord scan, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ScanHistoryRecord>> GetRecentScansAsync(int limit = 50, CancellationToken cancellationToken = default);
    Task RecordQuarantineEntryAsync(QuarantineManifestEntry entry, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<QuarantineManifestEntry>> GetQuarantineEntriesAsync(int limit = 200, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<QuarantineManifestEntry>> GetOperationQuarantineEntriesAsync(Guid operationId, CancellationToken cancellationToken = default);
    Task<bool> TryUpdateQuarantineTransferAsync(
        QuarantineManifestEntry expectedEntry,
        QuarantineTransferState nextState,
        DateTimeOffset? restoredAtUtc = null,
        CancellationToken cancellationToken = default);
    Task SaveSnapshotAsync(SystemConfigurationSnapshot snapshot, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<SystemConfigurationSnapshot>> GetSnapshotsAsync(int limit = 50, CancellationToken cancellationToken = default);
}

public interface IRegistryWriter
{
    RegistryBackupEntry CaptureSnapshot(string hiveName, string subKeyPath, string valueName);
    (bool Exists, string? ValueKind, string? Value) ReadValue(string hiveName, string subKeyPath, string valueName);
    bool SetDword(string hiveName, string subKeyPath, string valueName, int value);
    bool SetString(string hiveName, string subKeyPath, string valueName, string value);
    bool SetBinary(string hiveName, string subKeyPath, string valueName, byte[] value);
    bool DeleteValue(string hiveName, string subKeyPath, string valueName);
    bool RestoreSnapshot(RegistryBackupEntry snapshot);
}

public interface IRemediationPipeline
{
    Task<PipelineRunReport> RunAsync(
        IReadOnlyList<DiagnosticRule> rules,
        OperationMode mode,
        IReadOnlySet<string>? approvedRuleIds = null,
        CancellationToken cancellationToken = default,
        IProgress<MaintenanceProgress>? progress = null);
}

public interface IAdvancedScanner
{
    Task<AdvancedScanResult> ScanAsync(
        ScanRequest request,
        IReadOnlyList<DiagnosticRule> rules,
        IProgress<ScanProgressUpdate>? progress = null,
        CancellationToken cancellationToken = default);
}

public interface IQuarantineService
{
    Task<QuarantineManifestEntry?> QuarantineFileAsync(
        Guid operationId,
        string ruleId,
        string sourcePath,
        CancellationToken cancellationToken = default);

    Task<bool> RestoreFileAsync(
        QuarantineManifestEntry entry,
        CancellationToken cancellationToken = default);

    Task<bool> DeleteQuarantinedFileAsync(
        QuarantineManifestEntry entry,
        CancellationToken cancellationToken = default);

    Task<QuarantineReconciliationOutcome> ReconcilePendingEntryAsync(
        QuarantineManifestEntry entry,
        CancellationToken cancellationToken = default);
}
