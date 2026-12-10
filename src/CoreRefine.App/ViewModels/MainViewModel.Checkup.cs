using System.Diagnostics;
using System.IO;
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CoreRefine.Core;
using CoreRefine.Core.Models;
using CoreRefine.Diagnostics;
using Wpf.Ui.Controls;

namespace CoreRefine.App.ViewModels;

/// <summary>
/// The everyday flow: one check-up, results in plain words, fix, then a summary with undo.
/// It reuses the same engine, safety checks and recovery as the specialist pages.
/// </summary>
public sealed partial class MainViewModel
{
    private const long LeftoverFilesWorthALookBytes = 250L * 1024 * 1024;
    private const int StartupAppsWorthALook = 6;

    private IReadOnlyList<RegistryProbeResult> _registryProbes = [];
    private IReadOnlyList<ServiceDiagnostic> _serviceEvidence = [];
    private readonly Dictionary<string, long> _measuredBytes = new(StringComparer.OrdinalIgnoreCase);
    private bool _restartPendingForUpdates;
    private BootPerformance _bootPerformance = BootPerformance.Empty;
    private bool _keepAreaHistoryOnRefresh;
    private IReadOnlyList<FileScanSummary> _fileScanEvidence = [];

    /// <summary>Called after history is reloaded so an open area page shows the latest changes.</summary>
    private void OnHistoryRefreshed()
    {
        if (IsAreaSection && !_keepAreaHistoryOnRefresh)
            RefreshAreaHistory();
        else if (IsAreaSection)
        {
            AreaSafeFolder.Clear();
            if (SelectedCheckupArea is { Key: "Leftovers" } area)
                foreach (var entry in QuarantineEntries.Where(e => e.CanRestore && area.RuleIds.Contains(e.RuleId)))
                    AreaSafeFolder.Add(new SafeFolderRow(entry));
            OnPropertyChanged(nameof(HasAreaSafeFolder));
        }
    }

    public ObservableCollection<CheckupArea> CheckupAreas { get; } = [];
    public ObservableCollection<CheckupItem> CheckupItems { get; } = [];
    public ObservableCollection<CheckupItem> CheckedCheckupItems { get; } = [];
    public ObservableCollection<CheckupOutcome> CheckupOutcomes { get; } = [];

    [ObservableProperty] private bool _hasCheckup;
    [ObservableProperty] private string _checkupHeadline = "Checking your PC…";
    [ObservableProperty] private string _checkupSubline = "This only looks. Nothing changes until you choose to fix something.";
    [ObservableProperty] private string _checkupScoreText = "–";
    [ObservableProperty] private double _checkupScorePercent;
    [ObservableProperty] private string _doneHeadline = "All done";
    [ObservableProperty] private string _doneSubline = string.Empty;

    public bool IsResultsSection => SelectedSection == "Results";
    public bool IsDetailsSection => SelectedSection == "Details";
    public bool IsDoneSection => SelectedSection == "Done";
    public bool HasCheckupItems => CheckupItems.Count > 0;
    public bool HasNoCheckupItems => HasCheckup && CheckupItems.Count == 0;
    public int CheckedItemCount => CheckedCheckupItems.Count;
    public string FixButtonText => CheckedItemCount switch
    {
        0 => "Nothing chosen",
        1 => "Fix 1 item",
        var n => $"Fix {n} items"
    };
    public string CheckedSummary => CheckedItemCount == 0
        ? "Tick the things you want fixed."
        : $"{CheckedItemCount} chosen. {CheckedCheckupItems.Count(i => i.CanUndo)} can be undone afterwards.";
    public bool CanFixCheckup => !IsBusy && CheckedItemCount > 0;

    /// <summary>The everyday screens speak for themselves, so the technical status line is hidden there.</summary>
    public bool ShowStatusBanner => !(IsHomeSection || IsResultsSection || IsDetailsSection || IsDoneSection || IsAreaSection);

    private void NotifyCheckupSections()
    {
        OnPropertyChanged(nameof(ShowStatusBanner));
        OnPropertyChanged(nameof(IsResultsSection));
        OnPropertyChanged(nameof(IsDetailsSection));
        OnPropertyChanged(nameof(IsDoneSection));
        OnPropertyChanged(nameof(IsAreaSection));
    }

    // ----- One area's page: what was found, where, and what CoreRefine changed before -----

    [ObservableProperty] private CheckupArea? _selectedCheckupArea;
    public bool IsAreaSection => SelectedSection == "Area";
    public ObservableCollection<CheckupOutcome> AreaHistory { get; } = [];
    public ObservableCollection<SafeFolderRow> AreaSafeFolder { get; } = [];
    public bool HasAreaHistory => AreaHistory.Count > 0;
    public bool HasAreaSafeFolder => AreaSafeFolder.Count > 0;
    public bool ShowAreaSafeFolderSection => SelectedCheckupArea?.Key == "Leftovers";
    public bool HasAreaItems => SelectedCheckupArea?.HasItems == true;
    public bool ShowAreaNothingToFix => SelectedCheckupArea is { HasItems: false, HasSettingsShortcut: false };

    [RelayCommand]
    private void OpenCheckupArea(CheckupArea? area)
    {
        if (area is null)
            return;
        SelectedCheckupArea = area;
        RefreshAreaHistory();
        SelectedSection = "Area";
    }

    partial void OnSelectedCheckupAreaChanged(CheckupArea? value)
    {
        OnPropertyChanged(nameof(ShowAreaSafeFolderSection));
        OnPropertyChanged(nameof(HasAreaItems));
        OnPropertyChanged(nameof(ShowAreaNothingToFix));
    }

    private void RefreshAreaHistory()
    {
        AreaHistory.Clear();
        AreaSafeFolder.Clear();
        if (SelectedCheckupArea is { } area)
        {
            foreach (var row in OperationHistory
                         .Where(r => r.Mode == OperationMode.Live && area.RuleIds.Contains(r.RuleId))
                         .OrderByDescending(r => r.TimestampUtc)
                         .Take(30))
            {
                string title = _maintenanceOptions.TryGetValue(row.RuleId, out var option) ? PlainLanguage.Title(option) : row.RuleTitle;
                string when = row.TimestampUtc.ToLocalTime().ToString("d MMM yyyy, HH:mm");
                if (row.Status == OperationStatus.RolledBack)
                {
                    AreaHistory.Add(new CheckupOutcome(title, $"Changed on {when}, then undone.", true, null) { WasUndone = true });
                    continue;
                }
                if (row.Status == OperationStatus.Skipped)
                    continue; // nothing was changed, so there is nothing to show or undo
                bool ok = row.Record.Succeeded && row.Status is OperationStatus.Completed or OperationStatus.PartialFailure;
                AreaHistory.Add(new CheckupOutcome(title, ok ? $"Changed on {when}." : $"Tried on {when}, but it didn't finish.", ok, ok ? row : null));
            }

            if (area.Key == "Leftovers")
                foreach (var entry in QuarantineEntries.Where(e => e.CanRestore && area.RuleIds.Contains(e.RuleId)))
                    AreaSafeFolder.Add(new SafeFolderRow(entry));
        }
        OnPropertyChanged(nameof(HasAreaHistory));
        OnPropertyChanged(nameof(HasAreaSafeFolder));
    }

    partial void OnIsBusyChanged(bool value) => OnPropertyChanged(nameof(CanFixCheckup));

    [RelayCommand]
    private async Task RunCheckupAsync()
    {
        if (IsBusy)
            return;
        HasCheckup = false;
        CheckupHeadline = "Checking your PC…";
        CheckupSubline = "This only looks. Nothing changes until you choose to fix something.";
        SelectedSection = "Home";
        await RunScanCoreAsync(simulateDryRunOnAll: false);
    }

    [RelayCommand]
    private void ShowCheckupResults() => SelectedSection = "Results";

    [RelayCommand]
    private void ShowCheckupDetails() => SelectedSection = "Details";

    [RelayCommand]
    private async Task FixCheckupAsync(CheckupArea? onlyArea)
    {
        var chosen = (onlyArea?.Items.Where(i => i.IsChecked) ?? CheckedCheckupItems).ToArray();
        if (IsBusy || chosen.Length == 0)
            return;

        foreach (var option in _maintenanceOptions.Values)
            option.IsSelected = false;
        foreach (var item in chosen)
            item.Option.IsSelected = true;

        await ApplySelectionAsync();

        CheckupOutcomes.Clear();
        foreach (var item in chosen)
        {
            var result = PreviewResults.FirstOrDefault(r => r.RuleId.Equals(item.Option.Rule.Id, StringComparison.OrdinalIgnoreCase));
            if (result is null)
            {
                CheckupOutcomes.Add(new CheckupOutcome(item.Title, "This didn't run. Nothing was changed.", false, null));
                continue;
            }
            bool ok = result.Succeeded && result.VerificationPassed && !result.WasSkipped;
            var history = OperationHistory
                .Where(row => row.Mode == OperationMode.Live && row.RuleId.Equals(result.RuleId, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(row => row.TimestampUtc)
                .FirstOrDefault();
            CheckupOutcomes.Add(new CheckupOutcome(item.Title, PlainLanguage.Result(result), ok, ok ? history : null));
        }

        int done = CheckupOutcomes.Count(o => o.Succeeded);
        long moved = PreviewResults.Sum(r => Math.Max(r.ReclaimedBytes, r.QuarantinedBytesSameDrive));
        DoneHeadline = done == CheckupOutcomes.Count
            ? done == 1 ? "All done. 1 thing fixed." : $"All done. {done} things fixed."
            : $"{done} of {CheckupOutcomes.Count} fixed";
        DoneSubline = moved > 0
            ? $"{DefaultIssueDetector.FormatBytes(moved)} of files moved to the safe folder. Nothing else on your PC was changed."
            : "Nothing else on your PC was changed.";
        SelectedSection = "Done";

        // Look again so Home shows the PC as it is now.
        await RunScanCoreAsync(simulateDryRunOnAll: false);
    }

    [RelayCommand]
    private async Task UndoOutcomeAsync(CheckupOutcome? outcome)
    {
        if (outcome is not { CanUndo: true, History: { } row } || IsBusy)
            return;

        if (System.Windows.MessageBox.Show(System.Windows.Application.Current.MainWindow,
                $"Put \"{outcome.Title}\" back the way it was?",
                "Undo this change", System.Windows.MessageBoxButton.YesNo,
                System.Windows.MessageBoxImage.Question, System.Windows.MessageBoxResult.No) != System.Windows.MessageBoxResult.Yes)
            return;

        IsBusy = true;
        try
        {
            var (succeeded, message) = await _recoveryService.UndoOperationAsync(row.Record);
            _keepAreaHistoryOnRefresh = true;
            var updated = succeeded
                ? outcome with { Result = "Put back the way it was.", History = null, WasUndone = true }
                : outcome with { Result = $"Couldn't put this back. {message}" };
            foreach (var list in new[] { CheckupOutcomes, AreaHistory })
            {
                int index = list.IndexOf(outcome);
                if (index >= 0)
                    list[index] = updated;
            }
            StatusBanner = message;
            await RefreshHistoryCollectionsAsync();
        }
        catch (Exception ex)
        {
            StatusBanner = $"Undo didn't finish. {ex.Message}";
        }
        finally
        {
            _keepAreaHistoryOnRefresh = false;
            IsBusy = false;
        }
        if (row.RuleId == StartupToggleService.RuleId)
            await ReloadStartupAsync();
    }

    private void CaptureCheckupEvidence(PipelineRunReport report)
    {
        _registryProbes = report.Evidence.RegistryProbes;
        _serviceEvidence = report.Evidence.Services;
        _fileScanEvidence = report.Evidence.FileScans;
        _measuredBytes.Clear();
        foreach (var scan in report.Evidence.FileScans)
            _measuredBytes[scan.RuleId] = _measuredBytes.GetValueOrDefault(scan.RuleId) + scan.RecommendedBytes;
    }

    private void BuildCheckup(int interruptedOperations)
    {
        foreach (var item in CheckupItems)
            item.PropertyChanged -= OnCheckupItemChanged;
        CheckupAreas.Clear();
        CheckupItems.Clear();

        // 1. Leftover files: only cleaners that can run here, with sizes the scan measured.
        var leftovers = new List<CheckupItem>();
        foreach (var option in _maintenanceOptions.Values.Where(o =>
                     o.Rule.Category == RuleCategory.Cleaner && o.Rule.IsLiveExecutionEnabled &&
                     o.Rule.ExecutionMethod != nameof(AllowlistedExecutionMethod.ReadOnlyInspection)))
        {
            long bytes = _measuredBytes.GetValueOrDefault(option.Rule.Id);
            if (bytes <= 0)
                continue;
            var locations = _fileScanEvidence
                .Where(f => f.RuleId.Equals(option.Rule.Id, StringComparison.OrdinalIgnoreCase) && f.RecommendedBytes > 0)
                .OrderByDescending(f => f.RecommendedBytes)
                .Select(f => new CheckupLine(f.ResolvedPath,
                    $"{f.EligibleFilesCount:N0} old files · {DefaultIssueDetector.FormatBytes(f.RecommendedBytes)}" +
                    (f.RecentFilesSkippedCount > 0 ? $" · {f.RecentFilesSkippedCount:N0} recent files left alone" : "")))
                .ToList();
            leftovers.Add(new CheckupItem(option, bytes) { Locations = locations });
        }
        long leftoverBytes = leftovers.Sum(i => i.MeasuredBytes);
        var leftoverArea = new CheckupArea
        {
            Key = "Leftovers",
            Title = "Leftover files",
            Icon = SymbolRegular.Broom24,
            NeedsLook = leftoverBytes >= LeftoverFilesWorthALookBytes,
            Summary = leftoverBytes > 0
                ? $"{DefaultIssueDetector.FormatBytes(leftoverBytes)} of files apps and Windows no longer need."
                : "No old leftover files found.",
            RuleIds = _loadedRules.Where(r => r.Category == RuleCategory.Cleaner).Select(r => r.Id).ToHashSet(StringComparer.OrdinalIgnoreCase)
        };
        AddArea(leftoverArea, leftovers.OrderByDescending(i => i.MeasuredBytes));

        // 2. Start-up apps: CoreRefine doesn't switch these off itself, so point to Windows Settings.
        var startupApps = StartupEntries.OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToList();
        int startupCount = startupApps.Count(e => e.IsEnabled);
        var boot = _bootPerformance;
        string startupNote = boot.NeedsAdministrator
            ? "Windows only shows how much each app slows start-up to administrators. Restart CoreRefine as administrator to see it."
            : boot.LastBootTime is { } last
                ? $"Your last start-up took {last.TotalSeconds:0} seconds, measured by Windows." +
                  (boot.DelaysByFileName.Count == 0 ? " Windows didn't flag any app as slowing it down in the last 30 days." : "")
                : string.Empty;
        var startupArea = new CheckupArea
        {
            Key = "Startup",
            Title = "Start-up speed",
            Icon = SymbolRegular.Flash24,
            NeedsLook = startupCount >= StartupAppsWorthALook,
            Summary = startupCount switch
            {
                0 => "No apps open by themselves when you sign in.",
                1 => "1 app opens by itself when you sign in.",
                _ => $"{startupCount} apps open by themselves when you sign in. Turning off ones you don't need helps your PC start faster."
            },
            SettingsSection = "Startup",
            SettingsLabel = "Choose start-up apps in Windows Settings",
            LinesTitle = "Apps that open when you sign in",
            StartupNote = startupNote,
            RuleIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { StartupToggleService.RuleId },
            OfferAdministrator = boot.NeedsAdministrator
        };
        var memory = RunningMemoryByProcessName();
        var rows = startupApps.Select(app => BuildStartupRow(app, boot, memory))
            .OrderByDescending(r => r.IsEnabled)
            .ThenByDescending(r => r.BootDelay ?? TimeSpan.Zero)
            .ThenBy(r => r.Suggestion == StartupSuggestion.FineToTurnOff ? 0 : r.Suggestion == StartupSuggestion.YourChoice ? 1 : 2)
            .ThenByDescending(r => r.MemoryBytes ?? 0)
            .ThenBy(r => r.Name, StringComparer.OrdinalIgnoreCase);
        foreach (var row in rows)
            startupArea.StartupApps.Add(row);
        AddArea(startupArea, []);

        // 3. Ads & suggestions: only settings that are not already the way we'd set them.
        var adsOptions = _maintenanceOptions.Values
            .Where(o => PlainLanguage.AdsAndSuggestionRules.Contains(o.Rule.Id) && o.Rule.IsLiveExecutionEnabled)
            .ToList();
        var ads = new List<CheckupItem>();
        var alreadyOff = new List<CheckupLine>();
        foreach (var option in adsOptions)
        {
            if (_loadedRules.FirstOrDefault(r => r.Id == option.Rule.Id) is { } rule && RegistryTargetState.NeedsChange(rule, _registryProbes))
                ads.Add(new CheckupItem(option, 0));
            else
                alreadyOff.Add(new CheckupLine(PlainLanguage.Title(option), "Already done on this PC"));
        }
        var adsArea = new CheckupArea
        {
            Key = "Ads",
            Title = "Ads & suggestions",
            Icon = SymbolRegular.Megaphone24,
            NeedsLook = ads.Count > 0,
            Summary = ads.Count switch
            {
                0 => "Windows ads and suggestions are already turned off.",
                1 => "1 Windows setting shows you ads or suggestions.",
                _ => $"{ads.Count} Windows settings show you ads or suggestions."
            },
            RuleIds = PlainLanguage.AdsAndSuggestionRules,
            LinesTitle = "Already turned off"
        };
        foreach (var line in alreadyOff)
            adsArea.Lines.Add(line);
        AddArea(adsArea, ads);

        // 4. Windows health: things Windows itself reports. Fixed in Windows, not by CoreRefine.
        var updateServices = _loadedRules
            .Where(r => r.Category == RuleCategory.WindowsUpdate && r.TargetSpec?.Services is { Count: > 0 })
            .SelectMany(r => r.TargetSpec!.Services!)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        bool updatesTurnedOff = _serviceEvidence.Any(s => updateServices.Contains(s.ServiceName) && s.Exists &&
                                                          s.StartMode.Equals("Disabled", StringComparison.OrdinalIgnoreCase));
        var healthNotes = new List<string>();
        if (updatesTurnedOff)
            healthNotes.Add("Part of Windows Update is switched off, so your PC may miss security fixes.");
        if (_restartPendingForUpdates)
            healthNotes.Add("Windows needs a restart to finish installing updates.");
        if (interruptedOperations > 0)
            healthNotes.Add("A change CoreRefine was making didn't finish. Open Undo & history to check it.");
        var healthArea = new CheckupArea
        {
            Key = "Health",
            Title = "Windows health",
            Icon = SymbolRegular.HeartPulse24,
            NeedsLook = healthNotes.Count > 0,
            Summary = healthNotes.Count == 0 ? "Windows Update is on and nothing is waiting for a restart." : string.Join(" ", healthNotes),
            SettingsSection = healthNotes.Count > 0 ? "Update" : null,
            SettingsLabel = "Open Windows Update"
        };
        healthArea.Lines.Add(new CheckupLine("Windows Update", updatesTurnedOff ? "Part of it is switched off" : "Switched on"));
        healthArea.Lines.Add(new CheckupLine("Restart to finish updates", _restartPendingForUpdates ? "Needed" : "Not needed"));
        healthArea.Lines.Add(new CheckupLine("Unfinished CoreRefine changes", interruptedOperations == 0 ? "None" : interruptedOperations.ToString()));
        AddArea(healthArea, []);

        int good = CheckupAreas.Count(a => !a.NeedsLook);
        int look = CheckupAreas.Count - good;
        CheckupScoreText = $"{good}/{CheckupAreas.Count}";
        CheckupScorePercent = CheckupAreas.Count == 0 ? 0 : 100.0 * good / CheckupAreas.Count;
        CheckupHeadline = look switch
        {
            0 => "Your PC looks good",
            1 => "1 thing is worth a look",
            _ => $"{look} things are worth a look"
        };
        CheckupSubline = CheckupItems.Count > 0
            ? "We only looked. Nothing has been changed. You choose what to fix next."
            : "We only looked. Nothing needs fixing right now.";
        HasCheckup = true;
        UpdateCheckedItems();
        if (SelectedCheckupArea is { } open)
        {
            SelectedCheckupArea = CheckupAreas.FirstOrDefault(a => a.Key == open.Key);
            RefreshAreaHistory();
        }
    }

    private StartupAppRow BuildStartupRow(StartupEntryInfo app, BootPerformance boot, IReadOnlyDictionary<string, long> memory)
    {
        string name = app.Name;
        string publisher = PlainLanguage.Publisher(app.Name, app.Publisher);
        string? exe = app.ExecutablePath;
        if (exe is { Length: > 0 } && File.Exists(exe) && !exe.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                var info = FileVersionInfo.GetVersionInfo(exe);
                // Prefer the program's own name when the start-up entry is a code like "GoogleChromeAutoLaunch_0963…".
                if (!string.IsNullOrWhiteSpace(info.FileDescription) && LooksLikeCode(name))
                    name = info.FileDescription.Trim();
                if (!string.IsNullOrWhiteSpace(info.CompanyName))
                    publisher = PlainLanguage.Publisher(name, info.CompanyName.Trim());
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        string fileName = Path.GetFileName(exe ?? string.Empty);
        TimeSpan? delay = fileName.Length > 0 && boot.DelaysByFileName.TryGetValue(fileName, out var d) ? d.Delay : null;
        long? bytes = fileName.Length > 0 && memory.TryGetValue(Path.GetFileNameWithoutExtension(fileName), out var m) ? m : null;
        var (suggestion, reason) = StartupInsights.Suggest(app.Name, exe, publisher);
        var target = StartupToggleService.TargetFor(app);
        bool canToggle = target is not null && (!target.NeedsAdministrator || StartupToggleService.IsElevated);
        string note = _startupNotes.GetValueOrDefault(app.Id)
                      ?? (target is null ? "Windows has no on/off switch for this one."
                          : !canToggle ? "This starts for everyone on this PC. Restart CoreRefine as administrator to switch it."
                          : string.Empty);
        return new StartupAppRow(app, app.IsEnabled, canToggle, note, name, publisher, exe, suggestion, reason, delay, bytes, app.SourceLocation);
    }

    private readonly Dictionary<string, string> _startupNotes = new(StringComparer.OrdinalIgnoreCase);

    [RelayCommand]
    private async Task ToggleStartupAppAsync(StartupAppRow? row)
    {
        if (row is null || IsBusy || !row.CanToggle)
        {
            if (row is not null)
                await ReloadStartupAsync(); // put the switch back where Windows has it
            return;
        }

        IsBusy = true;
        try
        {
            var (_, message) = await _startupToggle.SetEnabledAsync(row.Entry, row.Name, !row.IsEnabled);
            _startupNotes[row.Entry.Id] = message;
            await RefreshHistoryCollectionsAsync();
        }
        catch (Exception ex)
        {
            _startupNotes[row.Entry.Id] = $"Couldn't change this. {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
        await ReloadStartupAsync();
    }

    /// <summary>Reads start-up entries again so switches show what Windows has now.</summary>
    private async Task ReloadStartupAsync()
    {
        var entries = await Task.Run(() => new StartupManagerProbe().CollectStartupEntries());
        StartupEntries.Clear();
        foreach (var entry in entries)
            StartupEntries.Add(entry);
        BuildCheckup(_interruptedOperationCount);
    }

    private static bool LooksLikeCode(string name) =>
        name.Contains('_') || name.Count(char.IsDigit) >= 4 || (name.Contains('.') && !name.Contains(' '));

    /// <summary>Memory each running program uses now, added up across its processes.</summary>
    private static Dictionary<string, long> RunningMemoryByProcessName()
    {
        var result = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                try
                {
                    result[process.ProcessName] = result.GetValueOrDefault(process.ProcessName) + process.WorkingSet64;
                }
                catch (InvalidOperationException) { }
            }
        }
        return result;
    }

    private void AddArea(CheckupArea area, IEnumerable<CheckupItem> items)
    {
        foreach (var item in items)
        {
            item.PropertyChanged += OnCheckupItemChanged;
            area.Items.Add(item);
            CheckupItems.Add(item);
        }
        CheckupAreas.Add(area);
    }

    private void OnCheckupItemChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(CheckupItem.IsChecked))
            UpdateCheckedItems();
    }

    private void UpdateCheckedItems()
    {
        CheckedCheckupItems.Clear();
        foreach (var item in CheckupItems.Where(i => i.IsChecked))
            CheckedCheckupItems.Add(item);
        foreach (var area in CheckupAreas)
            area.CheckedCount = area.Items.Count(i => i.IsChecked);
        OnPropertyChanged(nameof(CheckedItemCount));
        OnPropertyChanged(nameof(FixButtonText));
        OnPropertyChanged(nameof(CheckedSummary));
        OnPropertyChanged(nameof(CanFixCheckup));
        OnPropertyChanged(nameof(HasCheckupItems));
        OnPropertyChanged(nameof(HasNoCheckupItems));
    }
}
