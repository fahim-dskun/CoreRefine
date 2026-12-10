using CoreRefine.Core;
using CoreRefine.Core.Interfaces;
using CoreRefine.Core.Models;

namespace CoreRefine.Diagnostics;

public sealed class SystemEvidenceCollector(SafeFileScanner fileScanner) : ISystemEvidenceCollector
{
    private static readonly string[] CoreDiagnosticServices =
    [
        "wuauserv",
        "bits",
        "UsoSvc",
        "WaaSMedicSvc",
        "cryptsvc",
        "WinDefend",
        "mpssvc"
    ];

    public Task<SystemEvidenceSnapshot> CollectAsync(
        IReadOnlyList<DiagnosticRule> rules,
        CancellationToken cancellationToken = default)
    {
        return Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();

            var os = WindowsSystemProbe.CollectOsEnvironment();
            var hardware = WindowsSystemProbe.CollectHardwareSummary();
            var drives = WindowsSystemProbe.CollectFixedDrives();

            var serviceNames = new HashSet<string>(CoreDiagnosticServices, StringComparer.OrdinalIgnoreCase);
            foreach (var rule in rules)
            {
                if (rule.TargetSpec?.Services is null)
                    continue;
                foreach (var svc in rule.TargetSpec.Services)
                    serviceNames.Add(svc);
            }

            var services = WindowsSystemProbe.InspectServices(serviceNames);

            var fileScans = new List<FileScanSummary>();
            var registryProbes = new List<RegistryProbeResult>();

            foreach (var rule in rules)
            {
                cancellationToken.ThrowIfCancellationRequested();

                foreach (var expanded in RulePathExpander.Expand(rule))
                {
                    var scan = fileScanner.ScanDirectory(
                        rule.Id,
                        rule.Title,
                        expanded,
                        rule.TargetSpec?.MinAgeHours ?? 48,
                        rule.TargetSpec?.SkipReparsePoints ?? true,
                        rule.TargetSpec?.DefaultClassification ?? FileClassification.OptionalCleanup,
                        cancellationToken);

                    fileScans.Add(scan);
                }

                if (!string.IsNullOrWhiteSpace(rule.TargetSpec?.RegistryHive) &&
                    !string.IsNullOrWhiteSpace(rule.TargetSpec?.RegistrySubKey))
                {
                    var probe = WindowsRegistryProbe.ProbeValue(
                        rule.Id,
                        rule.TargetSpec.RegistryHive,
                        rule.TargetSpec.RegistrySubKey,
                        rule.TargetSpec.RegistryValueName ?? string.Empty,
                        os.IsManagedDevice);

                    registryProbes.Add(probe);
                }

                if (rule.TargetSpec?.RegistryTargets is { Count: > 0 } targets)
                {
                    foreach (var target in targets)
                        registryProbes.Add(WindowsRegistryProbe.ProbeValue(
                            rule.Id, target.Hive, target.SubKey, target.ValueName, os.IsManagedDevice));
                }
            }

            return new SystemEvidenceSnapshot
            {
                CapturedAtUtc = DateTimeOffset.UtcNow,
                Os = os,
                Hardware = hardware,
                Drives = drives,
                Services = services,
                FileScans = fileScans,
                RegistryProbes = registryProbes
            };
        }, cancellationToken);
    }
}
