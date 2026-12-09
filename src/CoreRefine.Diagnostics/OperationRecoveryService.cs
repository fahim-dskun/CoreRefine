using System.Text.Json;
using CoreRefine.Core;
using CoreRefine.Core.Interfaces;
using CoreRefine.Core.Models;

namespace CoreRefine.Diagnostics;

public sealed class OperationRecoveryService(
    IOperationHistoryStore historyStore,
    IRegistryWriter registryWriter,
    IQuarantineService quarantineService)
{
    public async Task<(bool Succeeded, string Message)> UndoOperationAsync(
        OperationHistoryRecord record,
        CancellationToken cancellationToken = default)
    {
        if (record.Mode != OperationMode.Live || !record.Reversible ||
            record.Status is not (OperationStatus.Completed or OperationStatus.PartialFailure))
            return (false, "This operation cannot be undone from history.");

        int regRestored = 0;
        int regTotal = 0;

        if (!string.IsNullOrWhiteSpace(record.RecoveryJson))
        {
            var snapshot = JsonSerializer.Deserialize<RecoverySnapshot>(record.RecoveryJson);
            if (snapshot is null || snapshot.OperationId != record.Id || snapshot.RuleId != record.RuleId)
                return (false, "The recovery backup does not match this operation.");

            regTotal = snapshot.RegistryBackups.Count;
            foreach (var entry in snapshot.RegistryBackups)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (TryUndoRegistryValue(entry))
                    regRestored++;
            }
        }

        var quarantineItems = (await historyStore.GetOperationQuarantineEntriesAsync(record.Id, cancellationToken))
            .Where(q => !q.Restored)
            .ToList();

        int filesRestored = 0;
        foreach (var q in quarantineItems)
        {
            try
            {
                if (q.CanRestore && await quarantineService.RestoreFileAsync(q, cancellationToken))
                    filesRestored++;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
                System.Security.SecurityException or ArgumentException)
            {
                // Leave the item's pending record visible and continue with independent files.
            }
        }

        if (regTotal == 0 && quarantineItems.Count == 0)
            return (false, "No reversible registry backups or quarantined files remain for this operation.");

        bool allOk = regRestored == regTotal && filesRestored == quarantineItems.Count;
        if (allOk)
        {
            await historyStore.UpdateOperationStatusAsync(
                record.Id,
                OperationStatus.RolledBack,
                succeeded: true,
                $"Rolled back ({regRestored} registry value(s), {filesRestored} quarantined file(s)).",
                cancellationToken);
            return (true, $"Successfully rolled back {regRestored} registry value(s) and {filesRestored} quarantined file(s).");
        }

        await historyStore.UpdateOperationStatusAsync(
            record.Id,
            OperationStatus.PartialFailure,
            succeeded: false,
            $"Partial rollback: restored {regRestored}/{regTotal} registry values and {filesRestored}/{quarantineItems.Count} files.",
            cancellationToken);
        return (false, $"Restored {regRestored}/{regTotal} settings and {filesRestored}/{quarantineItems.Count} files. Review changed settings, missing copies, and pending transfers before retrying.");
    }

    private bool TryUndoRegistryValue(RegistryBackupEntry entry)
    {
        try
        {
            var current = registryWriter.CaptureSnapshot(entry.Hive, entry.SubKey, entry.ValueName);
            if (current.ExistedBefore == entry.ExistedBefore &&
                current.ValueKind == entry.ValueKind && current.SerializedValue == entry.SerializedValue &&
                (current.MultiStringValues ?? []).SequenceEqual(entry.MultiStringValues ?? []))
                return true;

            bool stillApplied = entry.ExpectedAppliedKind is not null &&
                (entry.ExpectedAppliedKind == "Missing"
                    ? !current.ExistedBefore
                    : current.ExistedBefore && current.ValueKind == entry.ExpectedAppliedKind &&
                      current.SerializedValue == entry.ProposedValue);
            return stillApplied && registryWriter.RestoreSnapshot(entry);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
            System.Security.SecurityException or ArgumentException or FormatException or InvalidOperationException)
        {
            return false;
        }
    }
}
