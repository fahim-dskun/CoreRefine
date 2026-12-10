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

    public void Dispose()
    {
        if (Directory.Exists(_tempSandbox))
            Directory.Delete(_tempSandbox, recursive: true);
    }
}
