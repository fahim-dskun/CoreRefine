using CoreRefine.Diagnostics;
using CoreRefine.Rules;
using Xunit;

namespace CoreRefine.Tests;

public sealed class Phase3To5DiagnosticsTests
{
    [Fact]
    public async Task AllowlistedCommandRunner_RejectsNonAllowlistedExecutable_AndSupportsDryRun()
    {
        var runner = new AllowlistedCommandRunner();

        var blocked = await runner.RunSystemUtilityAsync("powershell.exe", ["-Command", "Get-Process"], dryRun: false, TimeSpan.FromSeconds(5));
        Assert.False(blocked.Executed);
        Assert.Contains("not in the System32 allowlist", blocked.BlockedReason);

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
