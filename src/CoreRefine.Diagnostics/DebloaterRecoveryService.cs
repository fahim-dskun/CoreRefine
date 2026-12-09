using CoreRefine.Core.Models;

namespace CoreRefine.Diagnostics;

public sealed class DebloaterRecoveryService(
    GamingDiagnosticsService gamingService,
    WindowsUpdateDiagnosticsService wuService)
{
    public IReadOnlyList<DebloaterRecoveryFinding> AnalyzePotentialDebloaterBreakages(OsEnvironmentInfo os)
    {
        var findings = new List<DebloaterRecoveryFinding>();

        // 1. Check ms-gamingoverlay mismatch caused by stripping Game Bar while leaving GameDVR enabled
        var gaming = gamingService.CollectReport();
        if (gaming.HasPotentialOverlayMismatch)
        {
            findings.Add(new DebloaterRecoveryFinding
            {
                Id = "RECOVER-GAMEBAR-001",
                Title = "Missing Xbox Game Bar with Active Game DVR Triggers",
                Category = "Gaming / Protocol Handler",
                CurrentState = gaming.OverlayDiagnosticNote ?? "Game Bar missing while Game DVR active.",
                RecommendedRestoration = "Either set AppCaptureEnabled=0 & GameDVR_Enabled=0 cleanly, or reinstall Microsoft.XboxGamingOverlay via Microsoft Store / WinGet.",
                IsManagedPolicyOverride = false,
                TargetRuleId = "GAM-DVR-002"
            });
        }

        // 2. Check Windows Update WSUS/policy block on unmanaged personal workstations
        var wuServerProbe = WindowsRegistryProbe.ProbeValue(
            "REC-WSUS",
            "HKEY_LOCAL_MACHINE",
            @"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate\AU",
            "UseWUServer",
            os.IsManagedDevice);

        if (wuServerProbe.Exists && wuServerProbe.CurrentValue == "1")
        {
            findings.Add(new DebloaterRecoveryFinding
            {
                Id = "RECOVER-WU-POLICY-002",
                Title = "UseWUServer Policy Override Present",
                Category = "Windows Update",
                CurrentState = os.IsManagedDevice
                    ? "UseWUServer=1 detected on a domain/MDM-managed device (likely intentional IT WSUS policy)."
                    : "UseWUServer=1 detected on an unmanaged workstation (common artifact of aggressive update-blocking scripts).",
                RecommendedRestoration = os.IsManagedDevice
                    ? "Do not modify on managed devices."
                    : "Review and remove orphaned UseWUServer policy key after capturing snapshot.",
                IsManagedPolicyOverride = os.IsManagedDevice,
                TargetRuleId = "REG-TARGETED-AUDIT-001"
            });
        }

        // 3. Check disabled Windows Update services
        var wuReport = wuService.Diagnose();
        foreach (var svc in wuReport.Services.Where(s => s.Exists && s.StartMode.Equals("Disabled", StringComparison.OrdinalIgnoreCase)))
        {
            findings.Add(new DebloaterRecoveryFinding
            {
                Id = $"RECOVER-SVC-{svc.ServiceName.ToUpperInvariant()}",
                Title = $"Servicing Service Disabled: {svc.DisplayName}",
                Category = "Windows Servicing",
                CurrentState = $"Service '{svc.ServiceName}' StartMode is Disabled.",
                RecommendedRestoration = "Restore default Manual/Automatic StartMode (requires Administrator elevation).",
                IsManagedPolicyOverride = os.IsManagedDevice,
                TargetRuleId = "WUP-SVC-HEALTH-001"
            });
        }

        // 4. Check BackgroundAccessApplications GlobalUserDisabled=1 (breaks Game Bar & Store background tasks)
        var bgDisabledProbe = WindowsRegistryProbe.ProbeValue(
            "REC-BG-APPS",
            "HKEY_CURRENT_USER",
            @"Software\Microsoft\Windows\CurrentVersion\BackgroundAccessApplications",
            "GlobalUserDisabled",
            os.IsManagedDevice);

        if (bgDisabledProbe.Exists && bgDisabledProbe.CurrentValue == "1")
        {
            findings.Add(new DebloaterRecoveryFinding
            {
                Id = "RECOVER-BG-APPS-004",
                Title = "Global Background UWP App Override Enabled (GlobalUserDisabled=1)",
                Category = "App Permissions",
                CurrentState = "GlobalUserDisabled=1 suppresses all Store/UWP background tasks and hides per-app Settings controls.",
                RecommendedRestoration = "Set GlobalUserDisabled=0 or remove override, then manage apps per-app in Windows Settings > Installed apps.",
                IsManagedPolicyOverride = os.IsManagedDevice,
                TargetRuleId = "REG-BG-APPS-AUDIT-002"
            });
        }

        // 5. Check Microsoft Store AppX presence
        if (!IsStorePresent())
        {
            findings.Add(new DebloaterRecoveryFinding
            {
                Id = "RECOVER-STORE-003",
                Title = "Microsoft Store Package Missing for Current User",
                Category = "Microsoft Store",
                CurrentState = "Microsoft.WindowsStore not found in current user's AppModel repository.",
                RecommendedRestoration = "Re-register Microsoft.WindowsStore AppX manifest or repair via Windows Update.",
                IsManagedPolicyOverride = os.IsManagedDevice,
                TargetRuleId = "REP-STORE-WSRESET-005"
            });
        }

        return findings;
    }

    private static bool IsStorePresent()
    {
        try
        {
            using var hkcu = Microsoft.Win32.RegistryKey.OpenBaseKey(
                Microsoft.Win32.RegistryHive.CurrentUser,
                Microsoft.Win32.RegistryView.Registry64);
            using var pkgRoot = hkcu.OpenSubKey(@"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages");
            if (pkgRoot is null)
                return true; // Assume present if AppModel key inaccessible

            return pkgRoot.GetSubKeyNames().Any(n => n.StartsWith("Microsoft.WindowsStore", StringComparison.OrdinalIgnoreCase));
        }
        catch
        {
            return true;
        }
    }
}
