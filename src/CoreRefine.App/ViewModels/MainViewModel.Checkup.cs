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
    public bool ShowStatusBanner => !(IsHomeSection || IsResultsSection || IsDetailsSection || IsDoneSection);

    private void NotifyCheckupSections()
    {
        OnPropertyChanged(nameof(ShowStatusBanner));
        OnPropertyChanged(nameof(IsResultsSection));
        OnPropertyChanged(nameof(IsDetailsSection));
        OnPropertyChanged(nameof(IsDoneSection));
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
    private async Task FixCheckupAsync()
    {
        if (!CanFixCheckup)
            return;

        var chosen = CheckedCheckupItems.ToArray();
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
            int index = CheckupOutcomes.IndexOf(outcome);
            if (index >= 0)
                CheckupOutcomes[index] = succeeded
                    ? outcome with { Result = "Put back the way it was.", History = null, WasUndone = true }
                    : outcome with { Result = $"Couldn't put this back. {message}" };
            StatusBanner = message;
            await RefreshHistoryCollectionsAsync();
        }
        catch (Exception ex)
        {
            StatusBanner = $"Undo didn't finish. {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void CaptureCheckupEvidence(PipelineRunReport report)
    {
        _registryProbes = report.Evidence.RegistryProbes;
        _serviceEvidence = report.Evidence.Services;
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
            if (bytes > 0)
                leftovers.Add(new CheckupItem(option, bytes));
        }
        long leftoverBytes = leftovers.Sum(i => i.MeasuredBytes);
        AddArea(new CheckupArea
        {
            Title = "Leftover files",
            Icon = SymbolRegular.Broom24,
            NeedsLook = leftoverBytes >= LeftoverFilesWorthALookBytes,
            Summary = leftoverBytes > 0
                ? $"{DefaultIssueDetector.FormatBytes(leftoverBytes)} of files apps and Windows no longer need."
                : "No old leftover files found."
        }, leftovers.OrderByDescending(i => i.MeasuredBytes));

        // 2. Start-up apps: CoreRefine doesn't switch these off itself, so point to Windows Settings.
        int startupCount = StartupEntries.Count(e => e.IsEnabled);
        AddArea(new CheckupArea
        {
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
            SettingsLabel = "Choose start-up apps"
        }, []);

        // 3. Ads & suggestions: only settings that are not already the way we'd set them.
        var ads = _maintenanceOptions.Values
            .Where(o => PlainLanguage.AdsAndSuggestionRules.Contains(o.Rule.Id) && o.Rule.IsLiveExecutionEnabled)
            .Where(o => _loadedRules.FirstOrDefault(r => r.Id == o.Rule.Id) is { } rule && RegistryTargetState.NeedsChange(rule, _registryProbes))
            .Select(o => new CheckupItem(o, 0))
            .ToList();
        AddArea(new CheckupArea
        {
            Title = "Ads & suggestions",
            Icon = SymbolRegular.Megaphone24,
            NeedsLook = ads.Count > 0,
            Summary = ads.Count switch
            {
                0 => "Windows ads and suggestions are already turned off.",
                1 => "1 Windows setting shows you ads or suggestions.",
                _ => $"{ads.Count} Windows settings show you ads or suggestions."
            }
        }, ads);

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
        AddArea(new CheckupArea
        {
            Title = "Windows health",
            Icon = SymbolRegular.HeartPulse24,
            NeedsLook = healthNotes.Count > 0,
            Summary = healthNotes.Count == 0 ? "Windows Update is on and nothing is waiting for a restart." : string.Join(" ", healthNotes),
            SettingsSection = healthNotes.Count > 0 ? "Update" : null,
            SettingsLabel = "Open Windows Update"
        }, []);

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
        OnPropertyChanged(nameof(CheckedItemCount));
        OnPropertyChanged(nameof(FixButtonText));
        OnPropertyChanged(nameof(CheckedSummary));
        OnPropertyChanged(nameof(CanFixCheckup));
        OnPropertyChanged(nameof(HasCheckupItems));
        OnPropertyChanged(nameof(HasNoCheckupItems));
    }
}
