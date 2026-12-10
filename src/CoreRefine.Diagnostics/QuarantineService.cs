using CoreRefine.Core.Interfaces;
using CoreRefine.Core.Models;
using CoreRefine.Core.Safety;

namespace CoreRefine.Diagnostics;

public sealed class QuarantineService : IQuarantineService
{
    private readonly string _quarantineRoot;
    private readonly IOperationHistoryStore _historyStore;

    public QuarantineService(IOperationHistoryStore historyStore, string? quarantineRoot = null)
    {
        _historyStore = historyStore;
        _quarantineRoot = quarantineRoot ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "CoreRefine",
            "Quarantine");
    }

    public async Task<QuarantineManifestEntry?> QuarantineFileAsync(
        Guid operationId,
        string ruleId,
        string sourcePath,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        // Immediate pre-execution target revalidation
        string canonicalSource = Path.GetFullPath(sourcePath);
        if (ProtectedPaths.IsProtectedFilesystemPath(canonicalSource) ||
            ProtectedPaths.IsProtectedCredentialOrSaveArtifact(canonicalSource))
            return null;

        if (!File.Exists(canonicalSource))
            return null;

        var attrs = File.GetAttributes(canonicalSource);
        if (HasReparsePoint(canonicalSource) ||
            NativeFileMetadata.IsCloudPlaceholder(attrs) ||
            NativeFileMetadata.IsHardLinked(canonicalSource) ||
            NativeFileMetadata.IsFileLockedByOtherProcess(canonicalSource))
            return null;

        var info = new FileInfo(canonicalSource);
        long fileSize = info.Length;

        string opDir = Path.GetFullPath(Path.Combine(_quarantineRoot, operationId.ToString("N")));
        if (HasReparsePoint(opDir))
            return null;
        Directory.CreateDirectory(opDir);

        string safeFileName = $"{Guid.NewGuid():N}_{Path.GetFileName(canonicalSource)}";
        string destPath = Path.Combine(opDir, safeFileName);

        string sourceRoot = Path.GetPathRoot(canonicalSource) ?? string.Empty;
        string destRoot = Path.GetPathRoot(Path.GetFullPath(destPath)) ?? string.Empty;
        bool sameVolume = string.Equals(sourceRoot, destRoot, StringComparison.OrdinalIgnoreCase);

        var entry = new QuarantineManifestEntry
        {
            Id = Guid.NewGuid(),
            OperationId = operationId,
            RuleId = ruleId,
            OriginalPath = canonicalSource,
            QuarantinePath = destPath,
            VolumeRoot = sourceRoot,
            SizeBytes = fileSize,
            QuarantinedAtUtc = DateTimeOffset.UtcNow,
            // Quarantined files moved within the same volume still occupy space on that drive.
            SameVolumeAsOriginal = sameVolume,
            TransferState = QuarantineTransferState.QuarantinePending
        };

        await _historyStore.RecordQuarantineEntryAsync(entry, cancellationToken);
        if (HasReparsePoint(canonicalSource) || HasReparsePoint(opDir))
            throw new IOException("A transfer path changed. Review the pending quarantine record.");
        File.Move(canonicalSource, destPath);
        await CompleteTransferAsync(entry);
        return entry with { TransferState = QuarantineTransferState.Complete };
    }

    public async Task<bool> RestoreFileAsync(
        QuarantineManifestEntry entry,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (!entry.CanRestore || !File.Exists(entry.QuarantinePath))
            return false;

        string source = Path.GetFullPath(entry.QuarantinePath);
        string operationFolder = Path.GetFullPath(Path.Combine(_quarantineRoot, entry.OperationId.ToString("N")));
        string target = Path.GetFullPath(entry.OriginalPath);
        if (!string.Equals(Path.GetDirectoryName(source), operationFolder, StringComparison.OrdinalIgnoreCase) ||
            HasReparsePoint(source) || HasReparsePoint(target) ||
            NativeFileMetadata.IsCloudPlaceholder(File.GetAttributes(source)) ||
            NativeFileMetadata.IsHardLinked(source) ||
            ProtectedPaths.IsProtectedFilesystemPath(target) ||
            ProtectedPaths.IsProtectedCredentialOrSaveArtifact(target) ||
            File.Exists(target) || Directory.Exists(target))
            return false;

        if (!await _historyStore.TryUpdateQuarantineTransferAsync(
            entry, QuarantineTransferState.RestorePending, cancellationToken: cancellationToken))
            return false;

        string? parentDir = Path.GetDirectoryName(target);
        if (!string.IsNullOrEmpty(parentDir))
            Directory.CreateDirectory(parentDir);

        if (HasReparsePoint(source) || HasReparsePoint(target))
            throw new IOException("A transfer path changed. Review the pending restore record.");
        File.Move(source, target);
        await CompleteTransferAsync(entry with { TransferState = QuarantineTransferState.RestorePending },
            DateTimeOffset.UtcNow);
        return true;
    }

    public async Task<bool> DeleteQuarantinedFileAsync(
        QuarantineManifestEntry entry,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!entry.CanRestore || !IsRecordedQuarantineCopy(entry) ||
            !await _historyStore.TryUpdateQuarantineTransferAsync(
                entry, QuarantineTransferState.PurgePending, cancellationToken: cancellationToken))
            return false;

        var pending = entry with { TransferState = QuarantineTransferState.PurgePending };
        if (!IsRecordedQuarantineCopy(pending))
            return false;

        try
        {
            File.Delete(pending.QuarantinePath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (IsRecordedQuarantineCopy(pending))
                await _historyStore.TryUpdateQuarantineTransferAsync(pending, QuarantineTransferState.Complete);
            throw;
        }
        if (!await _historyStore.TryUpdateQuarantineTransferAsync(pending, QuarantineTransferState.Purged))
        {
            var entries = await _historyStore.GetOperationQuarantineEntriesAsync(pending.OperationId);
            if (!entries.Any(copy => copy.Id == pending.Id && copy.TransferState == QuarantineTransferState.Purged))
                throw new InvalidOperationException("The file was deleted, but the quarantine record needs reconciliation.");
        }
        return true;
    }

    private bool IsRecordedQuarantineCopy(QuarantineManifestEntry entry)
    {
        var file = new FileInfo(entry.QuarantinePath);
        var operationFolder = Path.GetFullPath(Path.Combine(_quarantineRoot, entry.OperationId.ToString("N")));
        return string.Equals(file.DirectoryName, operationFolder, StringComparison.OrdinalIgnoreCase) &&
            file.Exists && file.Length == entry.SizeBytes && !HasReparsePoint(file.FullName) &&
            !NativeFileMetadata.IsHardLinked(file.FullName) && !NativeFileMetadata.IsCloudPlaceholder(file.Attributes);
    }

    public async Task<QuarantineReconciliationOutcome> ReconcilePendingEntryAsync(
        QuarantineManifestEntry entry,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (!entry.CanReconcile)
            return new QuarantineReconciliationOutcome(true, false, "Transfer is already finalized.");

        if (entry.TransferState == QuarantineTransferState.PurgePending)
        {
            var path = Path.GetFullPath(entry.QuarantinePath);
            var purgeFolder = Path.GetFullPath(Path.Combine(_quarantineRoot, entry.OperationId.ToString("N")));
            if (!string.Equals(Path.GetDirectoryName(path), purgeFolder, StringComparison.OrdinalIgnoreCase) ||
                HasReparsePoint(path) || Directory.Exists(path))
                return new QuarantineReconciliationOutcome(false, false, "The quarantine path needs manual review.");

            if (File.Exists(path))
                return new QuarantineReconciliationOutcome(false, false, "The copy still exists. Review it before taking action.");

            bool reconciled = await _historyStore.TryUpdateQuarantineTransferAsync(
                entry, QuarantineTransferState.Purged, cancellationToken: cancellationToken);
            return new QuarantineReconciliationOutcome(reconciled, false,
                reconciled ? "The quarantined copy is gone. The record now shows deletion." :
                "The record changed. Refresh Recovery and try again.");
        }

        bool originalExists = File.Exists(entry.OriginalPath);
        bool quarantineExists = File.Exists(entry.QuarantinePath);

        if (originalExists && quarantineExists)
        {
            return new QuarantineReconciliationOutcome(
                Resolved: false,
                HasCollision: true,
                Summary: "Both original and quarantine files exist (likely an interrupted cross-volume transfer). Inspect both paths before deleting either copy.");
        }

        if (originalExists)
            return new QuarantineReconciliationOutcome(false, false,
                "A file exists at the original location. Confirm its contents before closing the recovery record.");
        if (!quarantineExists)
            return new QuarantineReconciliationOutcome(false, false, "Neither copy could be found. Review the two paths.");

        var copy = new FileInfo(entry.QuarantinePath);
        var operationFolder = Path.GetFullPath(Path.Combine(_quarantineRoot, entry.OperationId.ToString("N")));
        if (entry.TransferState != QuarantineTransferState.QuarantinePending ||
            !entry.SameVolumeAsOriginal || copy.Length != entry.SizeBytes ||
            !string.Equals(copy.DirectoryName, operationFolder, StringComparison.OrdinalIgnoreCase) ||
            HasReparsePoint(copy.FullName) || HasReparsePoint(entry.OriginalPath))
            return new QuarantineReconciliationOutcome(false, false, "The quarantined copy needs manual review before recovery.");

        bool updated = await _historyStore.TryUpdateQuarantineTransferAsync(
            entry, QuarantineTransferState.Complete, cancellationToken: cancellationToken);
        return updated
            ? new QuarantineReconciliationOutcome(true, false, "Found the same-drive quarantine copy at the recorded path and size. You can now review and restore it.")
            : new QuarantineReconciliationOutcome(false, false, "The recovery record changed. Refresh Recovery and review its current status.");
    }

    private static bool HasReparsePoint(string path)
    {
        for (string? current = path; current is not null; current = Path.GetDirectoryName(current))
        {
            try
            {
                if (File.GetAttributes(current).HasFlag(FileAttributes.ReparsePoint))
                    return true;
            }
            catch (FileNotFoundException) { }
            catch (DirectoryNotFoundException) { }
        }

        return false;
    }

    private async Task CompleteTransferAsync(QuarantineManifestEntry pending, DateTimeOffset? restoredAtUtc = null)
    {
        // Once a move begins, finish recording it even if the caller cancels.
        if (!await _historyStore.TryUpdateQuarantineTransferAsync(
            pending, QuarantineTransferState.Complete, restoredAtUtc))
            throw new InvalidOperationException($"Quarantine manifest entry {pending.Id} changed during transfer.");
    }
}
