using CoreRefine.Core;
using CoreRefine.Core.Models;
using CoreRefine.Diagnostics;
using Microsoft.Win32;
using Xunit;

namespace CoreRefine.Tests;

public sealed class ApplicationInventoryScopeTests
{
    [Theory]
    [InlineData(RegistryHive.LocalMachine, AppInstallScope.AllUsers)]
    [InlineData(RegistryHive.CurrentUser, AppInstallScope.CurrentUser)]
    [InlineData(RegistryHive.ClassesRoot, AppInstallScope.Unknown)]
    public void ClassifyWin32ScopeMapsRegistryHive(RegistryHive hive, AppInstallScope expected)
    {
        Assert.Equal(expected, ApplicationInventoryCollector.ClassifyWin32Scope(hive));
    }

    [Fact]
    public void ClassifyStoreScopeDistinguishesProvisionedFromPerUser()
    {
        var provisioned = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Microsoft.WindowsCalculator",
            "Microsoft.BingNews"
        };

        Assert.Equal(AppInstallScope.ProvisionedAllUsers,
            ApplicationInventoryCollector.ClassifyStoreScope("microsoft.windowscalculator", provisioned));
        Assert.Equal(AppInstallScope.CurrentUser,
            ApplicationInventoryCollector.ClassifyStoreScope("Contoso.UserOnlyApp", provisioned));
    }

    [Theory]
    [InlineData("Microsoft.WindowsStore", AppReviewCategory.ProtectedComponent)]
    [InlineData("Microsoft.VCLibs.140.00", AppReviewCategory.ProtectedComponent)]
    [InlineData("Microsoft.WindowsAppRuntime.1.5", AppReviewCategory.ProtectedComponent)]
    [InlineData("Microsoft.BingWeather", AppReviewCategory.OptionalApp)]
    [InlineData("Contoso.UnknownPackage", AppReviewCategory.DependenciesUnknown)]
    public void ClassifyStorePackageFlagsProtectedOptionalAndUnknownDependencies(
        string packageName,
        AppReviewCategory expected)
    {
        Assert.Equal(expected, ApplicationInventoryCollector.ClassifyStorePackage(packageName));
    }

    [Fact]
    public void InstalledApplicationInfoSurfacesScopeUnknownDependenciesAndGatedRemoval()
    {
        var provisionedUnknown = new InstalledApplicationInfo
        {
            Id = "appx:Contoso.App",
            Name = "Contoso App",
            Publisher = "Contoso",
            Version = "1.0.0",
            Kind = AppKind.MicrosoftStore,
            InstallScope = AppInstallScope.ProvisionedAllUsers,
            ReviewCategory = AppReviewCategory.DependenciesUnknown
        };

        Assert.Equal("Provisioned (all users)", provisionedUnknown.ScopeLabel);
        Assert.Contains("new accounts", provisionedUnknown.ScopeDetail, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("Dependencies unknown", provisionedUnknown.DependencyBadge);
        Assert.Contains("cannot be determined", provisionedUnknown.DependencyDetail, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("gated", provisionedUnknown.RemovalPolicySummary, StringComparison.OrdinalIgnoreCase);

        var protectedComponent = provisionedUnknown with
        {
            ReviewCategory = AppReviewCategory.ProtectedComponent
        };

        Assert.Equal("Protected component", protectedComponent.DependencyBadge);
        Assert.Contains("blocked", protectedComponent.RemovalPolicySummary, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void CollectInventoryPopulatesScopeAndDependencyMetadata()
    {
        var collector = new ApplicationInventoryCollector();
        var apps = collector.CollectInventory(out _);

        Assert.NotEmpty(apps);
        Assert.All(apps, app =>
        {
            Assert.False(string.IsNullOrWhiteSpace(app.ScopeLabel));
            Assert.False(string.IsNullOrWhiteSpace(app.DependencyBadge));
            Assert.False(string.IsNullOrWhiteSpace(app.RemovalPolicySummary));
        });
        Assert.Contains(apps, app => app.InstallScope is AppInstallScope.AllUsers or AppInstallScope.CurrentUser or AppInstallScope.ProvisionedAllUsers);
    }
}
