using CoreRefine.Core.Models;
using CoreRefine.Core.Safety;
using Microsoft.Win32;

namespace CoreRefine.Diagnostics;

public sealed class RegistryDiagnosticsService
{
    public IReadOnlyList<RegistryDiagnosticFinding> RunTargetedAudit(
        IReadOnlyList<DiagnosticRule> rules,
        OsEnvironmentInfo os)
    {
        var findings = new List<RegistryDiagnosticFinding>();

        // 1. Audit rule-defined targeted registry keys (deduplicated across single/multi targets)
        foreach (var rule in rules)
        {
            foreach (var rt in DryRunBackupCoordinator.ResolveRegistryTargets(rule))
            {
                AddProbeFinding(
                    findings,
                    $"{rule.Id}:{rt.ValueName}",
                    rule.Category.ToString(),
                    rt.Hive,
                    rt.SubKey,
                    rt.ValueName,
                    rt.DesiredDword?.ToString() ?? rt.DesiredString,
                    rule.Description,
                    rule.PotentialSideEffects,
                    rule.RecoveryProcedure,
                    os.IsManagedDevice);
            }
        }

        // 2. Conservative check for orphaned Win32 uninstall references (missing InstallLocation only; never auto-deleted)
        AuditOrphanedUninstallEntries(findings);

        return findings;
    }

    private static void AddProbeFinding(
        List<RegistryDiagnosticFinding> findings,
        string id,
        string category,
        string hive,
        string subKey,
        string valueName,
        string? proposedValue,
        string purpose,
        string sideEffects,
        string recovery,
        bool isManaged)
    {
        var probe = WindowsRegistryProbe.ProbeValue(id, hive, subKey, valueName, isManaged);
        bool isProtected = ProtectedPaths.IsProtectedRegistryKey(hive, subKey) ||
                           (isManaged && subKey.Contains("Policies", StringComparison.OrdinalIgnoreCase));

        findings.Add(new RegistryDiagnosticFinding
        {
            Id = id,
            Category = category,
            Hive = hive,
            SubKey = subKey,
            ValueName = string.IsNullOrEmpty(valueName) ? "(Default)" : valueName,
            Exists = probe.Exists,
            ValueKind = probe.ValueKind,
            CurrentValue = probe.CurrentValue,
            ProposedValue = proposedValue,
            Purpose = purpose,
            SideEffects = sideEffects,
            RecoveryProcedure = recovery,
            IsProtectedOrManaged = isProtected
        });
    }

    private static void AuditOrphanedUninstallEntries(List<RegistryDiagnosticFinding> findings)
    {
        try
        {
            using var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var uninstall = hklm.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall", writable: false);
            if (uninstall is null)
                return;

            foreach (var subName in uninstall.GetSubKeyNames())
            {
                using var app = uninstall.OpenSubKey(subName, writable: false);
                var displayName = app?.GetValue("DisplayName")?.ToString()?.Trim();
                var installLocation = app?.GetValue("InstallLocation")?.ToString()?.Trim().Trim('"');

                if (string.IsNullOrWhiteSpace(displayName) || string.IsNullOrWhiteSpace(installLocation))
                    continue;

                // Only flag concrete filesystem paths whose folder is missing; never assume registry entry is unsafe to keep.
                if (Path.IsPathRooted(installLocation) && !Directory.Exists(installLocation))
                {
                    findings.Add(new RegistryDiagnosticFinding
                    {
                        Id = $"UNINST-ORPHAN:{subName}",
                        Category = "OrphanedUninstallAudit",
                        Hive = "HKEY_LOCAL_MACHINE",
                        SubKey = $@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{subName}",
                        ValueName = "InstallLocation",
                        Exists = true,
                        ValueKind = "String",
                        CurrentValue = installLocation,
                        ProposedValue = null,
                        Purpose = $"Uninstall entry '{displayName}' references missing InstallLocation '{installLocation}'. Informational audit only.",
                        SideEffects = "Removing uninstall entries prevents Windows Settings/Programs from tracking or repairing MSI packages if paths were moved.",
                        RecoveryProcedure = "Export key backup before any future manual removal.",
                        IsProtectedOrManaged = false
                    });
                }
            }
        }
        catch
        {
            // Ignore restricted uninstall branches.
        }
    }
}
