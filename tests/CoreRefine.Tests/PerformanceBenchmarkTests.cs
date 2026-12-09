using System.Diagnostics;
using CoreRefine.Core;
using CoreRefine.Core.Models;
using CoreRefine.Diagnostics;
using CoreRefine.Rules;
using Xunit;
using Xunit.Abstractions;

namespace CoreRefine.Tests;

public sealed class PerformanceBenchmarkTests(ITestOutputHelper output)
{
    [Fact]
    public async Task Benchmark_CatalogLoad_HostQuickScan_And_SyntheticDeepScan()
    {
        var catalogPath = Path.Combine(AppContext.BaseDirectory, "rules", "core-rules.v1.json");
        var sw = Stopwatch.StartNew();
        var catalog = await new JsonRuleCatalogProvider(catalogPath).LoadCatalogAsync();
        long catalogLoadMs = sw.ElapsedMilliseconds;

        var scanner = new AdvancedSystemScanner(new ApplicationInventoryCollector(), new StartupManagerProbe());

        sw.Restart();
        var quickResult = await scanner.ScanAsync(new ScanRequest { Mode = ScanMode.Quick }, catalog.Rules);
        long quickScanMs = sw.ElapsedMilliseconds;

        int hostFiles = quickResult.FolderSummaries.Sum(f => f.TotalFilesInspected);
        long routineBytes = quickResult.FolderSummaries.Sum(f => f.RecommendedBytes);
        long optionalBytes = quickResult.FolderSummaries.Sum(f => f.OptionalBytes);

        // Keep the scanner workload and the isolated duplicate pass separate.
        var syntheticDir = Path.Combine(Path.GetTempPath(), $"CoreRefine_Bench_{Guid.NewGuid():N}");
        Directory.CreateDirectory(syntheticDir);
        try
        {
            byte[] payloadA = new byte[70 * 1024];
            byte[] payloadB = new byte[70 * 1024];
            new Random(1).NextBytes(payloadA);
            new Random(2).NextBytes(payloadB);

            for (int i = 0; i < 200; i++)
            {
                var file = Path.Combine(syntheticDir, $"item_{i:D4}.tmp");
                File.WriteAllBytes(file, i % 10 == 0 ? payloadA : payloadB);
                File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddDays(-3));
            }

            var scan = new ScanRequest
            {
                Mode = ScanMode.Custom,
                CustomPaths = [syntheticDir],
                IncludeDuplicateAnalysis = true,
                LargeFileThresholdBytes = 4096
            };
            var scanTimes = new List<long>();
            var duplicateTimes = new List<long>();
            for (int run = 0; run < 3; run++)
            {
                sw.Restart();
                var deepResult = await scanner.ScanAsync(scan, []);
                scanTimes.Add(sw.ElapsedMilliseconds);
                Assert.False(deepResult.WasCancelled);
                Assert.Equal(2, deepResult.StorageAnalysis?.DuplicateGroups.Count);

                var files = new DirectoryInfo(syntheticDir).GetFiles();
                sw.Restart();
                var duplicates = DuplicateFileAnalyzer.FindDuplicates(files);
                duplicateTimes.Add(sw.ElapsedMilliseconds);
                Assert.Equal(2, duplicates.Count);
            }

            long workingSetMb = Process.GetCurrentProcess().WorkingSet64 / (1024 * 1024);

            output.WriteLine($"Catalog load ({catalog.Rules.Count} rules): {catalogLoadMs} ms");
            output.WriteLine($"Host Quick Scan: {quickScanMs} ms | Files: {hostFiles} | Routine Safe: {routineBytes / (1024.0 * 1024.0):F2} MB | Optional Caches: {optionalBytes / (1024.0 * 1024.0):F2} MB | Apps: {quickResult.Applications.Count} | Startup: {quickResult.StartupEntries.Count}");
            output.WriteLine($"Synthetic 200-file (70 KB each) Custom+Duplicate Scan: {string.Join(", ", scanTimes)} ms");
            output.WriteLine($"Duplicate analyzer only, same files: {string.Join(", ", duplicateTimes)} ms");
            output.WriteLine($"Test Process Working Set: {workingSetMb} MB");

            Assert.True(catalog.Rules.Count >= 20);
            Assert.False(quickResult.WasCancelled);
        }
        finally
        {
            if (Directory.Exists(syntheticDir))
                Directory.Delete(syntheticDir, recursive: true);
        }
    }
}
