using CoreRefine.Core;
using CoreRefine.Core.Safety;
using Xunit;

namespace CoreRefine.Tests;

public sealed class FileClassifierTests
{
    [Fact]
    public void Classify_ProtectsBrowserCredentialsAndGameSaves()
    {
        var chromeCreds = FileClassifier.Classify(
            "CLN-BRW-CHROME-004",
            @"C:\Users\Test\AppData\Local\Google\Chrome\User Data\Default\Login Data",
            4096,
            DateTimeOffset.UtcNow.AddDays(-10),
            FileClassification.RegenerableCache,
            "Google Chrome",
            "Test",
            "Test",
            true,
            isLockedByRunningProcess: false,
            isHardLinked: false,
            isCloudPlaceholder: false);

        var steamSave = FileClassifier.Classify(
            "CLN-GAM-001",
            @"C:\Program Files (x86)\Steam\userdata\12345\remote\save.dat",
            4096,
            DateTimeOffset.UtcNow.AddDays(-10),
            FileClassification.OptionalCleanup,
            "Steam",
            "Test",
            "Test",
            true,
            isLockedByRunningProcess: false,
            isHardLinked: false,
            isCloudPlaceholder: false);

        Assert.Equal(FileClassification.ProtectedOrActive, chromeCreds.Classification);
        Assert.False(chromeCreds.IsSelectedByDefault);
        Assert.Equal(FileClassification.ProtectedOrActive, steamSave.Classification);
        Assert.False(steamSave.IsSelectedByDefault);
    }

    [Fact]
    public void Classify_ProtectsCloudPlaceholdersAndRunningAppCaches()
    {
        var cloudFile = FileClassifier.Classify(
            "CLN-001",
            @"C:\Sandbox\Cache\cloud.tmp",
            1024,
            DateTimeOffset.UtcNow.AddDays(-5),
            FileClassification.RegenerableCache,
            "App",
            "Test",
            "Test",
            true,
            isLockedByRunningProcess: false,
            isHardLinked: false,
            isCloudPlaceholder: true);

        var lockedFile = FileClassifier.Classify(
            "CLN-001",
            @"C:\Sandbox\Cache\active.tmp",
            1024,
            DateTimeOffset.UtcNow.AddDays(-5),
            FileClassification.RegenerableCache,
            "Google Chrome",
            "Test",
            "Test",
            true,
            isLockedByRunningProcess: true,
            isHardLinked: false,
            isCloudPlaceholder: false);

        Assert.Equal(FileClassification.ProtectedOrActive, cloudFile.Classification);
        Assert.False(cloudFile.IsSelectedByDefault);
        Assert.Equal(FileClassification.ProtectedOrActive, lockedFile.Classification);
        Assert.False(lockedFile.IsSelectedByDefault);
    }

    [Fact]
    public void Classify_NeverAutoSelectsHardLinksOrPotentiallyValuableOrUnknown()
    {
        var hardLinked = FileClassifier.Classify(
            "CLN-001",
            @"C:\Sandbox\Cache\linked.bin",
            1024,
            DateTimeOffset.UtcNow.AddDays(-5),
            FileClassification.VerifiedDisposable,
            "App",
            "Test",
            "Test",
            true,
            isLockedByRunningProcess: false,
            isHardLinked: true,
            isCloudPlaceholder: false);

        var leftover = FileClassifier.Classify(
            "CLN-LEFT",
            @"C:\Sandbox\OldApp\config.ini",
            512,
            DateTimeOffset.UtcNow.AddDays(-30),
            FileClassification.PotentialLeftover,
            "OldApp",
            "Test",
            "Test",
            true,
            isLockedByRunningProcess: false,
            isHardLinked: false,
            isCloudPlaceholder: false);

        Assert.Equal(FileClassification.PotentiallyValuable, hardLinked.Classification);
        Assert.False(hardLinked.IsSelectedByDefault);
        Assert.Equal(FileClassification.PotentialLeftover, leftover.Classification);
        Assert.False(leftover.IsSelectedByDefault);
    }
}
