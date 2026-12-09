using CoreRefine.Core;
using CoreRefine.Core.Models;
using CoreRefine.Storage;
using Microsoft.Data.Sqlite;
using Xunit;

namespace CoreRefine.Tests;

public sealed class SqliteOperationHistoryStoreTests : IDisposable
{
    private readonly string _dbDir;
    private readonly string _dbPath;

    public SqliteOperationHistoryStoreTests()
    {
        _dbDir = Path.Combine(Path.GetTempPath(), $"CoreRefine_Db_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_dbDir);
        _dbPath = Path.Combine(_dbDir, "test_history.db");
    }

    [Fact]
    public async Task RecordAndReadOperations_PersistsMetadataInDescendingOrder()
    {
        var store = new SqliteOperationHistoryStore(_dbPath);
        await store.InitializeAsync();

        var first = new OperationHistoryRecord
        {
            Id = Guid.NewGuid(),
            TimestampUtc = DateTimeOffset.UtcNow.AddMinutes(-5),
            RuleId = "GAM-MODE-001",
            RuleTitle = "Game Mode",
            Mode = OperationMode.DryRun,
            Succeeded = true,
            Summary = "Planned dry-run",
            Reversible = true,
            RecoveryJson = """{"ExistedBefore":false}"""
        };

        var second = new OperationHistoryRecord
        {
            Id = Guid.NewGuid(),
            TimestampUtc = DateTimeOffset.UtcNow,
            RuleId = "CLN-TEMP-USER-001",
            RuleTitle = "User Temp",
            Mode = OperationMode.DryRun,
            Succeeded = true,
            Summary = "Planned cleanup",
            Reversible = false,
            RecoveryJson = null
        };

        await store.RecordOperationAsync(first);
        await store.RecordOperationAsync(second);

        var recent = await store.GetRecentOperationsAsync(10);

        Assert.Equal(2, recent.Count);
        Assert.Equal("CLN-TEMP-USER-001", recent[0].RuleId);
        Assert.Equal("GAM-MODE-001", recent[1].RuleId);
        Assert.Equal("""{"ExistedBefore":false}""", recent[1].RecoveryJson);
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_dbDir))
            Directory.Delete(_dbDir, recursive: true);
    }
}
