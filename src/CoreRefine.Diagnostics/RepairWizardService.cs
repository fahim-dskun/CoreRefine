using CoreRefine.Core.Models;

namespace CoreRefine.Diagnostics;

public sealed record TroubleshootingWizardPlan
{
    public required string ProblemTitle { get; init; }
    public required string SupportingEvidence { get; init; }
    public required IReadOnlyList<string> OrderedRuleIds { get; init; }
    public required string ExpectedOutcome { get; init; }
    public required string SideEffects { get; init; }
    public required string RecoveryLimitations { get; init; }
    public required bool RequiresElevation { get; init; }
    public required bool MayRequireRestart { get; init; }
}

public sealed class RepairWizardService
{
    public IReadOnlyList<TroubleshootingWizardPlan> BuildEvidenceBasedPlans(
        WindowsUpdateDiagnosticReport wuReport,
        GamingEnvironmentReport gamingReport,
        IReadOnlyList<DebloaterRecoveryFinding> debloaterFindings)
    {
        var plans = new List<TroubleshootingWizardPlan>();

        // 1. Windows Update metadata/cache corruption (0x8007000D, 0x80242006, 0x80070002)
        if (wuReport.RecommendedRepairRuleIds.Contains("WUP-RESET-CACHE-002", StringComparer.OrdinalIgnoreCase))
        {
            plans.Add(new TroubleshootingWizardPlan
            {
                ProblemTitle = "Windows Update Download Cache or Metadata Error",
                SupportingEvidence = string.Join(" ", wuReport.DetectedAnomalies),
                OrderedRuleIds = ["WUP-SVC-HEALTH-001", "WUP-RESET-CACHE-002"],
                ExpectedOutcome = "Stops update services cleanly, renames SoftwareDistribution & catroot2 to .bak, and restarts servicing.",
                SideEffects = "Clears Settings > Update History display and pending downloads; installed updates remain intact.",
                RecoveryLimitations = "Renamed .bak folders preserve rollback; re-checking for updates will re-download pending payloads.",
                RequiresElevation = true,
                MayRequireRestart = false
            });
        }

        // 2. Component Store / CBS corruption (0x800f0831, 0x800f081f) -> Always DISM before SFC
        if (wuReport.RecommendedRepairRuleIds.Contains("REP-DISM-RESTORE-002", StringComparer.OrdinalIgnoreCase))
        {
            plans.Add(new TroubleshootingWizardPlan
            {
                ProblemTitle = "Windows Component Store / Servicing Corruption",
                SupportingEvidence = string.Join(" ", wuReport.DetectedAnomalies),
                OrderedRuleIds = ["REP-DISM-ANALYZE-001", "REP-DISM-RESTORE-002", "REP-SFC-SCAN-003"],
                ExpectedOutcome = "Repairs the WinSxS component store first via DISM, then verifies protected OS binaries via SFC.",
                SideEffects = "CPU/disk intensive; DISM /RestoreHealth requires Windows Update connectivity or local /Source WIM/ESD.",
                RecoveryLimitations = "Servicing transactions are logged in CBS.log and are not individually undoable once committed.",
                RequiresElevation = true,
                MayRequireRestart = true
            });
        }

        // 3. ms-gamingoverlay protocol mismatch
        if (gamingReport.HasPotentialOverlayMismatch)
        {
            plans.Add(new TroubleshootingWizardPlan
            {
                ProblemTitle = "Missing Xbox Game Bar with Active Game DVR Protocol Triggers",
                SupportingEvidence = gamingReport.OverlayDiagnosticNote ?? "Game Bar missing while Game DVR enabled.",
                OrderedRuleIds = ["GAM-DVR-002"],
                ExpectedOutcome = "Suppresses background GameDVR capture calls (or prompts to reinstall Xbox Game Bar) to eliminate ms-gamingoverlay popups.",
                SideEffects = "Disables automatic background clip recording while keeping Gaming Services intact.",
                RecoveryLimitations = "Fully reversible via SQLite registry snapshot.",
                RequiresElevation = false,
                MayRequireRestart = false
            });
        }

        // 4. Third-party debloater service/policy damage
        foreach (var finding in debloaterFindings.Where(f => !f.IsManagedPolicyOverride))
        {
            plans.Add(new TroubleshootingWizardPlan
            {
                ProblemTitle = finding.Title,
                SupportingEvidence = finding.CurrentState,
                OrderedRuleIds = [finding.TargetRuleId],
                ExpectedOutcome = finding.RecommendedRestoration,
                SideEffects = "Restores standard Windows servicing or Store availability.",
                RecoveryLimitations = "Respects domain/MDM-managed workstations.",
                RequiresElevation = finding.Category == "Windows Servicing",
                MayRequireRestart = false
            });
        }

        return plans;
    }
}
