using CoreRefine.Core.Models;

namespace CoreRefine.Diagnostics;

/// <summary>Compares a rule's registry targets with what the scan found on this PC.</summary>
public static class RegistryTargetState
{
    /// <summary>
    /// True when a registry-based rule's current Windows state differs from what the rule would set.
    /// Values Windows manages through policy are left alone, because the user can't change them here.
    /// </summary>
    public static bool NeedsChange(DiagnosticRule rule, IEnumerable<RegistryProbeResult> probes)
    {
        if (rule.TargetSpec is not { } spec)
            return false;

        var targets = new List<(string Hive, string SubKey, string ValueName, int? Desired)>();
        if (spec.RegistryTargets is { Count: > 0 } list)
            targets.AddRange(list.Select(t => (t.Hive, t.SubKey, t.ValueName, t.DesiredDword)));
        else if (spec.RegistryHive is { } hive && spec.RegistrySubKey is { } subKey && spec.RegistryValueName is { } name)
            targets.Add((hive, subKey, name, spec.DesiredDword));

        var ruleProbes = probes.Where(p => p.RuleId.Equals(rule.Id, StringComparison.OrdinalIgnoreCase)).ToArray();
        foreach (var (hive, subKey, valueName, desired) in targets)
        {
            if (desired is not int wanted)
                continue;
            var probe = ruleProbes.FirstOrDefault(p =>
                p.Hive.Equals(hive, StringComparison.OrdinalIgnoreCase) &&
                p.SubKey.Equals(subKey, StringComparison.OrdinalIgnoreCase) &&
                p.ValueName.Equals(valueName, StringComparison.OrdinalIgnoreCase));
            if (probe is null || probe.PolicyManagedNote is not null)
                continue;
            if (!probe.Exists || probe.CurrentValue != wanted.ToString())
                return true;
        }
        return false;
    }
}
