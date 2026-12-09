using CoreRefine.Core;
using CoreRefine.Core.Engine;
using CoreRefine.Core.Interfaces;
using CoreRefine.Core.Models;
using CoreRefine.Core.Safety;
using CoreRefine.Diagnostics;
using CoreRefine.Storage;
using Microsoft.Data.Sqlite;
using Xunit;

namespace CoreRefine.Tests;

public sealed class ExecutionAndRollbackTests : IDisposable
{
    private readonly string _sandbox;
    private readonly string _dbPath;

    public ExecutionAndRollbackTests()
    {
        _sandbox = Path.Combine(Path.GetTempPath(), $"CoreRefine_Exec_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_sandbox);
        _dbPath = Path.Combine(_sandbox, "exec_test.db");
    }

    [Fact]
    public async Task LiveRegistryChange_PartialFailure_AutomaticallyRollsBackPriorChanges()
    {
        var fakeReg = new InMemoryRegistryWriter(failOnValueName: "FailKey");
        fakeReg.Seed("HKEY_CURRENT_USER", @"Software\TestApp", "FirstKey", "DWord", "1");

        var rule = new DiagnosticRule
        {
            Id = "TEST-REG-ROLLBACK",
            Title = "Multi-key rollback test",
            Category = RuleCategory.Gaming,
            Description = "Test",
            DetectionCriteria = "Test",
            SourceReferences = ["https://learn.microsoft.com/"],
            WindowsCompatibility = new WindowsCompatibility { MinBuild = 19045 },
            RiskLevel = RiskLevel.Low,
            RequiresAdmin = false,
            ExecutionMethod = AllowlistedExecutionMethod.SetRegistryDword,
            ExecutionEnabled = true,
            ValidationStatus = ValidationStatus.ProductionReady,
            Reversible = true,
            PotentialSideEffects = "None",
            RecoveryProcedure = "Restore",
            VerificationMethod = "Verify",
            TargetSpec = new RuleTargetSpec
            {
                RegistryTargets =
                [
                    new RegistryTargetEntry { Hive = "HKEY_CURRENT_USER", SubKey = @"Software\TestApp", ValueName = "FirstKey", DesiredDword = 0 },
                    new RegistryTargetEntry { Hive = "HKEY_CURRENT_USER", SubKey = @"Software\TestApp", ValueName = "FailKey", DesiredDword = 0 }
                ]
            }
        };

        var store = new SqliteOperationHistoryStore(_dbPath);
        var backupCoord = new DryRunBackupCoordinator(fakeReg);
        var executor = new SafeRuleExecutor(null, fakeReg, new AllowlistedCommandRunner());

        var safety = new SafetyValidator().Validate(rule, CreateOs());
        var recovery = await backupCoord.PrepareRecoveryAsync(Guid.NewGuid(), rule, OperationMode.Live);

        var result = await executor.ExecuteAsync(rule, OperationMode.Live, safety, recovery);

        Assert.False(result.Succeeded);
        Assert.Equal(OperationStatus.RolledBack, result.Status);
        // FirstKey must have been rolled back from 0 to original "1"
        Assert.Equal("1", fakeReg.Get("HKEY_CURRENT_USER", @"Software\TestApp", "FirstKey"));
        await store.InitializeAsync();
    }

    [Fact]
    public async Task LiveQuarantine_HandlesPartialFailureWithLockedFile_AndTracksSameVolumeBytes()
    {
        var cleanDir = Path.Combine(_sandbox, "CleanTarget");
        var quarantineDir = Path.Combine(_sandbox, "Quarantine");
        Directory.CreateDirectory(cleanDir);

        var eligibleFile = Path.Combine(cleanDir, "aged.tmp");
        var lockedFile = Path.Combine(cleanDir, "locked.tmp");
        await File.WriteAllBytesAsync(eligibleFile, new byte[4096]);
        await File.WriteAllBytesAsync(lockedFile, new byte[2048]);
        File.SetLastWriteTimeUtc(eligibleFile, DateTime.UtcNow.AddDays(-5));
        File.SetLastWriteTimeUtc(lockedFile, DateTime.UtcNow.AddDays(-5));

        var store = new SqliteOperationHistoryStore(_dbPath);
        var quarantine = new QuarantineService(store, quarantineDir);

        var rule = new DiagnosticRule
        {
            Id = "TEST-Q-PARTIAL",
            Title = "Quarantine partial failure test",
            Category = RuleCategory.Cleaner,
            Description = "Test",
            DetectionCriteria = "Test",
            SourceReferences = ["https://learn.microsoft.com/"],
            WindowsCompatibility = new WindowsCompatibility { MinBuild = 19045 },
            RiskLevel = RiskLevel.Low,
            RequiresAdmin = false,
            ExecutionMethod = AllowlistedExecutionMethod.QuarantineClassifiedFiles,
            ExecutionEnabled = true,
            ValidationStatus = ValidationStatus.ProductionReady,
            Reversible = true,
            PotentialSideEffects = "None",
            RecoveryProcedure = "Quarantine",
            VerificationMethod = "Verify",
            TargetSpec = new RuleTargetSpec { PathTemplate = cleanDir, MinAgeHours = 48 }
        };

        var safety = new SafetyValidator().Validate(rule, CreateOs(), p => p, _ => false);
        var executor = new SafeRuleExecutor(quarantine, null, null);
        var recovery = new RecoverySnapshot
        {
            OperationId = Guid.NewGuid(),
            RuleId = rule.Id,
            CreatedAtUtc = DateTimeOffset.UtcNow,
            IsReversible = true,
            RecoveryNotes = "Test"
        };

        // Hold an exclusive lock on lockedFile while executing
        using (var lockStream = new FileStream(lockedFile, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var result = await executor.ExecuteAsync(rule, OperationMode.Live, safety, recovery);

            Assert.True(result.Succeeded);
            Assert.Equal(OperationStatus.PartialFailure, result.Status);
            Assert.False(File.Exists(eligibleFile));
            Assert.True(File.Exists(lockedFile));
            Assert.Equal(4096, result.QuarantinedBytesSameDrive);
            Assert.Equal(0, result.ReclaimedBytes);
        }
    }

    [Fact]
    public async Task OperationJournal_DetectsInterruptedOperation()
    {
        var store = new SqliteOperationHistoryStore(_dbPath);
        var opId = Guid.NewGuid();

        await store.RecordOperationAsync(new OperationHistoryRecord
        {
            Id = opId,
            TimestampUtc = DateTimeOffset.UtcNow,
            RuleId = "REP-DISM-RESTORE-002",
            RuleTitle = "DISM RestoreHealth",
            Mode = OperationMode.Live,
            Status = OperationStatus.InProgress,
            Succeeded = false,
            Summary = "Interrupted mid-operation.",
            Reversible = false
        });

        var interrupted = await store.GetInterruptedOperationsAsync();
        Assert.Single(interrupted);
        Assert.Equal(opId, interrupted[0].Id);
        Assert.Equal(OperationStatus.InProgress, interrupted[0].Status);
    }

    [Fact]
    public async Task OperationRecoveryService_UndoOperation_RestoresRegistryAndQuarantinedFiles()
    {
        var fakeReg = new InMemoryRegistryWriter();
        fakeReg.Seed("HKEY_CURRENT_USER", @"Software\TestUndo", "Enabled", "DWord", "1");

        var store = new SqliteOperationHistoryStore(_dbPath);
        var quarantineDir = Path.Combine(_sandbox, "QuarantineUndo");
        var quarantine = new QuarantineService(store, quarantineDir);
        var recoveryService = new OperationRecoveryService(store, fakeReg, quarantine);

        var opId = Guid.NewGuid();
        await store.InitializeAsync();

        // Prepare a real quarantined file matching opId
        var tempFile = Path.Combine(_sandbox, "undo_target.tmp");
        await File.WriteAllTextAsync(tempFile, "recoverable bytes");
        var qEntry = await quarantine.QuarantineFileAsync(opId, "CLN-TEST-UNDO", tempFile);
        Assert.NotNull(qEntry);
        Assert.False(File.Exists(tempFile));

        // Modify registry and record completed operation snapshot
        fakeReg.SetDword("HKEY_CURRENT_USER", @"Software\TestUndo", "Enabled", 0);
        var snapshot = new RecoverySnapshot
        {
            OperationId = opId,
            RuleId = "TEST-UNDO",
            CreatedAtUtc = DateTimeOffset.UtcNow,
            IsReversible = true,
            RecoveryNotes = "Restore original",
            RegistryBackups =
            [
                new RegistryBackupEntry
                {
                    Hive = "HKEY_CURRENT_USER",
                    SubKey = @"Software\TestUndo",
                    ValueName = "Enabled",
                    ExistedBefore = true,
                    ValueKind = "DWord",
                    SerializedValue = "1",
                    ProposedValue = "0",
                    ExpectedAppliedKind = "DWord"
                }
            ]
        };
        var record = new OperationHistoryRecord
        {
            Id = opId,
            TimestampUtc = DateTimeOffset.UtcNow,
            RuleId = "TEST-UNDO",
            RuleTitle = "Undo test",
            Mode = OperationMode.Live,
            Status = OperationStatus.Completed,
            Succeeded = true,
            Summary = "Applied change",
            Reversible = true,
            RecoveryJson = System.Text.Json.JsonSerializer.Serialize(snapshot)
        };
        await store.RecordOperationAsync(record);

        var (ok, message) = await recoveryService.UndoOperationAsync(record);

        Assert.True(ok, message);
        Assert.Equal("1", fakeReg.Get("HKEY_CURRENT_USER", @"Software\TestUndo", "Enabled"));
        Assert.True(File.Exists(tempFile));

        var recent = await store.GetRecentOperationsAsync(5);
        Assert.Equal(OperationStatus.RolledBack, recent.Single(r => r.Id == opId).Status);
    }

    [Fact]
    public async Task QuarantineService_ReconcilePendingEntry_ResolvesOrFlagsCollisionsSafely()
    {
        var store = new SqliteOperationHistoryStore(_dbPath);
        await store.InitializeAsync();
        var quarantine = new QuarantineService(store, Path.Combine(_sandbox, "QuarantineReconcile"));

        // 1. QuarantinePending where file only exists in quarantine -> resolves to Active
        var operationId = Guid.NewGuid();
        var orig1 = Path.Combine(_sandbox, "pending1.tmp");
        var quar1 = Path.Combine(_sandbox, "QuarantineReconcile", operationId.ToString("N"), "q1.tmp");
        Directory.CreateDirectory(Path.GetDirectoryName(quar1)!);
        await File.WriteAllTextAsync(quar1, "moved");

        var entry1 = new QuarantineManifestEntry
        {
            Id = Guid.NewGuid(),
            OperationId = operationId,
            RuleId = "TEST-RECONCILE",
            OriginalPath = orig1,
            QuarantinePath = quar1,
            VolumeRoot = Path.GetPathRoot(orig1) ?? @"C:\",
            SizeBytes = 5,
            QuarantinedAtUtc = DateTimeOffset.UtcNow,
            SameVolumeAsOriginal = true,
            TransferState = QuarantineTransferState.QuarantinePending
        };
        await store.RecordQuarantineEntryAsync(entry1);

        var outcome1 = await quarantine.ReconcilePendingEntryAsync(entry1);
        Assert.True(outcome1.Resolved);
        Assert.False(outcome1.HasCollision);
        Assert.False((await quarantine.ReconcilePendingEntryAsync(entry1)).Resolved);

        // 2. RestorePending where BOTH original and quarantine copies exist -> preserves both as collision
        var orig2 = Path.Combine(_sandbox, "pending2.tmp");
        var quar2 = Path.Combine(_sandbox, "QuarantineReconcile", "q2.tmp");
        await File.WriteAllTextAsync(orig2, "orig");
        await File.WriteAllTextAsync(quar2, "quar");

        var entry2 = new QuarantineManifestEntry
        {
            Id = Guid.NewGuid(),
            OperationId = Guid.NewGuid(),
            RuleId = "TEST-COLLISION",
            OriginalPath = orig2,
            QuarantinePath = quar2,
            VolumeRoot = Path.GetPathRoot(orig2) ?? @"C:\",
            SizeBytes = 4,
            QuarantinedAtUtc = DateTimeOffset.UtcNow,
            SameVolumeAsOriginal = true,
            TransferState = QuarantineTransferState.RestorePending
        };
        await store.RecordQuarantineEntryAsync(entry2);

        var outcome2 = await quarantine.ReconcilePendingEntryAsync(entry2);
        Assert.False(outcome2.Resolved);
        Assert.True(outcome2.HasCollision);
        Assert.True(File.Exists(orig2));
        Assert.True(File.Exists(quar2));
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_sandbox))
            Directory.Delete(_sandbox, recursive: true);
    }

    private static OsEnvironmentInfo CreateOs() => new()
    {
        Edition = "Professional",
        BuildNumber = 26200,
        VersionString = "Windows 11 Pro (Build 26200)",
        Architecture = "X64",
        IsElevated = false,
        IsDomainJoined = false,
        IsMdmEnrolled = false,
        HasWindowsUpdatePolicyOverride = false
    };

    private sealed class InMemoryRegistryWriter(string? failOnValueName = null) : IRegistryWriter
    {
        private readonly Dictionary<string, (string Kind, string Value)> _store = new(StringComparer.OrdinalIgnoreCase);

        private static string Key(string hive, string subKey, string name) => $"{hive}\\{subKey}\\{name}";

        public void Seed(string hive, string subKey, string name, string kind, string value)
            => _store[Key(hive, subKey, name)] = (kind, value);

        public string? Get(string hive, string subKey, string name)
            => _store.TryGetValue(Key(hive, subKey, name), out var item) ? item.Value : null;

        public RegistryBackupEntry CaptureSnapshot(string hiveName, string subKeyPath, string valueName)
        {
            bool exists = _store.TryGetValue(Key(hiveName, subKeyPath, valueName), out var item);
            return new RegistryBackupEntry
            {
                Hive = hiveName,
                SubKey = subKeyPath,
                ValueName = valueName,
                ExistedBefore = exists,
                ValueKind = exists ? item.Kind : null,
                SerializedValue = exists ? item.Value : null
            };
        }

        public (bool Exists, string? ValueKind, string? Value) ReadValue(string hiveName, string subKeyPath, string valueName)
        {
            bool exists = _store.TryGetValue(Key(hiveName, subKeyPath, valueName), out var item);
            return exists ? (true, item.Kind, item.Value) : (false, null, null);
        }

        public bool SetBinary(string hiveName, string subKeyPath, string valueName, byte[] value)
        {
            _store[Key(hiveName, subKeyPath, valueName)] = ("Binary", Convert.ToHexString(value));
            return true;
        }

        public bool SetDword(string hiveName, string subKeyPath, string valueName, int value)
        {
            if (string.Equals(valueName, failOnValueName, StringComparison.OrdinalIgnoreCase))
                return false;
            _store[Key(hiveName, subKeyPath, valueName)] = ("DWord", value.ToString());
            return true;
        }

        public bool SetString(string hiveName, string subKeyPath, string valueName, string value)
        {
            _store[Key(hiveName, subKeyPath, valueName)] = ("String", value);
            return true;
        }

        public bool DeleteValue(string hiveName, string subKeyPath, string valueName)
        {
            _store.Remove(Key(hiveName, subKeyPath, valueName));
            return true;
        }

        public bool RestoreSnapshot(RegistryBackupEntry snapshot)
        {
            if (!snapshot.ExistedBefore)
                return DeleteValue(snapshot.Hive, snapshot.SubKey, snapshot.ValueName);
            _store[Key(snapshot.Hive, snapshot.SubKey, snapshot.ValueName)] =
                (snapshot.ValueKind ?? "String", snapshot.SerializedValue ?? string.Empty);
            return true;
        }
    }
}
