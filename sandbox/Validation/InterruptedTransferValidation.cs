using System.Diagnostics;
using CoreRefine.Core.Models;
using CoreRefine.Diagnostics;
using CoreRefine.Storage;
using Microsoft.Data.Sqlite;

internal static class InterruptedTransferValidation
{
    internal static async Task RunAsync(string root)
    {
        const string payload = "disposable process interruption fixture";
        string work = Directory.CreateDirectory(Path.Combine(root, "InterruptedTransfer")).FullName;
        string source = Path.Combine(work, "source.tmp");
        string database = Path.Combine(work, "history.db");
        string marker = Path.Combine(work, "ready");
        await File.WriteAllTextAsync(source, payload);
        var store = new SqliteOperationHistoryStore(database);
        await store.InitializeAsync();
        await SetFailureTriggerAsync(database, install: true);

        var options = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, CreateNoWindow = true };
        options.ArgumentList.Add("--interrupt-transfer");
        options.ArgumentList.Add(work);
        using var child = Process.Start(options) ?? throw new InvalidOperationException("Could not start the transfer fixture.");
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            while (!File.Exists(marker) && !child.HasExited)
                await Task.Delay(100, timeout.Token);
            if (child.HasExited)
                throw new InvalidOperationException("The transfer fixture exited before reaching its interruption point.");
        }
        finally
        {
            if (!child.HasExited)
                child.Kill();
            await child.WaitForExitAsync();
        }

        await SetFailureTriggerAsync(database, install: false);
        var reopened = new SqliteOperationHistoryStore(database);
        var entry = (await reopened.GetQuarantineEntriesAsync()).Single();
        var recovery = new QuarantineService(reopened, Path.Combine(work, "Quarantine"));
        if (entry.TransferState != QuarantineTransferState.QuarantinePending || File.Exists(source) ||
            !(await recovery.ReconcilePendingEntryAsync(entry)).Resolved)
            throw new InvalidOperationException("A terminated process left an unrecoverable pending transfer.");
        entry = (await reopened.GetQuarantineEntriesAsync()).Single();
        if (!await recovery.RestoreFileAsync(entry) || await File.ReadAllTextAsync(source) != payload)
            throw new InvalidOperationException("The interrupted fixture could not be restored.");
    }

    internal static async Task RunChildAsync(string work)
    {
        var folder = new DirectoryInfo(Path.GetFullPath(work));
        if (folder.Name != "InterruptedTransfer" || folder.Parent is not { } parent ||
            !parent.Name.StartsWith("CoreRefine-validation-", StringComparison.Ordinal) ||
            !string.Equals(parent.Parent?.FullName, Path.TrimEndingDirectorySeparator(Path.GetTempPath()), StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("The child accepts only the disposable validation fixture.");

        var store = new SqliteOperationHistoryStore(Path.Combine(work, "history.db"));
        var quarantine = new QuarantineService(store, Path.Combine(work, "Quarantine"));
        try
        {
            await quarantine.QuarantineFileAsync(Guid.NewGuid(), "FIXTURE-INTERRUPTED", Path.Combine(work, "source.tmp"));
        }
        catch (SqliteException ex) when (ex.Message.Contains("Stop at transfer boundary", StringComparison.Ordinal))
        {
            await File.WriteAllTextAsync(Path.Combine(work, "ready"), string.Empty);
            await Task.Delay(Timeout.InfiniteTimeSpan);
        }
    }

    private static async Task SetFailureTriggerAsync(string database, bool install)
    {
        await using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = database }.ToString());
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = install ? """
            CREATE TRIGGER interrupt_finalize BEFORE UPDATE ON quarantine_manifest WHEN NEW.transfer_state = 'Complete'
            BEGIN SELECT RAISE(ABORT, 'Stop at transfer boundary'); END;
            """ : "DROP TRIGGER interrupt_finalize;";
        await command.ExecuteNonQueryAsync();
    }
}
