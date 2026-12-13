using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CoreRefine.Core;
using CoreRefine.Core.Interfaces;
using CoreRefine.Core.Models;
using CoreRefine.Diagnostics;
using CoreRefine.App.Theming;
using Wpf.Ui.Controls;

namespace CoreRefine.App.ViewModels;

public sealed partial class MainViewModel : ObservableObject
{
    private readonly IRuleCatalogProvider _catalogProvider;
    private readonly IRemediationPipeline _pipeline;
    private readonly IAdvancedScanner _advancedScanner;
    private readonly IOperationHistoryStore _historyStore;
    private readonly IQuarantineService _quarantineService;
    private readonly OperationRecoveryService _recoveryService;
    private readonly GamingDiagnosticsService _gamingService;
    private readonly WindowsUpdateDiagnosticsService _wuService;
    private readonly DebloaterRecoveryService _debloaterRecoveryService;
    private readonly RegistryDiagnosticsService _registryService;
    private readonly SystemSnapshotService _snapshotService;
    private readonly RepairWizardService _wizardService;
    private readonly StartupToggleService _startupToggle;

    private CancellationTokenSource? _scanCts;
    private int _interruptedOperationCount;
    private IReadOnlyList<DiagnosticRule> _loadedRules = [];
    private IReadOnlyList<InstalledApplicationInfo> _allApps = [];
    private readonly Dictionary<string, MaintenanceOption> _maintenanceOptions = new(StringComparer.OrdinalIgnoreCase);

    public MainViewModel(
        IRuleCatalogProvider catalogProvider,
        IRemediationPipeline pipeline,
        IAdvancedScanner advancedScanner,
        IOperationHistoryStore historyStore,
        IQuarantineService quarantineService,
        OperationRecoveryService recoveryService,
        GamingDiagnosticsService gamingService,
        WindowsUpdateDiagnosticsService wuService,
        DebloaterRecoveryService debloaterRecoveryService,
        RegistryDiagnosticsService registryService,
        SystemSnapshotService snapshotService,
        RepairWizardService wizardService,
        StartupToggleService startupToggle)
    {
        _startupToggle = startupToggle;
        _catalogProvider = catalogProvider;
        _pipeline = pipeline;
        _advancedScanner = advancedScanner;
        _historyStore = historyStore;
        _quarantineService = quarantineService;
        _recoveryService = recoveryService;
        _gamingService = gamingService;
        _wuService = wuService;
        _debloaterRecoveryService = debloaterRecoveryService;
        _registryService = registryService;
        _snapshotService = snapshotService;
        _wizardService = wizardService;
    }

    [ObservableProperty] private string _selectedSection = "Home";
    [ObservableProperty] private bool _isAdvancedView;
    [ObservableProperty] private string _selectedProfile = "Recommended";
    [ObservableProperty] private string _selectedDebloatCategory = "All";
    [ObservableProperty] private string _reviewSummary = "Choose the actions you want to run.";
    [ObservableProperty] private string _registryActionStatus = "";
    [ObservableProperty] private bool _isMaintenanceRunning;
    [ObservableProperty] private bool _isRepairProgressIndeterminate = true;
    [ObservableProperty] private double _repairProgressPercent;
    [ObservableProperty] private string _repairProgressAction = "";
    [ObservableProperty] private string _repairProgressEstimate = "";
    [ObservableProperty] private string _repairProgressElapsed = "";
    [ObservableProperty] private bool _hasQuarantinedCopies;

    public IReadOnlyList<string> MaintenanceProfiles { get; } = ["Recommended", "Gaming", "Minimal Windows", "Custom"];
    public IReadOnlyList<string> DebloatCategories { get; } =
    [
        "All",
        "Windows Recommendations",
        "Privacy",
        "Start Menu and Taskbar",
        "Background Activity",
        "Gaming",
        "Advanced Settings"
    ];

    public IReadOnlyList<string> AppKinds { get; } = ["All", "Win32", "MicrosoftStore", "GamingLauncher", "DeveloperTool"];
    public IReadOnlyList<string> AppScopeFilters { get; } = ["All scopes", "Current user", "All users (machine)", "Provisioned (all users)", "Scope unknown"];
    public IReadOnlyList<string> AppSortOptions { get; } = ["Name", "Publisher", "Kind", "Scope", "Reported size", "Reported date"];
    public IReadOnlyList<string> AppReviewFilters { get; } = ["Any status", "Optional apps", "Protected components", "Has dependents", "Framework / resource", "Appears to be running", "Dependencies unknown"];

    public ObservableCollection<MaintenanceOption> ReviewOptions { get; } = [];
    public ObservableCollection<MaintenanceOption> DebloatOptions { get; } = [];
    public ObservableCollection<MaintenanceOption> BrowseOptions { get; } = [];
    public ObservableCollection<MaintenanceOption> SelectedOptions { get; } = [];
    public ObservableCollection<ExecutionStepResult> PreviewResults { get; } = [];
    public bool IsReviewSection => SelectedSection == "Review";
    public bool HasPreviewSelection => SelectedOptions.Count > 0;
    public bool HasLiveApplySelection => SelectedOptions.Any(option => option.Rule.IsLiveExecutionEnabled);
    public string SelectionLabel => $"Review selected ({SelectedOptions.Count})";
    public bool CanPreviewSelection => !IsBusy && HasPreviewSelection;
    public bool CanApplySelection => !IsBusy && HasLiveApplySelection;
    public bool ShowAdministratorAction => !IsBusy && SelectedOptions.Any(option => option.Rule.NeedsAdministrator);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNotBusy))]
    [NotifyPropertyChangedFor(nameof(CanPreviewSelection))]
    [NotifyPropertyChangedFor(nameof(CanApplySelection))]
    [NotifyPropertyChangedFor(nameof(ShowAdministratorAction))]
    private bool _isBusy;

    public bool IsNotBusy => !IsBusy;

    [ObservableProperty] private string _statusBanner = "Checking your PC. This only looks: nothing changes until you choose.";
    [ObservableProperty] private string _catalogVersion = "Not loaded";
    [ObservableProperty] private string _osDisplay = "Collecting...";
    [ObservableProperty] private string _privilegeDisplay = "Standard User";
    [ObservableProperty] private string _managedStatusDisplay = "Checking...";
    [ObservableProperty] private string _hardwareDisplay = "Collecting...";
    [ObservableProperty] private string _memoryDisplay = "Collecting...";
    [ObservableProperty] private string _uptimeDisplay = "-";
    [ObservableProperty] private string _lastScanTimestamp = "Not scanned yet";
    [ObservableProperty] private string _selectedTheme = MaterialThemeManager.Mode;
    [ObservableProperty] private string _selectedPalette = MaterialThemeManager.PaletteId;

    // Home overview
    [ObservableProperty] private string _homeStorageUsed = "-";
    [ObservableProperty] private string _homeStorageDetail = "Measuring your system drive...";
    [ObservableProperty] private double _homeStoragePercent;
    [ObservableProperty] private string _homeCleanable = "Not scanned";
    [ObservableProperty] private string _homeCleanableDetail = "Run Smart Scan to find files you can clean.";
    [ObservableProperty] private string _homeStartupCount = "-";
    [ObservableProperty] private string _homeStartupDetail = "Run Smart Scan to list apps that start with Windows.";

    // Smart Scan & App filter
    [ObservableProperty] private string _selectedScanMode = "Quick";
    [ObservableProperty] private bool _includeDuplicateAnalysis;
    [ObservableProperty] private string _customScanPathsText = string.Empty;
    [ObservableProperty] private string _excludedPathsText = string.Empty;
    [ObservableProperty] private int _scanProgressPercent;
    [ObservableProperty] private string _scanCurrentLocation = "Idle";
    [ObservableProperty] private string _scanElapsedDisplay = "0.0s";
    [ObservableProperty] private string _scanSummaryStats = "Start a scan to inspect temporary files, caches, and installed applications.";
    [ObservableProperty] private string _ruleSearchFilter = string.Empty;
    [ObservableProperty] private string _appSearchFilter = string.Empty;
    [ObservableProperty] private string _selectedAppKindFilter = "All";
    [ObservableProperty] private string _selectedAppScopeFilter = "All scopes";
    [ObservableProperty] private string _selectedAppSort = "Name";
    [ObservableProperty] private string _selectedAppReviewFilter = "Any status";
    [NotifyPropertyChangedFor(nameof(SelectedAppStorageSummary))]
    [NotifyPropertyChangedFor(nameof(SelectedAppInstallerSummary))]
    [NotifyPropertyChangedFor(nameof(CanOpenPackageSettings))]
    [ObservableProperty] private InstalledApplicationInfo? _selectedApplication;
    public bool CanOpenPackageSettings => SelectedApplication is { PackageFamilyName.Length: > 0,
        ReviewCategory: not AppReviewCategory.ProtectedComponent };
    public string SelectedAppInstallerSummary
    {
        get
        {
            var app = SelectedApplication;
            string date = app?.InstallerReportedDate?.ToString("d") ?? "Unavailable";
            string size = app?.InstallerEstimatedBytes is long bytes ? DefaultIssueDetector.FormatBytes(bytes) : "Unavailable";
            return $"Installer estimate: {size}. Reported date: {date}. Updates or repairs can change this date.";
        }
    }
    public string SelectedAppStorageSummary
    {
        get
        {
            var storage = ApplicationStorage.FirstOrDefault(item => item.ApplicationId == SelectedApplication?.Id);
            return storage is null
                ? "Storage for this app was not measured. A Deep or Custom scan can estimate files within the scanned locations."
                : $"Scanned storage: {DefaultIssueDetector.FormatBytes(storage.InstallBytes)} installed files, " +
                  $"{DefaultIssueDetector.FormatBytes(storage.CacheBytes)} cache. This is an estimate for scanned locations.";
        }
    }

    // Gaming
    [ObservableProperty] private string _gamingSummaryDisplay = "Not inspected yet.";
    [ObservableProperty] private string _gamingPowerPlanDisplay = "-";
    [ObservableProperty] private string _gamingOverlayWarning = string.Empty;

    // Windows Update
    [ObservableProperty] private string _wuPendingRebootDisplay = "Checking...";
    [ObservableProperty] private string _wuPauseStateDisplay = "Checking...";

    // Interrupted recovery banner
    [ObservableProperty] private string _interruptedAlertDisplay = "No interrupted operations detected.";

    public ObservableCollection<DriveRowViewModel> Drives { get; } = [];
    public ObservableCollection<ServiceDiagnostic> Services { get; } = [];
    public ObservableCollection<FileScanRowViewModel> FileScans { get; } = [];
    public ObservableCollection<ClassifiedFileItem> ClassifiedFiles { get; } = [];
    public ObservableCollection<InstalledApplicationInfo> Applications { get; } = [];
    public ObservableCollection<StartupEntryInfo> StartupEntries { get; } = [];
    public ObservableCollection<BrokenShortcutInfo> BrokenShortcuts { get; } = [];
    public ObservableCollection<OptionalFeatureInfo> OptionalFeatures { get; } = [];
    public ObservableCollection<ApplicationLeftoverCandidate> PotentialLeftovers { get; } = [];
    public ObservableCollection<RecommendationRowViewModel> AllRecommendations { get; } = [];
    public ObservableCollection<RecommendationRowViewModel> FilteredRecommendations { get; } = [];
    public ObservableCollection<RegistryDiagnosticFinding> RegistryFindings { get; } = [];
    public ObservableCollection<DebloaterRecoveryFinding> DebloaterFindings { get; } = [];
    public ObservableCollection<TroubleshootingWizardPlan> WizardPlans { get; } = [];
    public ObservableCollection<WindowsUpdateEventEntry> WindowsUpdateEvents { get; } = [];
    public ObservableCollection<DirectorySizeEntry> TopDirectories { get; } = [];
    public ObservableCollection<LargeFileEntry> LargestFiles { get; } = [];
    public ObservableCollection<FileTypeDistributionEntry> FileTypeDistribution { get; } = [];
    public ObservableCollection<AppStorageEntry> ApplicationStorage { get; } = [];
    public ObservableCollection<DuplicateGroup> DuplicateGroups { get; } = [];
    public ObservableCollection<QuarantineManifestEntry> QuarantineEntries { get; } = [];
    public ObservableCollection<OperationHistoryRowViewModel> OperationHistory { get; } = [];
    public ObservableCollection<ScanHistoryRecord> ScanHistory { get; } = [];
    public ObservableCollection<SystemConfigurationSnapshot> Snapshots { get; } = [];

    public bool IsHomeSection => SelectedSection == "Home";
    public bool IsOverviewSection => SelectedSection == "Overview";
    public bool IsSmartScanSection => SelectedSection == "SmartScan";
    public bool IsApplicationsSection => SelectedSection == "Applications";
    public bool IsStorageAnalysisSection => SelectedSection == "StorageAnalysis";
    public bool IsRecoverySection => SelectedSection == "Recovery";
    public bool IsSettingsSection => SelectedSection == "Settings";
    public bool IsGamingSection => SelectedSection == "Gaming";
    public bool IsWindowsUpdateSection => SelectedSection == "WindowsUpdate";
    public bool IsRegistrySection => SelectedSection == "Registry";
    public bool IsOptimizeSection => SelectedSection == "Optimize";
    public bool IsDebloatSection => SelectedSection == "Debloat";
    public bool IsRuleDomainSection => SelectedSection is "Cleaner" or "SystemRepair";
    public bool IsCleanerSection => SelectedSection == "Cleaner";
    public bool IsSystemRepairSection => SelectedSection == "SystemRepair";
    public string RuleDomainTitle => SelectedSection switch
    {
        "Cleaner" => "Clean up files",
        "SystemRepair" => "Fix Windows problems",
        _ => string.Empty
    };

    partial void OnSelectedSectionChanged(string value)
    {
        OnPropertyChanged(nameof(IsHomeSection));
        OnPropertyChanged(nameof(IsReviewSection));
        OnPropertyChanged(nameof(IsOverviewSection));
        OnPropertyChanged(nameof(IsSmartScanSection));
        OnPropertyChanged(nameof(IsApplicationsSection));
        OnPropertyChanged(nameof(IsStorageAnalysisSection));
        OnPropertyChanged(nameof(IsRecoverySection));
        OnPropertyChanged(nameof(IsSettingsSection));
        OnPropertyChanged(nameof(IsGamingSection));
        OnPropertyChanged(nameof(IsWindowsUpdateSection));
        OnPropertyChanged(nameof(IsRegistrySection));
        OnPropertyChanged(nameof(IsOptimizeSection));
        OnPropertyChanged(nameof(IsDebloatSection));
        OnPropertyChanged(nameof(IsRuleDomainSection));
        OnPropertyChanged(nameof(IsCleanerSection));
        OnPropertyChanged(nameof(IsSystemRepairSection));
        OnPropertyChanged(nameof(RuleDomainTitle));
        NotifyCheckupSections();
        RefreshFilteredRecommendations();
        RefreshDebloatOptions();
    }

    partial void OnIsAdvancedViewChanged(bool value)
    {
        if (!value && SelectedSection is "Overview" or "Gaming" or "WindowsUpdate" or "Registry")
            SelectedSection = "Home";
    }

    partial void OnRuleSearchFilterChanged(string value)
    {
        RefreshFilteredRecommendations();
        RefreshDebloatOptions();
    }

    partial void OnSelectedDebloatCategoryChanged(string value) => RefreshDebloatOptions();
    partial void OnAppSearchFilterChanged(string value) => RefreshFilteredApplications();
    partial void OnSelectedAppKindFilterChanged(string value) => RefreshFilteredApplications();
    partial void OnSelectedAppScopeFilterChanged(string value) => RefreshFilteredApplications();
    partial void OnSelectedAppSortChanged(string value) => RefreshFilteredApplications();
    partial void OnSelectedAppReviewFilterChanged(string value) => RefreshFilteredApplications();
    partial void OnSelectedProfileChanged(string value) => RefreshReviewOptions();

    [RelayCommand]
    private void OpenMaintenanceReview(string profile)
    {
        if (SelectedProfile != profile)
            SelectedProfile = profile;
        else
            RefreshReviewOptions();
        SelectedSection = "Review";
    }

    [RelayCommand]
    private void SendDebloatSelectionToReview()
    {
        SelectedSection = "Review";
    }

    private void RefreshDebloatOptions()
    {
        DebloatOptions.Clear();
        foreach (var item in AllRecommendations.Where(r => r.Category == RuleCategory.Debloat))
        {
            var option = _maintenanceOptions[item.Id];
            if (!string.Equals(SelectedDebloatCategory, "All", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(option.DebloatSubcategory, SelectedDebloatCategory, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!string.IsNullOrWhiteSpace(RuleSearchFilter) &&
                !option.Title.Contains(RuleSearchFilter, StringComparison.OrdinalIgnoreCase) &&
                !option.Explanation.Contains(RuleSearchFilter, StringComparison.OrdinalIgnoreCase) &&
                !item.Id.Contains(RuleSearchFilter, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            DebloatOptions.Add(option);
        }
    }

    private void RefreshReviewOptions()
    {
        ReviewOptions.Clear();

        foreach (var item in AllRecommendations.Where(item => SelectedProfile switch
        {
            "Recommended" => item.Id is "CLN-TEMP-USER-001" or "DEB-CONTENT-SILENT-002" or "DEB-EXPLORER-EXT-007" or "PRI-ADVERTISING-ID-001",
            "Gaming" => item.Id is "GAM-MODE-001" or "GAM-DVR-002" or "CLN-TEMP-USER-001",
            "Minimal Windows" => item.Id is "DEB-SEARCH-BING-001" or "DEB-CONTENT-SILENT-002" or "DEB-WIDGETS-COPILOT-003" or "DEB-START-RECS-005" or "DEB-TASKBAR-SEARCH-006" or "PRI-ADVERTISING-ID-001" or "PRI-TAILORED-EXP-002" or "PRI-APP-TRACKING-003",
            _ => true
        }))
        {
            ReviewOptions.Add(_maintenanceOptions[item.Id]);
        }
    }

    private void UpdateSelectedOptions()
    {
        SelectedOptions.Clear();
        foreach (var option in _maintenanceOptions.Values.Where(option => option.IsSelected))
            SelectedOptions.Add(option);
        OnPropertyChanged(nameof(SelectionLabel));
        OnPropertyChanged(nameof(HasPreviewSelection));
        OnPropertyChanged(nameof(HasLiveApplySelection));
        OnPropertyChanged(nameof(CanPreviewSelection));
        OnPropertyChanged(nameof(CanApplySelection));
        OnPropertyChanged(nameof(ShowAdministratorAction));
    }

    private void OnReviewOptionChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
    {
        if (args.PropertyName != nameof(MaintenanceOption.IsSelected))
            return;

        PreviewResults.Clear();
        UpdateSelectedOptions();
        int readySelected = SelectedOptions.Count(o => o.Rule.IsLiveExecutionEnabled);
        int totalSelected = SelectedOptions.Count;
        ReviewSummary = totalSelected == 0
            ? "Choose options below to preview or apply."
            : $"{totalSelected} selected. {readySelected} can run on this PC.";
    }

    [RelayCommand]
    private async Task PreviewSelectionAsync()
    {
        if (IsBusy || !HasPreviewSelection)
            return;

        var selected = SelectedOptions.Select(option => option.Rule).ToArray();
        var approved = selected.Select(rule => rule.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        IsBusy = true;
        PreviewResults.Clear();
        ReviewSummary = "Running dry-run preview (no changes will be applied)...";
        try
        {
            var rules = _loadedRules.Where(rule => approved.Contains(rule.Id)).ToArray();
            var report = await _pipeline.RunAsync(rules, OperationMode.DryRun, approved);
            foreach (var result in report.ExecutionResults)
                PreviewResults.Add(result);
            await RefreshHistoryCollectionsAsync();
            var planned = PreviewResults.Count(result => result.Status == OperationStatus.Planned);
            ReviewSummary = $"Previewed {planned} of {selected.Length} selected options. Your files and Windows settings remain unchanged.";
        }
        catch (Exception ex)
        {
            ReviewSummary = $"Preview could not finish. {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task ApplySelectionAsync()
    {
        if (IsBusy || !HasLiveApplySelection)
            return;

        var eligibleOptions = SelectedOptions
            .Where(o => o.Rule.IsLiveExecutionEnabled)
            .ToArray();

        if (eligibleOptions.Length == 0)
            return;

        int previewOnlyCount = SelectedOptions.Count - eligibleOptions.Length;
        var approvedIds = eligibleOptions.Select(o => o.Rule.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var selectedRules = _loadedRules.Where(rule => approvedIds.Contains(rule.Id)).ToArray();
        var repairs = selectedRules.Where(rule => rule.IsServicingAction).Select(rule => rule.Title).ToArray();
        if (repairs.Length > 0 && System.Windows.MessageBox.Show(
                System.Windows.Application.Current.MainWindow,
                $"{string.Join("\n", repairs)}\n\nWindows repair can take several minutes and may require a restart. CoreRefine cannot undo servicing changes.",
                "Run Windows repair?",
                System.Windows.MessageBoxButton.YesNo,
                System.Windows.MessageBoxImage.Question,
                System.Windows.MessageBoxResult.No) != System.Windows.MessageBoxResult.Yes)
            return;

        IsBusy = true;
        PreviewResults.Clear();
        ReviewSummary = "Running selected actions and checking results...";
        IsMaintenanceRunning = true;
        IsRepairProgressIndeterminate = true;
        RepairProgressPercent = 0;
        RepairProgressAction = "Preparing selected actions";
        RepairProgressEstimate = "Waiting for progress from Windows";
        RepairProgressElapsed = "Elapsed 00:00:00";
        var elapsed = Stopwatch.StartNew();
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += (_, _) => RepairProgressElapsed = "Elapsed " + elapsed.Elapsed.ToString(@"hh\:mm\:ss");
        timer.Start();
        var progress = new Progress<MaintenanceProgress>(update =>
        {
            if (!IsMaintenanceRunning)
                return;
            RepairProgressAction = update.Action;
            IsRepairProgressIndeterminate = update.Percent is null;
            RepairProgressPercent = update.Percent ?? 0;
            RepairProgressEstimate = update.EstimatedRemaining is TimeSpan remaining
                ? remaining == TimeSpan.Zero ? "Windows is finishing and reporting the result." :
                    $"About {Math.Max(1, Math.Ceiling(remaining.TotalMinutes))} min left"
                : "Estimating time from Windows progress…";
        });

        try
        {
            var report = await Task.Run(() =>
                _pipeline.RunAsync(_loadedRules, OperationMode.Live, approvedIds, progress: progress));
            ApplyReportToView(report);
            foreach (var result in report.ExecutionResults.Where(result => result.Succeeded && result.VerificationPassed))
                _maintenanceOptions[result.RuleId].IsSelected = false;
            foreach (var result in report.ExecutionResults)
                PreviewResults.Add(result);

            await RefreshHistoryCollectionsAsync();

            int succeeded = PreviewResults.Count(r => r.Status == OperationStatus.Completed && r.Succeeded && r.VerificationPassed);
            int skipped = PreviewResults.Count(r => r.WasSkipped) + previewOnlyCount;
            int needsReview = PreviewResults.Count - succeeded - skipped + previewOnlyCount;
            long sameDriveQ = PreviewResults.Sum(r => r.QuarantinedBytesSameDrive);
            long freed = PreviewResults.Sum(r => r.ReclaimedBytes);

            ReviewSummary =
                $"{succeeded} completed and verified. {needsReview} need review. {skipped} skipped. " +
                $"Quarantined on same drive: {DefaultIssueDetector.FormatBytes(sameDriveQ)}. " +
                $"Freed across volumes: {DefaultIssueDetector.FormatBytes(freed)}.";
            StatusBanner = ReviewSummary;
        }
        catch (Exception ex)
        {
            ReviewSummary = $"Execution stopped with an error: {ex.Message}";
            StatusBanner = ReviewSummary;
        }
        finally
        {
            timer.Stop();
            IsMaintenanceRunning = false;
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void RestartAsAdministrator()
    {
        if (IsBusy || Environment.ProcessPath is not { } executable)
            return;
        try
        {
            using var elevated = Process.Start(new ProcessStartInfo(executable)
            {
                UseShellExecute = true,
                Verb = "runas",
                WorkingDirectory = AppContext.BaseDirectory
            });
            if (elevated is not null)
                System.Windows.Application.Current.Shutdown();
        }
        catch (System.ComponentModel.Win32Exception)
        {
            StatusBanner = "Administrator launch was cancelled or denied by Windows.";
        }
    }

    [RelayCommand]
    private async Task RemoveRegistryValueAsync(RegistryDiagnosticFinding? finding)
    {
        if (IsBusy || finding is null || _registryService.CreateRemovalRule(finding, _loadedRules) is not { } rule)
            return;
        IsBusy = true;
        try
        {
            var report = await Task.Run(() => _pipeline.RunAsync([rule], OperationMode.Live, new HashSet<string> { rule.Id }));
            var result = report.ExecutionResults.Single();
            RegistryActionStatus = result.VerificationPassed && result.Succeeded
                ? $"Removed {finding.ValueName}. Use Recovery to restore it." : result.Summary;
            var refreshed = await Task.Run(() => _registryService.RunTargetedAudit(_loadedRules, report.Evidence.Os));
            RegistryFindings.Clear();
            foreach (var entry in refreshed)
                RegistryFindings.Add(entry);
            await RefreshHistoryCollectionsAsync();
        }
        catch (Exception ex)
        {
            RegistryActionStatus = $"Could not remove the value. {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    partial void OnSelectedThemeChanged(string value) => MaterialThemeManager.SetMode(value);

    partial void OnSelectedPaletteChanged(string value) => MaterialThemeManager.SetPalette(value);

    [RelayCommand]
    public async Task InitializeAsync() => await RunScanCoreAsync(simulateDryRunOnAll: false);

    [RelayCommand]
    public async Task RunReadOnlyScanAsync() => await RunScanCoreAsync(simulateDryRunOnAll: false);

    [RelayCommand]
    public async Task RunDryRunSimulationAsync() => await RunScanCoreAsync(simulateDryRunOnAll: true);

    [RelayCommand]
    public Task RunAdvancedScanAsync() => RunFileScanAsync(quickOnly: !IsAdvancedView);

    [RelayCommand]
    public Task StartQuickScanAsync()
    {
        if (IsBusy)
            return Task.CompletedTask;

        SelectedSection = "SmartScan";
        return RunFileScanAsync(quickOnly: true);
    }

    private async Task RunFileScanAsync(bool quickOnly)
    {
        if (IsBusy)
            return;

        IsBusy = true;
        _scanCts = new CancellationTokenSource();
        CancelScanCommand.NotifyCanExecuteChanged();
        ScanProgressPercent = 0;
        ScanCurrentLocation = "Starting scan";
        ScanElapsedDisplay = "0.0s";
        ScanSummaryStats = "Checking files and apps...";

        try
        {
            if (_loadedRules.Count == 0)
            {
                var catalog = await _catalogProvider.LoadCatalogAsync(_scanCts.Token);
                _loadedRules = catalog.Rules;
                CatalogVersion = $"Catalog {catalog.CatalogVersion} (Schema {catalog.SchemaVersion}) | {catalog.Rules.Count} rules";
            }

            var mode = !quickOnly && Enum.TryParse<ScanMode>(SelectedScanMode, out var parsed)
                ? parsed : ScanMode.Quick;
            var customPaths = CustomScanPathsText
                .Split([';', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            var exclusions = ExcludedPathsText
                .Split([';', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

            var request = new ScanRequest
            {
                Mode = mode,
                CustomPaths = customPaths,
                ExcludedPaths = exclusions,
                IncludeDuplicateAnalysis = !quickOnly && (IncludeDuplicateAnalysis || mode == ScanMode.Deep)
            };

            var progress = new Progress<ScanProgressUpdate>(u =>
            {
                ScanProgressPercent = u.PercentComplete;
                ScanCurrentLocation = $"{u.Stage}: {u.CurrentLocation}";
                ScanElapsedDisplay = $"{u.Elapsed.TotalSeconds:F1}s";
            });

            var result = await _advancedScanner.ScanAsync(request, _loadedRules, progress, _scanCts.Token);

            FileScans.Clear();
            foreach (var s in result.FolderSummaries)
            {
                FileScans.Add(new FileScanRowViewModel(
                    s.RuleId,
                    s.Label,
                    s.ResolvedPath,
                    s.EligibleFilesCount,
                    DefaultIssueDetector.FormatBytes(s.RecommendedBytes),
                    DefaultIssueDetector.FormatBytes(s.OptionalBytes),
                    s.RecentFilesSkippedCount,
                    s.ReparsePointsSkippedCount,
                    s.Notes ?? (s.DirectoryExists ? "Scanned cleanly" : "Not present")));
            }

            ClassifiedFiles.Clear();
            foreach (var f in result.ClassifiedFiles.Take(300))
                ClassifiedFiles.Add(f);

            _allApps = result.Applications;
            foreach (var option in _maintenanceOptions.Values)
                option.RelatedApp = FindRelatedApp(option.Rule.Id);
            RefreshFilteredApplications();

            StartupEntries.Clear();
            foreach (var st in result.StartupEntries)
                StartupEntries.Add(st);

            BrokenShortcuts.Clear();
            foreach (var bs in result.BrokenShortcuts)
                BrokenShortcuts.Add(bs);

            OptionalFeatures.Clear();
            foreach (var opt in result.OptionalFeatures.Take(100))
                OptionalFeatures.Add(opt);

            PotentialLeftovers.Clear();
            foreach (var pl in result.PotentialLeftovers)
                PotentialLeftovers.Add(pl);

            if (result.StorageAnalysis is not null)
            {
                TopDirectories.Clear();
                foreach (var d in result.StorageAnalysis.TopDirectories)
                    TopDirectories.Add(d);

                LargestFiles.Clear();
                foreach (var lf in result.StorageAnalysis.LargestFiles)
                    LargestFiles.Add(lf);

                FileTypeDistribution.Clear();
                foreach (var ft in result.StorageAnalysis.FileTypeDistribution)
                    FileTypeDistribution.Add(ft);

                ApplicationStorage.Clear();
                foreach (var appStor in result.StorageAnalysis.ApplicationStorage)
                    ApplicationStorage.Add(appStor);
                OnPropertyChanged(nameof(SelectedAppStorageSummary));

                DuplicateGroups.Clear();
                foreach (var dg in result.StorageAnalysis.DuplicateGroups)
                    DuplicateGroups.Add(dg);
            }

            long routineBytes = result.FolderSummaries.Sum(f => f.RecommendedBytes);
            long optionalBytes = result.FolderSummaries.Sum(f => f.OptionalBytes);
            int totalInspected = result.FolderSummaries.Sum(f => f.TotalFilesInspected);

            await _historyStore.RecordScanAsync(new ScanHistoryRecord
            {
                Id = result.ScanId,
                TimestampUtc = result.CompletedAtUtc,
                Mode = result.Mode,
                Duration = result.Duration,
                FilesInspected = totalInspected,
                EstimatedRecoverableBytes = routineBytes,
                AppsDetected = result.Applications.Count
            });

            await RefreshHistoryCollectionsAsync();

            ScanSummaryStats = result.WasCancelled
                ? $"Cancelled after {result.Duration.TotalSeconds:F1}s ({totalInspected:N0} files inspected)."
                : $"Reviewed {totalInspected:N0} files in {result.Duration.TotalSeconds:F1}s. " +
                  $"Routine cleanup candidates: {DefaultIssueDetector.FormatBytes(routineBytes)}. " +
                  $"Optional caches: {DefaultIssueDetector.FormatBytes(optionalBytes)}. " +
                  $"Found {result.Applications.Count} apps and {result.StartupEntries.Count} startup entries.";
            StatusBanner = ScanSummaryStats;
            if (!result.WasCancelled)
            {
                HomeCleanable = DefaultIssueDetector.FormatBytes(routineBytes);
                HomeCleanableDetail = "Old temporary files you can review and clean.";
                HomeStartupCount = result.StartupEntries.Count.ToString();
                HomeStartupDetail = result.StartupEntries.Count == 1 ? "app starts when you sign in" : "apps start when you sign in";
            }
        }
        catch (OperationCanceledException)
        {
            ScanSummaryStats = StatusBanner = "Scan cancelled.";
        }
        catch (Exception ex)
        {
            ScanSummaryStats = StatusBanner = $"Scan could not finish. {ex.Message}";
        }
        finally
        {
            _scanCts.Dispose();
            _scanCts = null;
            CancelScanCommand.NotifyCanExecuteChanged();
            IsBusy = false;
        }
    }

    private bool CanCancelScan() => _scanCts is { IsCancellationRequested: false };

    [RelayCommand(CanExecute = nameof(CanCancelScan))]
    public void CancelScan()
    {
        _scanCts?.Cancel();
        CancelScanCommand.NotifyCanExecuteChanged();
        ScanSummaryStats = StatusBanner = "Cancelling scan...";
    }

    [RelayCommand]
    public async Task CaptureSnapshotAsync()
    {
        if (IsBusy)
            return;

        IsBusy = true;
        try
        {
            if (_loadedRules.Count == 0)
                _loadedRules = (await _catalogProvider.LoadCatalogAsync()).Rules;

            var snap = await _snapshotService.CaptureAndSaveSnapshotAsync(
                $"Manual Snapshot ({DateTimeOffset.Now:yyyy-MM-dd HH:mm})",
                _loadedRules);
            await RefreshHistoryCollectionsAsync();
            StatusBanner = $"Saved configuration snapshot ({snap.CapturedRegistryValues.Count} registry values, {snap.CapturedServices.Count} services) to SQLite.";
        }
        catch (Exception ex)
        {
            StatusBanner = $"Snapshot error: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task RestoreQuarantinedFileAsync(QuarantineManifestEntry? entry)
    {
        if (entry is not { CanRestore: true } || IsBusy)
            return;

        var confirmation = System.Windows.MessageBox.Show(System.Windows.Application.Current.MainWindow,
            $"Return this file to its original location?{Environment.NewLine}{Environment.NewLine}{entry.OriginalPath}",
            "Restore quarantined file", System.Windows.MessageBoxButton.YesNo,
            System.Windows.MessageBoxImage.Question, System.Windows.MessageBoxResult.No);
        if (confirmation != System.Windows.MessageBoxResult.Yes)
            return;

        IsBusy = true;
        try
        {
            StatusBanner = await _quarantineService.RestoreFileAsync(entry)
                ? $"Restored {Path.GetFileName(entry.OriginalPath)}."
                : "This file could not be restored. Check whether the original location is already in use or the quarantined copy is missing.";
            await RefreshHistoryCollectionsAsync();
        }
        catch (Exception ex)
        {
            StatusBanner = $"Restore could not finish. Review the quarantined file and its original location. {ex.Message}";
            await RefreshHistoryCollectionsAsync();
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task DeleteQuarantinedFilesAsync(QuarantineManifestEntry? selected)
    {
        if (IsBusy)
            return;

        IEnumerable<QuarantineManifestEntry> candidates = selected is null
            ? QuarantineEntries.Where(entry => entry.CanRestore)
            : selected.CanRestore ? [selected] : [];
        var files = candidates.ToArray();
        if (files.Length == 0)
            return;

        string subject = files.Length == 1 ? Path.GetFileName(files[0].OriginalPath) : $"{files.Length} listed quarantine copies";
        if (System.Windows.MessageBox.Show(System.Windows.Application.Current.MainWindow,
                $"Permanently delete {subject}? Recovery cannot restore these copies after deletion.",
                "Delete from quarantine", System.Windows.MessageBoxButton.YesNo,
                System.Windows.MessageBoxImage.Warning, System.Windows.MessageBoxResult.No) != System.Windows.MessageBoxResult.Yes)
            return;

        IsBusy = true;
        try
        {
            var deleted = await Task.Run(async () =>
            {
                int count = 0;
                foreach (var entry in files)
                {
                    try
                    {
                        if (await _quarantineService.DeleteQuarantinedFileAsync(entry))
                            count++;
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
                    {
                        // Keep the record available for review, then continue with the other selected copies.
                    }
                }
                return count;
            });
            await RefreshHistoryCollectionsAsync();
            StatusBanner = deleted == files.Length ? $"Deleted {deleted} from quarantine." :
                $"Deleted {deleted} from quarantine. {files.Length - deleted} need review.";
        }
        catch (Exception ex)
        {
            StatusBanner = $"Quarantine deletion could not finish. {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task ReconcilePendingQuarantineAsync(QuarantineManifestEntry? entry)
    {
        if (entry is not { CanReconcile: true } || IsBusy)
            return;

        IsBusy = true;
        try
        {
            var outcome = await _quarantineService.ReconcilePendingEntryAsync(entry);
            StatusBanner = outcome.Summary;
            await RefreshHistoryCollectionsAsync();
        }
        catch (Exception ex)
        {
            StatusBanner = $"Reconciliation failed: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task UndoOperationAsync(OperationHistoryRowViewModel? row)
    {
        if (row is null || !row.CanUndo || IsBusy)
            return;

        var confirmation = System.Windows.MessageBox.Show(
            System.Windows.Application.Current.MainWindow,
            $"Undo '{row.Record.RuleTitle}'? CoreRefine puts back the settings and files it saved before this change.",
            "Undo maintenance change",
            System.Windows.MessageBoxButton.YesNo,
            System.Windows.MessageBoxImage.Question,
            System.Windows.MessageBoxResult.No);

        if (confirmation != System.Windows.MessageBoxResult.Yes)
            return;

        IsBusy = true;
        try
        {
            var (_, message) = await _recoveryService.UndoOperationAsync(row.Record);
            StatusBanner = message;
            await RefreshHistoryCollectionsAsync();
            await RunScanCoreAsync(simulateDryRunOnAll: false);
        }
        catch (Exception ex)
        {
            StatusBanner = $"Undo failed: {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private void OpenWindowsSettings(string section)
    {
        var uri = section switch
        {
            "Apps" => "ms-settings:appsfeatures",
            "Startup" => "ms-settings:startupapps",
            "Start" => "ms-settings:personalization-start",
            "Capture" => "ms-settings:gaming-gamedvr",
            "GameMode" => "ms-settings:gaming-gamemode",
            "Privacy" => "ms-settings:privacy",
            "Update" => "ms-settings:windowsupdate",
            "Taskbar" => "ms-settings:taskbar",
            "Notifications" => "ms-settings:notifications",
            "OptionalFeatures" => "ms-settings:optionalfeatures",
            "Storage" => "ms-settings:storagesense",
            "StorageSense" => "ms-settings:storagepolicies",
            "DeliveryOptimization" => "ms-settings:delivery-optimization",
            "Troubleshoot" => "ms-settings:troubleshoot",
            "Package" when CanOpenPackageSettings =>
                "ms-settings:appsfeatures-app?" + Uri.EscapeDataString(SelectedApplication!.PackageFamilyName!),
            _ => null
        };
        if (uri is null)
            return;

        try
        {
            using var launched = Process.Start(new ProcessStartInfo(uri)
            {
                UseShellExecute = true
            });
        }
        catch (System.ComponentModel.Win32Exception)
        {
            StatusBanner = "Windows Settings could not open this page. Open Settings from Start to find it.";
        }
    }

    [RelayCommand]
    private void OpenSelectedInstallFolder()
    {
        if (SelectedApplication?.InstallLocation is not { Length: > 0 } path || !Directory.Exists(path))
        {
            StatusBanner = "No accessible installation folder is recorded for the selected application.";
            return;
        }

        try
        {
            using var launched = Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"")
            {
                UseShellExecute = true
            });
        }
        catch (Exception ex)
        {
            StatusBanner = $"Could not open folder: {ex.Message}";
        }
    }

    [RelayCommand]
    public void SelectSection(string section)
    {
        if (!string.IsNullOrWhiteSpace(section))
            SelectedSection = section;
    }

    private async Task RunScanCoreAsync(bool simulateDryRunOnAll)
    {
        if (IsBusy)
            return;

        IsBusy = true;
        StatusBanner = simulateDryRunOnAll
            ? "Running 8-stage Dry-Run pipeline simulation (zero system modifications)..."
            : "Checking your PC. This only looks: nothing changes until you choose.";

        try
        {
            await _historyStore.InitializeAsync();
            var catalog = await _catalogProvider.LoadCatalogAsync();
            _loadedRules = catalog.Rules;
            CatalogVersion = $"Catalog {catalog.CatalogVersion} (Schema {catalog.SchemaVersion}) | {catalog.Rules.Count} rules";

            HashSet<string>? approvedForDryRun = simulateDryRunOnAll
                ? catalog.Rules.Select(r => r.Id).ToHashSet(StringComparer.OrdinalIgnoreCase)
                : null;

            var report = await _pipeline.RunAsync(catalog.Rules, OperationMode.DryRun, approvedForDryRun);
            ApplyReportToView(report);

            await Task.Run(() =>
            {
                var gaming = _gamingService.CollectReport();
                var wu = _wuService.Diagnose();
                var debloatRecover = _debloaterRecoveryService.AnalyzePotentialDebloaterBreakages(report.Evidence.Os);
                var regAudit = _registryService.RunTargetedAudit(catalog.Rules, report.Evidence.Os);
                var startups = new StartupManagerProbe().CollectStartupEntries();
                var bootPerformance = StartupInsights.ReadBootPerformance();
                var wizardPlans = _wizardService.BuildEvidenceBasedPlans(wu, gaming, debloatRecover);

                System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                {
                    GamingSummaryDisplay = $"Game Mode: {(gaming.GameModeEnabled ? "Enabled" : "Disabled")} | AppCapture: {(gaming.AppCaptureEnabled ? "On" : "Off")} | GameDVR: {(gaming.GameDvrEnabled ? "On" : "Off")} | Game Bar Package: {(gaming.GameBarPackageInstalled ? "Installed" : "Not Found")}";
                    GamingPowerPlanDisplay = $"Power Plan: {gaming.ActivePowerPlanName} | GPU(s): {(gaming.DetectedGpuNames.Count > 0 ? string.Join(" | ", gaming.DetectedGpuNames) : "Unknown")}";
                    GamingOverlayWarning = gaming.OverlayDiagnosticNote ?? "No Xbox Game Bar / Game DVR protocol mismatch detected.";

                    WuPendingRebootDisplay = wu.PendingRebootDetected
                        ? $"Pending Reboot: {string.Join(", ", wu.PendingRebootReasons)}"
                        : "No pending system restart markers detected.";
                    _restartPendingForUpdates = wu.PendingRebootDetected;
                    _bootPerformance = bootPerformance;
                    WuPauseStateDisplay = wu.UpdatesPaused
                        ? wu.PauseExpiryDescription ?? "Updates paused"
                        : "Windows Updates active (not paused).";

                    WindowsUpdateEvents.Clear();
                    foreach (var ev in wu.RecentEvents)
                        WindowsUpdateEvents.Add(ev);

                    DebloaterFindings.Clear();
                    foreach (var df in debloatRecover)
                        DebloaterFindings.Add(df);

                    WizardPlans.Clear();
                    foreach (var wp in wizardPlans)
                        WizardPlans.Add(wp);

                    RegistryFindings.Clear();
                    foreach (var rf in regAudit)
                        RegistryFindings.Add(rf);

                    StartupEntries.Clear();
                    foreach (var st in startups)
                        StartupEntries.Add(st);
                });
            });

            await RefreshHistoryCollectionsAsync();
            BuildCheckup(_interruptedOperationCount);

            StatusBanner = simulateDryRunOnAll
                ? $"Dry-run simulation complete: {report.ExecutionResults.Count} rules planned and logged to SQLite. Zero changes made."
                : $"Check-up finished. {CheckupHeadline}. Nothing was changed.";
        }
        catch (Exception ex)
        {
            StatusBanner = $"The check didn't finish. {ex.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task RefreshHistoryCollectionsAsync()
    {
        var history = await _historyStore.GetRecentOperationsAsync(100);
        OperationHistory.Clear();
        foreach (var item in history)
            OperationHistory.Add(new OperationHistoryRowViewModel(item));

        var interrupted = await _historyStore.GetInterruptedOperationsAsync();
        _interruptedOperationCount = interrupted.Count;
        InterruptedAlertDisplay = interrupted.Count == 0
            ? "No interrupted operations detected."
            : $"{interrupted.Count} incomplete or interrupted operation(s) found in journal. Review the Recovery tab.";

        var scans = await _historyStore.GetRecentScansAsync(30);
        ScanHistory.Clear();
        foreach (var s in scans)
            ScanHistory.Add(s);

        var snaps = await _historyStore.GetSnapshotsAsync(20);
        Snapshots.Clear();
        foreach (var sn in snaps)
            Snapshots.Add(sn);

        var quarantine = await _historyStore.GetQuarantineEntriesAsync(100);
        QuarantineEntries.Clear();
        foreach (var q in quarantine)
            QuarantineEntries.Add(q);
        HasQuarantinedCopies = QuarantineEntries.Any(entry => entry.CanRestore);
        OnHistoryRefreshed();
    }

    private void ApplyReportToView(PipelineRunReport report)
    {
        CaptureCheckupEvidence(report);
        var ev = report.Evidence;
        OsDisplay = $"{ev.Os.VersionString} | {ev.Os.Edition} ({ev.Os.Architecture})";
        PrivilegeDisplay = ev.Os.IsElevated ? "Administrator (Elevated)" : "Standard User (Least Privilege)";
        ManagedStatusDisplay = ev.Os.IsManagedDevice
            ? "Managed Policy Detected (Domain / MDM / WU Policy)"
            : "Unmanaged Local Workstation";

        HardwareDisplay = $"{ev.Hardware.MachineName} | {ev.Hardware.CpuName} ({ev.Hardware.LogicalProcessors} logical CPUs)";
        MemoryDisplay = $"{DefaultIssueDetector.FormatBytes(ev.Hardware.AvailableMemoryBytes)} free of {DefaultIssueDetector.FormatBytes(ev.Hardware.TotalMemoryBytes)}";
        UptimeDisplay = $"{(int)ev.Hardware.SystemUptime.TotalHours}h {ev.Hardware.SystemUptime.Minutes}m";
        LastScanTimestamp = report.CompletedAtUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");

        Drives.Clear();
        foreach (var d in ev.Drives)
        {
            long used = Math.Max(0, d.TotalBytes - d.FreeBytes);
            double pct = d.TotalBytes > 0 ? (double)used / d.TotalBytes * 100.0 : 0;
            if (string.Equals(d.RootPath, Path.GetPathRoot(Environment.SystemDirectory), StringComparison.OrdinalIgnoreCase))
            {
                HomeStorageUsed = DefaultIssueDetector.FormatBytes(used);
                HomeStorageDetail = $"used of {DefaultIssueDetector.FormatBytes(d.TotalBytes)} on {d.RootPath.TrimEnd('\\')}";
                HomeStoragePercent = pct;
            }
            Drives.Add(new DriveRowViewModel(
                d.RootPath,
                d.VolumeLabel,
                d.FileSystem,
                DefaultIssueDetector.FormatBytes(d.FreeBytes),
                DefaultIssueDetector.FormatBytes(d.TotalBytes),
                $"{pct:F1}% used",
                pct));
        }

        Services.Clear();
        foreach (var svc in ev.Services)
            Services.Add(svc);

        FileScans.Clear();
        foreach (var scan in ev.FileScans)
        {
            FileScans.Add(new FileScanRowViewModel(
                scan.RuleId,
                scan.Label,
                scan.ResolvedPath,
                scan.EligibleFilesCount,
                DefaultIssueDetector.FormatBytes(scan.RecommendedBytes),
                DefaultIssueDetector.FormatBytes(scan.OptionalBytes),
                scan.RecentFilesSkippedCount,
                scan.ReparsePointsSkippedCount,
                scan.Notes ?? (scan.DirectoryExists ? "Scanned cleanly (read-only)" : "Directory absent")));
        }

        var selectedIds = SelectedOptions.Select(option => option.Rule.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var option in _maintenanceOptions.Values)
            option.PropertyChanged -= OnReviewOptionChanged;
        _maintenanceOptions.Clear();
        AllRecommendations.Clear();
        foreach (var rec in report.Recommendations)
        {
            var item = new RecommendationRowViewModel(
                rec.Rule.Id,
                rec.Rule.Title,
                rec.Rule.Category,
                rec.Rule.ValidationStatus.ToString(),
                rec.Rule.RiskLevel.ToString(),
                rec.Rule.ExecutionMethod.ToString(),
                rec.Rule.RequiresAdmin ? "Admin" : "User",
                rec.Rule.Reversible ? "Reversible" : "Non-reversible",
                rec.Safety.IsAllowedForLiveExecution,
                rec.Issue.EvidenceSummary,
                rec.Safety.Explanation,
                rec.Rule.PotentialSideEffects,
                string.Join(", ", rec.Rule.SourceReferences),
                rec.Rule.Description,
                rec.Rule.RecoveryProcedure,
                rec.Safety.Outcomes is [SafetyOutcome.BlockedRequiresElevation]);
            AllRecommendations.Add(item);
            var option = new MaintenanceOption(item)
            {
                IsSelected = selectedIds.Contains(item.Id),
                RelatedApp = FindRelatedApp(item.Id)
            };
            option.PropertyChanged += OnReviewOptionChanged;
            _maintenanceOptions.Add(item.Id, option);
        }

        UpdateSelectedOptions();
        RefreshFilteredRecommendations();
        RefreshDebloatOptions();
        RefreshReviewOptions();
    }

    private InstalledApplicationInfo? FindRelatedApp(string ruleId)
    {
        string? product = ruleId switch
        {
            "CLN-BRW-CHROME-004" => "Google Chrome",
            "CLN-BRW-EDGE-005" => "Microsoft Edge",
            "CLN-BRW-BRAVE-006" => "Brave",
            "CLN-BRW-OPERA-007" => "Opera",
            "CLN-BRW-FIREFOX-008" => "Mozilla Firefox",
            "CLN-COM-ZOOM-015" => "Zoom",
            "CLN-DEV-ANDROID-LOG-021" => "Android Studio",
            "CLN-DEV-DOCKER-LOG-022" => "Docker Desktop",
            "CLN-CREATIVE-VFX-017" => "DaVinci Resolve",
            _ => null
        };
        return product is null ? null : _allApps.FirstOrDefault(app =>
            app.Name.Equals(product, StringComparison.OrdinalIgnoreCase) ||
            app.Name.StartsWith(product + " ", StringComparison.OrdinalIgnoreCase));
    }

    private void RefreshFilteredRecommendations()
    {
        FilteredRecommendations.Clear();
        BrowseOptions.Clear();

        RuleCategory? targetCategory = SelectedSection switch
        {
            "Cleaner" => RuleCategory.Cleaner,
            "Debloat" => RuleCategory.Debloat,
            "Optimize" => RuleCategory.Optimize,
            "Gaming" => RuleCategory.Gaming,
            "SystemRepair" => RuleCategory.SystemRepair,
            "WindowsUpdate" => RuleCategory.WindowsUpdate,
            "Registry" => RuleCategory.Registry,
            _ => null
        };

        foreach (var item in AllRecommendations)
        {
            if (targetCategory is not null && item.Category != targetCategory.Value)
                continue;

            if (!string.IsNullOrWhiteSpace(RuleSearchFilter) &&
                !item.Title.Contains(RuleSearchFilter, StringComparison.OrdinalIgnoreCase) &&
                !item.Id.Contains(RuleSearchFilter, StringComparison.OrdinalIgnoreCase))
                continue;

            FilteredRecommendations.Add(item);
            BrowseOptions.Add(_maintenanceOptions[item.Id]);
        }
    }

    private void RefreshFilteredApplications()
    {
        var priorSelection = SelectedApplication;
        Applications.Clear();

        IEnumerable<InstalledApplicationInfo> query = _allApps;

        if (!string.Equals(SelectedAppKindFilter, "All", StringComparison.OrdinalIgnoreCase))
        {
            query = query.Where(a => string.Equals(a.Kind.ToString(), SelectedAppKindFilter, StringComparison.OrdinalIgnoreCase));
        }

        query = SelectedAppScopeFilter switch
        {
            "Current user" => query.Where(a => a.InstallScope == AppInstallScope.CurrentUser),
            "All users (machine)" => query.Where(a => a.InstallScope == AppInstallScope.AllUsers),
            "Provisioned (all users)" => query.Where(a => a.InstallScope == AppInstallScope.ProvisionedAllUsers),
            "Scope unknown" => query.Where(a => a.InstallScope == AppInstallScope.Unknown),
            _ => query
        };

        query = SelectedAppReviewFilter switch
        {
            "Optional apps" => query.Where(a => a.ReviewCategory == AppReviewCategory.OptionalApp),
            "Protected components" => query.Where(a => a.ReviewCategory == AppReviewCategory.ProtectedComponent),
            "Has dependents" => query.Where(a => a.DependentPackages.Count > 0),
            "Framework / resource" => query.Where(a => a.IsFrameworkPackage || a.IsResourcePackage),
            "Appears to be running" => query.Where(a => a.IsRunning),
            "Dependencies unknown" => query.Where(a => a.ReviewCategory == AppReviewCategory.DependenciesUnknown),
            _ => query
        };

        if (!string.IsNullOrWhiteSpace(AppSearchFilter))
        {
            query = query.Where(app =>
                app.Name.Contains(AppSearchFilter, StringComparison.OrdinalIgnoreCase) ||
                app.Publisher.Contains(AppSearchFilter, StringComparison.OrdinalIgnoreCase));
        }

        query = SelectedAppSort switch
        {
            "Publisher" => query.OrderBy(a => a.Publisher, StringComparer.OrdinalIgnoreCase).ThenBy(a => a.Name, StringComparer.OrdinalIgnoreCase),
            "Kind" => query.OrderBy(a => a.Kind.ToString(), StringComparer.OrdinalIgnoreCase).ThenBy(a => a.Name, StringComparer.OrdinalIgnoreCase),
            "Scope" => query.OrderBy(a => a.ScopeLabel, StringComparer.OrdinalIgnoreCase).ThenBy(a => a.Name, StringComparer.OrdinalIgnoreCase),
            "Reported size" => query.OrderByDescending(a => a.InstallerEstimatedBytes).ThenBy(a => a.Name, StringComparer.OrdinalIgnoreCase),
            "Reported date" => query.OrderByDescending(a => a.InstallerReportedDate).ThenBy(a => a.Name, StringComparer.OrdinalIgnoreCase),
            _ => query.OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase)
        };

        foreach (var app in query)
            Applications.Add(app);

        SelectedApplication = priorSelection is null ? null :
            Applications.FirstOrDefault(app => app.Id == priorSelection.Id && app.Kind == priorSelection.Kind);
    }
}

public sealed record DriveRowViewModel(
    string RootPath,
    string VolumeLabel,
    string FileSystem,
    string FreeFormatted,
    string TotalFormatted,
    string UsedPercentText,
    double UsedPercentValue);

public sealed record FileScanRowViewModel(
    string RuleId,
    string Label,
    string ResolvedPath,
    int EligibleFilesCount,
    string RoutineSizeFormatted,
    string OptionalSizeFormatted,
    int RecentSkipped,
    int ReparseSkipped,
    string StatusNote);

public sealed record RecommendationRowViewModel(
    string Id,
    string Title,
    RuleCategory Category,
    string ValidationStatus,
    string RiskLevel,
    string ExecutionMethod,
    string PrivilegeScope,
    string Reversibility,
    bool IsLiveExecutionEnabled,
    string EvidenceSummary,
    string SafetyExplanation,
    string SideEffects,
    string Sources,
    string Description,
    string RecoveryProcedure,
    bool NeedsAdministrator);

public sealed record OperationHistoryRowViewModel(OperationHistoryRecord Record)
{
    public Guid Id => Record.Id;
    public string RuleId => Record.RuleId;
    public string RuleTitle => Record.RuleTitle;
    public OperationMode Mode => Record.Mode;
    public OperationStatus Status => Record.Status;
    public string Summary => Record.Summary;
    public DateTimeOffset TimestampUtc => Record.TimestampUtc;
    public bool CanUndo => Record.Mode == OperationMode.Live &&
                           Record.Reversible &&
                           Record.Status is OperationStatus.Completed or OperationStatus.PartialFailure;
}

public sealed partial class MaintenanceOption(RecommendationRowViewModel rule) : ObservableObject
{
    public RecommendationRowViewModel Rule { get; } = rule;
    [ObservableProperty] private bool _isSelected;
    [ObservableProperty] private InstalledApplicationInfo? _relatedApp;

    public string AvailabilityLabel => Rule.IsLiveExecutionEnabled
        ? Rule.ExecutionMethod == nameof(AllowlistedExecutionMethod.ReadOnlyInspection) ? "Check" : "Ready"
        : Rule.NeedsAdministrator ? "Requires administrator" : HasSettingsShortcut ? "Use Windows Settings" : "See details";

    public SymbolRegular IconSymbol => Rule.Category switch
    {
        RuleCategory.Cleaner => SymbolRegular.Delete24,
        RuleCategory.SystemRepair => SymbolRegular.Wrench24,
        RuleCategory.Gaming => SymbolRegular.Games24,
        _ => SymbolRegular.Window24
    };

    public bool UsesWindowsMark => Rule.Category is RuleCategory.Debloat or RuleCategory.WindowsUpdate
        or RuleCategory.Optimize or RuleCategory.Registry;

    public string? SettingsSection => Rule.IsLiveExecutionEnabled ? null : Rule.Id switch
    {
        "CLN-TEMP-WIN-002" or "CLN-DX-SHADER-004" or "CLN-DO-CACHE-005" => "Storage",
        "DEB-WIDGETS-COPILOT-003" or "DEB-TASKBAR-SEARCH-006"
            or "DEB-TASKBAR-ALIGN-011" or "DEB-TASKBAR-TASKVIEW-012" => "Taskbar",
        "DEB-START-RECS-005" => "Start",
        "DEB-TIPS-SUGGESTIONS-015" => "Notifications",
        "PRI-FEEDBACK-FREQ-004" => "Privacy",
        "GAM-DVR-002" => "Capture",
        "GAM-MODE-001" => "GameMode",
        "OPT-STORAGE-SENSE-001" => "StorageSense",
        "WUP-RESET-CACHE-002" or "REP-DISM-RESTORE-002" or "REP-SFC-SCAN-003" => "Troubleshoot",
        "REP-STORE-WSRESET-005" => "Apps",
        _ => null
    };

    public bool HasSettingsShortcut => SettingsSection is not null;

    public string DebloatSubcategory => Rule.Id switch
    {
        "DEB-CONTENT-SILENT-002" or "DEB-START-RECS-005" or "DEB-SEARCH-BING-001"
            or "DEB-LOCKSCREEN-TIPS-014" or "DEB-TIPS-SUGGESTIONS-015" => "Windows Recommendations",
        "PRI-ADVERTISING-ID-001" or "PRI-TAILORED-EXP-002" or "PRI-APP-TRACKING-003"
            or "PRI-FEEDBACK-FREQ-004" => "Privacy",
        "DEB-WIDGETS-COPILOT-003" or "DEB-TASKBAR-SEARCH-006" or "DEB-EXPLORER-EXT-007"
            or "DEB-CTX-CLASSIC-004" or "DEB-TASKBAR-ENDTASK-008" or "DEB-EXPLORER-HIDDEN-009"
            or "DEB-EXPLORER-THISPC-010" or "DEB-TASKBAR-ALIGN-011" or "DEB-TASKBAR-TASKVIEW-012"
            or "DEB-EXPLORER-SHAKE-013" => "Start Menu and Taskbar",
        "REG-BG-APPS-AUDIT-002" => "Background Activity",
        "GAM-MODE-001" or "GAM-DVR-002" => "Gaming",
        _ => "Advanced Settings"
    };

    public string Title => Rule.Id switch
    {
        "CLN-TEMP-USER-001" => "Clean older temporary files",
        "DEB-CONTENT-SILENT-002" => "Reduce Windows promotions and suggested apps",
        "DEB-SEARCH-BING-001" => "Keep Start menu search local (hide web results)",
        "DEB-WIDGETS-COPILOT-003" => "Hide Widgets and Copilot taskbar buttons",
        "DEB-START-RECS-005" => "Hide Start menu app and tip recommendations",
        "DEB-TASKBAR-SEARCH-006" => "Use compact search icon on taskbar",
        "DEB-EXPLORER-EXT-007" => "Show file name extensions in File Explorer",
        "DEB-TASKBAR-ENDTASK-008" => "Add End Task to taskbar right-click menu",
        "DEB-EXPLORER-HIDDEN-009" => "Show hidden files and folders in File Explorer",
        "DEB-EXPLORER-THISPC-010" => "Open File Explorer to This PC",
        "DEB-TASKBAR-ALIGN-011" => "Align Windows 11 taskbar to the left",
        "DEB-TASKBAR-TASKVIEW-012" => "Hide Task View button on taskbar",
        "DEB-EXPLORER-SHAKE-013" => "Disable title bar window shake (Aero Shake)",
        "DEB-LOCKSCREEN-TIPS-014" => "Disable lock screen tips and fun facts",
        "DEB-TIPS-SUGGESTIONS-015" => "Disable Windows tips and notification suggestions",
        "PRI-ADVERTISING-ID-001" => "Disable Windows Advertising ID",
        "PRI-TAILORED-EXP-002" => "Disable tailored diagnostic tips and ads",
        "PRI-APP-TRACKING-003" => "Disable Start menu app launch tracking",
        "PRI-FEEDBACK-FREQ-004" => "Disable Windows feedback prompts",
        "OPT-UI-DARKMODE-002" => "Enable Dark Mode for Windows and apps",
        "OPT-UI-TRANSPARENCY-003" => "Disable Windows transparency effects",
        "OPT-INPUT-STICKYKEYS-004" => "Disable Sticky Keys 5x Shift prompt",
        "GAM-MODE-001" => "Enable Windows Game Mode",
        "GAM-DVR-002" => "Disable background game clip recording",
        _ => Rule.Title
    };

    public string Explanation => Rule.Id switch
    {
        "CLN-TEMP-USER-001" => "Moves aged temporary files (older than 48 hours) to recoverable quarantine.",
        "DEB-CONTENT-SILENT-002" => "Stops silent promotional app suggestions and tips while keeping existing apps untouched.",
        "DEB-SEARCH-BING-001" => "Restricts Start menu search to local apps, settings, and files.",
        "DEB-WIDGETS-COPILOT-003" => "Hides Widgets and Copilot entry points without removing WebView2.",
        "DEB-START-RECS-005" => "Hides recommended promotional items inside the Windows 11 Start menu.",
        "DEB-TASKBAR-SEARCH-006" => "Switches the wide taskbar search box to a compact icon.",
        "DEB-EXPLORER-EXT-007" => "Shows full file extensions (like .txt and .exe) in File Explorer.",
        "DEB-TASKBAR-ENDTASK-008" => "Adds an End Task action to taskbar right-click menus on Windows 11.",
        "DEB-EXPLORER-HIDDEN-009" => "Displays hidden files and folders such as AppData in File Explorer.",
        "DEB-EXPLORER-THISPC-010" => "Opens new File Explorer windows to This PC instead of Home.",
        "DEB-TASKBAR-ALIGN-011" => "Aligns the Start button and taskbar icons to the left on Windows 11.",
        "DEB-TASKBAR-TASKVIEW-012" => "Hides the Task View icon on the taskbar while keeping Win+Tab active.",
        "DEB-EXPLORER-SHAKE-013" => "Prevents shaking a window title bar from minimizing other open windows.",
        "DEB-LOCKSCREEN-TIPS-014" => "Turns off promotional tips and fun facts on the Windows lock screen.",
        "DEB-TIPS-SUGGESTIONS-015" => "Stops Windows from showing tip notifications while you use your PC.",
        "PRI-ADVERTISING-ID-001" => "Prevents apps from reading a persistent per-user advertising identifier.",
        "PRI-TAILORED-EXP-002" => "Stops Microsoft from using diagnostic data for personalized tips and ads.",
        "PRI-APP-TRACKING-003" => "Stops Windows from tracking app launches for Start recommendations.",
        "PRI-FEEDBACK-FREQ-004" => "Stops periodic Windows feedback popups while keeping Feedback Hub available.",
        "OPT-UI-DARKMODE-002" => "Switches Windows shell and theme-aware apps to Dark Mode.",
        "OPT-UI-TRANSPARENCY-003" => "Turns off translucent window effects to reduce visual composition overhead.",
        "OPT-INPUT-STICKYKEYS-004" => "Disables the 5x Shift Sticky Keys prompt without disabling Accessibility settings.",
        "GAM-MODE-001" => "Prioritizes system scheduling while running games.",
        "GAM-DVR-002" => "Disables background video capture without removing Xbox Game Bar.",
        _ => Rule.SideEffects
    };
}
