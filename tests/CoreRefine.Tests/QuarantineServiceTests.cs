using CoreRefine.Core.Models;
using CoreRefine.Diagnostics;
using CoreRefine.Storage;
using Microsoft.Data.Sqlite;
using Xunit;

namespace CoreRefine.Tests;

public sealed class QuarantineServiceTests : IDisposable
{
    private readonly string _sandbox;
    private readonly string _quarantineDir;
    private readonly string _dbPath;

    public QuarantineServiceTests()
    {
        _sandbox = Path.Combine(Path.GetTempPath(), $"CoreRefine_Q_{Guid.NewGuid():N}");
        _quarantineDir = Path.Combine(_sandbox, "Quarantine");
        Directory.CreateDirectory(_sandbox);
        _dbPath = Path.Combine(_sandbox, "quarantine.db");
    }

    [Fact]
    public async Task QuarantineAndRestore_MovesFileSafelyAndReportsSameVolumeAccurately()
    {
        var store = new SqliteOperationHistoryStore(_dbPath);
        await store.InitializeAsync();
        var quarantine = new QuarantineService(store, _quarantineDir);

        var targetFile = Path.Combine(_sandbox, "stale_cache.tmp");
        await File.WriteAllTextAsync(targetFile, "cache-payload-12345");

        var opId = Guid.NewGuid();
        var entry = await quarantine.QuarantineFileAsync(opId, "CLN-TEMP-USER-001", targetFile);

        Assert.NotNull(entry);
        Assert.False(File.Exists(targetFile));
        Assert.True(File.Exists(entry.QuarantinePath));
        Assert.True(entry.SameVolumeAsOriginal);

        var restored = await quarantine.RestoreFileAsync(entry);
        Assert.True(restored);
        Assert.True(File.Exists(targetFile));
        Assert.False(File.Exists(entry.QuarantinePath));

        var manifest = await store.GetQuarantineEntriesAsync();
        Assert.Single(manifest);
        Assert.True(manifest[0].Restored);
    }

    [Fact]
    public async Task QuarantineFileAsync_RefusesProtectedCredentials()
    {
        var store = new SqliteOperationHistoryStore(_dbPath);
        var quarantine = new QuarantineService(store, _quarantineDir);

        var protectedFile = Path.Combine(_sandbox, "Login Data");
        await File.WriteAllTextAsync(protectedFile, "secret");

        var entry = await quarantine.QuarantineFileAsync(Guid.NewGuid(), "TEST", protectedFile);
        Assert.Null(entry);
        Assert.True(File.Exists(protectedFile));
    }

    [Fact]
    public async Task DeleteQuarantinedFileAsync_DeletesOnlyRecordedCopy()
    {
        var store = new SqliteOperationHistoryStore(_dbPath);
        var service = new QuarantineService(store, _quarantineDir);
        var original = Path.Combine(_sandbox, "fixture.tmp");
        await File.WriteAllTextAsync(original, "disposable");
        var entry = await service.QuarantineFileAsync(Guid.NewGuid(), "TEST", original);
        Assert.NotNull(entry);
        await File.WriteAllTextAsync(original, "replacement");

        Assert.False(await service.DeleteQuarantinedFileAsync(entry with { QuarantinePath = original }));
        Assert.True(await service.DeleteQuarantinedFileAsync(entry));
        Assert.False(File.Exists(entry.QuarantinePath));
        Assert.Equal("replacement", await File.ReadAllTextAsync(original));
        Assert.Empty(await store.GetQuarantineEntriesAsync());
        var manifest = Assert.Single(await store.GetOperationQuarantineEntriesAsync(entry.OperationId));
        Assert.Equal(QuarantineTransferState.Purged, manifest.TransferState);
        Assert.False(await service.RestoreFileAsync(manifest));
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_sandbox))
            Directory.Delete(_sandbox, recursive: true);
    }
}
