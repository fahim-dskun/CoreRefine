using CoreRefine.Core;
using CoreRefine.Core.Interfaces;
using CoreRefine.Core.Models;

namespace CoreRefine.Diagnostics;

public sealed class DefaultIssueDetector : IIssueDetector
{
    public IReadOnlyList<DetectedIssue> IdentifyIssues(
        IReadOnlyList<DiagnosticRule> rules,
        SystemEvidenceSnapshot evidence)
    {
        var issues = new List<DetectedIssue>();
        var scanByRule = evidence.FileScans
            .GroupBy(s => s.RuleId, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);
        var regByRule = evidence.RegistryProbes
            .GroupBy(r => r.RuleId, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.ToArray(), StringComparer.OrdinalIgnoreCase);

        foreach (var rule in rules)
        {
            if (scanByRule.TryGetValue(rule.Id, out var scans))
            {
                int totalEligible = scans.Sum(s => s.EligibleFilesCount);
                long recommendedBytes = scans.Sum(s => s.RecommendedBytes);
                long optionalBytes = scans.Sum(s => s.OptionalBytes);
                int totalRecent = scans.Sum(s => s.RecentFilesSkippedCount);
                bool anyDenied = scans.All(s => s.AccessDenied) && totalEligible == 0;

                if (anyDenied)
                {
                    issues.Add(new DetectedIssue
                    {
                        RuleId = rule.Id,
                        Title = rule.Title,
                        Category = rule.Category,
                        EvidenceSummary = $"Access restricted at '{scans[0].ResolvedPath}'. Elevation required for full inspection."
                    });
                }
                else if (totalEligible > 0)
                {
                    string summary = recommendedBytes > 0
                        ? $"Found {totalEligible:N0} aged file(s): {FormatBytes(recommendedBytes)} routine reclaimable across {scans.Count(s => s.DirectoryExists)} location(s). Skipped {totalRecent:N0} recent files."
                        : $"Found {totalEligible:N0} optional/troubleshooting file(s) ({FormatBytes(optionalBytes)}). Not selected for routine cleanup.";

                    issues.Add(new DetectedIssue
                    {
                        RuleId = rule.Id,
                        Title = rule.Title,
                        Category = rule.Category,
                        EstimatedReclaimableBytes = recommendedBytes,
                        EvidenceSummary = summary
                    });
                }
                continue;
            }

            if (regByRule.TryGetValue(rule.Id, out var probes))
            {
                if (rule.TargetSpec?.RegistryTargets is { Count: > 0 } targets)
                {
                    var details = new List<string>();
                    foreach (var target in targets)
                    {
                        var current = probes.FirstOrDefault(probe =>
                            probe.Hive.Equals(target.Hive, StringComparison.OrdinalIgnoreCase) &&
                            probe.SubKey.Equals(target.SubKey, StringComparison.OrdinalIgnoreCase) &&
                            probe.ValueName.Equals(target.ValueName, StringComparison.OrdinalIgnoreCase));
                        string state = current?.PolicyManagedNote ??
                            (current is { Exists: true } ? current.CurrentValue ?? "Unknown" : "Windows default");
                        details.Add($"{target.ValueName}: {state}");
                    }
                    issues.Add(new DetectedIssue
                    {
                        RuleId = rule.Id,
                        Title = rule.Title,
                        Category = rule.Category,
                        EvidenceSummary = string.Join(" • ", details)
                    });
                    continue;
                }

                var reg = probes[0];
                string stateText = reg.Exists
                    ? $"Current value: {reg.CurrentValue} ({reg.ValueKind})."
                    : "Registry value currently not set (Windows default).";

                if (rule.TargetSpec?.DesiredDword is int desired &&
                    (!reg.Exists || reg.CurrentValue != desired.ToString()))
                {
                    issues.Add(new DetectedIssue
                    {
                        RuleId = rule.Id,
                        Title = rule.Title,
                        Category = rule.Category,
                        EvidenceSummary = $"{stateText} Differs from optional configuration target ({desired})."
                    });
                }
                else if (rule.TargetSpec?.DesiredString is string desiredString &&
                         (!reg.Exists || !string.Equals(reg.CurrentValue, desiredString, StringComparison.Ordinal)))
                {
                    issues.Add(new DetectedIssue
                    {
                        RuleId = rule.Id,
                        Title = rule.Title,
                        Category = rule.Category,
                        EvidenceSummary = $"{stateText} Differs from optional configuration target ({desiredString})."
                    });
                }
                continue;
            }

            if (rule.Category == RuleCategory.WindowsUpdate && rule.TargetSpec?.Services is { Count: > 0 } targetSvcs)
            {
                var disabled = evidence.Services
                    .Where(s => targetSvcs.Contains(s.ServiceName, StringComparer.OrdinalIgnoreCase))
                    .Where(s => s.Exists && s.StartMode.Equals("Disabled", StringComparison.OrdinalIgnoreCase))
                    .ToList();

                if (disabled.Count > 0)
                {
                    issues.Add(new DetectedIssue
                    {
                        RuleId = rule.Id,
                        Title = rule.Title,
                        Category = rule.Category,
                        EvidenceSummary = $"Critical update services disabled: {string.Join(", ", disabled.Select(d => d.ServiceName))}."
                    });
                }
            }
        }

        return issues;
    }

    public static string FormatBytes(long bytes)
    {
        if (bytes < 1024) return $"{bytes} B";
        double kb = bytes / 1024.0;
        if (kb < 1024) return $"{kb:F1} KB";
        double mb = kb / 1024.0;
        if (mb < 1024) return $"{mb:F1} MB";
        double gb = mb / 1024.0;
        return $"{gb:F2} GB";
    }
}
