using CoreRefine.Core;
using CoreRefine.Core.Models;
using CoreRefine.Diagnostics;
using Xunit;

namespace CoreRefine.Tests;

public sealed class SafeFileScannerTests : IDisposable
{
    private readonly string _tempSandbox;

    public SafeFileScannerTests()
    {
        _tempSandbox = Path.Combine(Path.GetTempPath(), $"CoreRefine_Test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempSandbox);
    }

    [Fact]
    public void ScanDirectory_SeparatesAgedAndRecentFiles_WithoutModifyingFilesystem()
    {
        var oldFile = Path.Combine(_tempSandbox, "old_artifact.tmp");
        var recentFile = Path.Combine(_tempSandbox, "active_session.tmp");

        File.WriteAllBytes(oldFile, new byte[2048]);
        File.WriteAllBytes(recentFile, new byte[512]);
        File.SetLastWriteTimeUtc(oldFile, DateTime.UtcNow.AddHours(-72));
        File.SetLastWriteTimeUtc(recentFile, DateTime.UtcNow.AddMinutes(-10));

        var scanner = new SafeFileScanner();
        var summary = scanner.ScanDirectory("TEST-SCAN", "Sandbox Temp", _tempSandbox, minAgeHours: 48);

        Assert.True(summary.DirectoryExists);
        Assert.False(summary.AccessDenied);
        Assert.Equal(2, summary.TotalFilesInspected);
        Assert.Equal(1, summary.EligibleFilesCount);
        Assert.Equal(2048, summary.EligibleBytes);
        Assert.Equal(1, summary.RecentFilesSkippedCount);
        Assert.True(File.Exists(oldFile));
        Assert.True(File.Exists(recentFile));
    }

    [Theory]
    [InlineData(FileClassification.VerifiedDisposable, true)]
    [InlineData(FileClassification.RegenerableCache, true)]
    [InlineData(FileClassification.OptionalCleanup, false)]
    [InlineData(FileClassification.PotentialLeftover, false)]
    public void ScanDirectory_SplitsRoutineAndOptionalBytesByClassification(FileClassification classification, bool routine)
    {
        SeedAgedAndRecentFiles(_tempSandbox);

        var summary = new SafeFileScanner().ScanDirectory(
            "TEST-SPLIT", "Sandbox Cache", _tempSandbox, minAgeHours: 48,
            targetSpec: new RuleTargetSpec { DefaultClassification = classification });

        Assert.Equal(2048, summary.EligibleBytes);
        Assert.Equal(routine ? 2048 : 0, summary.RecommendedBytes);
        Assert.Equal(routine ? 0 : 2048, summary.OptionalBytes);
        Assert.Equal(classification, summary.DefaultClassification);
        if (routine)
            Assert.Null(summary.Notes);
        else
            Assert.StartsWith("Optional / troubleshooting cleanup only", summary.Notes);
    }

    [Fact]
    public void ScanDirectory_TreatsUnclassifiedFilesAsOptional()
    {
        SeedAgedAndRecentFiles(_tempSandbox);

        var summary = new SafeFileScanner().ScanDirectory("TEST-DEFAULT", "Sandbox", _tempSandbox, minAgeHours: 48);

        Assert.Equal(0, summary.RecommendedBytes);
        Assert.Equal(2048, summary.OptionalBytes);
    }

    [Fact]
    public async Task StartupEvidence_KeepsOptionalCachesOutOfRoutineEstimates()
    {
        var routineDir = Path.Combine(_tempSandbox, "Routine");
        var optionalDir = Path.Combine(_tempSandbox, "Optional");
        SeedAgedAndRecentFiles(routineDir);
        SeedAgedAndRecentFiles(optionalDir);
        var rules = new[]
        {
            CreateCleanerRule("TEST-ROUTINE", routineDir, FileClassification.RegenerableCache),
            CreateCleanerRule("TEST-OPTIONAL", optionalDir, FileClassification.OptionalCleanup)
        };

        var evidence = await new SystemEvidenceCollector(new SafeFileScanner()).CollectAsync(rules);
        var issues = new DefaultIssueDetector().IdentifyIssues(rules, evidence).ToDictionary(i => i.RuleId);

        var routineScan = Assert.Single(evidence.FileScans, s => s.RuleId == "TEST-ROUTINE");
        var optionalScan = Assert.Single(evidence.FileScans, s => s.RuleId == "TEST-OPTIONAL");
        Assert.Equal((2048, 0), (routineScan.RecommendedBytes, routineScan.OptionalBytes));
        Assert.Equal((0, 2048), (optionalScan.RecommendedBytes, optionalScan.OptionalBytes));

        Assert.Equal(2048, issues["TEST-ROUTINE"].EstimatedReclaimableBytes);
        Assert.Contains("routine reclaimable", issues["TEST-ROUTINE"].EvidenceSummary);
        Assert.Equal(0, issues["TEST-OPTIONAL"].EstimatedReclaimableBytes);
        Assert.Contains("Not selected for routine cleanup", issues["TEST-OPTIONAL"].EvidenceSummary);
        Assert.True(File.Exists(Path.Combine(optionalDir, "old_artifact.tmp")));
    }

    [Fact]
    public void ScanDirectory_RefusesProtectedWindowsDirectory()
    {
        var scanner = new SafeFileScanner();
        var summary = scanner.ScanDirectory("TEST-PROT", "Protected", @"C:\Windows\System32", minAgeHours: 0);

        Assert.True(summary.AccessDenied);
        Assert.Equal(0, summary.TotalFilesInspected);
        Assert.Contains("protected", summary.Notes, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ScanDirectory_CountsOnlyEligibleLogFilesAsOptional()
    {
        File.WriteAllBytes(Path.Combine(_tempSandbox, "older.LOG"), new byte[200]);
        File.WriteAllBytes(Path.Combine(_tempSandbox, "unrelated.json"), new byte[50]);
        var target = new RuleTargetSpec
        {
            AllowedFileExtensions = [".log"],
            DefaultClassification = FileClassification.OptionalCleanup
        };
        var summary = new SafeFileScanner().ScanDirectory(
            "TEST-LOG", "Logs", _tempSandbox, minAgeHours: 0, targetSpec: target);

        Assert.Equal(1, summary.EligibleFilesCount);
        Assert.Equal(200, summary.OptionalBytes);
        Assert.Equal(0, summary.RecommendedBytes);
    }

    private static void SeedAgedAndRecentFiles(string directory)
    {
        Directory.CreateDirectory(directory);
        var oldFile = Path.Combine(directory, "old_artifact.tmp");
        var recentFile = Path.Combine(directory, "active_session.tmp");
        File.WriteAllBytes(oldFile, new byte[2048]);
        File.WriteAllBytes(recentFile, new byte[512]);
        File.SetLastWriteTimeUtc(oldFile, DateTime.UtcNow.AddHours(-72));
        File.SetLastWriteTimeUtc(recentFile, DateTime.UtcNow.AddMinutes(-10));
    }

    private static DiagnosticRule CreateCleanerRule(string id, string path, FileClassification classification) => new()
    {
        Id = id,
        Title = id,
        Category = RuleCategory.Cleaner,
        Description = "Test",
        DetectionCriteria = "Test",
        SourceReferences = ["https://learn.microsoft.com/"],
        WindowsCompatibility = new WindowsCompatibility { MinBuild = 19045 },
        RiskLevel = RiskLevel.Low,
        RequiresAdmin = false,
        ExecutionMethod = AllowlistedExecutionMethod.QuarantineClassifiedFiles,
        ExecutionEnabled = false,
        ValidationStatus = ValidationStatus.DocumentedCandidate,
        Reversible = true,
        PotentialSideEffects = "None",
        RecoveryProcedure = "Restore",
        VerificationMethod = "Verify",
        TargetSpec = new RuleTargetSpec
        {
            PathTemplate = path,
            MinAgeHours = 48,
            DefaultClassification = classification
        }
    };

    public void Dispose()
    {
        if (Directory.Exists(_tempSandbox))
            Directory.Delete(_tempSandbox, recursive: true);
    }
}
