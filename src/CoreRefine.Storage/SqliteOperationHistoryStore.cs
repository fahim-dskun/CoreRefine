using System.Text.Json;
using CoreRefine.Core;
using CoreRefine.Core.Interfaces;
using CoreRefine.Core.Models;
using Microsoft.Data.Sqlite;

namespace CoreRefine.Storage;

public sealed class SqliteOperationHistoryStore : IOperationHistoryStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = false
    };

    private readonly string _connectionString;
    private bool _initialized;

    public SqliteOperationHistoryStore(string? databasePath = null)
    {
        var path = databasePath ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "CoreRefine",
            "corerefine.db");

        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = SqliteOpenMode.ReadWriteCreate
        }.ToString();
    }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        if (_initialized)
            return;

        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);

        const string ddl = """
            CREATE TABLE IF NOT EXISTS schema_migrations (
                version INTEGER PRIMARY KEY,
                applied_utc TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS operation_history (
                id TEXT PRIMARY KEY,
                timestamp_utc TEXT NOT NULL,
                rule_id TEXT NOT NULL,
                rule_title TEXT NOT NULL,
                mode TEXT NOT NULL,
                status TEXT NOT NULL DEFAULT 'Completed',
                succeeded INTEGER NOT NULL,
                summary TEXT NOT NULL,
                reversible INTEGER NOT NULL,
                recovery_json TEXT NULL
            );

            CREATE INDEX IF NOT EXISTS ix_operation_history_timestamp
                ON operation_history (timestamp_utc DESC);

            CREATE TABLE IF NOT EXISTS scan_history (
                id TEXT PRIMARY KEY,
                timestamp_utc TEXT NOT NULL,
                mode TEXT NOT NULL,
                duration_ms INTEGER NOT NULL,
                files_inspected INTEGER NOT NULL,
                estimated_recoverable_bytes INTEGER NOT NULL,
                apps_detected INTEGER NOT NULL
            );

            CREATE TABLE IF NOT EXISTS quarantine_manifest (
                id TEXT PRIMARY KEY,
                operation_id TEXT NOT NULL,
                rule_id TEXT NOT NULL,
                original_path TEXT NOT NULL,
                quarantine_path TEXT NOT NULL,
                volume_root TEXT NOT NULL,
                size_bytes INTEGER NOT NULL,
                quarantined_utc TEXT NOT NULL,
                same_volume INTEGER NOT NULL,
                restored INTEGER NOT NULL DEFAULT 0,
                restored_utc TEXT NULL
            );

            CREATE TABLE IF NOT EXISTS system_snapshots (
                id TEXT PRIMARY KEY,
                created_utc TEXT NOT NULL,
                label TEXT NOT NULL,
                snapshot_json TEXT NOT NULL
            );

            CREATE INDEX IF NOT EXISTS ix_quarantine_manifest_operation
                ON quarantine_manifest (operation_id);
            """;

        await using (var cmd = connection.CreateCommand())
        {
            cmd.CommandText = ddl;
            await cmd.ExecuteNonQueryAsync(cancellationToken);
        }

        // Serialize schema inspection and upgrades across connections.
        using var migration = connection.BeginTransaction(deferred: false);
        await EnsureColumnExistsAsync(connection, migration, "operation_history", "status", "TEXT NOT NULL DEFAULT 'Completed'", cancellationToken);
        await EnsureColumnExistsAsync(connection, migration, "quarantine_manifest", "transfer_state", "TEXT NOT NULL DEFAULT 'Complete'", cancellationToken);

        await using (var migrationCmd = connection.CreateCommand())
        {
            migrationCmd.Transaction = migration;
            migrationCmd.CommandText = """
                INSERT OR IGNORE INTO schema_migrations (version, applied_utc) VALUES (1, $appliedUtc);
                INSERT OR IGNORE INTO schema_migrations (version, applied_utc) VALUES (2, $appliedUtc);
                INSERT OR IGNORE INTO schema_migrations (version, applied_utc) VALUES (3, $appliedUtc);
                """;
            migrationCmd.Parameters.AddWithValue("$appliedUtc", DateTimeOffset.UtcNow.ToString("O"));
            await migrationCmd.ExecuteNonQueryAsync(cancellationToken);
        }

        await migration.CommitAsync(cancellationToken);
        _initialized = true;
    }

    private static async Task EnsureColumnExistsAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        string table,
        string column,
        string definition,
        CancellationToken cancellationToken)
    {
        await using var checkCmd = connection.CreateCommand();
        checkCmd.Transaction = transaction;
        checkCmd.CommandText = $"PRAGMA table_info({table});";
        var found = false;
        await using (var reader = await checkCmd.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                if (string.Equals(reader.GetString(1), column, StringComparison.OrdinalIgnoreCase))
                {
                    found = true;
                    break;
                }
            }
        }

        if (!found)
        {
            await using var alterCmd = connection.CreateCommand();
            alterCmd.Transaction = transaction;
            alterCmd.CommandText = $"ALTER TABLE {table} ADD COLUMN {column} {definition};";
            await alterCmd.ExecuteNonQueryAsync(cancellationToken);
        }
    }

    public async Task RecordOperationAsync(OperationHistoryRecord record, CancellationToken cancellationToken = default)
    {
        await InitializeAsync(cancellationToken);

        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);

        await using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            INSERT INTO operation_history (
                id, timestamp_utc, rule_id, rule_title, mode, status, succeeded, summary, reversible, recovery_json
            )
            VALUES (
                $id, $timestampUtc, $ruleId, $ruleTitle, $mode, $status, $succeeded, $summary, $reversible, $recoveryJson
            );
            """;

        cmd.Parameters.AddWithValue("$id", record.Id.ToString("D"));
        cmd.Parameters.AddWithValue("$timestampUtc", record.TimestampUtc.ToString("O"));
        cmd.Parameters.AddWithValue("$ruleId", record.RuleId);
        cmd.Parameters.AddWithValue("$ruleTitle", record.RuleTitle);
        cmd.Parameters.AddWithValue("$mode", record.Mode.ToString());
        cmd.Parameters.AddWithValue("$status", record.Status.ToString());
        cmd.Parameters.AddWithValue("$succeeded", record.Succeeded ? 1 : 0);
        cmd.Parameters.AddWithValue("$summary", record.Summary);
        cmd.Parameters.AddWithValue("$reversible", record.Reversible ? 1 : 0);
        cmd.Parameters.AddWithValue("$recoveryJson", (object?)record.RecoveryJson ?? DBNull.Value);

        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task UpdateOperationStatusAsync(
        Guid operationId,
        OperationStatus status,
        bool succeeded,
        string summary,
        CancellationToken cancellationToken = default)
    {
        await InitializeAsync(cancellationToken);

        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);

        await using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            UPDATE operation_history
            SET status = $status, succeeded = $succeeded, summary = $summary
            WHERE id = $id;
            """;
        cmd.Parameters.AddWithValue("$id", operationId.ToString("D"));
        cmd.Parameters.AddWithValue("$status", status.ToString());
        cmd.Parameters.AddWithValue("$succeeded", succeeded ? 1 : 0);
        cmd.Parameters.AddWithValue("$summary", summary);

        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<OperationHistoryRecord>> GetInterruptedOperationsAsync(
        CancellationToken cancellationToken = default)
    {
        await InitializeAsync(cancellationToken);

        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);

        await using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            SELECT id, timestamp_utc, rule_id, rule_title, mode, status, succeeded, summary, reversible, recovery_json
            FROM operation_history
            WHERE status IN ('InProgress', 'Interrupted', 'PartialFailure')
            ORDER BY timestamp_utc DESC
            LIMIT 100;
            """;

        var results = new List<OperationHistoryRecord>();
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            results.Add(new OperationHistoryRecord
            {
                Id = Guid.Parse(reader.GetString(0)),
                TimestampUtc = DateTimeOffset.Parse(reader.GetString(1)),
                RuleId = reader.GetString(2),
                RuleTitle = reader.GetString(3),
                Mode = Enum.Parse<OperationMode>(reader.GetString(4)),
                Status = Enum.TryParse<OperationStatus>(reader.GetString(5), out var status) ? status : OperationStatus.Interrupted,
                Succeeded = reader.GetInt32(6) == 1,
                Summary = reader.GetString(7),
                Reversible = reader.GetInt32(8) == 1,
                RecoveryJson = reader.IsDBNull(9) ? null : reader.GetString(9)
            });
        }

        return results;
    }

    public async Task<IReadOnlyList<OperationHistoryRecord>> GetRecentOperationsAsync(
        int limit = 100,
        CancellationToken cancellationToken = default)
    {
        await InitializeAsync(cancellationToken);

        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);

        await using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            SELECT id, timestamp_utc, rule_id, rule_title, mode, status, succeeded, summary, reversible, recovery_json
            FROM operation_history
            ORDER BY timestamp_utc DESC
            LIMIT $limit;
            """;
        cmd.Parameters.AddWithValue("$limit", Math.Clamp(limit, 1, 1000));

        var results = new List<OperationHistoryRecord>();
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            results.Add(new OperationHistoryRecord
            {
                Id = Guid.Parse(reader.GetString(0)),
                TimestampUtc = DateTimeOffset.Parse(reader.GetString(1)),
                RuleId = reader.GetString(2),
                RuleTitle = reader.GetString(3),
                Mode = Enum.Parse<OperationMode>(reader.GetString(4)),
                Status = Enum.TryParse<OperationStatus>(reader.GetString(5), out var status) ? status : OperationStatus.Completed,
                Succeeded = reader.GetInt32(6) == 1,
                Summary = reader.GetString(7),
                Reversible = reader.GetInt32(8) == 1,
                RecoveryJson = reader.IsDBNull(9) ? null : reader.GetString(9)
            });
        }

        return results;
    }

    public async Task RecordScanAsync(ScanHistoryRecord scan, CancellationToken cancellationToken = default)
    {
        await InitializeAsync(cancellationToken);

        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);

        await using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            INSERT INTO scan_history (
                id, timestamp_utc, mode, duration_ms, files_inspected, estimated_recoverable_bytes, apps_detected
            )
            VALUES (
                $id, $timestampUtc, $mode, $durationMs, $filesInspected, $recoverableBytes, $appsDetected
            );
            """;

        cmd.Parameters.AddWithValue("$id", scan.Id.ToString("D"));
        cmd.Parameters.AddWithValue("$timestampUtc", scan.TimestampUtc.ToString("O"));
        cmd.Parameters.AddWithValue("$mode", scan.Mode.ToString());
        cmd.Parameters.AddWithValue("$durationMs", (long)scan.Duration.TotalMilliseconds);
        cmd.Parameters.AddWithValue("$filesInspected", scan.FilesInspected);
        cmd.Parameters.AddWithValue("$recoverableBytes", scan.EstimatedRecoverableBytes);
        cmd.Parameters.AddWithValue("$appsDetected", scan.AppsDetected);

        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<ScanHistoryRecord>> GetRecentScansAsync(
        int limit = 50,
        CancellationToken cancellationToken = default)
    {
        await InitializeAsync(cancellationToken);

        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);

        await using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            SELECT id, timestamp_utc, mode, duration_ms, files_inspected, estimated_recoverable_bytes, apps_detected
            FROM scan_history
            ORDER BY timestamp_utc DESC
            LIMIT $limit;
            """;
        cmd.Parameters.AddWithValue("$limit", Math.Clamp(limit, 1, 500));

        var results = new List<ScanHistoryRecord>();
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            results.Add(new ScanHistoryRecord
            {
                Id = Guid.Parse(reader.GetString(0)),
                TimestampUtc = DateTimeOffset.Parse(reader.GetString(1)),
                Mode = Enum.Parse<ScanMode>(reader.GetString(2)),
                Duration = TimeSpan.FromMilliseconds(reader.GetInt64(3)),
                FilesInspected = reader.GetInt32(4),
                EstimatedRecoverableBytes = reader.GetInt64(5),
                AppsDetected = reader.GetInt32(6)
            });
        }

        return results;
    }

    public async Task RecordQuarantineEntryAsync(QuarantineManifestEntry entry, CancellationToken cancellationToken = default)
    {
        await InitializeAsync(cancellationToken);

        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);

        await using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            INSERT INTO quarantine_manifest (
                id, operation_id, rule_id, original_path, quarantine_path, volume_root, size_bytes,
                quarantined_utc, same_volume, restored, restored_utc, transfer_state
            )
            VALUES (
                $id, $operationId, $ruleId, $originalPath, $quarantinePath, $volumeRoot, $sizeBytes,
                $quarantinedUtc, $sameVolume, $restored, $restoredUtc, $transferState
            );
            """;

        cmd.Parameters.AddWithValue("$id", entry.Id.ToString("D"));
        cmd.Parameters.AddWithValue("$operationId", entry.OperationId.ToString("D"));
        cmd.Parameters.AddWithValue("$ruleId", entry.RuleId);
        cmd.Parameters.AddWithValue("$originalPath", entry.OriginalPath);
        cmd.Parameters.AddWithValue("$quarantinePath", entry.QuarantinePath);
        cmd.Parameters.AddWithValue("$volumeRoot", entry.VolumeRoot);
        cmd.Parameters.AddWithValue("$sizeBytes", entry.SizeBytes);
        cmd.Parameters.AddWithValue("$quarantinedUtc", entry.QuarantinedAtUtc.ToString("O"));
        cmd.Parameters.AddWithValue("$sameVolume", entry.SameVolumeAsOriginal ? 1 : 0);
        cmd.Parameters.AddWithValue("$restored", entry.Restored ? 1 : 0);
        cmd.Parameters.AddWithValue("$restoredUtc", entry.RestoredAtUtc?.ToString("O") ?? (object)DBNull.Value);
        cmd.Parameters.AddWithValue("$transferState", entry.TransferState.ToString());

        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    public Task<IReadOnlyList<QuarantineManifestEntry>> GetQuarantineEntriesAsync(
        int limit = 200,
        CancellationToken cancellationToken = default) =>
        ReadQuarantineEntriesAsync(null, Math.Clamp(limit, 1, 1000), cancellationToken);

    public Task<IReadOnlyList<QuarantineManifestEntry>> GetOperationQuarantineEntriesAsync(
        Guid operationId, CancellationToken cancellationToken = default) =>
        ReadQuarantineEntriesAsync(operationId, -1, cancellationToken);

    private async Task<IReadOnlyList<QuarantineManifestEntry>> ReadQuarantineEntriesAsync(
        Guid? operationId, int limit, CancellationToken cancellationToken)
    {
        await InitializeAsync(cancellationToken);

        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);

        await using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            SELECT id, operation_id, rule_id, original_path, quarantine_path, volume_root, size_bytes,
                   quarantined_utc, same_volume, restored, restored_utc, transfer_state
            FROM quarantine_manifest
            WHERE ($operationId IS NULL AND transfer_state <> 'Purged') OR operation_id = $operationId
            ORDER BY (transfer_state NOT IN ('Complete', 'Purged')) DESC, quarantined_utc DESC
            LIMIT $limit;
            """;
        cmd.Parameters.AddWithValue("$operationId", (object?)operationId?.ToString("D") ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$limit", limit);

        var results = new List<QuarantineManifestEntry>();
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            results.Add(new QuarantineManifestEntry
            {
                Id = Guid.Parse(reader.GetString(0)),
                OperationId = Guid.Parse(reader.GetString(1)),
                RuleId = reader.GetString(2),
                OriginalPath = reader.GetString(3),
                QuarantinePath = reader.GetString(4),
                VolumeRoot = reader.GetString(5),
                SizeBytes = reader.GetInt64(6),
                QuarantinedAtUtc = DateTimeOffset.Parse(reader.GetString(7)),
                SameVolumeAsOriginal = reader.GetInt32(8) == 1,
                Restored = reader.GetInt32(9) == 1,
                RestoredAtUtc = reader.IsDBNull(10) ? null : DateTimeOffset.Parse(reader.GetString(10)),
                TransferState = Enum.Parse<QuarantineTransferState>(reader.GetString(11))
            });
        }

        return results;
    }

    public async Task<bool> TryUpdateQuarantineTransferAsync(
        QuarantineManifestEntry expectedEntry,
        QuarantineTransferState nextState,
        DateTimeOffset? restoredAtUtc = null,
        CancellationToken cancellationToken = default)
    {
        await InitializeAsync(cancellationToken);

        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);

        await using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            UPDATE quarantine_manifest
            SET transfer_state = $nextState, restored = ($restoredUtc IS NOT NULL), restored_utc = $restoredUtc
            WHERE id = $id AND transfer_state = $expectedState AND restored = 0
              AND original_path = $originalPath AND quarantine_path = $quarantinePath;
            """;
        cmd.Parameters.AddWithValue("$id", expectedEntry.Id.ToString("D"));
        cmd.Parameters.AddWithValue("$originalPath", expectedEntry.OriginalPath);
        cmd.Parameters.AddWithValue("$quarantinePath", expectedEntry.QuarantinePath);
        cmd.Parameters.AddWithValue("$expectedState", expectedEntry.TransferState.ToString());
        cmd.Parameters.AddWithValue("$nextState", nextState.ToString());
        cmd.Parameters.AddWithValue("$restoredUtc", restoredAtUtc?.ToString("O") ?? (object)DBNull.Value);
        return await cmd.ExecuteNonQueryAsync(cancellationToken) == 1;
    }

    public async Task SaveSnapshotAsync(SystemConfigurationSnapshot snapshot, CancellationToken cancellationToken = default)
    {
        await InitializeAsync(cancellationToken);

        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);

        await using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            INSERT INTO system_snapshots (id, created_utc, label, snapshot_json)
            VALUES ($id, $createdUtc, $label, $snapshotJson);
            """;
        cmd.Parameters.AddWithValue("$id", snapshot.Id.ToString("D"));
        cmd.Parameters.AddWithValue("$createdUtc", snapshot.CreatedAtUtc.ToString("O"));
        cmd.Parameters.AddWithValue("$label", snapshot.Label);
        cmd.Parameters.AddWithValue("$snapshotJson", JsonSerializer.Serialize(snapshot, JsonOptions));

        await cmd.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<SystemConfigurationSnapshot>> GetSnapshotsAsync(
        int limit = 50,
        CancellationToken cancellationToken = default)
    {
        await InitializeAsync(cancellationToken);

        await using var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);

        await using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            SELECT snapshot_json
            FROM system_snapshots
            ORDER BY created_utc DESC
            LIMIT $limit;
            """;
        cmd.Parameters.AddWithValue("$limit", Math.Clamp(limit, 1, 200));

        var results = new List<SystemConfigurationSnapshot>();
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            var item = JsonSerializer.Deserialize<SystemConfigurationSnapshot>(reader.GetString(0), JsonOptions);
            if (item is not null)
                results.Add(item);
        }

        return results;
    }
}
