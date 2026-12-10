using System.Collections.Concurrent;
using System.Diagnostics;
using CoreRefine.Core;
using CoreRefine.Core.Interfaces;
using CoreRefine.Core.Models;
using CoreRefine.Core.Safety;

namespace CoreRefine.Diagnostics;

public sealed class AdvancedSystemScanner(
    ApplicationInventoryCollector appInventoryCollector,
    StartupManagerProbe startupProbe) : IAdvancedScanner
{
    public async Task<AdvancedScanResult> ScanAsync(
        ScanRequest request,
        IReadOnlyList<DiagnosticRule> rules,
        IProgress<ScanProgressUpdate>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var scanId = Guid.NewGuid();
        var startedAt = DateTimeOffset.UtcNow;
        var sw = Stopwatch.StartNew();

        var applications = Array.Empty<InstalledApplicationInfo>();
        var startupEntries = Array.Empty<StartupEntryInfo>();
        var brokenShortcuts = Array.Empty<BrokenShortcutInfo>();
        var optionalFeatures = Array.Empty<OptionalFeatureInfo>();
        var potentialLeftovers = Array.Empty<ApplicationLeftoverCandidate>();
        var runningProcesses = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var folderSummaries = new ConcurrentBag<FileScanSummary>();
        var classifiedFiles = new ConcurrentBag<ClassifiedFileItem>();
        var storageCandidates = new ConcurrentBag<FileInfo>();

        try
        {
            progress?.Report(new ScanProgressUpdate
            {
                Stage = "Application & Startup Inventory",
                CurrentLocation = "Inspecting installed applications, startup entries, and running processes...",
                PercentComplete = 5,
                Elapsed = sw.Elapsed
            });

            await Task.Run(() =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                applications = appInventoryCollector.CollectInventory(out runningProcesses).ToArray();
                startupEntries = startupProbe.CollectStartupEntries().ToArray();

                if (request.Mode is ScanMode.Deep or ScanMode.Custom)
                {
                    brokenShortcuts = ShellLinkInspector.DetectBrokenShortcuts(cancellationToken).ToArray();
                    potentialLeftovers = SystemExtensionsProbe.DetectPotentialLeftovers(applications, cancellationToken).ToArray();
                }

                if (request.Mode == ScanMode.Deep)
                {
                    optionalFeatures = SystemExtensionsProbe.InspectOptionalFeatures(cancellationToken).ToArray();
                }
            }, cancellationToken);

            var cleanerRules = rules
                .Where(r => r.Category == RuleCategory.Cleaner)
                .Where(r => request.IncludedCategories is null || request.IncludedCategories.Contains(r.Category))
                .ToList();

            var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var targets = new List<(DiagnosticRule Rule, string ExpandedPath)>();

            foreach (var rule in cleanerRules)
            {
                foreach (var resolved in RulePathExpander.Expand(rule))
                {
                    string canonical;
                    try { canonical = Path.GetFullPath(resolved); } catch { canonical = resolved; }

                    if (ProtectedPaths.IsExcluded(canonical, request.ExcludedPaths))
                        continue;

                    if (seenPaths.Add(canonical))
                        targets.Add((rule, canonical));
                }
            }

            if (request.Mode == ScanMode.Custom && request.CustomPaths.Count > 0)
            {
                var customRule = new DiagnosticRule
                {
                    Id = "CUSTOM-PATH-SCAN",
                    Title = "Custom Folder Inspection",
                    Category = RuleCategory.Cleaner,
                    Description = "Read-only inspection of user-selected path.",
                    DetectionCriteria = "Custom path scan",
                    SourceReferences = ["https://learn.microsoft.com/"],
                    WindowsCompatibility = new WindowsCompatibility { MinBuild = 19045 },
                    RiskLevel = RiskLevel.Low,
                    RequiresAdmin = false,
                    ExecutionMethod = AllowlistedExecutionMethod.ReadOnlyInspection,
                    ExecutionEnabled = false,
                    ValidationStatus = ValidationStatus.DocumentedCandidate,
                    Reversible = true,
                    PotentialSideEffects = "Read-only scan; files remain untouched.",
                    RecoveryProcedure = "No mutation performed.",
                    VerificationMethod = "Compare scanned file counts and sizes.",
                    TargetSpec = new RuleTargetSpec
                    {
                        MinAgeHours = 0,
                        DefaultClassification = FileClassification.OptionalCleanup,
                        AssociatedApp = "User Selected Folder"
                    }
                };

                foreach (var customPath in request.CustomPaths)
                {
                    var expanded = Environment.ExpandEnvironmentVariables(customPath);
                    string canonical;
                    try { canonical = Path.GetFullPath(expanded); } catch { canonical = expanded; }

                    if (!ProtectedPaths.IsExcluded(canonical, request.ExcludedPaths) && seenPaths.Add(canonical))
                        targets.Add((customRule, canonical));
                }
            }

            int totalTargets = Math.Max(1, targets.Count);
            int completedTargets = 0;
            int totalFilesInspected = 0;
            long totalRecommended = 0;

            var parallelOptions = new ParallelOptions
            {
                MaxDegreeOfParallelism = Math.Clamp(request.MaxConcurrency, 1, 8),
                CancellationToken = cancellationToken
            };

            await Parallel.ForEachAsync(targets, parallelOptions, (target, ct) =>
            {
                ct.ThrowIfCancellationRequested();

                var (rule, path) = target;
                var summary = ScanSingleTarget(
                    rule,
                    path,
                    runningProcesses,
                    classifiedFiles,
                    request.Mode != ScanMode.Quick ? storageCandidates : null,
                    ct);

                folderSummaries.Add(summary);

                int inspected = Interlocked.Add(ref totalFilesInspected, summary.TotalFilesInspected);
                long recommended = Interlocked.Add(ref totalRecommended, summary.RecommendedBytes);
                int done = Interlocked.Increment(ref completedTargets);

                progress?.Report(new ScanProgressUpdate
                {
                    Stage = $"{request.Mode} Scan",
                    CurrentLocation = path,
                    PercentComplete = 10 + (int)(done / (double)totalTargets * 65.0),
                    FilesInspected = inspected,
                    EstimatedReclaimableBytes = recommended,
                    AppsDetected = applications.Length,
                    Elapsed = sw.Elapsed
                });

                return ValueTask.CompletedTask;
            });

            StorageAnalysisResult? storageAnalysis = null;
            if (request.Mode is ScanMode.Deep or ScanMode.Custom)
            {
                progress?.Report(new ScanProgressUpdate
                {
                    Stage = "Storage & Duplicate Analysis",
                    CurrentLocation = "Building directory hierarchy, file type distribution, app storage, and duplicate candidates...",
                    PercentComplete = 82,
                    FilesInspected = totalFilesInspected,
                    EstimatedReclaimableBytes = totalRecommended,
                    AppsDetected = applications.Length,
                    Elapsed = sw.Elapsed
                });

                storageAnalysis = await Task.Run(() =>
                    BuildStorageAnalysis(
                        storageCandidates,
                        classifiedFiles,
                        applications,
                        request,
                        sw.Elapsed,
                        cancellationToken),
                    cancellationToken);
            }

            progress?.Report(new ScanProgressUpdate
            {
                Stage = "Completed",
                CurrentLocation = "Scan complete.",
                PercentComplete = 100,
                FilesInspected = totalFilesInspected,
                EstimatedReclaimableBytes = totalRecommended,
                AppsDetected = applications.Length,
                Elapsed = sw.Elapsed
            });

            sw.Stop();
            return new AdvancedScanResult
            {
                ScanId = scanId,
                Mode = request.Mode,
                StartedAtUtc = startedAt,
                CompletedAtUtc = DateTimeOffset.UtcNow,
                Duration = sw.Elapsed,
                WasCancelled = false,
                FolderSummaries = folderSummaries.OrderByDescending(s => s.RecommendedBytes).ThenByDescending(s => s.OptionalBytes).ToList(),
                ClassifiedFiles = classifiedFiles.OrderByDescending(f => f.SizeBytes).Take(2000).ToList(),
                Applications = applications,
                StartupEntries = startupEntries,
                BrokenShortcuts = brokenShortcuts,
                OptionalFeatures = optionalFeatures,
                PotentialLeftovers = potentialLeftovers,
                StorageAnalysis = storageAnalysis
            };
        }
        catch (OperationCanceledException)
        {
            sw.Stop();
            return new AdvancedScanResult
            {
                ScanId = scanId,
                Mode = request.Mode,
                StartedAtUtc = startedAt,
                CompletedAtUtc = DateTimeOffset.UtcNow,
                Duration = sw.Elapsed,
                WasCancelled = true,
                FolderSummaries = folderSummaries.ToList(),
                ClassifiedFiles = classifiedFiles.Take(500).ToList(),
                Applications = applications,
                StartupEntries = startupEntries,
                BrokenShortcuts = brokenShortcuts,
                OptionalFeatures = optionalFeatures,
                PotentialLeftovers = potentialLeftovers,
                StorageAnalysis = null
            };
        }
    }

    private static FileScanSummary ScanSingleTarget(
        DiagnosticRule rule,
        string resolvedPath,
        HashSet<string> runningProcesses,
        ConcurrentBag<ClassifiedFileItem> classifiedFiles,
        ConcurrentBag<FileInfo>? storageCandidates,
        CancellationToken cancellationToken)
    {
        var defaultClassification = rule.TargetSpec?.DefaultClassification ?? FileClassification.OptionalCleanup;

        if (ProtectedPaths.IsProtectedFilesystemPath(resolvedPath))
        {
            return new FileScanSummary
            {
                RuleId = rule.Id,
                Label = rule.Title,
                ResolvedPath = resolvedPath,
                DirectoryExists = Directory.Exists(resolvedPath),
                AccessDenied = true,
                TotalFilesInspected = 0,
                EligibleFilesCount = 0,
                EligibleBytes = 0,
                RecommendedBytes = 0,
                OptionalBytes = 0,
                DefaultClassification = defaultClassification,
                RecentFilesSkippedCount = 0,
                ReparsePointsSkippedCount = 0,
                Notes = "Blocked: target falls inside a protected OS or user directory."
            };
        }

        if (!Directory.Exists(resolvedPath))
        {
            return new FileScanSummary
            {
                RuleId = rule.Id,
                Label = rule.Title,
                ResolvedPath = resolvedPath,
                DirectoryExists = false,
                AccessDenied = false,
                TotalFilesInspected = 0,
                EligibleFilesCount = 0,
                EligibleBytes = 0,
                RecommendedBytes = 0,
                OptionalBytes = 0,
                DefaultClassification = defaultClassification,
                RecentFilesSkippedCount = 0,
                ReparsePointsSkippedCount = 0,
                Notes = "Not present on this system."
            };
        }

        if (SafeFileScanner.IsReparsePoint(resolvedPath))
        {
            return new FileScanSummary
            {
                RuleId = rule.Id,
                Label = rule.Title,
                ResolvedPath = resolvedPath,
                DirectoryExists = true,
                AccessDenied = false,
                TotalFilesInspected = 0,
                EligibleFilesCount = 0,
                EligibleBytes = 0,
                RecommendedBytes = 0,
                OptionalBytes = 0,
                DefaultClassification = defaultClassification,
                RecentFilesSkippedCount = 0,
                ReparsePointsSkippedCount = 1,
                Notes = "Skipped: directory is a reparse point / symbolic link."
            };
        }

        int minAgeHours = rule.TargetSpec?.MinAgeHours ?? 48;
        var cutoffUtc = DateTime.UtcNow - TimeSpan.FromHours(Math.Max(0, minAgeHours));
        bool appIsRunning = rule.TargetSpec?.ProcessLockNames is { Count: > 0 } locks &&
                            locks.Any(l => runningProcesses.Contains(l));

        var appName = rule.TargetSpec?.AssociatedApp ?? rule.Title;

        int totalFiles = 0;
        int eligibleFiles = 0;
        long eligibleBytes = 0;
        long recommendedBytes = 0;
        long optionalBytes = 0;
        int recentSkipped = 0;
        int reparseSkipped = 0;
        bool anyAccessDenied = false;

        var stack = new Stack<string>();
        stack.Push(resolvedPath);

        var enumOpts = new EnumerationOptions
        {
            IgnoreInaccessible = true,
            ReturnSpecialDirectories = false,
            RecurseSubdirectories = false
        };

        while (stack.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var dir = stack.Pop();

            try
            {
                foreach (var sub in Directory.EnumerateDirectories(dir, "*", enumOpts))
                {
                    if (SafeFileScanner.IsReparsePoint(sub))
                    {
                        reparseSkipped++;
                        continue;
                    }
                    stack.Push(sub);
                }

                foreach (var filePath in Directory.EnumerateFiles(dir, "*", enumOpts))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    try
                    {
                        var info = new FileInfo(filePath);
                        if (info.Attributes.HasFlag(FileAttributes.ReparsePoint))
                        {
                            reparseSkipped++;
                            continue;
                        }

                        if (NativeFileMetadata.IsCloudPlaceholder(info.Attributes))
                        {
                            reparseSkipped++;
                            continue;
                        }

                        totalFiles++;
                        storageCandidates?.Add(info);

                        if (rule.TargetSpec?.MatchesFileName(filePath) == false)
                            continue;

                        if (info.LastWriteTimeUtc > cutoffUtc)
                        {
                            recentSkipped++;
                            continue;
                        }

                        var classified = FileClassifier.Classify(
                            rule.Id,
                            info.FullName,
                            info.Length,
                            new DateTimeOffset(info.LastWriteTimeUtc, TimeSpan.Zero),
                            defaultClassification,
                            appName,
                            rule.DetectionCriteria,
                            rule.PotentialSideEffects,
                            rule.Reversible,
                            appIsRunning,
                            isHardLinked: false,
                            isCloudPlaceholder: false);

                        if (classified.Classification != FileClassification.ProtectedOrActive)
                        {
                            eligibleFiles++;
                            eligibleBytes += info.Length;
                            if (classified.IsSelectedByDefault)
                                recommendedBytes += info.Length;
                            else
                                optionalBytes += info.Length;
                        }

                        classifiedFiles.Add(classified);
                    }
                    catch (UnauthorizedAccessException)
                    {
                        anyAccessDenied = true;
                    }
                    catch (IOException)
                    {
                        // Transient file lock or concurrent modification.
                    }
                }
            }
            catch (UnauthorizedAccessException)
            {
                anyAccessDenied = true;
            }
            catch (IOException)
            {
                // Transient IO error.
            }
        }

        return new FileScanSummary
        {
            RuleId = rule.Id,
            Label = rule.Title,
            ResolvedPath = resolvedPath,
            DirectoryExists = true,
            AccessDenied = anyAccessDenied && totalFiles == 0,
            TotalFilesInspected = totalFiles,
            EligibleFilesCount = eligibleFiles,
            EligibleBytes = eligibleBytes,
            RecommendedBytes = recommendedBytes,
            OptionalBytes = optionalBytes,
            DefaultClassification = defaultClassification,
            RecentFilesSkippedCount = recentSkipped,
            ReparsePointsSkippedCount = reparseSkipped,
            Notes = appIsRunning
                ? "Associated app is running. These files are protected while the app is active."
                : defaultClassification == FileClassification.OptionalCleanup
                    ? "Optional / troubleshooting cleanup only (excluded from routine Quick Scan totals)."
                    : (anyAccessDenied ? "Partial scan: restricted subfolders skipped." : null)
        };
    }

    private static StorageAnalysisResult BuildStorageAnalysis(
        ConcurrentBag<FileInfo> files,
        ConcurrentBag<ClassifiedFileItem> classified,
        InstalledApplicationInfo[] applications,
        ScanRequest request,
        TimeSpan elapsed,
        CancellationToken cancellationToken)
    {
        var drives = WindowsSystemProbe.CollectFixedDrives();
        var fileList = files.ToList();
        long totalScannedBytes = Math.Max(1, fileList.Sum(f => f.Length));

        var topDirs = fileList
            .GroupBy(f => f.DirectoryName ?? string.Empty, StringComparer.OrdinalIgnoreCase)
            .Select(g =>
            {
                long dirBytes = g.Sum(x => x.Length);
                return new DirectorySizeEntry
                {
                    FullPath = g.Key,
                    TotalBytes = dirBytes,
                    FileCount = g.Count(),
                    PercentOfTotal = Math.Round((double)dirBytes / totalScannedBytes * 100.0, 2)
                };
            })
            .OrderByDescending(d => d.TotalBytes)
            .Take(25)
            .ToList();

        var largestFiles = fileList
            .Where(f => f.Length >= request.LargeFileThresholdBytes)
            .OrderByDescending(f => f.Length)
            .Take(50)
            .Select(f => new LargeFileEntry
            {
                FullPath = f.FullName,
                SizeBytes = f.Length,
                LastModifiedUtc = new DateTimeOffset(f.LastWriteTimeUtc, TimeSpan.Zero)
            })
            .ToList();

        var extensionDist = fileList
            .GroupBy(f => string.IsNullOrEmpty(f.Extension) ? "(no extension)" : f.Extension.ToLowerInvariant())
            .Select(g => new FileTypeDistributionEntry
            {
                ExtensionGroup = g.Key,
                FileCount = g.Count(),
                TotalBytes = g.Sum(x => x.Length)
            })
            .OrderByDescending(e => e.TotalBytes)
            .Take(20)
            .ToList();

        var duplicates = request.IncludeDuplicateAnalysis
            ? DuplicateFileAnalyzer.FindDuplicates(fileList, cancellationToken: cancellationToken)
            : [];

        var appStorage = applications
            .Where(a => a.AssociatedCachePaths.Count > 0 || !string.IsNullOrWhiteSpace(a.InstallLocation))
            .Select(a =>
            {
                  var cacheRoots = a.AssociatedCachePaths.Select(DirectoryPrefix).OfType<string>().ToArray();
                  var installRoot = DirectoryPrefix(a.InstallLocation);
                  long cacheSize = 0;
                  long installSize = 0;
                  foreach (var file in fileList)
                  {
                      if (cacheRoots.Any(root => file.FullName.StartsWith(root, StringComparison.OrdinalIgnoreCase)))
                          cacheSize += file.Length;
                      else if (installRoot is not null && file.FullName.StartsWith(installRoot, StringComparison.OrdinalIgnoreCase))
                          installSize += file.Length;
                  }
                return new AppStorageEntry
                {
                      ApplicationId = a.Id,
                    ApplicationName = a.Name,
                    Kind = a.Kind.ToString(),
                    InstallBytes = installSize,
                    CacheBytes = cacheSize
                };
            })
            .Where(x => x.TotalBytes > 0)
            .OrderByDescending(x => x.TotalBytes)
            .Take(25)
            .ToList();

        long recommended = classified.Where(c => c.IsSelectedByDefault).Sum(c => c.SizeBytes);
        long optional = classified.Where(c => !c.IsSelectedByDefault && c.Classification != FileClassification.ProtectedOrActive).Sum(c => c.SizeBytes);

        return new StorageAnalysisResult
        {
            AnalyzedAtUtc = DateTimeOffset.UtcNow,
            Elapsed = elapsed,
            Drives = drives,
            TopDirectories = topDirs,
            LargestFiles = largestFiles,
            FileTypeDistribution = extensionDist,
            DuplicateGroups = duplicates,
            ApplicationStorage = appStorage,
            TotalRecommendedRecoverableBytes = recommended,
            TotalOptionalRecoverableBytes = optional
        };
    }

    private static string? DirectoryPrefix(string? path) =>
        string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path)
            ? null
            : Path.EndsInDirectorySeparator(path) ? path : path + Path.DirectorySeparatorChar;
}
