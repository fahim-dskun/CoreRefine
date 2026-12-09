using System.Text.Json;
using CoreRefine.Core.Interfaces;
using CoreRefine.Core.Models;

namespace CoreRefine.Diagnostics;

public sealed class SystemSnapshotService(
    IOperationHistoryStore historyStore,
    RegistryDiagnosticsService registryDiagnostics)
{
    private static readonly JsonSerializerOptions PrettyJsonOptions = new()
    {
        WriteIndented = true
    };

    public async Task<SystemConfigurationSnapshot> CaptureAndSaveSnapshotAsync(
        string label,
        IReadOnlyList<DiagnosticRule> rules,
        CancellationToken cancellationToken = default)
    {
        var os = WindowsSystemProbe.CollectOsEnvironment();
        var services = WindowsSystemProbe.InspectServices(["wuauserv", "bits", "UsoSvc", "WaaSMedicSvc", "cryptsvc", "WinDefend", "mpssvc"]);

        var findings = registryDiagnostics.RunTargetedAudit(rules, os);
        var backups = findings
            .Where(f => f.Category != "OrphanedUninstallAudit")
            .Select(f => new RegistryBackupEntry
            {
                Hive = f.Hive,
                SubKey = f.SubKey,
                ValueName = f.ValueName == "(Default)" ? string.Empty : f.ValueName,
                ExistedBefore = f.Exists,
                ValueKind = f.ValueKind,
                SerializedValue = f.CurrentValue,
                ProposedValue = f.ProposedValue
            })
            .ToList();

        var snapshot = new SystemConfigurationSnapshot
        {
            Id = Guid.NewGuid(),
            CreatedAtUtc = DateTimeOffset.UtcNow,
            Label = string.IsNullOrWhiteSpace(label) ? $"Snapshot {DateTimeOffset.Now:yyyy-MM-dd HH:mm}" : label,
            Os = os,
            CapturedRegistryValues = backups,
            CapturedServices = services,
            LimitationsNote = "Configuration snapshot captures tracked registry values, types, existence flags, and core service states. It is not a full disk image or Volume Shadow Copy backup."
        };

        await historyStore.SaveSnapshotAsync(snapshot, cancellationToken);
        return snapshot;
    }

    public static async Task ExportDiagnosticReportAsync(
        string outputPath,
        object reportPayload,
        CancellationToken cancellationToken = default)
    {
        var dir = Path.GetDirectoryName(outputPath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        await using var stream = File.Create(outputPath);
        await JsonSerializer.SerializeAsync(stream, reportPayload, PrettyJsonOptions, cancellationToken);
    }
}
