using System.Management;
using CoreRefine.Core.Models;

namespace CoreRefine.Diagnostics;

public static class SystemExtensionsProbe
{
    private static readonly HashSet<string> KnownSystemAppDataFolders = new(StringComparer.OrdinalIgnoreCase)
    {
        "Microsoft", "Packages", "Temp", "D3DSCache", "CrashDumps", "ConnectedDevicesPlatform",
        "Publishers", "ElevatedDiagnostics", "PeerDistRepub", "PlaceholderTileLogoFolder",
        "VirtualStore", "CoreRefine", "Programs", "Windows", "Comms", "NuGet", "pip", "npm-cache",
        "Google", "Mozilla", "BraveSoftware", "Opera Software", "NVIDIA", "AMD", "Intel",
        "Steam", "EpicGamesLauncher", "Ubisoft Game Launcher", "Riot Games", "Electronic Arts",
        "Discord", "Slack", "Spotify", "Adobe", "Blackmagic Design", "Blender Foundation",
        "JetBrains", "Docker", "Code", "Zoom", "obs-studio"
    };

    public static IReadOnlyList<OptionalFeatureInfo> InspectOptionalFeatures(CancellationToken cancellationToken = default)
    {
        var features = new List<OptionalFeatureInfo>();
        try
        {
            using var searcher = new ManagementObjectSearcher(
                "SELECT Name, Caption, InstallState FROM Win32_OptionalFeature");
            foreach (var obj in searcher.Get())
            {
                cancellationToken.ThrowIfCancellationRequested();
                var name = obj["Name"]?.ToString();
                if (string.IsNullOrWhiteSpace(name))
                    continue;

                var caption = obj["Caption"]?.ToString() ?? name;
                int stateCode = obj["InstallState"] is not null ? Convert.ToInt32(obj["InstallState"]) : 4;
                string state = stateCode switch
                {
                    1 => "Enabled",
                    2 => "Disabled",
                    3 => "Absent",
                    _ => "Unknown"
                };

                features.Add(new OptionalFeatureInfo
                {
                    Name = name,
                    Caption = caption,
                    State = state
                });
            }
        }
        catch
        {
            // WMI may be restricted or unavailable in minimal environments.
        }

        return features.OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public static IReadOnlyList<ApplicationLeftoverCandidate> DetectPotentialLeftovers(
        IReadOnlyList<InstalledApplicationInfo> installedApps,
        CancellationToken cancellationToken = default)
    {
        var appTokens = installedApps
            .SelectMany(a => new[] { a.Name, a.Publisher })
            .Where(s => !string.IsNullOrWhiteSpace(s) && s != "Unknown")
            .SelectMany(s => s.Split([' ', '-', '_', '.', '(', ')'], StringSplitOptions.RemoveEmptyEntries))
            .Where(t => t.Length >= 4)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var roots = new (string Path, string Category)[]
        {
            (Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LocalAppData"),
            (Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "RoamingAppData")
        };

        var candidates = new List<ApplicationLeftoverCandidate>();
        foreach (var (root, category) in roots)
        {
            if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
                continue;

            IEnumerable<string> dirs;
            try
            {
                dirs = Directory.EnumerateDirectories(root);
            }
            catch
            {
                continue;
            }

            foreach (var dir in dirs)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (SafeFileScanner.IsReparsePoint(dir))
                    continue;

                var name = Path.GetFileName(dir);
                if (string.IsNullOrWhiteSpace(name) || KnownSystemAppDataFolders.Contains(name))
                    continue;

                // If folder matches any installed app or publisher token, do not classify as leftover.
                if (appTokens.Any(tok => name.Contains(tok, StringComparison.OrdinalIgnoreCase)))
                    continue;

                long totalBytes = 0;
                int fileCount = 0;
                DateTime latestWrite = Directory.GetLastWriteTimeUtc(dir);

                try
                {
                    foreach (var file in Directory.EnumerateFiles(dir, "*", new System.IO.EnumerationOptions
                    {
                        IgnoreInaccessible = true,
                        RecurseSubdirectories = true,
                        AttributesToSkip = FileAttributes.ReparsePoint
                    }))
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        var fi = new FileInfo(file);
                        if (NativeFileMetadata.IsCloudPlaceholder(fi.Attributes))
                            continue;

                        fileCount++;
                        totalBytes += fi.Length;
                        if (fi.LastWriteTimeUtc > latestWrite)
                            latestWrite = fi.LastWriteTimeUtc;

                        if (fileCount >= 5000)
                            break; // Bound enumeration cost per candidate folder.
                    }
                }
                catch
                {
                    continue;
                }

                if (fileCount == 0 || totalBytes < 64 * 1024)
                    continue;

                candidates.Add(new ApplicationLeftoverCandidate
                {
                    FolderPath = dir,
                    FolderName = name,
                    RootCategory = category,
                    EstimatedBytes = totalBytes,
                    FileCount = fileCount,
                    LastModifiedUtc = new DateTimeOffset(latestWrite, TimeSpan.Zero),
                    ReviewNote = "Unmatched AppData folder — review manually. May contain portable apps, saves, or user configs; never auto-deleted."
                });
            }
        }

        return candidates.OrderByDescending(c => c.EstimatedBytes).Take(50).ToList();
    }
}
