using System.Diagnostics.Eventing.Reader;
using CoreRefine.Core.Models;
using Microsoft.Win32;

namespace CoreRefine.Diagnostics;

public sealed class WindowsUpdateDiagnosticsService
{
    private static readonly string[] WuServices = ["wuauserv", "bits", "UsoSvc", "WaaSMedicSvc", "cryptsvc"];

    public WindowsUpdateDiagnosticReport Diagnose()
    {
        var pendingReasons = DetectPendingReboots();
        var (updatesPaused, pauseExpiry) = DetectPauseState();
        var services = WindowsSystemProbe.InspectServices(WuServices);
        var recentEvents = ReadRecentWindowsUpdateEvents(maxEvents: 15);

        var anomalies = new List<string>();
        var recommendedRuleIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var svc in services)
        {
            if (svc.Exists && svc.StartMode.Equals("Disabled", StringComparison.OrdinalIgnoreCase))
            {
                anomalies.Add($"Windows Update service '{svc.ServiceName}' ({svc.DisplayName}) is set to Disabled.");
                recommendedRuleIds.Add("WUP-SVC-HEALTH-001");
            }
        }

        if (pendingReasons.Count > 0)
        {
            anomalies.Add($"Pending system restart markers present: {string.Join(", ", pendingReasons)}.");
        }

        foreach (var ev in recentEvents)
        {
            var msg = ev.Message;
            if (msg.Contains("0x8007000D", StringComparison.OrdinalIgnoreCase) ||
                msg.Contains("0x80242006", StringComparison.OrdinalIgnoreCase) ||
                msg.Contains("0x80070002", StringComparison.OrdinalIgnoreCase))
            {
                anomalies.Add($"Detected Windows Update cache/metadata error in event log (Event {ev.EventId}).");
                recommendedRuleIds.Add("WUP-RESET-CACHE-002");
            }

            if (msg.Contains("0x800f0831", StringComparison.OrdinalIgnoreCase) ||
                msg.Contains("0x800f081f", StringComparison.OrdinalIgnoreCase))
            {
                anomalies.Add($"Detected Servicing/Component Store error in event log (Event {ev.EventId}).");
                recommendedRuleIds.Add("REP-DISM-RESTORE-002");
                recommendedRuleIds.Add("REP-SFC-SCAN-003");
            }
        }

        return new WindowsUpdateDiagnosticReport
        {
            CapturedAtUtc = DateTimeOffset.UtcNow,
            PendingRebootDetected = pendingReasons.Count > 0,
            PendingRebootReasons = pendingReasons,
            UpdatesPaused = updatesPaused,
            PauseExpiryDescription = pauseExpiry,
            Services = services,
            RecentEvents = recentEvents,
            DetectedAnomalies = anomalies.Distinct().ToList(),
            RecommendedRepairRuleIds = recommendedRuleIds.ToList()
        };
    }

    public static IReadOnlyList<string> DetectPendingReboots()
    {
        var reasons = new List<string>();
        try
        {
            using var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);

            using (var wu = hklm.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired"))
            {
                if (wu is not null)
                    reasons.Add("Windows Update RebootRequired");
            }

            using (var cbs = hklm.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing\RebootPending"))
            {
                if (cbs is not null)
                    reasons.Add("Component Based Servicing RebootPending");
            }

            using (var sm = hklm.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Session Manager"))
            {
                if (sm?.GetValue("PendingFileRenameOperations") is string[] pendingOps && pendingOps.Length > 0)
                    reasons.Add($"PendingFileRenameOperations ({pendingOps.Length} entries)");
            }

            using (var vol = hklm.OpenSubKey(@"SOFTWARE\Microsoft\Updates"))
            {
                if (vol?.GetValue("UpdateExeVolatile") is int v && v != 0)
                    reasons.Add("UpdateExeVolatile");
            }
        }
        catch
        {
            // Skip inaccessible keys.
        }

        return reasons;
    }

    private static (bool Paused, string? Description) DetectPauseState()
    {
        try
        {
            using var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var ux = hklm.OpenSubKey(@"SOFTWARE\Microsoft\WindowsUpdate\UX\Settings");
            var expiryStr = ux?.GetValue("PauseUpdatesExpiryTime")?.ToString();
            if (!string.IsNullOrWhiteSpace(expiryStr) &&
                DateTimeOffset.TryParse(expiryStr, out var expiry) &&
                expiry > DateTimeOffset.UtcNow)
            {
                return (true, $"Paused until {expiry.ToLocalTime():yyyy-MM-dd HH:mm}");
            }
        }
        catch
        {
            // Ignore.
        }

        return (false, null);
    }

    private static IReadOnlyList<WindowsUpdateEventEntry> ReadRecentWindowsUpdateEvents(int maxEvents)
    {
        var events = new List<WindowsUpdateEventEntry>();
        try
        {
            var query = new EventLogQuery("Microsoft-Windows-WindowsUpdateClient/Operational", PathType.LogName)
            {
                ReverseDirection = true
            };

            using var reader = new EventLogReader(query);
            for (int i = 0; i < maxEvents; i++)
            {
                using var record = reader.ReadEvent();
                if (record is null)
                    break;

                string message;
                try
                {
                    message = record.FormatDescription() ?? $"WindowsUpdateClient Event {record.Id}";
                }
                catch
                {
                    message = $"WindowsUpdateClient Event {record.Id}";
                }

                events.Add(new WindowsUpdateEventEntry
                {
                    TimestampUtc = record.TimeCreated?.ToUniversalTime() ?? DateTimeOffset.UtcNow,
                    EventId = record.Id,
                    Level = record.LevelDisplayName ?? record.Level?.ToString() ?? "Information",
                    Message = message.Length > 240 ? message[..240] + "..." : message
                });
            }
        }
        catch
        {
            // Event log channel may be restricted or unavailable in minimal environments.
        }

        return events;
    }
}
