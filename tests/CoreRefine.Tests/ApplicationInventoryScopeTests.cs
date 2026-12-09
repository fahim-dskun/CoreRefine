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

        Assert.Equal("Protected / non-removable", protectedComponent.DependencyBadge);
        Assert.Contains("blocked", protectedComponent.RemovalPolicySummary, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ParseAppxManifestExtractsFrameworkResourceAndDependencies()
    {
        const string manifestXml = """
            <?xml version="1.0" encoding="utf-8"?>
            <Package xmlns="http://schemas.microsoft.com/appx/manifest/foundation/windows10">
              <Properties>
                <Framework>true</Framework>
                <ResourcePackage>false</ResourcePackage>
              </Properties>
              <Dependencies>
                <PackageDependency Name="Microsoft.VCLibs.140.00" MinVersion="14.0.0.0" Publisher="CN=Microsoft" />
                <PackageDependency Name="Microsoft.UI.Xaml.2.8" MinVersion="8.2310.30001.0" Publisher="CN=Microsoft" />
                <PackageDependency Name="Microsoft.VCLibs.140.00" MinVersion="14.0.0.0" Publisher="CN=Microsoft" />
              </Dependencies>
            </Package>
            """;

        var meta = ApplicationInventoryCollector.ParseAppxManifest(manifestXml);

        Assert.True(meta.IsFramework);
        Assert.False(meta.IsResource);
        Assert.Equal(["Microsoft.UI.Xaml.2.8", "Microsoft.VCLibs.140.00"], meta.DeclaredDependencies);
    }

    [Fact]
    public void BuildReverseDependencyMapComputesExactDependents()
    {
        var reverse = ApplicationInventoryCollector.BuildReverseDependencyMap(
        [
            ("Contoso.AppA", "Contoso App A", ["Microsoft.VCLibs.140.00", "Microsoft.UI.Xaml.2.8"]),
            ("Contoso.AppB", "Contoso App B", ["Microsoft.VCLibs.140.00"])
        ]);

        Assert.Equal(["Contoso App A", "Contoso App B"], reverse["Microsoft.VCLibs.140.00"]);
        Assert.Equal(["Contoso App A"], reverse["Microsoft.UI.Xaml.2.8"]);
    }

    [Fact]
    public void ClassifyStorePackageProtectsFrameworkResourceNonRemovableAndDependedUponPackages()
    {
        Assert.Equal(AppReviewCategory.ProtectedComponent,
            ApplicationInventoryCollector.ClassifyStorePackage("Contoso.CustomLib", isFramework: true));
        Assert.Equal(AppReviewCategory.ProtectedComponent,
            ApplicationInventoryCollector.ClassifyStorePackage("Contoso.LangPack", isResource: true));
        Assert.Equal(AppReviewCategory.ProtectedComponent,
            ApplicationInventoryCollector.ClassifyStorePackage("Contoso.SystemShell", isNonRemovable: true));
        Assert.Equal(AppReviewCategory.ProtectedComponent,
            ApplicationInventoryCollector.ClassifyStorePackage("Contoso.SharedDep", hasDependents: true));
    }

    [Fact]
    public void InstalledApplicationInfoSurfacesReverseDependentsAndReinstallPath()
    {
        var sharedRuntime = new InstalledApplicationInfo
        {
            Id = "appx:Microsoft.VCLibs.140.00",
            Name = "Microsoft VCLibs",
            Publisher = "Microsoft Store / AppX",
            Version = "14.0.0",
            Kind = AppKind.MicrosoftStore,
            InstallScope = AppInstallScope.ProvisionedAllUsers,
            ReviewCategory = AppReviewCategory.ProtectedComponent,
            IsFrameworkPackage = true,
            HasManifestMetadata = true,
            DependentPackages = ["App One", "App Two"]
        };

        Assert.Equal("Required by 2 apps", sharedRuntime.DependencyBadge);
        Assert.Contains("App One, App Two", sharedRuntime.DependencyDetail);
        Assert.Contains("Framework", sharedRuntime.PackageAttributesSummary);
        Assert.Contains("blocked", sharedRuntime.RemovalPolicySummary, StringComparison.OrdinalIgnoreCase);

        var win32Repairable = new InstalledApplicationInfo
        {
            Id = "win32:tool",
            Name = "Sample Tool",
            Publisher = "Contoso",
            Version = "2.0",
            Kind = AppKind.Win32,
            InstallScope = AppInstallScope.AllUsers,
            ModifyPath = @"MsiExec.exe /I{1234}"
        };

        Assert.Contains("modify/repair", win32Repairable.ReinstallPathSummary, StringComparison.OrdinalIgnoreCase);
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
            Assert.False(string.IsNullOrWhiteSpace(app.ReinstallPathSummary));
            Assert.False(string.IsNullOrWhiteSpace(app.RemovalPolicySummary));
        });
        Assert.Contains(apps, app => app.InstallScope is AppInstallScope.AllUsers or AppInstallScope.CurrentUser or AppInstallScope.ProvisionedAllUsers);
        Assert.Contains(apps, app => app.HasManifestMetadata);
    }
}
