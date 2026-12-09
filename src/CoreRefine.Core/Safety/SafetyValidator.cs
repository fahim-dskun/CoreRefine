using CoreRefine.Core.Interfaces;
using CoreRefine.Core.Models;

namespace CoreRefine.Core.Safety;

public sealed class SafetyValidator : ISafetyValidator
{
    public SafetyCheckResult Validate(
        DiagnosticRule rule,
        OsEnvironmentInfo os,
        Func<string, string>? pathExpander = null,
        Func<string, bool>? reparsePointChecker = null)
    {
        ArgumentNullException.ThrowIfNull(rule);
        ArgumentNullException.ThrowIfNull(os);

        var outcomes = new List<SafetyOutcome>();
        var reasons = new List<string>();

        // 1. OS compatibility check
        bool osCompatible = os.BuildNumber >= rule.WindowsCompatibility.MinBuild &&
                            (!rule.WindowsCompatibility.MaxBuild.HasValue || os.BuildNumber <= rule.WindowsCompatibility.MaxBuild.Value);
        if (!osCompatible)
        {
            outcomes.Add(SafetyOutcome.BlockedUnsupportedOs);
            var range = rule.WindowsCompatibility.MaxBuild is int maximum
                ? $"{rule.WindowsCompatibility.MinBuild} to {maximum}"
                : $"{rule.WindowsCompatibility.MinBuild} or later";
            reasons.Add($"Requires Windows build {range}. This PC uses build {os.BuildNumber}.");
        }

        if (rule.LiveValidatedBuilds.Count > 0 && !rule.LiveValidatedBuilds.Contains(os.BuildNumber))
        {
            outcomes.Add(SafetyOutcome.BlockedUnvalidatedBuild);
            reasons.Add($"Live changes are available on tested Windows builds only ({string.Join(", ", rule.LiveValidatedBuilds)}).");
        }

        // 2. Protected filesystem target validation (single or multi-path templates)
        var candidatePaths = new List<string>();
        if (!string.IsNullOrWhiteSpace(rule.TargetSpec?.PathTemplate))
            candidatePaths.Add(rule.TargetSpec.PathTemplate);
        if (rule.TargetSpec?.PathTemplates is { Count: > 0 } multiPaths)
            candidatePaths.AddRange(multiPaths);

        foreach (var raw in candidatePaths)
        {
            if (ProtectedPaths.ContainsParentTraversal(raw))
            {
                outcomes.Add(SafetyOutcome.BlockedInvalidTargetPath);
                reasons.Add($"Path template '{raw}' contains parent directory traversal ('..').");
                continue;
            }

            var expanded = pathExpander is not null
                ? pathExpander(raw)
                : Environment.ExpandEnvironmentVariables(raw);

            if (ProtectedPaths.IsProtectedFilesystemPath(expanded) ||
                ProtectedPaths.IsProtectedCredentialOrSaveArtifact(expanded))
            {
                outcomes.Add(SafetyOutcome.BlockedProtectedTarget);
                reasons.Add($"Target path '{expanded}' is inside a protected system, credential, or user directory.");
            }
            else if (reparsePointChecker is not null && reparsePointChecker(expanded))
            {
                outcomes.Add(SafetyOutcome.BlockedReparsePoint);
                reasons.Add($"Target path '{expanded}' or its parent is a reparse point/junction.");
            }
        }

        // 3. Protected registry validation (single or multi-target entries)
        if (!string.IsNullOrWhiteSpace(rule.TargetSpec?.RegistryHive) &&
            !string.IsNullOrWhiteSpace(rule.TargetSpec?.RegistrySubKey))
        {
            if (ProtectedPaths.IsProtectedRegistryKey(rule.TargetSpec.RegistryHive, rule.TargetSpec.RegistrySubKey))
            {
                outcomes.Add(SafetyOutcome.BlockedProtectedTarget);
                reasons.Add("Target registry key belongs to protected Windows security controls.");
            }
        }

        if (rule.TargetSpec?.RegistryTargets is { Count: > 0 } regTargets)
        {
            foreach (var rt in regTargets)
            {
                if (ProtectedPaths.IsProtectedRegistryKey(rt.Hive, rt.SubKey))
                {
                    outcomes.Add(SafetyOutcome.BlockedProtectedTarget);
                    reasons.Add($"Target registry key '{rt.Hive}\\{rt.SubKey}' belongs to protected Windows security controls.");
                }
            }
        }

        // 4. Managed-device / GPO conflict guard for policy-sensitive rules
        if ((os.IsManagedDevice && rule.Category is RuleCategory.WindowsUpdate or RuleCategory.Debloat ||
             os.HasWindowsUpdatePolicyOverride && rule.Category == RuleCategory.WindowsUpdate) &&
            rule.ExecutionMethod != AllowlistedExecutionMethod.ReadOnlyInspection)
        {
            outcomes.Add(SafetyOutcome.BlockedManagedDevice);
            reasons.Add("Device is domain/MDM/policy-managed; policy-sensitive modifications are blocked by default.");
        }

        // 5. Elevation check
        if (rule.RequiresAdmin && !os.IsElevated)
        {
            outcomes.Add(SafetyOutcome.BlockedRequiresElevation);
            reasons.Add("Live execution requires Administrator privileges.");
        }

        // 6. Validation maturity gate
        if (rule.ValidationStatus != ValidationStatus.ProductionReady)
        {
            outcomes.Add(SafetyOutcome.BlockedNotProductionReady);
            reasons.Add($"Rule validation status is '{rule.ValidationStatus}' (only 'ProductionReady' rules may modify the system).");
        }

        // 7. Explicit rule enablement flag
        if (!rule.ExecutionEnabled)
        {
            outcomes.Add(SafetyOutcome.BlockedExecutionDisabled);
            reasons.Add("System modification is disabled for this rule in the current catalog.");
        }

        if (outcomes.Count == 0)
            outcomes.Add(SafetyOutcome.Allowed);

        var distinctOutcomes = outcomes.Distinct().ToList();

        bool allowedForDryRun =
            osCompatible &&
            !distinctOutcomes.Contains(SafetyOutcome.BlockedProtectedTarget) &&
            !distinctOutcomes.Contains(SafetyOutcome.BlockedInvalidTargetPath) &&
            !distinctOutcomes.Contains(SafetyOutcome.BlockedReparsePoint);

        bool allowedForLive = distinctOutcomes.Count == 1 && distinctOutcomes[0] == SafetyOutcome.Allowed;

        return new SafetyCheckResult
        {
            RuleId = rule.Id,
            IsCompatibleWithOs = osCompatible,
            IsAllowedForDryRun = allowedForDryRun,
            IsAllowedForLiveExecution = allowedForLive,
            Outcomes = distinctOutcomes,
            Explanation = reasons.Count == 0
                ? "All compatibility, safety, and maturity gates passed."
                : string.Join(" ", reasons)
        };
    }
}
