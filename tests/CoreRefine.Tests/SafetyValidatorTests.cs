using CoreRefine.Core;
using CoreRefine.Core.Models;
using CoreRefine.Core.Safety;
using Xunit;

namespace CoreRefine.Tests;

public sealed class SafetyValidatorTests
{
    private readonly SafetyValidator _validator = new();

    private static OsEnvironmentInfo CreateOs(
        int build = 26200,
        bool isElevated = true,
        bool isDomainJoined = false,
        bool isMdmEnrolled = false) => new()
    {
        Edition = "Professional",
        BuildNumber = build,
        VersionString = $"Windows 11 (Build {build})",
        Architecture = "X64",
        IsElevated = isElevated,
        IsDomainJoined = isDomainJoined,
        IsMdmEnrolled = isMdmEnrolled,
        HasWindowsUpdatePolicyOverride = false
    };

    private static DiagnosticRule CreateRule(
        RuleCategory category = RuleCategory.Cleaner,
        bool requiresAdmin = false,
        AllowlistedExecutionMethod method = AllowlistedExecutionMethod.CleanAllowlistedTempDirectory,
        ValidationStatus status = ValidationStatus.ProductionReady,
        bool executionEnabled = true,
        RuleTargetSpec? targetSpec = null) => new()
    {
        Id = "TEST-001",
        Title = "Test Rule",
        Category = category,
        Description = "Test",
        DetectionCriteria = "Test",
        SourceReferences = ["https://learn.microsoft.com/"],
        WindowsCompatibility = new WindowsCompatibility { MinBuild = 19045 },
        RiskLevel = RiskLevel.Low,
        RequiresAdmin = requiresAdmin,
        ExecutionMethod = method,
        ExecutionEnabled = executionEnabled,
        ValidationStatus = status,
        Reversible = true,
        PotentialSideEffects = "None",
        RecoveryProcedure = "Restore",
        VerificationMethod = "Verify",
        TargetSpec = targetSpec
    };

    [Theory]
    [InlineData(@"C:\Windows\System32")]
    [InlineData(@"C:\Windows\WinSxS")]
    [InlineData(@"C:\Windows\Prefetch")]
    [InlineData(@"C:\Program Files")]
    [InlineData(@"C:\")]
    public void Validate_BlocksProtectedFilesystemPaths(string protectedPath)
    {
        var rule = CreateRule(targetSpec: new RuleTargetSpec { PathTemplate = protectedPath });
        var result = _validator.Validate(rule, CreateOs(), p => p);

        Assert.False(result.IsAllowedForDryRun);
        Assert.False(result.IsAllowedForLiveExecution);
        Assert.Contains(SafetyOutcome.BlockedProtectedTarget, result.Outcomes);
    }

    [Fact]
    public void Validate_BlocksRootOfDriveHoldingCurrentDirectory()
    {
        // Windows resolves a bare drive letter such as "C:" to the current directory on that
        // drive, so the root check must not depend on which drive the process runs from.
        var driveRoot = Path.GetPathRoot(Environment.CurrentDirectory)!;
        var rule = CreateRule(targetSpec: new RuleTargetSpec { PathTemplate = driveRoot });
        var result = _validator.Validate(rule, CreateOs(), p => p);

        Assert.True(ProtectedPaths.IsProtectedFilesystemPath(driveRoot));
        Assert.False(result.IsAllowedForDryRun);
        Assert.False(result.IsAllowedForLiveExecution);
        Assert.Contains(SafetyOutcome.BlockedProtectedTarget, result.Outcomes);
    }

    [Fact]
    public void Validate_BlocksParentDirectoryTraversal()
    {
        var rule = CreateRule(targetSpec: new RuleTargetSpec { PathTemplate = @"%LOCALAPPDATA%\Temp\..\..\Windows\System32" });
        var result = _validator.Validate(rule, CreateOs());

        Assert.False(result.IsAllowedForDryRun);
        Assert.False(result.IsAllowedForLiveExecution);
        Assert.Contains(SafetyOutcome.BlockedInvalidTargetPath, result.Outcomes);
    }

    [Fact]
    public void Validate_BlocksReparsePoints()
    {
        var rule = CreateRule(targetSpec: new RuleTargetSpec { PathTemplate = @"C:\Sandbox\LinkTemp" });
        var result = _validator.Validate(
            rule,
            CreateOs(),
            pathExpander: p => p,
            reparsePointChecker: _ => true);

        Assert.False(result.IsAllowedForDryRun);
        Assert.False(result.IsAllowedForLiveExecution);
        Assert.Contains(SafetyOutcome.BlockedReparsePoint, result.Outcomes);
    }

    [Fact]
    public void Validate_BlocksProtectedSecurityRegistryKeys()
    {
        var rule = CreateRule(
            category: RuleCategory.Registry,
            method: AllowlistedExecutionMethod.SetRegistryDword,
            targetSpec: new RuleTargetSpec
            {
                RegistryHive = "HKEY_LOCAL_MACHINE",
                RegistrySubKey = @"SYSTEM\CurrentControlSet\Services\WinDefend",
                RegistryValueName = "Start"
            });

        var result = _validator.Validate(rule, CreateOs());

        Assert.False(result.IsAllowedForDryRun);
        Assert.False(result.IsAllowedForLiveExecution);
        Assert.Contains(SafetyOutcome.BlockedProtectedTarget, result.Outcomes);
    }

    [Fact]
    public void Validate_BlocksManagedDevicePolicyModifications()
    {
        var rule = CreateRule(category: RuleCategory.Debloat, method: AllowlistedExecutionMethod.SetRegistryDword);
        var result = _validator.Validate(rule, CreateOs(isDomainJoined: true));

        Assert.True(result.IsAllowedForDryRun);
        Assert.False(result.IsAllowedForLiveExecution);
        Assert.Contains(SafetyOutcome.BlockedManagedDevice, result.Outcomes);
    }

    [Fact]
    public void Validate_DisabledModificationsStillRequireASupportedAction()
    {
        var rule = CreateRule(
            status: ValidationStatus.DocumentedCandidate,
            executionEnabled: false,
            targetSpec: new RuleTargetSpec { PathTemplate = @"C:\Sandbox\Temp" });

        var result = _validator.Validate(rule, CreateOs(), p => p, _ => false);

        Assert.True(result.IsAllowedForDryRun);
        Assert.False(result.IsAllowedForLiveExecution);
        Assert.Contains(SafetyOutcome.BlockedExecutionDisabled, result.Outcomes);
    }

    [Fact]
    public void Validate_AllowsLiveExecutionOnlyWhenAllGatesPass()
    {
        var rule = CreateRule(
            requiresAdmin: true,
            status: ValidationStatus.ProductionReady,
            executionEnabled: true,
            targetSpec: new RuleTargetSpec { PathTemplate = @"C:\Sandbox\Temp" });

        var result = _validator.Validate(rule, CreateOs(isElevated: true), p => p, _ => false);

        Assert.True(result.IsAllowedForDryRun);
        Assert.True(result.IsAllowedForLiveExecution);
        Assert.Single(result.Outcomes, SafetyOutcome.Allowed);
    }

    [Theory]
    [InlineData(19045, true)]
    [InlineData(26100, true)]
    [InlineData(26200, true)]
    [InlineData(26400, false)]
    public void Validate_UsesFeatureCompatibilityRatherThanTestedBuildList(int build, bool allowed)
    {
        var rule = CreateRule(status: ValidationStatus.DocumentedCandidate, executionEnabled: true)
            with { LiveValidatedBuilds = [26100], WindowsCompatibility = new() { MinBuild = 19045, MaxBuild = 26300 } };
        var result = _validator.Validate(rule, CreateOs() with { BuildNumber = build });

        Assert.Equal(allowed, result.IsAllowedForLiveExecution);
        Assert.Equal(allowed, result.IsAllowedForDryRun);
    }

    [Fact]
    public void Validate_AllowsReadOnlyChecksWithoutElevation()
    {
        var rule = CreateRule(method: AllowlistedExecutionMethod.ReadOnlyInspection,
            requiresAdmin: true, executionEnabled: false);
        Assert.True(_validator.Validate(rule, CreateOs(isElevated: false)).IsAllowedForLiveExecution);
    }

    [Fact]
    public void Validate_ManagesUpdateCacheSeparatelyFromWindowsRepairs()
    {
        var rule = CreateRule(category: RuleCategory.WindowsUpdate,
            method: AllowlistedExecutionMethod.ResetWindowsUpdateCache, requiresAdmin: true);
        var os = CreateOs() with { HasWindowsUpdatePolicyOverride = true };
        var result = _validator.Validate(rule, os);
        Assert.False(result.IsAllowedForLiveExecution);
        Assert.Contains(SafetyOutcome.BlockedManagedDevice, result.Outcomes);

        var repair = CreateRule(category: RuleCategory.SystemRepair,
            method: AllowlistedExecutionMethod.RunDismRestoreHealth, requiresAdmin: true);
        Assert.True(_validator.Validate(repair, os).IsAllowedForLiveExecution);
        Assert.Contains(SafetyOutcome.BlockedRequiresElevation,
            _validator.Validate(repair, os with { IsElevated = false }).Outcomes);
    }
}
