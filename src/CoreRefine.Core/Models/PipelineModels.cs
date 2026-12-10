namespace CoreRefine.Core.Models;

public sealed record DetectedIssue
{
    public required string RuleId { get; init; }
    public required string Title { get; init; }
    public required RuleCategory Category { get; init; }
    public required string EvidenceSummary { get; init; }
    public long EstimatedReclaimableBytes { get; init; }
}

public sealed record SafetyCheckResult
{
    public required string RuleId { get; init; }
    public required bool IsCompatibleWithOs { get; init; }
    public required bool IsAllowedForDryRun { get; init; }
    public required bool IsAllowedForLiveExecution { get; init; }
    public required IReadOnlyList<SafetyOutcome> Outcomes { get; init; }
    public required string Explanation { get; init; }
}

public sealed record MaintenanceProgress(
    string Action, double? Percent, TimeSpan? EstimatedRemaining);

public sealed record RepairRecommendation
{
    public required DiagnosticRule Rule { get; init; }
    public required DetectedIssue Issue { get; init; }
    public required SafetyCheckResult Safety { get; init; }
    public required string RecommendedActionSummary { get; init; }
}

public sealed record RegistryBackupEntry
{
    public required string Hive { get; init; }
    public required string SubKey { get; init; }
    public required string ValueName { get; init; }
    public required bool ExistedBefore { get; init; }
    public string? ValueKind { get; init; }
    public string? SerializedValue { get; init; }
    public string[]? MultiStringValues { get; init; }
    public string? ProposedValue { get; init; }
    public string? ExpectedAppliedKind { get; init; }
}

public sealed record RecoverySnapshot
{
    public required Guid OperationId { get; init; }
    public required string RuleId { get; init; }
    public required DateTimeOffset CreatedAtUtc { get; init; }
    public required bool IsReversible { get; init; }
    public required string RecoveryNotes { get; init; }
    public IReadOnlyList<RegistryBackupEntry> RegistryBackups { get; init; } = [];
    public IReadOnlyList<string> QuarantinedPaths { get; init; } = [];
}

public sealed record ExecutionStepResult
{
    public required string RuleId { get; init; }
    public required OperationMode Mode { get; init; }
    public OperationStatus Status { get; init; } = OperationStatus.Completed;
    public required bool Succeeded { get; init; }
    public required bool WasSkipped { get; init; }
    public required string Summary { get; init; }
    public long ReclaimedBytes { get; init; }
    public long QuarantinedBytesSameDrive { get; init; }
    public bool VerificationPassed { get; init; }
    public string? VerificationMessage { get; init; }
}

public sealed record OperationHistoryRecord
{
    public required Guid Id { get; init; }
    public required DateTimeOffset TimestampUtc { get; init; }
    public required string RuleId { get; init; }
    public required string RuleTitle { get; init; }
    public required OperationMode Mode { get; init; }
    public OperationStatus Status { get; init; } = OperationStatus.Completed;
    public required bool Succeeded { get; init; }
    public required string Summary { get; init; }
    public required bool Reversible { get; init; }
    public string? RecoveryJson { get; init; }
}

public sealed record PipelineRunReport
{
    public required Guid RunId { get; init; }
    public required DateTimeOffset StartedAtUtc { get; init; }
    public required DateTimeOffset CompletedAtUtc { get; init; }
    public required OperationMode Mode { get; init; }
    public required SystemEvidenceSnapshot Evidence { get; init; }
    public required IReadOnlyList<RepairRecommendation> Recommendations { get; init; }
    public required IReadOnlyList<ExecutionStepResult> ExecutionResults { get; init; }
}

public sealed record WindowsUpdateDiagnosticReport
{
    public required DateTimeOffset CapturedAtUtc { get; init; }
    public required bool PendingRebootDetected { get; init; }
    public required IReadOnlyList<string> PendingRebootReasons { get; init; }
    public required bool UpdatesPaused { get; init; }
    public string? PauseExpiryDescription { get; init; }
    public required IReadOnlyList<ServiceDiagnostic> Services { get; init; }
    public required IReadOnlyList<WindowsUpdateEventEntry> RecentEvents { get; init; }
    public required IReadOnlyList<string> DetectedAnomalies { get; init; }
    public required IReadOnlyList<string> RecommendedRepairRuleIds { get; init; }
}

public sealed record WindowsUpdateEventEntry
{
    public required DateTimeOffset TimestampUtc { get; init; }
    public required int EventId { get; init; }
    public required string Level { get; init; }
    public required string Message { get; init; }
}

public sealed record GamingEnvironmentReport
{
    public required bool GameModeEnabled { get; init; }
    public required bool AppCaptureEnabled { get; init; }
    public required bool GameDvrEnabled { get; init; }
    public required bool GameBarPackageInstalled { get; init; }
    public required bool GamingServicesRunning { get; init; }
    public required string ActivePowerPlanName { get; init; }
    public required string ActivePowerPlanGuid { get; init; }
    public required IReadOnlyList<string> DetectedGpuNames { get; init; }
    public required bool HasPotentialOverlayMismatch { get; init; }
    public string? OverlayDiagnosticNote { get; init; }
}

public sealed record DebloaterRecoveryFinding
{
    public required string Id { get; init; }
    public required string Title { get; init; }
    public required string Category { get; init; }
    public required string CurrentState { get; init; }
    public required string RecommendedRestoration { get; init; }
    public required bool IsManagedPolicyOverride { get; init; }
    public required string TargetRuleId { get; init; }
}

public sealed record RegistryDiagnosticFinding
{
    public required string Id { get; init; }
    public required string Category { get; init; }
    public required string Hive { get; init; }
    public required string SubKey { get; init; }
    public required string ValueName { get; init; }
    public required bool Exists { get; init; }
    public string? ValueKind { get; init; }
    public string? CurrentValue { get; init; }
    public string? ProposedValue { get; init; }
    public required string Purpose { get; init; }
    public required string SideEffects { get; init; }
    public required string RecoveryProcedure { get; init; }
    public required bool IsProtectedOrManaged { get; init; }
    public string? RemovalRuleId { get; init; }
    public bool CanRemove => RemovalRuleId is not null;
}

public sealed record SystemConfigurationSnapshot
{
    public required Guid Id { get; init; }
    public required DateTimeOffset CreatedAtUtc { get; init; }
    public required string Label { get; init; }
    public required OsEnvironmentInfo Os { get; init; }
    public required IReadOnlyList<RegistryBackupEntry> CapturedRegistryValues { get; init; }
    public required IReadOnlyList<ServiceDiagnostic> CapturedServices { get; init; }
    public required string LimitationsNote { get; init; }
}
