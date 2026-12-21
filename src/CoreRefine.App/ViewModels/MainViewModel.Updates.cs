using System.Reflection;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CoreRefine.App.Updates;
using Velopack;

namespace CoreRefine.App.ViewModels;

public sealed partial class MainViewModel
{
    private static readonly string VersionLabel = typeof(App).Assembly
        .GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion.Split('+')[0];
    private static readonly bool Beta = VersionLabel.Contains('-');
    private readonly DispatcherTimer _updateTimer = new() { Interval = TimeSpan.FromMinutes(5) };
    private UpdateManager? _manager;
    private UpdateInfo? _available;

    public string AppVersion => $"v{VersionLabel}";
    public string AppCredit => $"CoreRefine v{VersionLabel} by DSKUN.DEV";
    public string UpdateHeading => $"App updates · {(Beta ? "Beta" : "Stable")} · v{VersionLabel}";
    [ObservableProperty] private bool _canUseUpdater;
    [ObservableProperty] private bool _updateAvailable;
    [ObservableProperty] private string _updateStatus = "Portable copy. Download a new ZIP from GitHub Releases to update.";

    internal void StartUpdateChecks()
    {
        if (Environment.IsPrivilegedProcess)
        {
            UpdateStatus = "Open CoreRefine without administrator rights to check for app updates.";
            return;
        }
        try
        {
            var probe = new UpdateManager(new CoreRefineSource(null, Beta));
            if (!probe.IsInstalled || probe.IsPortable) return;
        }
        catch
        {
            UpdateStatus = "Could not find the updater. Run Setup again to repair the installation.";
            return;
        }
        CanUseUpdater = true;
        _updateTimer.Tick += (_, _) =>
        {
            if (!UpdateAvailable && CheckForUpdatesCommand.CanExecute(null))
                CheckForUpdatesCommand.Execute(null);
        };
        _updateTimer.Start();
        CheckForUpdatesCommand.Execute(null);
    }

    [RelayCommand]
    private async Task CheckForUpdatesAsync()
    {
        if (!CanUseUpdater || Environment.IsPrivilegedProcess) return;
        UpdateAvailable = false;
        _available = null;
        _manager = null;
        UpdateStatus = "Checking GitHub Releases…";
        try
        {
            var token = await GitHubAccess.ReadAsync();
            var manager = new UpdateManager(new CoreRefineSource(token, Beta));
            if (!manager.IsInstalled || manager.IsPortable) throw new InvalidOperationException();
            var update = await manager.CheckForUpdatesAsync();
            if (update is null)
            {
                UpdateStatus = $"Up to date. Checked at {DateTime.Now:t}.";
                return;
            }
            _manager = manager;
            _available = update;
            UpdateStatus = $"Version {update.TargetFullRelease.Version} is available. Save your work before restarting.";
            UpdateAvailable = true;
        }
        catch
        {
            UpdateStatus = "Couldn’t check GitHub. Check your connection and repository access. For a private copy, sign in with GitHub CLI or set COREREFINE_GITHUB_TOKEN.";
        }
    }

    [RelayCommand]
    private async Task InstallUpdateAsync()
    {
        if (IsBusy || IsMaintenanceRunning || Environment.IsPrivilegedProcess ||
            _manager is not { } manager || _available is not { } update) return;
        CanUseUpdater = false;
        UpdateAvailable = false;
        IsBusy = true;
        try
        {
            UpdateStatus = "Downloading the update…";
            await manager.DownloadUpdatesAsync(update);
            if (IsMaintenanceRunning) throw new InvalidOperationException();
            manager.ApplyUpdatesAndRestart(update.TargetFullRelease);
        }
        catch
        {
            UpdateStatus = "Couldn’t install the update. Check your connection and try again.";
            CanUseUpdater = true;
            UpdateAvailable = true;
        }
        finally { IsBusy = false; }
    }
}
