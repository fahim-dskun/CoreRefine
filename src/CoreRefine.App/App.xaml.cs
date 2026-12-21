using System.IO;
using System.Diagnostics;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CoreRefine.App.Theming;
using CoreRefine.App.ViewModels;
using CoreRefine.Core.Engine;
using CoreRefine.Core.Interfaces;
using CoreRefine.Core.Safety;
using CoreRefine.Diagnostics;
using CoreRefine.Rules;
using CoreRefine.Storage;
using Microsoft.Extensions.DependencyInjection;

namespace CoreRefine.App;

public partial class App : Application
{
    private ServiceProvider? _serviceProvider;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var services = new ServiceCollection();
        var renderOutput = e.Args.Length >= 2 && string.Equals(e.Args[0], "--verify-render", StringComparison.OrdinalIgnoreCase)
            ? Path.GetFullPath(e.Args[1]) : null;

        // Material 3 palette + light/dark mode, restored from the user's last choice.
        MaterialThemeManager.PersistChoices = renderOutput is null;
        MaterialThemeManager.LoadAndApply();
        if (renderOutput is not null && e.Args is [_, _, "--theme", var palette, var mode])
        {
            MaterialThemeManager.SetPalette(palette);
            MaterialThemeManager.SetMode(mode);
        }
        ConfigureServices(services, renderOutput);
        _serviceProvider = services.BuildServiceProvider();

        var mainWindow = _serviceProvider.GetRequiredService<MainWindow>();
        if (renderOutput is not null && e.Args is [_, _, "--position", var x, var y] &&
            int.TryParse(x, out int left) && int.TryParse(y, out int top))
        {
            mainWindow.WindowStartupLocation = WindowStartupLocation.Manual;
            mainWindow.Left = left;
            mainWindow.Top = top;
        }

        mainWindow.Show();
        if (renderOutput is null)
            ((MainViewModel)mainWindow.DataContext).StartUpdateChecks();

        if (renderOutput is not null)
        {
            var outputDir = renderOutput;
            DispatcherUnhandledException += (_, args) =>
            {
                Directory.CreateDirectory(outputDir);
                File.WriteAllText(Path.Combine(outputDir, "render-error.txt"), args.Exception.ToString());
                args.Handled = true;
                Shutdown(1);
            };
            try
            {
                await RunVisualVerificationAsync(mainWindow, outputDir);
                Shutdown(0);
            }
            catch (Exception ex)
            {
                Directory.CreateDirectory(outputDir);
                File.WriteAllText(Path.Combine(outputDir, "render-error.txt"), ex.ToString());
                Shutdown(1);
            }
        }
    }

    private static async Task RunVisualVerificationAsync(MainWindow window, string outputDir)
    {
        Directory.CreateDirectory(outputDir);
        var vm = (MainViewModel)window.DataContext;

        // Wait for OnLoaded InitializeAsync to finish
        for (int i = 0; i < 60 && (vm.IsBusy || vm.AllRecommendations.Count == 0); i++)
            await Task.Delay(150);

        await Task.Delay(300);

        // Run a real Quick Scan on the guest so Applications / Smart Scan have live data
        var scan = Stopwatch.StartNew();
        await vm.RunAdvancedScanCommand.ExecuteAsync(null);
        scan.Stop();
        var quickScan = vm.ScanSummaryStats;
        var dpi = VisualTreeHelper.GetDpi(window);
        await Task.Delay(250);

        string[] sections =
        [
            "Home", "SmartScan", "StorageAnalysis", "Applications",
            "Cleaner", "Debloat", "Optimize", "Review",
            "SystemRepair", "Recovery", "Settings",
            "Overview", "Gaming", "WindowsUpdate", "Registry"
        ];
        foreach (var sec in sections)
        {
            if (sec is "Overview" or "Gaming" or "WindowsUpdate" or "Registry")
                vm.IsAdvancedView = true;

            vm.SelectSectionCommand.Execute(sec);
            await Task.Delay(180);
            window.UpdateLayout();
            RenderElementToPng(window, Path.Combine(outputDir, $"view_{sec.ToLowerInvariant()}.png"));
        }

        // Everyday check-up flow: Home -> What we found -> Exactly what changes -> All done.
        // The "All done" rows are sample data so nothing on this PC is changed while rendering.
        vm.IsAdvancedView = false;
        vm.CheckupOutcomes.Clear();
        vm.CheckupOutcomes.Add(new CheckupOutcome("Leftover files from apps and installers", "Moved 1.2 GB to the safe folder.", true, null));
        vm.CheckupOutcomes.Add(new CheckupOutcome("Hide ads and tips in Start", "Put back the way it was.", true, null) { WasUndone = true });
        vm.CheckupOutcomes.Add(new CheckupOutcome("Old error reports", "This didn't finish, so it was left as it was.", false, null));
        vm.DoneHeadline = "All done. 2 things fixed.";
        vm.DoneSubline = "1.2 GB of files moved to the safe folder. Nothing else on your PC was changed.";
        foreach (var mode in new[] { "Light", "Dark" })
        {
            vm.SelectedTheme = mode;
            foreach (var sec in new[] { "Home", "Results", "Details", "Done" })
            {
                vm.SelectSectionCommand.Execute(sec);
                await Task.Delay(180);
                window.UpdateLayout();
                RenderElementToPng(window, Path.Combine(outputDir, $"checkup_{sec.ToLowerInvariant()}_{mode.ToLowerInvariant()}.png"));
            }
            foreach (var area in vm.CheckupAreas.ToArray())
            {
                vm.OpenCheckupAreaCommand.Execute(area);
                await Task.Delay(180);
                window.UpdateLayout();
                RenderElementToPng(window, Path.Combine(outputDir, $"area_{area.Key.ToLowerInvariant()}_{mode.ToLowerInvariant()}.png"));
            }
        }
        vm.SelectedTheme = "Light";

        // Test Dark theme + minimum window resize (960x640) on Declutter Windows
        vm.IsAdvancedView = true;
        vm.SelectedTheme = "Dark";
        vm.SelectSectionCommand.Execute("Debloat");
        window.Width = 960;
        window.Height = 640;
        await Task.Delay(250);
        window.UpdateLayout();
        RenderElementToPng(window, Path.Combine(outputDir, "view_debloat_dark_960x640.png"));

        // Test Light theme on Review & Apply
        vm.SelectedTheme = "Light";
        vm.OpenMaintenanceReviewCommand.Execute("Recommended");
        var tempOption = vm.ReviewOptions.Single(option => option.Rule.Id == "CLN-TEMP-USER-001");
        tempOption.IsSelected = true;
        vm.OpenMaintenanceReviewCommand.Execute("Minimal Windows");
        vm.SelectSectionCommand.Execute("Applications");
        vm.SendDebloatSelectionToReviewCommand.Execute(null);
        if (vm.SelectedOptions.Count != 1 || vm.SelectedOptions[0] != tempOption ||
            vm.ReviewOptions.Contains(tempOption))
            throw new InvalidOperationException("Selection did not survive page and profile changes.");
        await vm.PreviewSelectionCommand.ExecuteAsync(null);
        if (vm.PreviewResults.Count != 1 || vm.PreviewResults[0].RuleId != tempOption.Rule.Id ||
            vm.PreviewResults[0].Status != Core.OperationStatus.Planned)
            throw new InvalidOperationException("Preview did not produce a result for just the selected option.");
        window.Width = 1280;
        window.Height = 820;
        await Task.Delay(250);
        window.UpdateLayout();
        RenderElementToPng(window, Path.Combine(outputDir, "view_review_light.png"));
        foreach (var palette in MaterialPalettes.All)
        {
            vm.SelectedPalette = palette.Id;
            foreach (var mode in new[] { "Light", "Dark" })
            {
                vm.SelectedTheme = mode;
                await window.Dispatcher.InvokeAsync(window.UpdateLayout, System.Windows.Threading.DispatcherPriority.Render);
                RenderElementToPng(window, Path.Combine(outputDir, $"view_review_{palette.Id.ToLowerInvariant()}_{mode.ToLowerInvariant()}.png"));
            }
        }
        vm.SelectSectionCommand.Execute("SystemRepair");
        vm.RepairProgressAction = "Repair Windows system files";
        vm.RepairProgressPercent = 62;
        vm.IsRepairProgressIndeterminate = false;
        vm.RepairProgressEstimate = "About 4 min left";
        vm.RepairProgressElapsed = "Elapsed 00:02:03";
        vm.IsMaintenanceRunning = true;
        foreach (var mode in new[] { "Light", "Dark" })
        {
            vm.SelectedTheme = mode;
            await window.Dispatcher.InvokeAsync(window.UpdateLayout, System.Windows.Threading.DispatcherPriority.Render);
            RenderElementToPng(window, Path.Combine(outputDir, $"view_repair_progress_{mode.ToLowerInvariant()}.png"));
        }
        vm.IsMaintenanceRunning = false;
        var topLeft = window.PointToScreen(new Point(0, 0));
        await File.WriteAllTextAsync(Path.Combine(outputDir, "render-checks.json"), JsonSerializer.Serialize(new
        {
            windowDpi = dpi.PixelsPerInchX,
            windowLeft = topLeft.X,
            windowTop = topLeft.Y,
            quickScanWallMilliseconds = scan.ElapsedMilliseconds,
            quickScan,
            liveEligible = vm.AllRecommendations.Count(item => item.IsLiveExecutionEnabled),
            canRunSelected = vm.CanApplySelection,
            preservedCrossPageSelection = true,
            individualPreviewPassed = true
        }, new JsonSerializerOptions { WriteIndented = true }));
    }

    private static void RenderElementToPng(FrameworkElement element, string filePath)
    {
        int width = Math.Max(1, (int)Math.Ceiling(element.ActualWidth));
        int height = Math.Max(1, (int)Math.Ceiling(element.ActualHeight));

        var backdropBrush = (Brush)Current.FindResource("M3.Surface");

        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.DrawRectangle(backdropBrush, null, new Rect(0, 0, width, height));
            dc.DrawRectangle(new VisualBrush(element), null, new Rect(0, 0, width, height));
        }

        var rtb = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(dv);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(rtb));
        using var fs = File.Create(filePath);
        encoder.Save(fs);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _serviceProvider?.Dispose();
        base.OnExit(e);
    }

    private static void ConfigureServices(IServiceCollection services, string? renderOutput)
    {
        services.AddSingleton<IRuleCatalogProvider, JsonRuleCatalogProvider>();
        services.AddSingleton<SafeFileScanner>();
        services.AddSingleton<ApplicationInventoryCollector>();
        services.AddSingleton<StartupManagerProbe>();
        services.AddSingleton<IAdvancedScanner, AdvancedSystemScanner>();
        services.AddSingleton<GamingDiagnosticsService>();
        services.AddSingleton<WindowsUpdateDiagnosticsService>();
        services.AddSingleton<DebloaterRecoveryService>();
        services.AddSingleton<RegistryDiagnosticsService>();
        services.AddSingleton<AllowlistedCommandRunner>();

        services.AddSingleton<IRegistryWriter, WindowsRegistryWriter>();
        services.AddSingleton<RepairWizardService>();
        services.AddSingleton<ISystemEvidenceCollector, SystemEvidenceCollector>();
        services.AddSingleton<IIssueDetector, DefaultIssueDetector>();
        services.AddSingleton<ISafetyValidator, SafetyValidator>();
        services.AddSingleton<IBackupCoordinator, DryRunBackupCoordinator>();
        services.AddSingleton<IRuleExecutor, SafeRuleExecutor>();
        services.AddSingleton<IOperationHistoryStore>(_ => new SqliteOperationHistoryStore(
            renderOutput is null ? null : Path.Combine(renderOutput, "render-history.db")));
        services.AddSingleton<IQuarantineService>(provider => new QuarantineService(
            provider.GetRequiredService<IOperationHistoryStore>(),
            renderOutput is null ? null : Path.Combine(renderOutput, "Quarantine")));
        services.AddSingleton<OperationRecoveryService>();
        services.AddSingleton<StartupToggleService>();
        services.AddSingleton<SystemSnapshotService>();
        services.AddSingleton<IRemediationPipeline, RemediationPipeline>();

        services.AddSingleton<MainViewModel>();
        services.AddSingleton<MainWindow>();
    }
}
