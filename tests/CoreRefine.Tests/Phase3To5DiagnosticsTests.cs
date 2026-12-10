using CoreRefine.Diagnostics;
using CoreRefine.Rules;
using Xunit;

namespace CoreRefine.Tests;

public sealed class Phase3To5DiagnosticsTests
{
    [Theory]
    [InlineData("[=====   62.3%   ]", 62.3)]
    [InlineData("Verification 18% complete.", 18.0)]
    [InlineData("62,3 %", 62.3)]
    [InlineData("6\0%\0", 6.0)]
    [InlineData("Working", null)]
    [InlineData("160%", null)]
    public void ServicingProgress_ParsesWindowsOutput(string output, double? expected)
        => Assert.Equal(expected, AllowlistedCommandRunner.ReadPercent(output));

    [Theory]
    [InlineData("Windows Resource Protection found corrupt files but was unable to fix some of them.", true)]
    [InlineData("Windows Resource Protection could not perform the requested operation.", true)]
    [InlineData("Windows Resource Protection did not find any integrity violations.", false)]
    public void SfcReview_IdentifiesUnresolvedFindingsInWindowsOutput(string output, bool expected)
        => Assert.Equal(expected, SafeRuleExecutor.HasUnresolvedSfcFindings(output));

    [Fact]
    public async Task AllowlistedCommandRunner_RejectsNonAllowlistedExecutable_AndSupportsDryRun()
    {
        var runner = new AllowlistedCommandRunner();

        var blocked = await runner.RunSystemUtilityAsync("powershell.exe", ["-Command", "Get-Process"], dryRun: false, TimeSpan.FromSeconds(5));
        Assert.False(blocked.Executed);
        Assert.Contains("outside the System32 allowlist", blocked.BlockedReason);

        var unsafeArguments = await runner.RunSystemUtilityAsync(
            "dism.exe", ["/Online", "/Cleanup-Image", "/StartComponentCleanup", "/ResetBase"],
            dryRun: false, TimeSpan.FromSeconds(5));
        Assert.False(unsafeArguments.Executed);
        Assert.Contains("outside the System32 allowlist", unsafeArguments.BlockedReason);

        var dryRun = await runner.RunSystemUtilityAsync("dism.exe", ["/Online", "/Cleanup-Image", "/AnalyzeComponentStore"], dryRun: true, TimeSpan.FromSeconds(5));
        Assert.False(dryRun.Executed);
        Assert.Equal(0, dryRun.ExitCode);
        Assert.Contains("[DRY-RUN]", dryRun.StandardOutput);
    }

    [Fact]
    public void ReadOnlyDiagnosticServices_CollectWithoutThrowingOrMutating()
    {
        var os = WindowsSystemProbe.CollectOsEnvironment();
        var gaming = new GamingDiagnosticsService().CollectReport();
        var wu = new WindowsUpdateDiagnosticsService().Diagnose();
        var startup = new StartupManagerProbe().CollectStartupEntries();
        var recovery = new DebloaterRecoveryService(new GamingDiagnosticsService(), new WindowsUpdateDiagnosticsService())
            .AnalyzePotentialDebloaterBreakages(os);

        Assert.True(os.BuildNumber > 0);
        Assert.False(string.IsNullOrWhiteSpace(gaming.ActivePowerPlanGuid));
        Assert.NotEmpty(wu.Services);
        Assert.NotNull(startup);
        Assert.NotNull(recovery);
    }

    [Fact]
    public async Task RegistryDiagnosticsService_AuditsCatalogTargetsReadOnly()
    {
        var catalogPath = Path.Combine(AppContext.BaseDirectory, "rules", "core-rules.v1.json");
        var catalog = await new JsonRuleCatalogProvider(catalogPath).LoadCatalogAsync();
        var os = WindowsSystemProbe.CollectOsEnvironment();

        var findings = new RegistryDiagnosticsService().RunTargetedAudit(catalog.Rules, os);

        Assert.NotEmpty(findings);
        Assert.Contains(findings, f => f.Hive.Equals("HKEY_CURRENT_USER", StringComparison.OrdinalIgnoreCase));
    }
}
