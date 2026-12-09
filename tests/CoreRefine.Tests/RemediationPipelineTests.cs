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

public sealed class RemediationPipelineTests : IDisposable
{
    private readonly string _dbDir;
    private readonly string _dbPath;

    public RemediationPipelineTests()
    {
        _dbDir = Path.Combine(Path.GetTempPath(), $"CoreRefine_Pipe_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_dbDir);
        _dbPath = Path.Combine(_dbDir, "pipeline.db");
    }

    [Fact]
    public async Task RunAsync_InDryRunMode_ExecutesAll8StagesAndLogsToSqlite()
    {
        var rule = new DiagnosticRule
        {
            Id = "CLN-TEMP-USER-001",
            Title = "User Temporary Files",
            Category = RuleCategory.Cleaner,
            Description = "Test temp",
            DetectionCriteria = "Test",
            SourceReferences = ["https://learn.microsoft.com/"],
            WindowsCompatibility = new WindowsCompatibility { MinBuild = 19045 },
            RiskLevel = RiskLevel.Low,
            RequiresAdmin = false,
            ExecutionMethod = AllowlistedExecutionMethod.CleanAllowlistedTempDirectory,
            ExecutionEnabled = false,
            ValidationStatus = ValidationStatus.DocumentedCandidate,
            Reversible = false,
            PotentialSideEffects = "None",
            RecoveryProcedure = "Quarantine",
            VerificationMethod = "Re-scan"
        };

        var store = new SqliteOperationHistoryStore(_dbPath);
        var pipeline = new RemediationPipeline(
            new FakeEvidenceCollector(),
            new DefaultIssueDetector(),
            new SafetyValidator(),
            new DryRunBackupCoordinator(),
            new SafeRuleExecutor(),
            store);

        var approved = new HashSet<string> { rule.Id };
        var report = await pipeline.RunAsync([rule], OperationMode.DryRun, approved);

        Assert.Single(report.Recommendations);
        Assert.Single(report.ExecutionResults);
        Assert.True(report.ExecutionResults[0].Succeeded);
        Assert.False(report.ExecutionResults[0].WasSkipped);
        Assert.True(report.ExecutionResults[0].VerificationPassed);

        var persisted = await store.GetRecentOperationsAsync();
        Assert.Single(persisted);
        Assert.Equal(OperationMode.DryRun, persisted[0].Mode);
    }

    [Fact]
    public async Task RunAsync_InLiveMode_BlocksUnvalidatedRuleExecution()
    {
        var rule = new DiagnosticRule
        {
            Id = "REP-DISM-RESTORE-002",
            Title = "DISM RestoreHealth",
            Category = RuleCategory.SystemRepair,
            Description = "DISM",
            DetectionCriteria = "Test",
            SourceReferences = ["https://learn.microsoft.com/"],
            WindowsCompatibility = new WindowsCompatibility { MinBuild = 19045 },
            RiskLevel = RiskLevel.Moderate,
            RequiresAdmin = true,
            ExecutionMethod = AllowlistedExecutionMethod.RunDismRestoreHealth,
            ExecutionEnabled = false,
            ValidationStatus = ValidationStatus.DocumentedCandidate,
            Reversible = false,
            PotentialSideEffects = "Servicing",
            RecoveryProcedure = "CBS.log",
            VerificationMethod = "DISM /ScanHealth"
        };

        var store = new SqliteOperationHistoryStore(_dbPath);
        var pipeline = new RemediationPipeline(
            new FakeEvidenceCollector(),
            new DefaultIssueDetector(),
            new SafetyValidator(),
            new DryRunBackupCoordinator(),
            new SafeRuleExecutor(),
            store);

        var report = await pipeline.RunAsync([rule], OperationMode.Live, new HashSet<string> { rule.Id });

        Assert.Single(report.ExecutionResults);
        Assert.False(report.ExecutionResults[0].Succeeded);
        Assert.True(report.ExecutionResults[0].WasSkipped);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_dbDir))
            Directory.Delete(_dbDir, recursive: true);
    }

    private sealed class FakeEvidenceCollector : ISystemEvidenceCollector
    {
        public Task<SystemEvidenceSnapshot> CollectAsync(
            IReadOnlyList<DiagnosticRule> rules,
            CancellationToken cancellationToken = default)
        {
            return Task.FromResult(new SystemEvidenceSnapshot
            {
                CapturedAtUtc = DateTimeOffset.UtcNow,
                Os = new OsEnvironmentInfo
                {
                    Edition = "Professional",
                    BuildNumber = 26200,
                    VersionString = "Windows 11 Pro (Build 26200)",
                    Architecture = "X64",
                    IsElevated = false,
                    IsDomainJoined = false,
                    IsMdmEnrolled = false,
                    HasWindowsUpdatePolicyOverride = false
                },
                Hardware = new HardwareSummary
                {
                    MachineName = "TEST-PC",
                    CpuName = "Test CPU",
                    LogicalProcessors = 8,
                    TotalMemoryBytes = 16L * 1024 * 1024 * 1024,
                    AvailableMemoryBytes = 8L * 1024 * 1024 * 1024,
                    SystemUptime = TimeSpan.FromHours(4)
                },
                Drives = [],
                Services = [],
                FileScans =
                [
                    new FileScanSummary
                    {
                        RuleId = "CLN-TEMP-USER-001",
                        Label = "User Temporary Files",
                        ResolvedPath = @"C:\Users\Test\AppData\Local\Temp",
                        DirectoryExists = true,
                        AccessDenied = false,
                        TotalFilesInspected = 5,
                        EligibleFilesCount = 3,
                        EligibleBytes = 4096,
                        RecentFilesSkippedCount = 2,
                        ReparsePointsSkippedCount = 0
                    }
                ],
                RegistryProbes = []
            });
        }
    }
}
