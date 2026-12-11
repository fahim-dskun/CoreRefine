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

    [Fact]
    public async Task Benchmark_QuickVsCustom_FixedSmallAndLargeFixtures_SameMeasurementBoundaries()
    {
        var scanner = new AdvancedSystemScanner(new ApplicationInventoryCollector(), new StartupManagerProbe());
        var fileScanner = new SafeFileScanner();

        var fixtures = new (string Name, int FileCount, int SubdirCount)[]
        {
            ("Small", 200, 10),
            ("Large", 2000, 40)
        };

        foreach (var (name, fileCount, subdirCount) in fixtures)
        {
            var root = CreateFixedFixture(name, fileCount, subdirCount);
            try
            {
                var quickRule = CreateFixtureQuickRule(root);
                var quickRequest = new ScanRequest { Mode = ScanMode.Quick };
                var customNoDupRequest = new ScanRequest
                {
                    Mode = ScanMode.Custom,
                    CustomPaths = [root],
                    IncludeDuplicateAnalysis = false,
                    LargeFileThresholdBytes = 64 * 1024
                };
                var customWithDupRequest = new ScanRequest
                {
                    Mode = ScanMode.Custom,
                    CustomPaths = [root],
                    IncludeDuplicateAnalysis = true,
                    LargeFileThresholdBytes = 64 * 1024
                };

                // Warm-up pass to normalize filesystem cache and JIT before timing
                _ = fileScanner.ScanDirectory(quickRule.Id, quickRule.Title, root, minAgeHours: 0);
                _ = await scanner.ScanAsync(quickRequest, [quickRule]);

                const int runs = 3;
                var fileWalkMs = new List<long>(runs);
                var quickMs = new List<long>(runs);
                var customNoDupMs = new List<long>(runs);
                var customWithDupMs = new List<long>(runs);
                var sw = new Stopwatch();

                for (int i = 0; i < runs; i++)
                {
                    sw.Restart();
                    var fsSummary = fileScanner.ScanDirectory(quickRule.Id, quickRule.Title, root, minAgeHours: 0);
                    fileWalkMs.Add(sw.ElapsedMilliseconds);
                    Assert.Equal(fileCount, fsSummary.TotalFilesInspected);

                    sw.Restart();
                    var quickResult = await scanner.ScanAsync(quickRequest, [quickRule]);
                    quickMs.Add(sw.ElapsedMilliseconds);
                    Assert.False(quickResult.WasCancelled);
                    Assert.Equal(fileCount, quickResult.FolderSummaries.Sum(f => f.TotalFilesInspected));

                    sw.Restart();
                    var customNoDupResult = await scanner.ScanAsync(customNoDupRequest, []);
                    customNoDupMs.Add(sw.ElapsedMilliseconds);
                    Assert.False(customNoDupResult.WasCancelled);
                    Assert.Equal(fileCount, customNoDupResult.FolderSummaries.Sum(f => f.TotalFilesInspected));
                    Assert.NotNull(customNoDupResult.StorageAnalysis);

                    sw.Restart();
                    var customWithDupResult = await scanner.ScanAsync(customWithDupRequest, []);
                    customWithDupMs.Add(sw.ElapsedMilliseconds);
                    Assert.False(customWithDupResult.WasCancelled);
                    Assert.Equal(fileCount, customWithDupResult.FolderSummaries.Sum(f => f.TotalFilesInspected));
                    Assert.True(customWithDupResult.StorageAnalysis!.DuplicateGroups.Count >= 2);
                }

                output.WriteLine($"[{name} Fixture: {fileCount} files across {subdirCount} dirs]");
                output.WriteLine($"  SafeFileScanner only        : {FormatTiming(fileWalkMs)}");
                output.WriteLine($"  Quick Scan (fixture rule)   : {FormatTiming(quickMs)}");
                output.WriteLine($"  Custom Scan (no duplicates) : {FormatTiming(customNoDupMs)}");
                output.WriteLine($"  Custom Scan (+SHA-256 dups) : {FormatTiming(customWithDupMs)}");
            }
            finally
            {
                if (Directory.Exists(root))
                    Directory.Delete(root, recursive: true);
            }
        }
    }

    private static string CreateFixedFixture(string label, int fileCount, int subdirCount)
    {
        var root = Path.Combine(Path.GetTempPath(), $"CoreRefine_Perf_{label}_{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);

        var dirs = new string[subdirCount];
        for (int d = 0; d < subdirCount; d++)
        {
            dirs[d] = Path.Combine(root, $"sub_{d:D2}");
            Directory.CreateDirectory(dirs[d]);
        }

        // Fixed deterministic payloads: two repeated 70 KB payloads (above duplicate threshold) + varied 4-16 KB files
        var dupPayloadA = new byte[70 * 1024];
        var dupPayloadB = new byte[70 * 1024];
        new Random(101).NextBytes(dupPayloadA);
        new Random(202).NextBytes(dupPayloadB);

        var rng = new Random(42);
        var aged = DateTime.UtcNow.AddDays(-10);
        var recent = DateTime.UtcNow.AddMinutes(-30);

        for (int i = 0; i < fileCount; i++)
        {
            var dir = dirs[i % subdirCount];
            var ext = (i % 4) switch { 0 => ".tmp", 1 => ".log", 2 => ".cache", _ => ".dat" };
            var path = Path.Combine(dir, $"item_{i:D4}{ext}");

            byte[] content;
            if (i < 10)
            {
                content = i % 2 == 0 ? dupPayloadA : dupPayloadB;
            }
            else
            {
                content = new byte[4096 + (i % 4) * 4096];
                rng.NextBytes(content);
            }

            File.WriteAllBytes(path, content);
            File.SetLastWriteTimeUtc(path, i % 10 == 0 ? recent : aged);
        }

        return root;
    }

    private static DiagnosticRule CreateFixtureQuickRule(string targetDirectory) => new()
    {
        Id = "PERF-FIXTURE-QUICK",
        Title = "Fixed Performance Fixture",
        Category = RuleCategory.Cleaner,
        Description = "Read-only synthetic fixture target for Quick vs Custom benchmark parity.",
        DetectionCriteria = "Fixed synthetic directory",
        SourceReferences = ["https://learn.microsoft.com/"],
        WindowsCompatibility = new WindowsCompatibility { MinBuild = 19045 },
        RiskLevel = RiskLevel.Low,
        RequiresAdmin = false,
        ExecutionMethod = AllowlistedExecutionMethod.ReadOnlyInspection,
        ExecutionEnabled = false,
        ValidationStatus = ValidationStatus.DocumentedCandidate,
        Reversible = true,
        PotentialSideEffects = "None (read-only).",
        RecoveryProcedure = "None.",
        VerificationMethod = "Compare inspected file counts.",
        TargetSpec = new RuleTargetSpec
        {
            PathTemplate = targetDirectory,
            MinAgeHours = 0,
            SkipReparsePoints = true,
            DefaultClassification = FileClassification.OptionalCleanup,
            AssociatedApp = "Performance Fixture"
        }
    };

    private static string FormatTiming(List<long> samples)
    {
        var sorted = samples.OrderBy(x => x).ToList();
        long median = sorted[sorted.Count / 2];
        return $"runs=[{string.Join(", ", samples)}] ms | min={sorted[0]} ms, median={median} ms, max={sorted[^1]} ms";
    }
}
