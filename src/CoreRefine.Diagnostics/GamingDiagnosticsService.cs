using System.Runtime.InteropServices;
using System.ServiceProcess;
using CoreRefine.Core.Models;
using Microsoft.Win32;

namespace CoreRefine.Diagnostics;

public sealed partial class GamingDiagnosticsService
{
    public static readonly Guid BalancedPlanGuid = new("381b4222-f694-41f0-9685-ff5bb260df2e");
    public static readonly Guid HighPerformancePlanGuid = new("8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c");
    public static readonly Guid PowerSaverPlanGuid = new("a1841308-3541-4fab-bc81-f71556f20b4a");
    public static readonly Guid UltimatePerformancePlanGuid = new("e9a42b02-d5df-448d-aa00-03f14749eb61");

    public GamingEnvironmentReport CollectReport()
    {
        var gameModeProbe = WindowsRegistryProbe.ProbeValue("GAM-MODE", "HKEY_CURRENT_USER", @"Software\Microsoft\GameBar", "AutoGameModeEnabled");
        var appCaptureProbe = WindowsRegistryProbe.ProbeValue("GAM-CAP", "HKEY_CURRENT_USER", @"Software\Microsoft\Windows\CurrentVersion\GameDVR", "AppCaptureEnabled");
        var gameDvrProbe = WindowsRegistryProbe.ProbeValue("GAM-DVR", "HKEY_CURRENT_USER", @"System\GameConfigStore", "GameDVR_Enabled");

        bool gameModeEnabled = !gameModeProbe.Exists || gameModeProbe.CurrentValue != "0";
        bool appCaptureEnabled = appCaptureProbe.Exists && appCaptureProbe.CurrentValue == "1";
        bool gameDvrEnabled = gameDvrProbe.Exists && gameDvrProbe.CurrentValue == "1";

        bool gameBarInstalled = IsAppXInstalled("Microsoft.XboxGamingOverlay");
        bool gamingServicesRunning = IsServiceRunning("GamingServices");

        var (planGuid, planName) = GetActivePowerScheme();
        var gpus = ReadGpuNames();

        bool overlayMismatch = !gameBarInstalled && (appCaptureEnabled || gameDvrEnabled);
        string? mismatchNote = overlayMismatch
            ? "Xbox Game Bar package is missing while Game DVR/AppCapture triggers are still enabled; this commonly causes 'ms-gamingoverlay' link popups."
            : null;

        return new GamingEnvironmentReport
        {
            GameModeEnabled = gameModeEnabled,
            AppCaptureEnabled = appCaptureEnabled,
            GameDvrEnabled = gameDvrEnabled,
            GameBarPackageInstalled = gameBarInstalled,
            GamingServicesRunning = gamingServicesRunning,
            ActivePowerPlanName = planName,
            ActivePowerPlanGuid = planGuid.ToString("D"),
            DetectedGpuNames = gpus,
            HasPotentialOverlayMismatch = overlayMismatch,
            OverlayDiagnosticNote = mismatchNote
        };
    }

    public static (Guid PlanGuid, string FriendlyName) GetActivePowerScheme()
    {
        nint pGuid = nint.Zero;
        try
        {
            uint res = PowerGetActiveScheme(nint.Zero, out pGuid);
            if (res == 0 && pGuid != nint.Zero)
            {
                var guid = Marshal.PtrToStructure<Guid>(pGuid);
                string name = guid == BalancedPlanGuid ? "Balanced"
                    : guid == HighPerformancePlanGuid ? "High Performance"
                    : guid == PowerSaverPlanGuid ? "Power Saver"
                    : guid == UltimatePerformancePlanGuid ? "Ultimate Performance"
                    : $"Custom ({guid:D})";
                return (guid, name);
            }
        }
        catch
        {
            // Fallback if powrprof unavailable.
        }
        finally
        {
            if (pGuid != nint.Zero)
                LocalFree(pGuid);
        }

        return (BalancedPlanGuid, "Balanced (Default)");
    }

    private static IReadOnlyList<string> ReadGpuNames()
    {
        var gpus = new List<string>();
        try
        {
            using var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var displayClass = hklm.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}");
            if (displayClass is null)
                return gpus;

            foreach (var sub in displayClass.GetSubKeyNames())
            {
                if (!int.TryParse(sub, out _))
                    continue;
                using var adapter = displayClass.OpenSubKey(sub);
                var desc = adapter?.GetValue("DriverDesc")?.ToString()?.Trim();
                var ver = adapter?.GetValue("DriverVersion")?.ToString()?.Trim();
                if (!string.IsNullOrWhiteSpace(desc))
                {
                    gpus.Add(string.IsNullOrWhiteSpace(ver) ? desc : $"{desc} (Driver {ver})");
                }
            }
        }
        catch
        {
            // Ignore inaccessible class keys.
        }

        return gpus;
    }

    private static bool IsAppXInstalled(string packagePrefix)
    {
        try
        {
            using var hkcu = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry64);
            using var pkgRoot = hkcu.OpenSubKey(@"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages");
            if (pkgRoot is null)
                return false;

            return pkgRoot.GetSubKeyNames().Any(n => n.StartsWith(packagePrefix, StringComparison.OrdinalIgnoreCase));
        }
        catch
        {
            return false;
        }
    }

    private static bool IsServiceRunning(string serviceName)
    {
        try
        {
            using var sc = new ServiceController(serviceName);
            return sc.Status == ServiceControllerStatus.Running;
        }
        catch
        {
            return false;
        }
    }

    [LibraryImport("powrprof.dll")]
    private static partial uint PowerGetActiveScheme(nint userRootPowerKey, out nint activePolicyGuid);

    [LibraryImport("kernel32.dll")]
    private static partial nint LocalFree(nint hMem);
}
