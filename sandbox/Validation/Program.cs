using System.Diagnostics;
using System.Text.Json;
using CoreRefine.Core;
using CoreRefine.Core.Models;
using CoreRefine.Core.Safety;
using CoreRefine.Diagnostics;
using CoreRefine.Rules;
using CoreRefine.Storage;
using Microsoft.Data.Sqlite;

var validationDirectory = Path.Combine(Path.GetTempPath(), "CoreRefineSandbox", "Validation");
bool isSandboxUser = string.Equals(Environment.UserName, "WDAGUtilityAccount", StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(Environment.UserName, "SYSTEM", StringComparison.OrdinalIgnoreCase) ||
                     Environment.UserName.EndsWith("$", StringComparison.Ordinal);
if (!isSandboxUser ||
    !string.Equals(AppContext.BaseDirectory.TrimEnd('\\'), validationDirectory, StringComparison.OrdinalIgnoreCase) ||
    !File.Exists(@"C:\CoreRefineInput\Run-InGuest.ps1"))
    throw new InvalidOperationException("Run validation from the staged Windows Sandbox configuration.");

if (args is ["--interrupt-transfer", var directory])
{
    await InterruptedTransferValidation.RunChildAsync(directory);
    return;
}

if (args is ["--servicing-smoke"])
{
    var catalog = await new JsonRuleCatalogProvider(@"C:\CoreRefineInput\App\rules\core-rules.v1.json").LoadCatalogAsync();
    var servicingRule = catalog.Rules.Single(rule => rule.ExecutionMethod == AllowlistedExecutionMethod.RunSfcScanNow);
    var os = WindowsSystemProbe.CollectOsEnvironment();
    var safety = new SafetyValidator().Validate(servicingRule, os);
    var servicingRecovery = await new DryRunBackupCoordinator()
        .PrepareRecoveryAsync(Guid.NewGuid(), servicingRule, OperationMode.Live);
    var updates = new System.Collections.Concurrent.ConcurrentQueue<MaintenanceProgress>();
    var progress = new Progress<MaintenanceProgress>(updates.Enqueue);
    using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(4));
    ExecutionStepResult? result = null;
    try
    {
        result = await new SafeRuleExecutor().ExecuteAsync(servicingRule, OperationMode.Live, safety, servicingRecovery,
            timeout.Token, progress);
    }
    catch (OperationCanceledException) when (timeout.IsCancellationRequested)
    {
    }
    var payload = new
    {
        build = os.BuildNumber,
        elevated = os.IsElevated,
        timedOut = timeout.IsCancellationRequested,
        result,
        percentages = updates.Select(update => update.Percent).OfType<double>().Order().ToArray(),
        estimatedRemaining = updates.Any(update => update.EstimatedRemaining is { TotalSeconds: > 0 })
    };
    await File.WriteAllTextAsync(@"C:\CoreRefineResults\servicing-smoke.json", JsonSerializer.Serialize(payload));
    return;
}

var stopwatch = Stopwatch.StartNew();
var root = Directory.CreateTempSubdirectory("CoreRefine-validation-").FullName;
var store = new SqliteOperationHistoryStore(Path.Combine(root, "history.db"));
await store.InitializeAsync();
var quarantine = new QuarantineService(store, Path.Combine(root, "Quarantine"));

const string rule = "CLN-TEMP-USER-001";
const string original = "synthetic cache contents";
var source = Path.Combine(root, "stale-cache.tmp");
var credentials = Path.Combine(root, "Login Data");
await File.WriteAllTextAsync(source, original);
await File.WriteAllTextAsync(credentials, "synthetic credential fixture");

var operation = Guid.NewGuid();
Require(await quarantine.QuarantineFileAsync(operation, rule, credentials) is null &&
        File.Exists(credentials), "Credential fixture was not protected.");

using (File.Open(source, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
    Require(await quarantine.QuarantineFileAsync(operation, rule, source) is null,
        "Quarantine accepted a locked file.");

var entry = await quarantine.QuarantineFileAsync(operation, rule, source)
    ?? throw new InvalidOperationException("Quarantine refused an unlocked cache fixture.");
Require(!File.Exists(source) && entry.SameVolumeAsOriginal &&
        await File.ReadAllTextAsync(entry.QuarantinePath) == original, "Quarantine contents differ.");

var reopenedStore = new SqliteOperationHistoryStore(Path.Combine(root, "history.db"));
var persisted = (await reopenedStore.GetQuarantineEntriesAsync()).Single();
Require(persisted.Id == entry.Id && !persisted.Restored, "Manifest state differs after reopening.");

await File.WriteAllTextAsync(source, "replacement");
var recovery = new QuarantineService(reopenedStore, Path.Combine(root, "Quarantine"));
Require(!await recovery.RestoreFileAsync(persisted) &&
        await File.ReadAllTextAsync(source) == "replacement" && File.Exists(persisted.QuarantinePath),
    "Restore did not preserve the replacement and quarantined copy.");

File.Delete(source);
Require(await recovery.RestoreFileAsync(persisted) && await File.ReadAllTextAsync(source) == original &&
        !File.Exists(persisted.QuarantinePath) && (await reopenedStore.GetQuarantineEntriesAsync()).Single().Restored,
    "Restore did not recover the original contents and update the manifest.");

await using var journal = new SqliteConnection(new SqliteConnectionStringBuilder
{
    DataSource = Path.Combine(root, "history.db")
}.ToString());
await journal.OpenAsync();
await ExecuteSqlAsync("ALTER TABLE quarantine_manifest DROP COLUMN transfer_state;");
var upgradedStore = new SqliteOperationHistoryStore(journal.DataSource);
var upgraded = (await upgradedStore.GetQuarantineEntriesAsync()).Single();
Require(upgraded.Id == entry.Id && upgraded.Restored && upgraded.RestoredAtUtc.HasValue &&
        upgraded.TransferState == QuarantineTransferState.Complete, "Migration changed existing manifest history.");

var upgradedService = new QuarantineService(upgradedStore, Path.Combine(root, "Quarantine"));
await ExecuteSqlAsync("""
    CREATE TRIGGER fail_finalize BEFORE UPDATE ON quarantine_manifest
    WHEN NEW.transfer_state = 'Complete'
    BEGIN SELECT RAISE(ABORT, 'Injected journal failure'); END;
    """);
await ExpectJournalFailureAsync(() => upgradedService.QuarantineFileAsync(operation, rule, source));
var pendingQuarantine = (await upgradedStore.GetQuarantineEntriesAsync(limit: 1)).Single();
Require(pendingQuarantine.TransferState == QuarantineTransferState.QuarantinePending &&
        !File.Exists(source) && await File.ReadAllTextAsync(pendingQuarantine.QuarantinePath) == original &&
        !await upgradedService.RestoreFileAsync(pendingQuarantine),
    "Failed quarantine finalization lost the recovery record or allowed a retry.");

await ExecuteSqlAsync("DROP TRIGGER fail_finalize;");
Require((await upgradedService.ReconcilePendingEntryAsync(pendingQuarantine)).Resolved &&
        !(await upgradedService.ReconcilePendingEntryAsync(pendingQuarantine)).Resolved,
    "Pending move reconciliation failed or allowed a stale journal update.");
var secondSource = Path.Combine(root, "second-cache.tmp");
await File.WriteAllTextAsync(secondSource, original);
var second = await upgradedService.QuarantineFileAsync(operation, rule, secondSource)
    ?? throw new InvalidOperationException("Could not quarantine the second fixture.");
await ExecuteSqlAsync("""
    CREATE TRIGGER fail_restore BEFORE UPDATE ON quarantine_manifest WHEN NEW.restored = 1
    BEGIN SELECT RAISE(ABORT, 'Injected journal failure'); END;
    """);
await ExpectJournalFailureAsync(() => upgradedService.RestoreFileAsync(second));
var afterFailure = new SqliteOperationHistoryStore(journal.DataSource);
var pendingRestore = (await afterFailure.GetQuarantineEntriesAsync()).Single(item => item.Id == second.Id);
Require(pendingRestore.TransferState == QuarantineTransferState.RestorePending && !pendingRestore.Restored &&
        !File.Exists(second.QuarantinePath) && await File.ReadAllTextAsync(secondSource) == original &&
        !await upgradedService.RestoreFileAsync(second),
    "Failed restore finalization lost the recovery record or allowed a stale retry.");

await RegistryValidation.RunAsync(root);
await TempRuleValidation.RunAsync(root);
var purgeSource = Path.Combine(root, "disposable-purge-fixture.tmp");
await File.WriteAllTextAsync(purgeSource, "temporary file");
var purgeEntry = await upgradedService.QuarantineFileAsync(Guid.NewGuid(), rule, purgeSource)
    ?? throw new InvalidOperationException("Could not quarantine the purge fixture.");
await File.WriteAllTextAsync(purgeSource, "replacement data");
Require(await upgradedService.DeleteQuarantinedFileAsync(purgeEntry) &&
        !File.Exists(purgeEntry.QuarantinePath) && await File.ReadAllTextAsync(purgeSource) == "replacement data",
    "Quarantine deletion touched the original location or kept the disposable copy.");
var purgeRecord = (await upgradedStore.GetOperationQuarantineEntriesAsync(purgeEntry.OperationId)).Single();
Require(purgeRecord.TransferState == QuarantineTransferState.Purged, "Quarantine deletion was not recorded.");

var suiteSummary = await RuleSuiteValidation.RunAllAsync(root);
await InterruptedTransferValidation.RunAsync(root);
Console.WriteLine($"Quarantine, permanent deletion, forced child termination, registry rollback, and rule suite passed in {stopwatch.ElapsedMilliseconds} ms. {suiteSummary}");

async Task ExecuteSqlAsync(string sql)
{
    await using var command = journal.CreateCommand();
    command.CommandText = sql;
    await command.ExecuteNonQueryAsync();
}

static async Task ExpectJournalFailureAsync(Func<Task> transfer)
{
    try
    {
        await transfer();
    }
    catch (SqliteException exception) when (exception.Message.Contains("Injected journal failure", StringComparison.Ordinal))
    {
        return;
    }

    throw new InvalidOperationException("The journal failure was not observed.");
}

static void Require(bool condition, string message)
{
    if (!condition)
        throw new InvalidOperationException(message);
}
