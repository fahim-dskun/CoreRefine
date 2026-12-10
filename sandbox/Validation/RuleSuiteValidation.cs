using CoreRefine.Core;
using CoreRefine.Core.Engine;
using CoreRefine.Core.Models;
using CoreRefine.Core.Safety;
using CoreRefine.Diagnostics;
using CoreRefine.Rules;
using CoreRefine.Storage;

internal static class RuleSuiteValidation
{
    private static readonly string[] ValidatableCleaningRuleIds =
    [
        "CLN-TEMP-USER-001",
        "CLN-DUMP-CRASH-003",
        "CLN-BRW-CHROME-004",
        "CLN-BRW-EDGE-005",
        "CLN-BRW-BRAVE-006",
        "CLN-BRW-OPERA-007",
        "CLN-BRW-FIREFOX-008",
        "CLN-GAM-LAUNCHERS-009",
        "CLN-COM-APPS-010",
        "CLN-GAM-RIOT-013",
        "CLN-COM-ZOOM-015",
        "CLN-DEV-JETBRAINS-LOG-020",
        "CLN-DEV-ANDROID-LOG-021",
        "CLN-DEV-DOCKER-LOG-022",
        "CLN-TEMP-WIN-002",
        "CLN-DEV-TOOLS-011",
        "CLN-DX-SHADER-004",
        "CLN-DX-INTEL-014",
        "CLN-DEV-NUGET-PLUGIN-019",
        "CLN-CREATIVE-VFX-017"
    ];

    private static readonly string[] ValidatableRegistryRuleIds =
    [
        "GAM-MODE-001",
        "GAM-DVR-002",
        "DEB-SEARCH-BING-001",
        "DEB-CONTENT-SILENT-002",
        "DEB-WIDGETS-COPILOT-003",
        "DEB-START-RECS-005",
        "DEB-TASKBAR-SEARCH-006",
        "DEB-EXPLORER-EXT-007",
        "PRI-ADVERTISING-ID-001",
        "PRI-TAILORED-EXP-002",
        "PRI-APP-TRACKING-003",
        "OPT-STORAGE-SENSE-001",
        "REG-BG-APPS-AUDIT-002"
    ];

    internal static async Task<string> RunAllAsync(string root)
    {
        var catalog = await new JsonRuleCatalogProvider(@"C:\CoreRefineInput\App\rules\core-rules.v1.json")
            .LoadCatalogAsync();

        var store = new SqliteOperationHistoryStore(Path.Combine(root, "suite.db"));
        await store.InitializeAsync();

        var quarantine = new QuarantineService(store, Path.Combine(root, "SuiteQuarantine"));
        var writer = new WindowsRegistryWriter();
        var recoveryService = new OperationRecoveryService(store, writer, quarantine);
        var pipeline = new RemediationPipeline(
            new SystemEvidenceCollector(new SafeFileScanner()),
            new DefaultIssueDetector(),
            new SafetyValidator(),
            new DryRunBackupCoordinator(writer),
            new SafeRuleExecutor(quarantine, writer, new AllowlistedCommandRunner()),
            store);

        // 1. Validate HKCU registry rules individually inside disposable Windows Sandbox guest.
        // Note: DEB-WIDGETS-COPILOT-003 (TaskbarDa) is expected to fail safely under Windows 11 UCPD.sys and remain disabled.
        var passedRegistry = new List<string>();
        var ucpdBlockedRegistry = new List<string>();
        foreach (var id in ValidatableRegistryRuleIds)
        {
            var baseRule = catalog.Rules.Single(r => r.Id == id);
            var candidate = baseRule with
            {
                ExecutionEnabled = true,
                ValidationStatus = ValidationStatus.ProductionReady
            };

            var approved = new HashSet<string> { id };
            var liveReport = await pipeline.RunAsync([candidate], OperationMode.Live, approved);
            var step = liveReport.ExecutionResults.Single();
            if (id == "DEB-WIDGETS-COPILOT-003")
            {
                Require(!step.Succeeded, "DEB-WIDGETS-COPILOT-003 unexpectedly bypassed Windows UCPD protection.");
                ucpdBlockedRegistry.Add($"{id}=>BlockedCleanly({step.Status})");
                continue;
            }

            Require(step.Succeeded && !step.WasSkipped && step.VerificationPassed,
                $"Rule {id} failed live execution or verification: {step.Summary} | {step.VerificationMessage}");

            var opRecord = (await store.GetRecentOperationsAsync(10)).First(o => o.RuleId == id && o.Mode == OperationMode.Live);
            var (undone, undoMsg) = await recoveryService.UndoOperationAsync(opRecord);
            Require(undone, $"Undo failed for rule {id}: {undoMsg}");
            passedRegistry.Add(id);
        }

        // 2. Validate cleaning rules against isolated guest profile directories (incl. wildcard Firefox cache2)
        var guestLocal = Path.Combine(root, "GuestProfile", "Local");
        var guestRoaming = Path.Combine(root, "GuestProfile", "Roaming");
        Directory.CreateDirectory(guestLocal);
        Directory.CreateDirectory(guestRoaming);

        var prevLocal = Environment.GetEnvironmentVariable("LOCALAPPDATA");
        var prevRoaming = Environment.GetEnvironmentVariable("APPDATA");
        var prevProfile = Environment.GetEnvironmentVariable("USERPROFILE");

        int cleanValidated = 0;
        var passedCleaning = new List<string>();
        var blockedCleaning = new List<string>();
        try
        {
            Environment.SetEnvironmentVariable("LOCALAPPDATA", guestLocal);
            Environment.SetEnvironmentVariable("APPDATA", guestRoaming);
            Environment.SetEnvironmentVariable("USERPROFILE", Path.Combine(root, "GuestProfile"));

            // Seed sample disposable cache files (> 8 days old) + protected Login Data inside each expanded path
            foreach (var id in ValidatableCleaningRuleIds)
            {
                var baseRule = catalog.Rules.Single(r => r.Id == id);
                if (id == "CLN-TEMP-WIN-002")
                {
                    Require(baseRule.RequiresAdmin && baseRule.TargetSpec?.PathTemplate == @"%SystemRoot%\Temp",
                        "Windows Temp cleanup must stay scoped to Windows Temp and require elevation.");
                    baseRule = baseRule with
                    {
                        TargetSpec = baseRule.TargetSpec! with { PathTemplate = Path.Combine(guestLocal, "SystemTempFixture") }
                    };
                }

                // Seed a Firefox wildcard profile folder for CLN-BRW-FIREFOX-008 and Chrome/Edge profile folders
                if (id == "CLN-BRW-FIREFOX-008")
                    Directory.CreateDirectory(Path.Combine(guestLocal, "Mozilla", "Firefox", "Profiles", "sandbox.default-release", "cache2"));
                if (id == "CLN-BRW-CHROME-004")
                    Directory.CreateDirectory(Path.Combine(guestLocal, "Google", "Chrome", "User Data", "Default", "Cache"));
                if (id == "CLN-BRW-EDGE-005")
                    Directory.CreateDirectory(Path.Combine(guestLocal, "Microsoft", "Edge", "User Data", "Default", "Cache"));
                if (id == "CLN-BRW-BRAVE-006")
                    Directory.CreateDirectory(Path.Combine(guestLocal, "BraveSoftware", "Brave-Browser", "User Data", "Default", "Cache"));
                if (id == "CLN-DEV-JETBRAINS-LOG-020")
                    Directory.CreateDirectory(Path.Combine(guestLocal, "JetBrains", "SandboxIDE", "log"));
                if (id == "CLN-DEV-ANDROID-LOG-021")
                    Directory.CreateDirectory(Path.Combine(guestLocal, "Google", "AndroidStudioSandbox", "log"));

                var expandedTargets = RulePathExpander.Expand(baseRule);
                bool filtersExtensions = baseRule.TargetSpec?.AllowedFileExtensions.Count > 0;
                string extension = filtersExtensions ? ".LOG" : ".tmp";
                var seededFiles = new List<(string Aged, string Recent, string Cred, string? Other)>();

                foreach (var targetDir in expandedTargets)
                {
                    if (targetDir.StartsWith(@"C:\Program Files", StringComparison.OrdinalIgnoreCase) ||
                        targetDir.StartsWith(@"C:\ProgramData", StringComparison.OrdinalIgnoreCase))
                        continue;

                    Directory.CreateDirectory(targetDir);
                    var aged = Path.Combine(targetDir, $"aged_{Guid.NewGuid():N}{extension}");
                    var recent = Path.Combine(targetDir, $"recent_{Guid.NewGuid():N}{extension}");
                    var cred = Path.Combine(targetDir, "Login Data");
                    var other = filtersExtensions ? Path.Combine(targetDir, $"state_{Guid.NewGuid():N}.json") : null;

                    await File.WriteAllTextAsync(aged, "disposable cache payload");
                    await File.WriteAllTextAsync(recent, "active session payload");
                    await File.WriteAllTextAsync(cred, "protected credential");
                    File.SetLastWriteTimeUtc(aged, DateTime.UtcNow.AddDays(-10));
                    if (other is not null)
                    {
                        await File.WriteAllTextAsync(other, "unrelated app state");
                        File.SetLastWriteTimeUtc(other, DateTime.UtcNow.AddDays(-10));
                    }
                    seededFiles.Add((aged, recent, cred, other));
                }

                Require(seededFiles.Count > 0, $"No fixtures were created for {id}.");

                var candidate = baseRule with
                {
                    ExecutionEnabled = true,
                    ValidationStatus = ValidationStatus.ProductionReady
                };

                var liveReport = await pipeline.RunAsync([candidate], OperationMode.Live, new HashSet<string> { id });
                var step = liveReport.ExecutionResults.Single();
                if (!step.Succeeded || step.WasSkipped)
                {
                    blockedCleaning.Add($"{id}=>{step.Summary}");
                    continue;
                }

                foreach (var (aged, recent, cred, other) in seededFiles)
                {
                    Require(!File.Exists(aged), $"Aged file was not quarantined for {id}: {aged}");
                    Require(File.Exists(recent), $"Recent file was unexpectedly moved for {id}: {recent}");
                    Require(File.Exists(cred), $"Protected credential was unexpectedly moved for {id}: {cred}");
                    Require(other is null || File.Exists(other), $"An unrelated file was moved for {id}: {other}");
                }

                var opRecord = (await store.GetRecentOperationsAsync(10)).First(o => o.RuleId == id && o.Mode == OperationMode.Live);
                var (undone, undoMsg) = await recoveryService.UndoOperationAsync(opRecord);
                Require(undone, $"Quarantine undo failed for {id}: {undoMsg}");

                foreach (var (aged, _, _, _) in seededFiles)
                    Require(File.Exists(aged) && await File.ReadAllTextAsync(aged) == "disposable cache payload",
                        $"Original bytes were not restored by Undo for {id}: {aged}");

                cleanValidated++;
                passedCleaning.Add(id);
            }
        }
        finally
        {
            Environment.SetEnvironmentVariable("LOCALAPPDATA", prevLocal);
            Environment.SetEnvironmentVariable("APPDATA", prevRoaming);
            Environment.SetEnvironmentVariable("USERPROFILE", prevProfile);
        }

        // 3. Validate QuarantineReconciliation on interrupted/collision states
        var colSource = Path.Combine(root, "collision.tmp");
        var colQuar = Path.Combine(root, "SuiteQuarantine", "col_copy.tmp");
        await File.WriteAllTextAsync(colSource, "a");
        await File.WriteAllTextAsync(colQuar, "b");
        var collisionEntry = new QuarantineManifestEntry
        {
            Id = Guid.NewGuid(),
            OperationId = Guid.NewGuid(),
            RuleId = "TEST-COLLISION",
            OriginalPath = colSource,
            QuarantinePath = colQuar,
            VolumeRoot = @"C:\",
            SizeBytes = 1,
            QuarantinedAtUtc = DateTimeOffset.UtcNow,
            SameVolumeAsOriginal = false,
            TransferState = QuarantineTransferState.RestorePending
        };
        await store.RecordQuarantineEntryAsync(collisionEntry);
        var colOutcome = await quarantine.ReconcilePendingEntryAsync(collisionEntry);
        Require(colOutcome.HasCollision && !colOutcome.Resolved && File.Exists(colSource) && File.Exists(colQuar),
            "ReconcilePendingEntryAsync failed to preserve both colliding files.");

        Require(blockedCleaning.Count == 0, $"One or more cleaning rules failed: {string.Join(" ; ", blockedCleaning)}");
        const string diskRuleId = "REP-DISK-CHKDSK-SCAN-007";
        var diskRule = catalog.Rules.Single(rule => rule.Id == diskRuleId);
        using var diskTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        var diskRun = await pipeline.RunAsync([diskRule], OperationMode.Live,
            new HashSet<string> { diskRuleId }, diskTimeout.Token);
        var diskResult = diskRun.ExecutionResults.Single();
        Require(diskResult.VerificationPassed, $"Read-only disk check failed: {diskResult.Summary}");

        return $"PassedRegistry({passedRegistry.Count}): [{string.Join(",", passedRegistry)}]; ExpectedUcpdGuard({ucpdBlockedRegistry.Count}): [{string.Join(",", ucpdBlockedRegistry)}]; PassedCleaning({cleanValidated}): [{string.Join(",", passedCleaning)}]; CollisionReconciliation(OK); Diagnostics: {diskRuleId}=passed";
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }
}
