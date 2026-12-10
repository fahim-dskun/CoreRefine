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
        bool isInspection = rule.ExecutionMethod == AllowlistedExecutionMethod.ReadOnlyInspection;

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
        bool updateRelated = rule.ExecutionMethod == AllowlistedExecutionMethod.ResetWindowsUpdateCache ||
                             rule.Category == RuleCategory.WindowsUpdate;
        if (!isInspection && (os.IsManagedDevice && (updateRelated || rule.Category == RuleCategory.Debloat) ||
                              os.HasWindowsUpdatePolicyOverride && updateRelated))
        {
            outcomes.Add(SafetyOutcome.BlockedManagedDevice);
            reasons.Add("Device is domain/MDM/policy-managed; policy-sensitive modifications are blocked by default.");
        }

        // 5. Elevation check
        if (!isInspection && rule.RequiresAdmin && !os.IsElevated)
        {
            outcomes.Add(SafetyOutcome.BlockedRequiresElevation);
            reasons.Add("Live execution requires Administrator privileges.");
        }

        if (!isInspection && !rule.ExecutionEnabled)
        {
            outcomes.Add(SafetyOutcome.BlockedExecutionDisabled);
            reasons.Add("CoreRefine has no supported action for this item. See the available next steps.");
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
            Explanation = string.Join(" ", reasons)
        };
    }
}
