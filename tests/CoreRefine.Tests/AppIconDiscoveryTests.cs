using CoreRefine.Diagnostics;
using Xunit;

namespace CoreRefine.Tests;

public sealed class AppIconDiscoveryTests
{
    [Theory]
    [InlineData("\"C:\\Program Files\\7-Zip\\7zFM.exe\",0", @"C:\Program Files\7-Zip\7zFM.exe", 0)]
    [InlineData("C:\\Apps\\tool.exe,3", @"C:\Apps\tool.exe", 3)]
    [InlineData("C:\\Apps\\shell.dll,-101", @"C:\Apps\shell.dll", -101)]
    [InlineData("C:\\Apps\\app.ico", @"C:\Apps\app.ico", 0)]
    [InlineData("\"C:\\Apps\\app.exe\"", @"C:\Apps\app.exe", 0)]
    [InlineData("C:\\Odd,Folder\\app.exe", @"C:\Odd,Folder\app.exe", 0)]
    public void ParseDisplayIconSplitsPathAndIndex(string value, string expectedPath, int expectedIndex)
    {
        var parsed = ApplicationInventoryCollector.ParseDisplayIcon(value);

        Assert.NotNull(parsed);
        Assert.Equal(expectedPath, parsed.Value.Path);
        Assert.Equal(expectedIndex, parsed.Value.Index);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void ParseDisplayIconReturnsNullForEmptyValues(string? value)
    {
        Assert.Null(ApplicationInventoryCollector.ParseDisplayIcon(value));
    }

    [Fact]
    public void ParseDisplayIconExpandsEnvironmentVariables()
    {
        var parsed = ApplicationInventoryCollector.ParseDisplayIcon(@"%SystemRoot%\System32\shell32.dll,4");

        Assert.NotNull(parsed);
        Assert.DoesNotContain("%", parsed.Value.Path);
        Assert.EndsWith(@"System32\shell32.dll", parsed.Value.Path, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(4, parsed.Value.Index);
    }

    [Fact]
    public void ParseAppxManifestPrefersSquare44LogoOverPackageLogo()
    {
        const string xml = """
            <Package xmlns="http://schemas.microsoft.com/appx/manifest/foundation/windows10"
                     xmlns:uap="http://schemas.microsoft.com/appx/manifest/uap/windows10">
              <Properties><Logo>Assets\StoreLogo.png</Logo></Properties>
              <Applications>
                <Application Id="App">
                  <uap:VisualElements Square44x44Logo="Assets\Square44x44Logo.png" Square150x150Logo="Assets\Tile.png" />
                </Application>
              </Applications>
            </Package>
            """;

        Assert.Equal(@"Assets\Square44x44Logo.png", ApplicationInventoryCollector.ParseAppxManifest(xml).LogoRelativePath);
    }

    [Fact]
    public void ParseAppxManifestFallsBackToPackageLogo()
    {
        const string xml = """
            <Package xmlns="http://schemas.microsoft.com/appx/manifest/foundation/windows10">
              <Properties><Logo>Images\StoreLogo.png</Logo></Properties>
            </Package>
            """;

        Assert.Equal(@"Images\StoreLogo.png", ApplicationInventoryCollector.ParseAppxManifest(xml).LogoRelativePath);
    }

    [Fact]
    public void ResolveAppxLogoPathPicksBestQualifiedVariant()
    {
        var root = Path.Combine(Path.GetTempPath(), "corerefine-logo-" + Guid.NewGuid().ToString("N"));
        var assets = Directory.CreateDirectory(Path.Combine(root, "Assets")).FullName;
        try
        {
            foreach (var name in new[]
                     {
                         "Square44x44Logo.scale-100.png",
                         "Square44x44Logo.scale-200.png",
                         "Square44x44Logo.targetsize-16.png",
                         "Square44x44Logo.targetsize-48.png",
                         "Square44x44Logo.targetsize-48_altform-unplated.png",
                         "Square44x44Logo.targetsize-48_contrast-black.png",
                         "Other.targetsize-48.png"
                     })
            {
                File.WriteAllBytes(Path.Combine(assets, name), [0]);
            }

            var resolved = ApplicationInventoryCollector.ResolveAppxLogoPath(root, @"Assets\Square44x44Logo.png");

            Assert.Equal(Path.Combine(assets, "Square44x44Logo.targetsize-48_altform-unplated.png"), resolved);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void ResolveAppxLogoPathUsesUnqualifiedFileOrNull()
    {
        var root = Path.Combine(Path.GetTempPath(), "corerefine-logo-" + Guid.NewGuid().ToString("N"));
        var assets = Directory.CreateDirectory(Path.Combine(root, "Assets")).FullName;
        try
        {
            File.WriteAllBytes(Path.Combine(assets, "Logo.png"), [0]);

            Assert.Equal(Path.Combine(assets, "Logo.png"), ApplicationInventoryCollector.ResolveAppxLogoPath(root, "Assets/Logo.png"));
            Assert.Null(ApplicationInventoryCollector.ResolveAppxLogoPath(root, @"Assets\Missing.png"));
            Assert.Null(ApplicationInventoryCollector.ResolveAppxLogoPath(null, @"Assets\Logo.png"));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
