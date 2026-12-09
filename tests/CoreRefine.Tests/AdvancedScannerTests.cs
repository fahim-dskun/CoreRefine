using CoreRefine.Core;
using CoreRefine.Core.Models;
using CoreRefine.Diagnostics;
using Xunit;

namespace CoreRefine.Tests;

public sealed class AdvancedScannerTests : IDisposable
{
    private readonly string _sandbox;

    public AdvancedScannerTests()
    {
        _sandbox = Path.Combine(Path.GetTempPath(), $"CoreRefine_AdvScan_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_sandbox);
    }

    [Fact]
    public async Task ScanAsync_CustomMode_RespectsExclusionsAndBuildsStorageAnalysis()
    {
        var includedDir = Path.Combine(_sandbox, "Included");
        var excludedDir = Path.Combine(_sandbox, "Excluded");
        Directory.CreateDirectory(includedDir);
        Directory.CreateDirectory(excludedDir);

        var includedFile = Path.Combine(includedDir, "big_cache.bin");
        var excludedFile = Path.Combine(excludedDir, "skip_me.bin");
        await File.WriteAllBytesAsync(includedFile, new byte[80 * 1024]);
        await File.WriteAllBytesAsync(excludedFile, new byte[80 * 1024]);

        var scanner = new AdvancedSystemScanner(new ApplicationInventoryCollector(), new StartupManagerProbe());
        var request = new ScanRequest
        {
            Mode = ScanMode.Custom,
            CustomPaths = [includedDir, excludedDir],
            ExcludedPaths = [excludedDir],
            IncludeDuplicateAnalysis = true,
            LargeFileThresholdBytes = 32 * 1024
        };

        var result = await scanner.ScanAsync(request, []);

        Assert.False(result.WasCancelled);
        Assert.Single(result.FolderSummaries);
        Assert.Equal(includedDir, result.FolderSummaries[0].ResolvedPath);
        Assert.NotNull(result.StorageAnalysis);
        Assert.Single(result.StorageAnalysis.LargestFiles);
        Assert.Equal(includedFile, result.StorageAnalysis.LargestFiles[0].FullPath);
    }

    [Fact]
    public async Task ScanAsync_SupportsCancellation()
    {
        var scanner = new AdvancedSystemScanner(new ApplicationInventoryCollector(), new StartupManagerProbe());
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var result = await scanner.ScanAsync(new ScanRequest { Mode = ScanMode.Quick }, [], cancellationToken: cts.Token);
        Assert.True(result.WasCancelled);
    }

    public void Dispose()
    {
        if (Directory.Exists(_sandbox))
            Directory.Delete(_sandbox, recursive: true);
    }
}
