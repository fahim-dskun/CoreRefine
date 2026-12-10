using CoreRefine.Core;
using CoreRefine.Core.Models;
using CoreRefine.Diagnostics;
using Xunit;

namespace CoreRefine.Tests;

/// <summary>
/// The check-up only offers a Windows setting when it is not already the way the rule sets it,
/// so "Ads &amp; suggestions" never shows something that is already turned off.
/// </summary>
public sealed class RegistryTargetStateTests
{
    private const string Hive = "HKEY_CURRENT_USER";
    private const string SubKey = @"Software\Microsoft\Windows\CurrentVersion\AdvertisingInfo";

    [Fact]
    public void SettingAlreadyAtTargetDoesNotNeedChange() =>
        Assert.False(RegistryTargetState.NeedsChange(SingleValueRule(), [Probe(exists: true, value: "0")]));

    [Fact]
    public void SettingWithOtherValueNeedsChange() =>
        Assert.True(RegistryTargetState.NeedsChange(SingleValueRule(), [Probe(exists: true, value: "1")]));

    [Fact]
    public void MissingValueUsesWindowsDefaultAndNeedsChange() =>
        Assert.True(RegistryTargetState.NeedsChange(SingleValueRule(), [Probe(exists: false, value: null)]));

    [Fact]
    public void PolicyManagedValueIsLeftAlone() =>
        Assert.False(RegistryTargetState.NeedsChange(SingleValueRule(),
            [Probe(exists: true, value: "1") with { PolicyManagedNote = "Managed by your organisation" }]));

    [Fact]
    public void UnprobedRuleIsNotOffered() =>
        Assert.False(RegistryTargetState.NeedsChange(SingleValueRule(), []));

    [Fact]
    public void MultiTargetRuleNeedsChangeWhenAnyTargetDiffers()
    {
        var rule = SingleValueRule() with
        {
            TargetSpec = new RuleTargetSpec
            {
                RegistryTargets =
                [
                    new RegistryTargetEntry { Hive = Hive, SubKey = SubKey, ValueName = "A", DesiredDword = 0 },
                    new RegistryTargetEntry { Hive = Hive, SubKey = SubKey, ValueName = "B", DesiredDword = 0 }
                ]
            }
        };

        Assert.False(RegistryTargetState.NeedsChange(rule,
            [Probe(true, "0") with { ValueName = "A" }, Probe(true, "0") with { ValueName = "B" }]));
        Assert.True(RegistryTargetState.NeedsChange(rule,
            [Probe(true, "0") with { ValueName = "A" }, Probe(true, "1") with { ValueName = "B" }]));
    }

    private static RegistryProbeResult Probe(bool exists, string? value) => new()
    {
        RuleId = "PRI-ADVERTISING-ID-001",
        Hive = Hive,
        SubKey = SubKey,
        ValueName = "Enabled",
        Exists = exists,
        CurrentValue = value
    };

    private static DiagnosticRule SingleValueRule() => new()
    {
        Id = "PRI-ADVERTISING-ID-001",
        Title = "Disable Windows Advertising ID",
        Category = RuleCategory.Debloat,
        Description = "Test",
        DetectionCriteria = "Test",
        SourceReferences = ["https://learn.microsoft.com/"],
        WindowsCompatibility = new WindowsCompatibility { MinBuild = 19045 },
        RiskLevel = RiskLevel.Low,
        RequiresAdmin = false,
        ExecutionMethod = AllowlistedExecutionMethod.SetRegistryDword,
        ExecutionEnabled = true,
        ValidationStatus = ValidationStatus.DocumentedCandidate,
        Reversible = true,
        PotentialSideEffects = "None",
        RecoveryProcedure = "Restore",
        VerificationMethod = "Verify",
        TargetSpec = new RuleTargetSpec
        {
            RegistryHive = Hive,
            RegistrySubKey = SubKey,
            RegistryValueName = "Enabled",
            DesiredDword = 0
        }
    };
}
