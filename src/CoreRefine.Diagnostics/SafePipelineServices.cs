using CoreRefine.Core;
using CoreRefine.Core.Interfaces;
using CoreRefine.Core.Models;
using CoreRefine.Core.Safety;

namespace CoreRefine.Diagnostics;

public sealed class DryRunBackupCoordinator(IRegistryWriter? registryWriter = null) : IBackupCoordinator
{
    private readonly IRegistryWriter _registryWriter = registryWriter ?? new WindowsRegistryWriter();

    internal static IReadOnlyList<RegistryTargetEntry> ResolveRegistryTargets(DiagnosticRule rule)
    {
        var targets = new List<RegistryTargetEntry>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void TryAdd(RegistryTargetEntry candidate)
        {
            if (string.IsNullOrWhiteSpace(candidate.Hive) || string.IsNullOrWhiteSpace(candidate.SubKey))
                return;

            string key = $"{candidate.Hive}\\{candidate.SubKey}\\{candidate.ValueName}";
            if (seen.Add(key))
                targets.Add(candidate);
        }

        if (rule.TargetSpec?.RegistryTargets is { Count: > 0 } multi)
        {
            foreach (var rt in multi)
                TryAdd(rt);
        }

        if (!string.IsNullOrWhiteSpace(rule.TargetSpec?.RegistryHive) &&
            !string.IsNullOrWhiteSpace(rule.TargetSpec?.RegistrySubKey))
        {
            TryAdd(new RegistryTargetEntry
            {
                Hive = rule.TargetSpec.RegistryHive,
                SubKey = rule.TargetSpec.RegistrySubKey,
                ValueName = rule.TargetSpec.RegistryValueName ?? string.Empty,
                ValueKind = rule.TargetSpec.RegistryValueKind ?? "DWord",
                DesiredDword = rule.TargetSpec.DesiredDword,
                DesiredString = rule.TargetSpec.DesiredString
            });
        }

        return targets;
    }

    public Task<RecoverySnapshot> PrepareRecoveryAsync(
        Guid operationId,
        DiagnosticRule rule,
        OperationMode mode,
        CancellationToken cancellationToken = default)
    {
        var registryBackups = ResolveRegistryTargets(rule)
            .Select(rt =>
            {
                var backup = _registryWriter.CaptureSnapshot(rt.Hive, rt.SubKey, rt.ValueName);
                return rule.ExecutionMethod switch
                {
                    AllowlistedExecutionMethod.SetRegistryDword => backup with
                    {
                        ExpectedAppliedKind = "DWord",
                        ProposedValue = (rt.DesiredDword ?? 0).ToString(System.Globalization.CultureInfo.InvariantCulture)
                    },
                    AllowlistedExecutionMethod.SetRegistryString => backup with
                    {
                        ExpectedAppliedKind = "String",
                        ProposedValue = rt.DesiredString ?? string.Empty
                    },
                    AllowlistedExecutionMethod.DeleteRegistryValue => backup with { ExpectedAppliedKind = "Missing" },
                    _ => backup
                };
            })
            .ToList();

        var snapshot = new RecoverySnapshot
        {
            OperationId = operationId,
            RuleId = rule.Id,
            CreatedAtUtc = DateTimeOffset.UtcNow,
            IsReversible = rule.Reversible,
            RecoveryNotes = mode == OperationMode.DryRun
                ? $"Dry-run backup preview captured. {rule.RecoveryProcedure}"
                : rule.RecoveryProcedure,
            RegistryBackups = registryBackups
        };

        return Task.FromResult(snapshot);
    }
}

public sealed class SafeRuleExecutor(
    IQuarantineService? quarantineService = null,
    IRegistryWriter? registryWriter = null,
    AllowlistedCommandRunner? commandRunner = null) : IRuleExecutor
{
    private readonly IRegistryWriter _registryWriter = registryWriter ?? new WindowsRegistryWriter();
    private readonly AllowlistedCommandRunner _commandRunner = commandRunner ?? new AllowlistedCommandRunner();

    public async Task<ExecutionStepResult> ExecuteAsync(
        DiagnosticRule rule,
        OperationMode mode,
        SafetyCheckResult safety,
        RecoverySnapshot recovery,
        CancellationToken cancellationToken = default,
        IProgress<MaintenanceProgress>? progress = null)
    {
        if (!safety.IsAllowedForDryRun)
        {
            return new ExecutionStepResult
            {
                RuleId = rule.Id,
                Mode = mode,
                Status = OperationStatus.Skipped,
                Succeeded = false,
                WasSkipped = true,
                Summary = $"Blocked by SafetyValidator: {safety.Explanation}"
            };
        }

        if (mode == OperationMode.DryRun)
        {
            return new ExecutionStepResult
            {
                RuleId = rule.Id,
                Mode = OperationMode.DryRun,
                Status = OperationStatus.Planned,
                Succeeded = true,
                WasSkipped = false,
                Summary = $"[DRY-RUN] Planned {rule.ExecutionMethod} for '{rule.Title}'. Backups captured ({recovery.RegistryBackups.Count} registry entries). Zero changes applied."
            };
        }

        if (!safety.IsAllowedForLiveExecution ||
            (!rule.ExecutionEnabled && rule.ExecutionMethod != AllowlistedExecutionMethod.ReadOnlyInspection))
        {
            return new ExecutionStepResult
            {
                RuleId = rule.Id,
                Mode = OperationMode.Live,
                Status = OperationStatus.Skipped,
                Succeeded = false,
                WasSkipped = true,
                Summary = $"Live execution blocked: {safety.Explanation}"
            };
        }

        switch (rule.ExecutionMethod)
        {
            case AllowlistedExecutionMethod.ReadOnlyInspection:
                return new ExecutionStepResult
                {
                    RuleId = rule.Id,
                    Mode = OperationMode.Live,
                    Status = OperationStatus.Completed,
                    Succeeded = true,
                    WasSkipped = false,
                    Summary = $"Completed read-only inspection for '{rule.Title}'."
                };

            case AllowlistedExecutionMethod.QuarantineClassifiedFiles:
            case AllowlistedExecutionMethod.CleanAllowlistedTempDirectory:
                return await ExecuteQuarantineCleanupAsync(rule, recovery.OperationId, cancellationToken);

            case AllowlistedExecutionMethod.SetRegistryDword:
            case AllowlistedExecutionMethod.SetRegistryString:
            case AllowlistedExecutionMethod.DeleteRegistryValue:
                return ExecuteRegistryChange(rule, recovery);

            case AllowlistedExecutionMethod.RestoreRegistrySnapshot:
                return ExecuteRegistryRestore(rule, recovery);

            case AllowlistedExecutionMethod.RunDismAnalyzeComponentStore:
            case AllowlistedExecutionMethod.RunDismRestoreHealth:
            case AllowlistedExecutionMethod.RunSfcScanNow:
            case AllowlistedExecutionMethod.FlushDnsCache:
            case AllowlistedExecutionMethod.ResetWinsockCatalog:
            case AllowlistedExecutionMethod.ResetMicrosoftStoreCache:
            case AllowlistedExecutionMethod.RunChkdskReadOnly:
                return await ExecuteAllowlistedUtilityAsync(rule, progress, cancellationToken);

            default:
                return new ExecutionStepResult
                {
                    RuleId = rule.Id,
                    Mode = OperationMode.Live,
                    Status = OperationStatus.Skipped,
                    Succeeded = false,
                    WasSkipped = true,
                    Summary = $"CoreRefine cannot apply this action. Check the rule details for supported manual options."
                };
        }
    }

    private async Task<ExecutionStepResult> ExecuteQuarantineCleanupAsync(
        DiagnosticRule rule,
        Guid operationId,
        CancellationToken cancellationToken)
    {
        if (quarantineService is null)
        {
            return new ExecutionStepResult
            {
                RuleId = rule.Id,
                Mode = OperationMode.Live,
                Status = OperationStatus.Skipped,
                Succeeded = false,
                WasSkipped = true,
                Summary = "Quarantine service unavailable."
            };
        }

        if (rule.TargetSpec?.ProcessLockNames is { Count: > 0 } lockProcs)
        {
            var running = ApplicationInventoryCollector.GetRunningProcessNames();
            if (lockProcs.Any(p => running.Contains(p)))
            {
                return new ExecutionStepResult
                {
                    RuleId = rule.Id,
                    Mode = OperationMode.Live,
                    Status = OperationStatus.Skipped,
                    Succeeded = false,
                    WasSkipped = true,
                    Summary = $"Skipped: associated application ({string.Join(", ", lockProcs)}) is currently running."
                };
            }
        }

        int minAgeHours = rule.TargetSpec?.MinAgeHours ?? 48;
        var cutoffUtc = DateTime.UtcNow - TimeSpan.FromHours(Math.Max(0, minAgeHours));
        int quarantinedCount = 0;
        int protectedSkipped = 0;
        int failedCount = 0;
        long sameDriveBytes = 0;
        long reclaimedBytes = 0;

        foreach (var resolved in RulePathExpander.Expand(rule))
        {
            if (!Directory.Exists(resolved) ||
                ProtectedPaths.IsProtectedFilesystemPath(resolved) ||
                SafeFileScanner.IsReparsePoint(resolved))
            {
                continue;
            }

            foreach (var file in Directory.EnumerateFiles(resolved, "*", new EnumerationOptions
            {
                IgnoreInaccessible = true,
                RecurseSubdirectories = true,
                AttributesToSkip = FileAttributes.ReparsePoint
            }))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (rule.TargetSpec?.MatchesFileName(file) == false)
                    continue;
                try
                {
                    if (ProtectedPaths.IsProtectedFilesystemPath(file) ||
                        ProtectedPaths.IsProtectedCredentialOrSaveArtifact(file) ||
                        SafeFileScanner.IsReparsePoint(file))
                    {
                        protectedSkipped++;
                        continue;
                    }

                    var fi = new FileInfo(file);
                    if (fi.LastWriteTimeUtc > cutoffUtc)
                        continue;

                    var entry = await quarantineService.QuarantineFileAsync(operationId, rule.Id, file, cancellationToken);
                    if (entry is not null && !File.Exists(entry.OriginalPath) && File.Exists(entry.QuarantinePath))
                    {
                        quarantinedCount++;
                        if (entry.SameVolumeAsOriginal)
                            sameDriveBytes += entry.SizeBytes;
                        else
                            reclaimedBytes += entry.SizeBytes;
                    }
                    else
                    {
                        failedCount++;
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    failedCount++;
                }
            }
        }

        var status = failedCount > 0
            ? OperationStatus.PartialFailure
            : OperationStatus.Completed;

        return new ExecutionStepResult
        {
            RuleId = rule.Id,
            Mode = OperationMode.Live,
            Status = status,
            Succeeded = quarantinedCount > 0 || failedCount == 0,
            WasSkipped = false,
            ReclaimedBytes = reclaimedBytes,
            QuarantinedBytesSameDrive = sameDriveBytes,
            VerificationPassed = failedCount == 0,
            VerificationMessage = $"Confirmed {quarantinedCount} quarantined file(s); {protectedSkipped} protected file(s) preserved; failed: {failedCount}.",
            Summary = $"Quarantined {quarantinedCount} file(s) ({DefaultIssueDetector.FormatBytes(sameDriveBytes)} held on same drive, {DefaultIssueDetector.FormatBytes(reclaimedBytes)} freed). Protected skipped: {protectedSkipped}. Failed: {failedCount}."
        };
    }

    private ExecutionStepResult ExecuteRegistryChange(DiagnosticRule rule, RecoverySnapshot recovery)
    {
        var applied = new List<RegistryBackupEntry>();
        try
        {
            var targets = DryRunBackupCoordinator.ResolveRegistryTargets(rule);

            if (targets.Count == 0)
                throw new InvalidOperationException("No registry targets were configured.");

            var changes = targets.Select(target => (Target: target, Backup:
                recovery.RegistryBackups.FirstOrDefault(b =>
                    b.Hive.Equals(target.Hive, StringComparison.OrdinalIgnoreCase) &&
                    b.SubKey.Equals(target.SubKey, StringComparison.OrdinalIgnoreCase) &&
                    b.ValueName.Equals(target.ValueName, StringComparison.OrdinalIgnoreCase))
                ?? throw new InvalidOperationException($"Missing recovery snapshot for '{target.ValueName}'."))).ToArray();

            foreach (var (target, backup) in changes)
            {
                if (rule.ExecutionMethod == AllowlistedExecutionMethod.DeleteRegistryValue &&
                    target.ExpectedCurrentValue is { } expected)
                {
                    var current = _registryWriter.ReadValue(target.Hive, target.SubKey, target.ValueName);
                    if (!backup.ExistedBefore || backup.ValueKind != target.ValueKind ||
                        backup.SerializedValue != expected || !current.Exists ||
                        current.ValueKind != target.ValueKind || current.Value != expected)
                        throw new InvalidOperationException("The value changed after review. Refresh Registry Diagnostics and try again.");
                }

                bool ok = rule.ExecutionMethod switch
                {
                    AllowlistedExecutionMethod.SetRegistryDword => _registryWriter.SetDword(
                        target.Hive, target.SubKey, target.ValueName, target.DesiredDword ?? 0),
                    AllowlistedExecutionMethod.SetRegistryString => _registryWriter.SetString(
                        target.Hive, target.SubKey, target.ValueName, target.DesiredString ?? string.Empty),
                    AllowlistedExecutionMethod.DeleteRegistryValue => _registryWriter.DeleteValue(
                        target.Hive, target.SubKey, target.ValueName),
                    _ => false
                };

                if (!ok)
                    throw new InvalidOperationException($"Registry operation failed at {target.Hive}\\{target.SubKey}\\{target.ValueName}.");

                applied.Add(backup);
            }

            return new ExecutionStepResult
            {
                RuleId = rule.Id,
                Mode = OperationMode.Live,
                Status = OperationStatus.Completed,
                Succeeded = true,
                WasSkipped = false,
                Summary = $"Applied {targets.Count} registry target(s) with backup snapshot preserved."
            };
        }
        catch (Exception ex)
        {
            applied.Reverse();
            int restored = RestoreRegistryEntries(applied);

            return new ExecutionStepResult
            {
                RuleId = rule.Id,
                Mode = OperationMode.Live,
                Status = applied.Count > 0 && restored == applied.Count
                    ? OperationStatus.RolledBack : OperationStatus.PartialFailure,
                Succeeded = false,
                WasSkipped = false,
                Summary = $"Registry change stopped. Restored {restored}/{applied.Count} applied value(s). {ex.Message}"
            };
        }
    }

    private ExecutionStepResult ExecuteRegistryRestore(DiagnosticRule rule, RecoverySnapshot recovery)
    {
        int restored = RestoreRegistryEntries(recovery.RegistryBackups);

        bool allOk = restored == recovery.RegistryBackups.Count;
        return new ExecutionStepResult
        {
            RuleId = rule.Id,
            Mode = OperationMode.Live,
            Status = allOk ? OperationStatus.Completed : OperationStatus.PartialFailure,
            Succeeded = allOk,
            WasSkipped = false,
            Summary = $"Restored {restored}/{recovery.RegistryBackups.Count} registry backup entries."
        };
    }

    private int RestoreRegistryEntries(IEnumerable<RegistryBackupEntry> entries)
    {
        int restored = 0;
        foreach (var entry in entries)
        {
            try
            {
                if (_registryWriter.RestoreSnapshot(entry))
                    restored++;
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException
                or IOException or ArgumentException or FormatException)
            {
                // Keep processing independent backups. The result reports incomplete recovery.
            }
        }

        return restored;
    }

    private async Task<ExecutionStepResult> ExecuteAllowlistedUtilityAsync(
        DiagnosticRule rule,
        IProgress<MaintenanceProgress>? progress,
        CancellationToken cancellationToken)
    {
        (string Executable, string[] Arguments) invocation = rule.ExecutionMethod switch
        {
            AllowlistedExecutionMethod.RunDismAnalyzeComponentStore =>
                ("dism.exe", ["/Online", "/Cleanup-Image", "/AnalyzeComponentStore"]),
            AllowlistedExecutionMethod.RunDismRestoreHealth =>
                ("dism.exe", ["/Online", "/Cleanup-Image", "/RestoreHealth"]),
            AllowlistedExecutionMethod.RunSfcScanNow => ("sfc.exe", ["/scannow"]),
            AllowlistedExecutionMethod.FlushDnsCache => ("ipconfig.exe", ["/flushdns"]),
            AllowlistedExecutionMethod.ResetWinsockCatalog => ("netsh.exe", ["winsock", "reset"]),
            AllowlistedExecutionMethod.ResetMicrosoftStoreCache => ("wsreset.exe", []),
            AllowlistedExecutionMethod.RunChkdskReadOnly =>
                ("chkdsk.exe", [Path.GetPathRoot(Environment.SystemDirectory)!.TrimEnd('\\')]),
            _ => throw new InvalidOperationException($"No system utility is configured for {rule.ExecutionMethod}.")
        };

        progress?.Report(new MaintenanceProgress(rule.Title, null, null));
        var result = await _commandRunner.RunSystemUtilityAsync(
            invocation.Executable,
            invocation.Arguments,
            dryRun: false,
            rule.IsServicingAction || rule.ExecutionMethod == AllowlistedExecutionMethod.RunDismAnalyzeComponentStore
                ? TimeSpan.FromHours(2) : TimeSpan.FromMinutes(20),
            cancellationToken,
            (percent, remaining) => progress?.Report(new MaintenanceProgress(rule.Title, percent, remaining)));

        var output = string.IsNullOrWhiteSpace(result.StandardError) ? result.StandardOutput : result.StandardError;
        output = output.Trim();
        bool sfc = rule.ExecutionMethod == AllowlistedExecutionMethod.RunSfcScanNow;
        bool sfcUnresolved = sfc && HasUnresolvedSfcFindings(result.StandardOutput);
        bool completed = result.Executed && result.ExitCode == 0 && !sfcUnresolved;
        bool verified = completed && (!rule.IsServicingAction ||
            sfc && result.StandardOutput.Contains("did not find any integrity violations", StringComparison.OrdinalIgnoreCase));
        if (output.Length > 2500)
        {
            int firstFullLine = output.IndexOf('\n', output.Length - 2500);
            output = firstFullLine < 0 ? output[^2500..] : output[(firstFullLine + 1)..].TrimStart();
        }

        return new ExecutionStepResult
        {
            RuleId = rule.Id,
            Mode = OperationMode.Live,
            Status = completed ? OperationStatus.Completed : OperationStatus.PartialFailure,
            Succeeded = completed,
            WasSkipped = !result.Executed,
            VerificationPassed = verified,
            VerificationMessage = sfcUnresolved ? "Windows reports that some files could not be repaired." :
                completed && !verified ? "Windows finished the command. Review its findings and any restart instructions." :
                verified ? "Windows reported command completion." : null,
            Summary = result.BlockedReason ?? $"{invocation.Executable} exited with code {result.ExitCode}.\n{output}".TrimEnd()
        };
    }

    internal static bool HasUnresolvedSfcFindings(string output) =>
        output.Contains("unable to fix some of them", StringComparison.OrdinalIgnoreCase) ||
        output.Contains("could not perform the requested operation", StringComparison.OrdinalIgnoreCase) ||
        output.Contains("could not start the repair service", StringComparison.OrdinalIgnoreCase);

    public Task<(bool Passed, string Message)> VerifyAsync(
        DiagnosticRule rule,
        OperationMode mode,
        CancellationToken cancellationToken = default)
    {
        if (mode == OperationMode.DryRun)
            return Task.FromResult((true, "Dry-run simulation verified; system state remains untouched."));

        if (rule.ExecutionMethod is AllowlistedExecutionMethod.SetRegistryDword
            or AllowlistedExecutionMethod.SetRegistryString
            or AllowlistedExecutionMethod.DeleteRegistryValue)
        {
            var targets = DryRunBackupCoordinator.ResolveRegistryTargets(rule);

            foreach (var target in targets)
            {
                var (exists, _, currentVal) = _registryWriter.ReadValue(target.Hive, target.SubKey, target.ValueName);
                if (rule.ExecutionMethod == AllowlistedExecutionMethod.DeleteRegistryValue)
                {
                    if (exists)
                        return Task.FromResult((false, $"Verification failed: '{target.ValueName}' still exists."));
                }
                else
                {
                    string expected = rule.ExecutionMethod == AllowlistedExecutionMethod.SetRegistryDword
                        ? (target.DesiredDword ?? 0).ToString()
                        : (target.DesiredString ?? string.Empty);

                    if (!exists || !string.Equals(currentVal, expected, StringComparison.Ordinal))
                        return Task.FromResult((false, $"Verification failed: '{target.ValueName}' is '{currentVal ?? "(missing)"}' (expected '{expected}')."));
                }
            }

            return Task.FromResult((true, $"Verified {targets.Count} registry target(s) match expected configuration."));
        }

        return Task.FromResult((false, $"Automatic verification is unavailable. Review: {rule.VerificationMethod}"));
    }
}
