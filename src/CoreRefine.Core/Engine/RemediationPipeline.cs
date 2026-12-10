using System.Text.Json;
using CoreRefine.Core.Interfaces;
using CoreRefine.Core.Models;

namespace CoreRefine.Core.Engine;

public sealed class RemediationPipeline(
    ISystemEvidenceCollector evidenceCollector,
    IIssueDetector issueDetector,
    ISafetyValidator safetyValidator,
    IBackupCoordinator backupCoordinator,
    IRuleExecutor ruleExecutor,
    IOperationHistoryStore historyStore) : IRemediationPipeline
{
    public async Task<PipelineRunReport> RunAsync(
        IReadOnlyList<DiagnosticRule> rules,
        OperationMode mode,
        IReadOnlySet<string>? approvedRuleIds = null,
        CancellationToken cancellationToken = default,
        IProgress<MaintenanceProgress>? progress = null)
    {
        var runId = Guid.NewGuid();
        var startedAt = DateTimeOffset.UtcNow;

        // Stage 1: System scanning & evidence collection (read-only)
        var evidence = await evidenceCollector.CollectAsync(rules, cancellationToken);

        // Stage 2: Issue identification
        var issues = issueDetector.IdentifyIssues(rules, evidence);
        var issueByRuleId = issues.ToDictionary(i => i.RuleId, StringComparer.OrdinalIgnoreCase);

        // Stage 3 & 4: Repair recommendation + compatibility & safety validation
        var recommendations = new List<RepairRecommendation>(rules.Count);
        foreach (var rule in rules)
        {
            var safety = safetyValidator.Validate(rule, evidence.Os);
            var issue = issueByRuleId.TryGetValue(rule.Id, out var detected)
                ? detected
                : new DetectedIssue
                {
                    RuleId = rule.Id,
                    Title = rule.Title,
                    Category = rule.Category,
                    EvidenceSummary = "No anomaly detected; available for inspection."
                };

            var actionSummary = safety.IsAllowedForLiveExecution
                ? "Ready to run."
                : $"Dry-run / inspection only: {safety.Explanation}";

            recommendations.Add(new RepairRecommendation
            {
                Rule = rule,
                Issue = issue,
                Safety = safety,
                RecommendedActionSummary = actionSummary
            });
        }

        // Stage 5-8: User approval -> Backup prep -> Operation journaling -> Controlled execution -> Verification
        var results = new List<ExecutionStepResult>();
        if (approvedRuleIds is not null && approvedRuleIds.Count > 0)
        {
            var selected = recommendations.Where(item => approvedRuleIds.Contains(item.Rule.Id)).ToArray();
            var imageRepair = mode == OperationMode.Live ? selected.FirstOrDefault(item =>
                item.Rule.ExecutionMethod == AllowlistedExecutionMethod.RunDismRestoreHealth) : null;

            foreach (var recommendation in selected.OrderBy(item =>
                         imageRepair is not null && item.Rule.ExecutionMethod == AllowlistedExecutionMethod.RunSfcScanNow))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (imageRepair is not null && recommendation.Rule.ExecutionMethod == AllowlistedExecutionMethod.RunSfcScanNow &&
                    !results.Any(step => step.RuleId == imageRepair.Rule.Id && step.Succeeded))
                {
                    results.Add(new ExecutionStepResult
                    {
                        RuleId = recommendation.Rule.Id,
                        Mode = mode,
                        Status = OperationStatus.Skipped,
                        Succeeded = false,
                        WasSkipped = true,
                        Summary = "System File Checker was skipped because the selected DISM repair did not complete."
                    });
                    continue;
                }
                var operationId = Guid.NewGuid();

                // Stage 6: Backup & recovery preparation
                RecoverySnapshot recovery;
                try
                {
                    recovery = await backupCoordinator.PrepareRecoveryAsync(
                        operationId, recommendation.Rule, mode, cancellationToken);
                }
                catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException
                    or IOException or ArgumentException or InvalidOperationException)
                {
                    results.Add(new ExecutionStepResult
                    {
                        RuleId = recommendation.Rule.Id,
                        Mode = mode,
                        Status = OperationStatus.Skipped,
                        Succeeded = false,
                        WasSkipped = true,
                        Summary = $"Recovery snapshot failed: {ex.Message}"
                    });
                    continue;
                }

                // Write InProgress journal record so crashes/power loss are detectable on next startup
                await historyStore.RecordOperationAsync(
                    new OperationHistoryRecord
                    {
                        Id = operationId,
                        TimestampUtc = DateTimeOffset.UtcNow,
                        RuleId = recommendation.Rule.Id,
                        RuleTitle = recommendation.Rule.Title,
                        Mode = mode,
                        Status = OperationStatus.InProgress,
                        Succeeded = false,
                        Summary = "Operation started; awaiting completion.",
                        Reversible = recommendation.Rule.Reversible,
                        RecoveryJson = JsonSerializer.Serialize(recovery)
                    },
                    cancellationToken);

                ExecutionStepResult executionResult;
                try
                {
                    // Stage 7: Controlled execution
                    executionResult = await ruleExecutor.ExecuteAsync(
                        recommendation.Rule,
                        mode,
                        recommendation.Safety,
                        recovery,
                        cancellationToken,
                        progress);

                    if (mode == OperationMode.DryRun && executionResult.Status == OperationStatus.Planned)
                    {
                        executionResult = executionResult with
                        {
                            Summary = string.Join("\n", new[] { recommendation.Issue.EvidenceSummary, recommendation.Safety.Explanation }
                                .Where(message => !string.IsNullOrWhiteSpace(message)))
                        };
                    }

                    if (mode == OperationMode.Live && recommendation.Rule.ExecutionMethod == AllowlistedExecutionMethod.ReadOnlyInspection &&
                        executionResult.Succeeded)
                    {
                        executionResult = executionResult with
                        {
                            Summary = recommendation.Issue.EvidenceSummary,
                            VerificationPassed = true,
                            VerificationMessage = "Current system state checked."
                        };
                    }

                    // Stage 8: Post-execution verification
                    if (executionResult.Succeeded && !executionResult.WasSkipped &&
                        executionResult.VerificationMessage is null)
                    {
                        var (verified, verifyMsg) = await ruleExecutor.VerifyAsync(
                            recommendation.Rule,
                            mode,
                            cancellationToken);

                        executionResult = executionResult with
                        {
                            VerificationPassed = verified,
                            VerificationMessage = verifyMsg
                        };
                    }
                }
                catch (OperationCanceledException)
                {
                    await historyStore.UpdateOperationStatusAsync(
                        operationId,
                        OperationStatus.Interrupted,
                        succeeded: false,
                        "Operation interrupted by cancellation.",
                        CancellationToken.None);
                    throw;
                }
                catch (Exception ex)
                {
                    executionResult = new ExecutionStepResult
                    {
                        RuleId = recommendation.Rule.Id,
                        Mode = mode,
                        Status = OperationStatus.PartialFailure,
                        Succeeded = false,
                        WasSkipped = false,
                        Summary = $"Execution failed with exception: {ex.Message}"
                    };
                }

                results.Add(executionResult);

                var finalStatus = executionResult.WasSkipped
                    ? OperationStatus.Skipped
                    : executionResult.Status;

                await historyStore.UpdateOperationStatusAsync(
                    operationId,
                    finalStatus,
                    executionResult.Succeeded,
                    executionResult.Summary,
                    cancellationToken);
            }
        }

        return new PipelineRunReport
        {
            RunId = runId,
            StartedAtUtc = startedAt,
            CompletedAtUtc = DateTimeOffset.UtcNow,
            Mode = mode,
            Evidence = evidence,
            Recommendations = recommendations,
            ExecutionResults = results
        };
    }
}
