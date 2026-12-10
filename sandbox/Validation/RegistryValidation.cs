using System.Text.Json;
using CoreRefine.Core;
using CoreRefine.Core.Engine;
using CoreRefine.Core.Interfaces;
using CoreRefine.Core.Models;
using CoreRefine.Core.Safety;
using CoreRefine.Diagnostics;
using CoreRefine.Storage;
using Microsoft.Win32;

internal static class RegistryValidation
{
    internal static async Task RunAsync(string root)
    {
        const string hive = "HKEY_CURRENT_USER";
        string path = $@"Software\CoreRefine-Sandbox-{Guid.NewGuid():N}";
        using var registry = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry64);
        var writer = new WindowsRegistryWriter();

        try
        {
            using var key = registry.CreateSubKey(path);
            (string Name, object Value, RegistryValueKind Kind)[] fixtures =
            [
                ("First", -1, RegistryValueKind.DWord),
                ("Large", long.MinValue, RegistryValueKind.QWord),
                ("Binary", new byte[] { 0, 255, 2 }, RegistryValueKind.Binary),
                ("List", new[] { "first | second", "last" }, RegistryValueKind.MultiString),
                ("Expandable", @"%TEMP%\fixture", RegistryValueKind.ExpandString),
                ("", "", RegistryValueKind.String)
            ];
            foreach (var (name, value, kind) in fixtures)
            {
                key.SetValue(name, value, kind);
                var snapshot = writer.CaptureSnapshot(hive, path, name);
                var persisted = JsonSerializer.Deserialize<RegistryBackupEntry>(JsonSerializer.Serialize(snapshot))!;
                key.DeleteValue(name);
                Check(writer.RestoreSnapshot(persisted) && key.GetValueKind(name) == kind &&
                    JsonSerializer.Serialize(key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames)) ==
                    JsonSerializer.Serialize(value), $"Registry round trip differed for '{name}' ({kind}).");
            }

            var missing = writer.CaptureSnapshot(hive, path, "Missing");
            Check(!missing.ExistedBefore && writer.SetDword(hive, path, "Missing", 1) &&
                writer.RestoreSnapshot(missing) && key.GetValue("Missing") is null,
                "Restoring a missing value left the new value behind.");
            Check(!writer.RestoreSnapshot(writer.CaptureSnapshot(hive, path, "First") with
                { SerializedValue = "invalid" }) && Equals(key.GetValue("First"), -1),
                "A malformed numeric snapshot changed the registry.");

            var rule = new DiagnosticRule
            {
                Id = "SANDBOX-REGISTRY",
                Title = "Synthetic registry rollback",
                Category = RuleCategory.Gaming,
                Description = "Disposable Sandbox fixture",
                DetectionCriteria = "Synthetic",
                SourceReferences = [],
                WindowsCompatibility = new WindowsCompatibility { MinBuild = 19045 },
                RiskLevel = RiskLevel.Low,
                RequiresAdmin = false,
                ExecutionMethod = AllowlistedExecutionMethod.SetRegistryDword,
                ExecutionEnabled = true,
                ValidationStatus = ValidationStatus.ProductionReady,
                Reversible = true,
                PotentialSideEffects = "Disposable fixture only",
                RecoveryProcedure = "Restore the value snapshots.",
                VerificationMethod = "Compare registry value and type.",
                TargetSpec = new RuleTargetSpec
                {
                    RegistryTargets =
                    [
                        new() { Hive = hive, SubKey = path, ValueName = "First", DesiredDword = 10 },
                        new() { Hive = hive, SubKey = path, ValueName = "Second", DesiredDword = 20 }
                    ]
                }
            };
            var os = new OsEnvironmentInfo
            {
                Edition = "Sandbox",
                BuildNumber = Environment.OSVersion.Version.Build,
                VersionString = Environment.OSVersion.VersionString,
                Architecture = "X64",
                IsElevated = false,
                IsDomainJoined = false,
                IsMdmEnrolled = false,
                HasWindowsUpdatePolicyOverride = false
            };
            var safety = new SafetyValidator().Validate(rule, os);
            var evidence = await new SystemEvidenceCollector(new SafeFileScanner()).CollectAsync([rule]);
            var finding = new DefaultIssueDetector().IdentifyIssues([rule], evidence).Single();
            Check(evidence.RegistryProbes.Count == 2 &&
                finding.EvidenceSummary.Contains("First: -1", StringComparison.Ordinal) &&
                finding.EvidenceSummary.Contains("Second: Windows default", StringComparison.Ordinal),
                "The review did not report current values for both targets.");
            var backup = await new DryRunBackupCoordinator(writer)
                .PrepareRecoveryAsync(Guid.NewGuid(), rule, OperationMode.Live);
            var enabledExecutor = new SafeRuleExecutor(registryWriter: writer);
            var disabled = rule with { ExecutionEnabled = false };
            var denied = await enabledExecutor.ExecuteAsync(disabled, OperationMode.Live,
                new SafetyValidator().Validate(disabled, os), backup);
            Check(denied.WasSkipped && Equals(key.GetValue("First"), -1), "Disabled rule wrote a value.");

            var incomplete = await enabledExecutor.ExecuteAsync(rule, OperationMode.Live, safety,
                backup with { RegistryBackups = [backup.RegistryBackups[0]] });
            Check(!incomplete.Succeeded && Equals(key.GetValue("First"), -1), "Missing backup allowed a write.");

            var rollback = await new SafeRuleExecutor(registryWriter: new FailingWriter(writer, false))
                .ExecuteAsync(rule, OperationMode.Live, safety, backup);
            Check(rollback.Status == OperationStatus.RolledBack && !rollback.Succeeded &&
                Equals(key.GetValue("First"), -1) && key.GetValue("Second") is null,
                "A partially applied rule did not restore the original value.");

            var partial = await new SafeRuleExecutor(registryWriter: new FailingWriter(writer, true))
                .ExecuteAsync(rule, OperationMode.Live, safety, backup);
            Check(partial.Status == OperationStatus.PartialFailure && !partial.Succeeded &&
                Equals(key.GetValue("First"), 10), "A failed rollback was reported as successful.");

            var store = new SqliteOperationHistoryStore(Path.Combine(root, "undo-conflicts.db"));
            var recovery = new OperationRecoveryService(store, writer,
                new QuarantineService(store, Path.Combine(root, "UndoQuarantine")));
            var record = new OperationHistoryRecord
            {
                Id = backup.OperationId,
                RuleId = rule.Id,
                RuleTitle = rule.Title,
                TimestampUtc = DateTimeOffset.UtcNow,
                Mode = OperationMode.Live,
                Status = OperationStatus.PartialFailure,
                Succeeded = false,
                Summary = "Synthetic operation with a later user edit",
                Reversible = true,
                RecoveryJson = JsonSerializer.Serialize(backup)
            };
            await store.RecordOperationAsync(record);
            key.SetValue("First", 99, RegistryValueKind.DWord);
            Check(!(await recovery.UndoOperationAsync(record)).Succeeded && Equals(key.GetValue("First"), 99),
                "Undo overwrote a later registry edit.");
            key.SetValue("First", 10, RegistryValueKind.DWord);
            Check((await recovery.UndoOperationAsync(record)).Succeeded && Equals(key.GetValue("First"), -1),
                "Undo failed after the tested applied value was restored.");

            var diagnostics = new RegistryDiagnosticsService();
            var removable = diagnostics.RunTargetedAudit([rule], os).Single(entry => entry.ValueName == "First");
            Check(removable.CanRemove, "Current-user diagnostic value was not offered for removal.");
            var removal = diagnostics.CreateRemovalRule(removable, [rule])
                ?? throw new InvalidOperationException("Missing diagnostic removal action.");
            var pipeline = new RemediationPipeline(new SystemEvidenceCollector(new SafeFileScanner()),
                new DefaultIssueDetector(), new SafetyValidator(), new DryRunBackupCoordinator(writer),
                enabledExecutor, store);
            var approved = new HashSet<string> { removal.Id };

            key.SetValue("First", 111, RegistryValueKind.DWord);
            var stale = await pipeline.RunAsync([removal], OperationMode.Live, approved);
            Check(!stale.ExecutionResults.Single().Succeeded && Equals(key.GetValue("First"), 111),
                "A changed diagnostic value was removed using stale evidence.");
            key.SetValue("First", -1, RegistryValueKind.DWord);
            var deleted = await pipeline.RunAsync([removal], OperationMode.Live, approved);
            Check(deleted.ExecutionResults.Single().VerificationPassed && key.GetValue("First") is null,
                "Targeted registry deletion did not remove the reviewed value.");
            var removalRecord = (await store.GetRecentOperationsAsync(8)).First(entry =>
                entry.RuleId == removal.Id && entry.Status == OperationStatus.Completed);
            Check((await recovery.UndoOperationAsync(removalRecord)).Succeeded && Equals(key.GetValue("First"), -1),
                "Recovery did not restore the deleted value.");
        }
        finally
        {
            registry.DeleteSubKeyTree(path, throwOnMissingSubKey: false);
        }
    }

    private static void Check(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }

    private sealed class FailingWriter(WindowsRegistryWriter writer, bool failRestore) : IRegistryWriter
    {
        public RegistryBackupEntry CaptureSnapshot(string hive, string key, string name)
            => writer.CaptureSnapshot(hive, key, name);

        public (bool Exists, string? ValueKind, string? Value) ReadValue(string hive, string key, string name)
            => writer.ReadValue(hive, key, name);

        public bool SetBinary(string hive, string key, string name, byte[] value)
            => writer.SetBinary(hive, key, name, value);

        public bool SetDword(string hive, string key, string name, int value)
            => name != "Second" && writer.SetDword(hive, key, name, value);

        public bool SetString(string hive, string key, string name, string value)
            => writer.SetString(hive, key, name, value);

        public bool DeleteValue(string hive, string key, string name) => writer.DeleteValue(hive, key, name);

        public bool RestoreSnapshot(RegistryBackupEntry backup) => !failRestore && writer.RestoreSnapshot(backup);
    }
}
