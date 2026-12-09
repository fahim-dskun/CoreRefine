using CoreRefine.Core.Models;
using CoreRefine.Core.Safety;

namespace CoreRefine.Diagnostics;

public static class RulePathExpander
{
    public static IReadOnlyList<string> Expand(DiagnosticRule rule)
    {
        var templates = new List<string>();
        if (!string.IsNullOrWhiteSpace(rule.TargetSpec?.PathTemplate))
            templates.Add(rule.TargetSpec.PathTemplate);
        if (rule.TargetSpec?.PathTemplates is { Count: > 0 } multi)
            templates.AddRange(multi);

        var results = new List<string>();
        foreach (var raw in templates)
        {
            if (ProtectedPaths.ContainsParentTraversal(raw))
                continue;

            var expanded = Environment.ExpandEnvironmentVariables(raw);
            if (!expanded.Contains('*'))
            {
                results.Add(expanded);
                continue;
            }

            var parts = expanded.Split(['\\'], StringSplitOptions.RemoveEmptyEntries);
            int starIdx = Array.FindIndex(parts, p => p.Contains('*'));
            if (starIdx <= 0)
                continue;

            var prefix = string.Join('\\', parts[..starIdx]);
            if (expanded.StartsWith(@"\\", StringComparison.Ordinal))
                prefix = @"\\" + prefix;
            else if (prefix.Length == 2 && prefix[1] == ':')
                prefix += @"\";

            if (!Directory.Exists(prefix))
                continue;

            try
            {
                var pattern = parts[starIdx];
                var suffix = starIdx + 1 < parts.Length ? string.Join('\\', parts[(starIdx + 1)..]) : string.Empty;
                foreach (var matchDir in Directory.EnumerateDirectories(prefix, pattern))
                {
                    var candidate = string.IsNullOrEmpty(suffix) ? matchDir : Path.Combine(matchDir, suffix);
                    results.Add(candidate);
                }
            }
            catch
            {
                // Skip inaccessible profile roots.
            }
        }

        return results.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }
}
