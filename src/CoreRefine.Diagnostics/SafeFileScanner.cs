using CoreRefine.Core;
using CoreRefine.Core.Models;
using CoreRefine.Core.Safety;

namespace CoreRefine.Diagnostics;

public sealed class SafeFileScanner
{
    internal const string OptionalCleanupNote =
        "Optional / troubleshooting cleanup only (excluded from routine Quick Scan totals).";

    private readonly TimeProvider _timeProvider;

    public SafeFileScanner(TimeProvider? timeProvider = null)
    {
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public FileScanSummary ScanDirectory(
        string ruleId,
        string label,
        string pathTemplate,
        int minAgeHours,
        bool skipReparsePoints = true,
        CancellationToken cancellationToken = default,
        RuleTargetSpec? targetSpec = null)
    {
        if (ProtectedPaths.ContainsParentTraversal(pathTemplate))
        {
            return new FileScanSummary
            {
                RuleId = ruleId,
                Label = label,
                ResolvedPath = pathTemplate,
                DirectoryExists = false,
                AccessDenied = true,
                TotalFilesInspected = 0,
                EligibleFilesCount = 0,
                EligibleBytes = 0,
                RecentFilesSkippedCount = 0,
                ReparsePointsSkippedCount = 0,
                Notes = "Blocked: path template contains parent directory traversal."
            };
        }

        string expandedPath = Environment.ExpandEnvironmentVariables(pathTemplate);
        string resolvedPath;
        try
        {
            resolvedPath = Path.GetFullPath(expandedPath);
        }
        catch
        {
            resolvedPath = expandedPath;
        }

        if (ProtectedPaths.IsProtectedFilesystemPath(resolvedPath))
        {
            return new FileScanSummary
            {
                RuleId = ruleId,
                Label = label,
                ResolvedPath = resolvedPath,
                DirectoryExists = Directory.Exists(resolvedPath),
                AccessDenied = true,
                TotalFilesInspected = 0,
                EligibleFilesCount = 0,
                EligibleBytes = 0,
                RecentFilesSkippedCount = 0,
                ReparsePointsSkippedCount = 0,
                Notes = "Blocked: target falls inside a protected OS or user directory."
            };
        }

        if (!Directory.Exists(resolvedPath))
        {
            return new FileScanSummary
            {
                RuleId = ruleId,
                Label = label,
                ResolvedPath = resolvedPath,
                DirectoryExists = false,
                AccessDenied = false,
                TotalFilesInspected = 0,
                EligibleFilesCount = 0,
                EligibleBytes = 0,
                RecentFilesSkippedCount = 0,
                ReparsePointsSkippedCount = 0,
                Notes = "Directory does not exist on this system."
            };
        }

        if (skipReparsePoints && IsReparsePoint(resolvedPath))
        {
            return new FileScanSummary
            {
                RuleId = ruleId,
                Label = label,
                ResolvedPath = resolvedPath,
                DirectoryExists = true,
                AccessDenied = false,
                TotalFilesInspected = 0,
                EligibleFilesCount = 0,
                EligibleBytes = 0,
                RecentFilesSkippedCount = 0,
                ReparsePointsSkippedCount = 1,
                Notes = "Skipped: root directory is a reparse point / symbolic link."
            };
        }

        var cutoffUtc = _timeProvider.GetUtcNow().UtcDateTime - TimeSpan.FromHours(Math.Max(0, minAgeHours));
        int totalFiles = 0;
        int eligibleFiles = 0;
        long eligibleBytes = 0;
        int recentSkipped = 0;
        int reparseSkipped = 0;
        bool anyAccessDenied = false;

        var pendingDirs = new Stack<string>();
        pendingDirs.Push(resolvedPath);

        while (pendingDirs.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var currentDir = pendingDirs.Pop();

            IEnumerable<string> subDirs;
            try
            {
                subDirs = Directory.EnumerateDirectories(currentDir);
            }
            catch (UnauthorizedAccessException)
            {
                anyAccessDenied = true;
                continue;
            }
            catch (IOException)
            {
                continue;
            }

            foreach (var subDir in subDirs)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (skipReparsePoints && IsReparsePoint(subDir))
                {
                    reparseSkipped++;
                    continue;
                }

                pendingDirs.Push(subDir);
            }

            IEnumerable<string> files;
            try
            {
                files = Directory.EnumerateFiles(currentDir);
            }
            catch (UnauthorizedAccessException)
            {
                anyAccessDenied = true;
                continue;
            }
            catch (IOException)
            {
                continue;
            }

            foreach (var file in files)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (targetSpec?.MatchesFileName(file) == false ||
                    ProtectedPaths.IsProtectedCredentialOrSaveArtifact(file))
                    continue;
                try
                {
                    var info = new FileInfo(file);
                    if (skipReparsePoints && info.Attributes.HasFlag(FileAttributes.ReparsePoint))
                    {
                        reparseSkipped++;
                        continue;
                    }

                    totalFiles++;
                    if (info.LastWriteTimeUtc <= cutoffUtc)
                    {
                        eligibleFiles++;
                        eligibleBytes += info.Length;
                    }
                    else
                    {
                        recentSkipped++;
                    }
                }
                catch (UnauthorizedAccessException)
                {
                    anyAccessDenied = true;
                }
                catch (IOException)
                {
                    // Skip vanished or transient locked files during read-only inspection.
                }
            }
        }

        // Split the same way as the full scan: only classifications whose files are selected by
        // default count toward routine cleanup. Everything else is optional, including a scan
        // without a rule classification.
        var defaultClassification = targetSpec?.DefaultClassification ?? FileClassification.OptionalCleanup;
        bool routine = FileClassifier.IsSelectedByDefault(defaultClassification);

        return new FileScanSummary
        {
            RuleId = ruleId,
            Label = label,
            ResolvedPath = resolvedPath,
            DirectoryExists = true,
            AccessDenied = anyAccessDenied && totalFiles == 0,
            TotalFilesInspected = totalFiles,
            EligibleFilesCount = eligibleFiles,
            EligibleBytes = eligibleBytes,
            RecommendedBytes = routine ? eligibleBytes : 0,
            OptionalBytes = routine ? 0 : eligibleBytes,
            DefaultClassification = defaultClassification,
            RecentFilesSkippedCount = recentSkipped,
            ReparsePointsSkippedCount = reparseSkipped,
            Notes = anyAccessDenied
                ? "Partial scan: some restricted subfolders required elevation and were skipped."
                : routine ? null : OptionalCleanupNote
        };
    }

    public static bool IsReparsePoint(string path)
    {
        try
        {
            var attrs = File.GetAttributes(path);
            return attrs.HasFlag(FileAttributes.ReparsePoint);
        }
        catch
        {
            return false;
        }
    }
}
