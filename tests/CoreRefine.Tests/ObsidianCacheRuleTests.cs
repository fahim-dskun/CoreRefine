using System.Diagnostics;
using System.Security.Cryptography;
using CoreRefine.Core;
using CoreRefine.Core.Models;
using CoreRefine.Core.Safety;
using CoreRefine.Diagnostics;
using CoreRefine.Rules;
using CoreRefine.Storage;
using Microsoft.Data.Sqlite;
using Xunit;

namespace CoreRefine.Tests;

/// <summary>
/// Disposable fixture for the CLN-NOTES-OBSIDIAN-023 candidate. It mirrors Obsidian's
/// %APPDATA%\obsidian layout so the shipped path templates are checked for exact matching,
/// recently written and in-use files, and the user data that must stay outside the target.
/// </summary>
public sealed class ObsidianCacheRuleTests : IDisposable
{
    private const string RuleId = "CLN-NOTES-OBSIDIAN-023";

    private static readonly (string Path, int Size)[] AgedCacheFiles =
    [
        (@"Cache\Cache_Data\index", 4096),
        (@"Cache\Cache_Data\data_0", 8192),
        (@"Cache\Cache_Data\f_000001", 16384),
        (@"Code Cache\js\index", 1024),
        (@"Code Cache\js\5c3a1f0e9b2d4c71_0", 3072)
    ];

    private static readonly (string Path, int Size)[] RecentCacheFiles =
    [
        (@"Cache\Cache_Data\f_000002", 2048),
        (@"Code Cache\wasm\index", 512)
    ];

    // Aged on purpose: only exact path matching, not the age filter, keeps these out.
    private static readonly (string Path, int Size)[] ExcludedUserData =
    [
        ("obsidian.json", 256),
        ("Preferences", 512),
        ("Local State", 512),
        ("3bd62f4b9b050f5e.json", 128),
        ("obsidian-1.12.7.asar", 65536),
        (@"IndexedDB\app_obsidian.md_0.indexeddb.leveldb\000003.log", 4096),
        (@"Local Storage\leveldb\000005.ldb", 2048),
        (@"Session Storage\000004.log", 1024),
        (@"Network\Cookies", 1024),
        (@"GPUCache\data_0", 8192)
    ];

    private static readonly (string Path, int Size)[] VaultFiles =
    [
        (@"Notes\Daily.md", 300),
        (@"Notes\.obsidian\workspace.json", 700)
    ];

    private readonly string _root;
    private readonly string _roaming;
    private readonly string _appData;
    private readonly string _vaults;
    private readonly string _state;

    public ObsidianCacheRuleTests()
    {
        _root = Path.Combine(Path.GetTempPath(), $"CoreRefine_Obsidian_{Guid.NewGuid():N}");
        _roaming = Path.Combine(_root, "Roaming");
        _appData = Path.Combine(_roaming, "obsidian");
        _vaults = Path.Combine(_root, "Vaults");
        _state = Path.Combine(_root, "State");
        Directory.CreateDirectory(_state);

        var aged = DateTime.UtcNow.AddDays(-30);
        var recent = DateTime.UtcNow.AddMinutes(-15);
        int seed = 1;
        foreach (var (path, size) in AgedCacheFiles.Concat(ExcludedUserData))
            WriteFile(Path.Combine(_appData, path), size, aged, seed++);
        foreach (var (path, size) in RecentCacheFiles)
            WriteFile(Path.Combine(_appData, path), size, recent, seed++);
        foreach (var (path, size) in VaultFiles)
            WriteFile(Path.Combine(_vaults, path), size, aged, seed++);
    }

    [Fact]
    public async Task ShippedCatalog_DefinesObsidianCacheAsDisabledCandidate()
    {
        var rule = await LoadShippedRuleAsync();

        Assert.Equal(RuleCategory.Cleaner, rule.Category);
        Assert.Equal(AllowlistedExecutionMethod.QuarantineClassifiedFiles, rule.ExecutionMethod);
        Assert.False(rule.ExecutionEnabled);
        Assert.Equal(ValidationStatus.DocumentedCandidate, rule.ValidationStatus);
        Assert.False(rule.RequiresAdmin);
        Assert.Empty(rule.LiveValidatedBuilds);
        Assert.True(rule.Reversible);

        var spec = rule.TargetSpec!;
        Assert.Null(spec.PathTemplate);
        Assert.Equal(new[] { @"%APPDATA%\obsidian\Cache", @"%APPDATA%\obsidian\Code Cache" }, spec.PathTemplates!);
        Assert.Equal(72, spec.MinAgeHours);
        Assert.True(spec.SkipReparsePoints);
        Assert.Equal(FileClassification.OptionalCleanup, spec.DefaultClassification);
        Assert.Equal(new[] { "Obsidian" }, spec.ProcessLockNames!);
    }

    [Fact]
    public async Task PathTemplates_ResolveToOnlyTheTwoCacheFolders()
    {
        var rule = RebaseToFixture(await LoadShippedRuleAsync());

        var resolved = RulePathExpander.Expand(rule);

        Assert.Equal(
            new[] { Path.Combine(_appData, "Cache"), Path.Combine(_appData, "Code Cache") },
            resolved);
    }

    [Fact]
    public async Task ReadOnlyScan_CountsOnlyAgedCacheFiles_AndChangesNothing()
    {
        var rule = RebaseToFixture(await LoadShippedRuleAsync());
        var before = SnapshotUserVisibleFiles();
        var scanner = new SafeFileScanner();

        var summaries = RulePathExpander.Expand(rule)
            .Select(path => scanner.ScanDirectory(rule.Id, rule.Title, path, rule.TargetSpec!.MinAgeHours!.Value))
            .ToList();

        Assert.All(summaries, s => Assert.True(s.DirectoryExists && !s.AccessDenied));
        Assert.Equal(AgedCacheFiles.Length + RecentCacheFiles.Length, summaries.Sum(s => s.TotalFilesInspected));
        Assert.Equal(AgedCacheFiles.Length, summaries.Sum(s => s.EligibleFilesCount));
        Assert.Equal(AgedCacheFiles.Sum(f => (long)f.Size), summaries.Sum(s => s.EligibleBytes));
        Assert.Equal(RecentCacheFiles.Length, summaries.Sum(s => s.RecentFilesSkippedCount));
        Assert.Equal(before, SnapshotUserVisibleFiles());
    }

    [Fact]
    public async Task ShippedRule_StaysPreviewOnly_AndMovesNothing()
    {
        var rule = RebaseToFixture(await LoadShippedRuleAsync());
        var before = SnapshotUserVisibleFiles();

        var safety = new SafetyValidator().Validate(rule, CreateOs(), p => p, _ => false);
        var result = await CreateExecutor().ExecuteAsync(rule, OperationMode.Live, safety, CreateRecovery(rule));

        Assert.True(safety.IsAllowedForDryRun);
        Assert.False(safety.IsAllowedForLiveExecution);
        Assert.Contains(SafetyOutcome.BlockedExecutionDisabled, safety.Outcomes);
        Assert.Contains(SafetyOutcome.BlockedNotProductionReady, safety.Outcomes);
        Assert.True(result.WasSkipped);
        Assert.Equal(before, SnapshotUserVisibleFiles());
    }

    [Fact]
    public async Task QuarantineHandler_MovesOnlyAgedCacheFiles_AndRestoresThem()
    {
        // Test-only promotion: exercises the handler the rule would use if it were validated later.
        var rule = EnableForFixture(RebaseToFixture(await LoadShippedRuleAsync()), "CoreRefineFixtureNoSuchProcess");
        var before = SnapshotUserVisibleFiles();
        var store = new SqliteOperationHistoryStore(Path.Combine(_state, "history.db"));
        var quarantine = new QuarantineService(store, Path.Combine(_state, "Quarantine"));
        var recovery = CreateRecovery(rule);

        var safety = new SafetyValidator().Validate(rule, CreateOs(), p => p, _ => false);
        var result = await new SafeRuleExecutor(quarantine).ExecuteAsync(rule, OperationMode.Live, safety, recovery);

        Assert.True(safety.IsAllowedForLiveExecution, safety.Explanation);
        Assert.Equal(OperationStatus.Completed, result.Status);
        Assert.Equal(AgedCacheFiles.Sum(f => (long)f.Size), result.QuarantinedBytesSameDrive);
        Assert.All(AgedCacheFiles, f => Assert.False(File.Exists(Path.Combine(_appData, f.Path)), f.Path));

        var afterCleanup = SnapshotUserVisibleFiles();
        foreach (var file in RecentCacheFiles.Select(f => AppDataKey(f.Path))
                     .Concat(ExcludedUserData.Select(f => AppDataKey(f.Path)))
                     .Concat(VaultFiles.Select(f => VaultKey(f.Path))))
        {
            Assert.Equal(before[file], afterCleanup[file]);
        }

        var entries = await store.GetOperationQuarantineEntriesAsync(recovery.OperationId);
        Assert.Equal(AgedCacheFiles.Length, entries.Count);
        foreach (var entry in entries)
            Assert.True(await quarantine.RestoreFileAsync(entry), entry.OriginalPath);

        Assert.Equal(before, SnapshotUserVisibleFiles());
    }

    [Fact]
    public async Task QuarantineHandler_SkipsEverythingWhileTheAppIsRunning()
    {
        // The test host stands in for a running Obsidian process.
        var runningProcess = Process.GetCurrentProcess().ProcessName;
        var rule = EnableForFixture(RebaseToFixture(await LoadShippedRuleAsync()), runningProcess);
        var before = SnapshotUserVisibleFiles();

        var safety = new SafetyValidator().Validate(rule, CreateOs(), p => p, _ => false);
        var result = await CreateExecutor().ExecuteAsync(rule, OperationMode.Live, safety, CreateRecovery(rule));

        Assert.True(result.WasSkipped);
        Assert.Contains("currently running", result.Summary);
        Assert.Equal(before, SnapshotUserVisibleFiles());
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    private static async Task<DiagnosticRule> LoadShippedRuleAsync()
    {
        var catalogPath = Path.Combine(AppContext.BaseDirectory, "rules", "core-rules.v1.json");
        var catalog = await new JsonRuleCatalogProvider(catalogPath).LoadCatalogAsync();
        return catalog.Rules.Single(r => r.Id == RuleId);
    }

    private DiagnosticRule RebaseToFixture(DiagnosticRule rule)
    {
        var spec = rule.TargetSpec!;
        return rule with
        {
            TargetSpec = spec with
            {
                PathTemplate = Rebase(spec.PathTemplate),
                PathTemplates = spec.PathTemplates?.Select(t => Rebase(t)!).ToList()
            }
        };
    }

    private string? Rebase(string? template) =>
        template?.Replace("%APPDATA%", _roaming, StringComparison.OrdinalIgnoreCase);

    private static DiagnosticRule EnableForFixture(DiagnosticRule rule, string processLockName) => rule with
    {
        ExecutionEnabled = true,
        ValidationStatus = ValidationStatus.ProductionReady,
        TargetSpec = rule.TargetSpec! with { ProcessLockNames = [processLockName] }
    };

    private SafeRuleExecutor CreateExecutor() =>
        new(new QuarantineService(new SqliteOperationHistoryStore(Path.Combine(_state, "history.db")), Path.Combine(_state, "Quarantine")));

    private static RecoverySnapshot CreateRecovery(DiagnosticRule rule) => new()
    {
        OperationId = Guid.NewGuid(),
        RuleId = rule.Id,
        CreatedAtUtc = DateTimeOffset.UtcNow,
        IsReversible = true,
        RecoveryNotes = "Obsidian cache fixture"
    };

    private static OsEnvironmentInfo CreateOs() => new()
    {
        Edition = "Professional",
        BuildNumber = 26100,
        VersionString = "Windows 11 Pro (Build 26100)",
        Architecture = "X64",
        IsElevated = false,
        IsDomainJoined = false,
        IsMdmEnrolled = false,
        HasWindowsUpdatePolicyOverride = false
    };

    private static string AppDataKey(string relative) => Path.Combine("Roaming", "obsidian", relative);

    private static string VaultKey(string relative) => Path.Combine("Vaults", relative);

    /// <summary>Relative path to SHA-256 for every file outside the test's own state folder.</summary>
    private Dictionary<string, string> SnapshotUserVisibleFiles()
    {
        var snapshot = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var folder in new[] { _roaming, _vaults })
        {
            foreach (var file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
                snapshot[Path.GetRelativePath(_root, file)] = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file)));
        }

        return snapshot;
    }

    private static void WriteFile(string path, int size, DateTime lastWriteUtc, int seed)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var bytes = new byte[size];
        new Random(seed).NextBytes(bytes);
        File.WriteAllBytes(path, bytes);
        File.SetLastWriteTimeUtc(path, lastWriteUtc);
    }
}
