using CoreRefine.Core;
using CoreRefine.Core.Interfaces;
using CoreRefine.Core.Models;
using CoreRefine.Core.Safety;
using CoreRefine.Diagnostics;
using CoreRefine.Rules;
using Xunit;

namespace CoreRefine.Tests;

public sealed class WinUtilTweaksPackTests
{
    private static readonly string[] ExpectedWinUtilRuleIds =
    [
        "DEB-TASKBAR-ENDTASK-008",
        "DEB-EXPLORER-HIDDEN-009",
        "DEB-EXPLORER-THISPC-010",
        "DEB-TASKBAR-ALIGN-011",
        "DEB-TASKBAR-TASKVIEW-012",
        "DEB-EXPLORER-SHAKE-013",
        "PRI-FEEDBACK-FREQ-004",
        "DEB-LOCKSCREEN-TIPS-014",
        "DEB-TIPS-SUGGESTIONS-015",
        "OPT-UI-DARKMODE-002",
        "OPT-UI-TRANSPARENCY-003",
        "OPT-INPUT-STICKYKEYS-004"
    ];

    [Fact]
    public async Task ShippedCatalog_DefinesAll12WinUtilStyleTweaksAsPreviewOnlyHkcuCandidates()
    {
        var catalog = await LoadCatalogAsync();

        foreach (var id in ExpectedWinUtilRuleIds)
        {
            var rule = Assert.Single(catalog.Rules, r => r.Id == id);
            Assert.Equal(RuleCategory.Debloat, rule.Category);
            Assert.False(rule.RequiresAdmin);
            Assert.True(rule.Reversible);
            Assert.False(rule.ExecutionEnabled);
            Assert.Equal(ValidationStatus.DocumentedCandidate, rule.ValidationStatus);
            Assert.Empty(rule.LiveValidatedBuilds);
            Assert.True(
                rule.ExecutionMethod is AllowlistedExecutionMethod.SetRegistryDword or AllowlistedExecutionMethod.SetRegistryString,
                $"Unexpected execution method on {id}: {rule.ExecutionMethod}");
            Assert.NotEmpty(rule.SourceReferences);

            var spec = rule.TargetSpec!;
            if (spec.RegistryTargets is { Count: > 0 } targets)
            {
                Assert.All(targets, t => Assert.Equal("HKEY_CURRENT_USER", t.Hive));
            }
            else
            {
                Assert.Equal("HKEY_CURRENT_USER", spec.RegistryHive);
                Assert.False(string.IsNullOrWhiteSpace(spec.RegistrySubKey));
                Assert.False(string.IsNullOrWhiteSpace(spec.RegistryValueName));
            }
        }
    }

    [Fact]
    public async Task ShippedRules_AllowDryRun_AndBlockLiveExecution()
    {
        var catalog = await LoadCatalogAsync();
        var validator = new SafetyValidator();
        var os = CreateOs();

        foreach (var id in ExpectedWinUtilRuleIds)
        {
            var rule = catalog.Rules.Single(r => r.Id == id);
            var safety = validator.Validate(rule, os);

            Assert.True(safety.IsAllowedForDryRun, $"{id} should allow dry-run preview.");
            Assert.False(safety.IsAllowedForLiveExecution, $"{id} must remain blocked for live execution.");
            Assert.Contains(SafetyOutcome.BlockedExecutionDisabled, safety.Outcomes);
        }
    }

    [Theory]
    [InlineData("DEB-TASKBAR-ENDTASK-008", @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced\TaskbarDeveloperSettings", "TaskbarEndTask", "DWord", "0", "1")]
    [InlineData("DEB-LOCKSCREEN-TIPS-014", @"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager", "RotatingLockScreenOverlayEnabled", "DWord", "1", "0")]
    [InlineData("OPT-UI-DARKMODE-002", @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", "DWord", "1", "0")]
    [InlineData("OPT-INPUT-STICKYKEYS-004", @"Control Panel\Accessibility\StickyKeys", "Flags", "String", "510", "506")]
    public async Task TestOnlyPromotion_AppliesAndRollsBackCleanlyInMemory(
        string ruleId,
        string subKey,
        string valueName,
        string originalKind,
        string originalValue,
        string expectedAppliedValue)
    {
        var catalog = await LoadCatalogAsync();
        var shipped = catalog.Rules.Single(r => r.Id == ruleId);
        var promoted = shipped with
        {
            ExecutionEnabled = true,
            ValidationStatus = ValidationStatus.ProductionReady
        };

        var fakeReg = new FakeRegistryWriter();
        fakeReg.Seed("HKEY_CURRENT_USER", subKey, valueName, originalKind, originalValue);

        var backupCoord = new DryRunBackupCoordinator(fakeReg);
        var executor = new SafeRuleExecutor(null, fakeReg, new AllowlistedCommandRunner());
        var safety = new SafetyValidator().Validate(promoted, CreateOs());
        Assert.True(safety.IsAllowedForLiveExecution, safety.Explanation);

        var recovery = await backupCoord.PrepareRecoveryAsync(Guid.NewGuid(), promoted, OperationMode.Live);
        var result = await executor.ExecuteAsync(promoted, OperationMode.Live, safety, recovery);

        Assert.True(result.Succeeded, result.Summary);
        Assert.Equal(OperationStatus.Completed, result.Status);
        Assert.Equal(expectedAppliedValue, fakeReg.ReadValue("HKEY_CURRENT_USER", subKey, valueName).Value);

        foreach (var snapshot in recovery.RegistryBackups)
            Assert.True(fakeReg.RestoreSnapshot(snapshot));

        Assert.Equal(originalValue, fakeReg.ReadValue("HKEY_CURRENT_USER", subKey, valueName).Value);
    }

    [Fact]
    public async Task DefaultIssueDetector_DetectsStringRegistryTargetMismatchAndSkipsWhenAlreadySet()
    {
        var catalog = await LoadCatalogAsync();
        var stickyRule = catalog.Rules.Single(r => r.Id == "OPT-INPUT-STICKYKEYS-004");
        var detector = new DefaultIssueDetector();

        var mismatchEvidence = new SystemEvidenceSnapshot
        {
            CapturedAtUtc = DateTimeOffset.UtcNow,
            Os = CreateOs(),
            Hardware = new HardwareSummary
            {
                MachineName = "TEST-PC",
                CpuName = "Test",
                LogicalProcessors = 4,
                TotalMemoryBytes = 8L * 1024 * 1024 * 1024,
                AvailableMemoryBytes = 4L * 1024 * 1024 * 1024,
                SystemUptime = TimeSpan.FromHours(1)
            },
            Drives = [],
            Services = [],
            FileScans = [],
            RegistryProbes =
            [
                new RegistryProbeResult
                {
                    RuleId = stickyRule.Id,
                    Hive = "HKEY_CURRENT_USER",
                    SubKey = @"Control Panel\Accessibility\StickyKeys",
                    ValueName = "Flags",
                    Exists = true,
                    ValueKind = "String",
                    CurrentValue = "510"
                }
            ]
        };

        var detected = detector.IdentifyIssues([stickyRule], mismatchEvidence);
        Assert.Single(detected);
        Assert.Contains("506", detected[0].EvidenceSummary);

        var matchedEvidence = mismatchEvidence with
        {
            RegistryProbes = [mismatchEvidence.RegistryProbes[0] with { CurrentValue = "506" }]
        };
        Assert.Empty(detector.IdentifyIssues([stickyRule], matchedEvidence));
    }

    private static async Task<RuleCatalog> LoadCatalogAsync()
    {
        var catalogPath = Path.Combine(AppContext.BaseDirectory, "rules", "core-rules.v1.json");
        return await new JsonRuleCatalogProvider(catalogPath).LoadCatalogAsync();
    }

    private static OsEnvironmentInfo CreateOs() => new()
    {
        Edition = "Professional",
        BuildNumber = 26100,
        VersionString = "Windows 11 Pro (Build 26100)",
        Architecture = "X64",
        IsElevated = false,
        IsDomainJoined = false,
        IsMdmEnrolled = false,
        HasWindowsUpdatePolicyOverride = false
    };

    private sealed class FakeRegistryWriter : IRegistryWriter
    {
        private readonly Dictionary<string, (string Kind, string Value)> _store = new(StringComparer.OrdinalIgnoreCase);

        private static string Key(string hive, string subKey, string valueName) => $"{hive}\\{subKey}::{valueName}";

        public void Seed(string hive, string subKey, string valueName, string kind, string value) =>
            _store[Key(hive, subKey, valueName)] = (kind, value);

        public RegistryBackupEntry CaptureSnapshot(string hiveName, string subKeyPath, string valueName)
        {
            bool exists = _store.TryGetValue(Key(hiveName, subKeyPath, valueName), out var item);
            return new RegistryBackupEntry
            {
                Hive = hiveName,
                SubKey = subKeyPath,
                ValueName = valueName,
                ExistedBefore = exists,
                ValueKind = exists ? item.Kind : null,
                SerializedValue = exists ? item.Value : null
            };
        }

        public (bool Exists, string? ValueKind, string? Value) ReadValue(string hiveName, string subKeyPath, string valueName)
        {
            bool exists = _store.TryGetValue(Key(hiveName, subKeyPath, valueName), out var item);
            return exists ? (true, item.Kind, item.Value) : (false, null, null);
        }

        public bool SetBinary(string hiveName, string subKeyPath, string valueName, byte[] value)
        {
            _store[Key(hiveName, subKeyPath, valueName)] = ("Binary", Convert.ToHexString(value));
            return true;
        }

        public bool SetDword(string hiveName, string subKeyPath, string valueName, int value)
        {
            _store[Key(hiveName, subKeyPath, valueName)] = ("DWord", value.ToString());
            return true;
        }

        public bool SetString(string hiveName, string subKeyPath, string valueName, string value)
        {
            _store[Key(hiveName, subKeyPath, valueName)] = ("String", value);
            return true;
        }

        public bool DeleteValue(string hiveName, string subKeyPath, string valueName)
        {
            _store.Remove(Key(hiveName, subKeyPath, valueName));
            return true;
        }

        public bool RestoreSnapshot(RegistryBackupEntry snapshot)
        {
            if (!snapshot.ExistedBefore)
                return DeleteValue(snapshot.Hive, snapshot.SubKey, snapshot.ValueName);
            _store[Key(snapshot.Hive, snapshot.SubKey, snapshot.ValueName)] =
                (snapshot.ValueKind ?? "String", snapshot.SerializedValue ?? string.Empty);
            return true;
        }
    }
}
