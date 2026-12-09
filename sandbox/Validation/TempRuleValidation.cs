using CoreRefine.Core;
using CoreRefine.Core.Engine;
using CoreRefine.Core.Safety;
using CoreRefine.Diagnostics;
using CoreRefine.Rules;
using CoreRefine.Storage;

internal static class TempRuleValidation
{
    internal static async Task RunAsync(string root)
    {
        const string id = "CLN-TEMP-USER-001";
        var catalog = await new JsonRuleCatalogProvider(@"C:\CoreRefineInput\App\rules\core-rules.v1.json")
            .LoadCatalogAsync();
        var shippedRule = catalog.Rules.Single(rule => rule.Id == id);
        Require(shippedRule.ExecutionEnabled && shippedRule.ValidationStatus == ValidationStatus.ProductionReady,
            "The promoted temp rule must be ProductionReady with ExecutionEnabled=true.");
        var disabledRule = catalog.Rules.Single(rule => rule.Id == "WUP-RESET-CACHE-002");
        Require(!disabledRule.ExecutionEnabled, "Unvalidated Windows Update repair rule must remain disabled.");

        var localData = Path.Combine(root, "TempRuleProfile");
        var temp = Directory.CreateDirectory(Path.Combine(localData, "Temp")).FullName;
        var aged = Path.Combine(temp, "aged.tmp");
        var recent = Path.Combine(temp, "recent.tmp");
        await File.WriteAllTextAsync(aged, "aged temporary data");
        await File.WriteAllTextAsync(recent, "recent temporary data");
        File.SetLastWriteTimeUtc(aged, DateTime.UtcNow.AddHours(-72));

        var store = new SqliteOperationHistoryStore(Path.Combine(root, "temp-rule.db"));
        var quarantine = new QuarantineService(store, Path.Combine(root, "TempRuleQuarantine"));
        var scanner = new SafeFileScanner();
        var pipeline = new RemediationPipeline(new SystemEvidenceCollector(scanner), new DefaultIssueDetector(),
            new SafetyValidator(), new DryRunBackupCoordinator(), new SafeRuleExecutor(quarantine), store);
        var approved = new HashSet<string> { id };
        var previousLocalData = Environment.GetEnvironmentVariable("LOCALAPPDATA");
        try
        {
            Environment.SetEnvironmentVariable("LOCALAPPDATA", localData);
            Require(Environment.ExpandEnvironmentVariables(shippedRule.TargetSpec!.PathTemplate!) == temp,
                "The original catalog target did not resolve to the disposable fixture.");
            var disabled = await pipeline.RunAsync([disabledRule], OperationMode.Live, new HashSet<string> { disabledRule.Id });
            Require(disabled.ExecutionResults.Single().WasSkipped && File.Exists(aged),
                "The shipped execution gate did not block the unvalidated rule.");

            var unapproved = await pipeline.RunAsync([shippedRule], OperationMode.Live);
            Require(unapproved.ExecutionResults.Count == 0 && File.Exists(aged) &&
                unapproved.Evidence.FileScans.Single().EligibleFilesCount == 1,
                "Detection or approval gating failed for the aged temp fixture.");

            var live = await pipeline.RunAsync([shippedRule], OperationMode.Live, approved);
            var result = live.ExecutionResults.Single();
            var entry = (await store.GetQuarantineEntriesAsync()).Single();
            Require(result.Succeeded && result.VerificationPassed && result.ReclaimedBytes == 0 &&
                result.QuarantinedBytesSameDrive == entry.SizeBytes && !File.Exists(aged) && File.Exists(recent),
                "Approved execution did not preserve recent files or report the move accurately.");
            Require(await quarantine.RestoreFileAsync(entry) && await File.ReadAllTextAsync(aged) == "aged temporary data",
                "The temp rule fixture could not be restored.");
        }
        finally
        {
            Environment.SetEnvironmentVariable("LOCALAPPDATA", previousLocalData);
        }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }
}
