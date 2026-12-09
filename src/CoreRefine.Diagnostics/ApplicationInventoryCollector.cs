using System.Diagnostics;
using System.Globalization;
using System.Xml.Linq;
using CoreRefine.Core;
using CoreRefine.Core.Models;
using Microsoft.Win32;

namespace CoreRefine.Diagnostics;

public sealed class ApplicationInventoryCollector
{
    private static readonly HashSet<string> OptionalStoreApps = new(StringComparer.OrdinalIgnoreCase)
    {
        "Microsoft.BingNews", "Microsoft.BingWeather", "Microsoft.MicrosoftSolitaireCollection",
        "Microsoft.WindowsFeedbackHub"
    };

    private static readonly HashSet<string> ProtectedStoreApps = new(StringComparer.OrdinalIgnoreCase)
    {
        "Microsoft.WindowsStore", "Microsoft.StorePurchaseApp", "Microsoft.DesktopAppInstaller",
        "Microsoft.GamingServices", "Microsoft.Windows.ShellExperienceHost",
        "Microsoft.Windows.StartMenuExperienceHost", "Microsoft.Windows.Search", "Microsoft.SecHealthUI",
        "Microsoft.Windows.SecHealthUI", "Microsoft.Windows.NarratorQuickStart"
    };

    public IReadOnlyList<InstalledApplicationInfo> CollectInventory(out HashSet<string> runningProcessNames)
    {
        runningProcessNames = GetRunningProcessNames();
        var apps = new Dictionary<string, InstalledApplicationInfo>(StringComparer.OrdinalIgnoreCase);

        CollectWin32UninstallApps(RegistryHive.LocalMachine, RegistryView.Registry64, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall", apps, runningProcessNames);
        CollectWin32UninstallApps(RegistryHive.LocalMachine, RegistryView.Registry32, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall", apps, runningProcessNames);
        CollectWin32UninstallApps(RegistryHive.CurrentUser, RegistryView.Registry64, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall", apps, runningProcessNames);
        CollectStoreApps(apps, runningProcessNames);
        DetectWellKnownLaunchersAndDevTools(apps, runningProcessNames);

        return apps.Values
            .OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public static HashSet<string> GetRunningProcessNames()
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var proc in Process.GetProcesses())
        {
            try
            {
                names.Add(proc.ProcessName);
            }
            catch
            {
                // Ignore exited processes.
            }
            finally
            {
                proc.Dispose();
            }
        }
        return names;
    }

    private static void CollectWin32UninstallApps(
        RegistryHive hive,
        RegistryView view,
        string subKeyPath,
        Dictionary<string, InstalledApplicationInfo> apps,
        HashSet<string> runningProcesses)
    {
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(hive, view);
            using var uninstallKey = baseKey.OpenSubKey(subKeyPath, writable: false);
            if (uninstallKey is null)
                return;

            foreach (var subName in uninstallKey.GetSubKeyNames())
            {
                using var appKey = uninstallKey.OpenSubKey(subName, writable: false);
                if (appKey is null)
                    continue;

                var displayName = appKey.GetValue("DisplayName")?.ToString()?.Trim();
                if (string.IsNullOrWhiteSpace(displayName))
                    continue;

                if (appKey.GetValue("SystemComponent") is int sysComp && sysComp == 1)
                    continue;

                var publisher = appKey.GetValue("Publisher")?.ToString()?.Trim() ?? "Unknown";
                var version = appKey.GetValue("DisplayVersion")?.ToString()?.Trim() ?? "Unknown";
                var installLocation = appKey.GetValue("InstallLocation")?.ToString()?.Trim();
                var uninstallString = appKey.GetValue("UninstallString")?.ToString()?.Trim();
                var modifyPath = appKey.GetValue("ModifyPath")?.ToString()?.Trim();
                var icon = ParseDisplayIcon(appKey.GetValue("DisplayIcon")?.ToString());
                var installedDate = appKey.GetValue("InstallDate") as string;
                var date = DateOnly.TryParseExact(installedDate, "yyyyMMdd", CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out var parsed) ? parsed : (DateOnly?)null;
                var size = appKey.GetValue("EstimatedSize");

                var kind = ClassifyAppKind(displayName, publisher);
                var key = $"win32:{displayName}:{version}";
                if (apps.ContainsKey(key))
                    continue;

                apps[key] = new InstalledApplicationInfo
                {
                    Id = subName,
                    Name = displayName,
                    Publisher = publisher,
                    Version = version,
                    Kind = kind,
                    InstallScope = ClassifyWin32Scope(hive),
                    InstallLocation = string.IsNullOrWhiteSpace(installLocation) ? null : installLocation,
                    IconPath = icon?.Path,
                    IconIndex = icon?.Index ?? 0,
                    InstallerReportedDate = date,
                    InstallerEstimatedBytes = size is int kib and > 0 ? kib * 1024L : null,
                    UninstallString = string.IsNullOrWhiteSpace(uninstallString) ? null : uninstallString,
                    ModifyPath = string.IsNullOrWhiteSpace(modifyPath) ? null : modifyPath,
                    AssociatedCachePaths = ResolveKnownCachePaths(displayName),
                    IsRunning = IsAnyProcessMatching(displayName, runningProcesses)
                };
            }
        }
        catch
        {
            // Skip inaccessible registry branches.
        }
    }

    public sealed record AppxManifestMetadata(
        bool IsFramework,
        bool IsResource,
        IReadOnlyList<string> DeclaredDependencies,
        string? LogoRelativePath = null);

    private static void CollectStoreApps(
        Dictionary<string, InstalledApplicationInfo> apps,
        HashSet<string> runningProcesses)
    {
        try
        {
            var provisionedPackages = GetAppxAllUserStorePackageNames("Applications");
            var inboxPackages = GetAppxAllUserStorePackageNames("InboxApplications");
            using var hkcu = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry64);
            using var packagesKey = hkcu.OpenSubKey(
                @"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages",
                writable: false);

            if (packagesKey is null)
                return;

            var collectedStore = new List<(string DictKey, string ShortName, InstalledApplicationInfo App)>();

            foreach (var fullName in packagesKey.GetSubKeyNames())
            {
                using var pkg = packagesKey.OpenSubKey(fullName, writable: false);
                if (pkg is null)
                    continue;

                var displayName = pkg.GetValue("DisplayName")?.ToString();
                var packageRoot = pkg.GetValue("PackageRootFolder")?.ToString();
                var shortName = fullName.Split('_')[0];
                var publisherId = fullName[(fullName.LastIndexOf('_') + 1)..];
                var cleanName = ResolveStoreDisplayName(displayName, shortName);

                var id = $"appx:{shortName}";
                if (apps.ContainsKey(id))
                    continue;

                var manifest = TryReadAppxManifest(packageRoot);
                bool isInbox = inboxPackages.Contains(shortName);
                bool isSystemAppPath = IsSystemAppLocation(packageRoot);
                bool isNonRemovable = isSystemAppPath || ProtectedStoreApps.Contains(shortName);
                bool isFramework = manifest?.IsFramework == true;
                bool isResource = manifest?.IsResource == true;
                var declaredDeps = manifest?.DeclaredDependencies ?? [];

                var reviewCategory = ClassifyStorePackage(shortName, isFramework, isResource, isNonRemovable, hasDependents: false);

                var app = new InstalledApplicationInfo
                {
                    Id = fullName,
                    Name = cleanName,
                    Publisher = "Microsoft Store / AppX",
                    Version = ExtractAppXVersion(fullName),
                    Kind = AppKind.MicrosoftStore,
                    InstallScope = ClassifyStoreScope(shortName, provisionedPackages),
                    PackageFamilyName = fullName.Count(c => c == '_') == 4 && publisherId.Length == 13
                        ? $"{shortName}_{publisherId}" : null,
                    ReviewCategory = reviewCategory,
                    IsFrameworkPackage = isFramework,
                    IsResourcePackage = isResource,
                    IsNonRemovable = isNonRemovable,
                    IsInboxApp = isInbox,
                    HasManifestMetadata = manifest is not null,
                    DeclaredDependencies = declaredDeps,
                    InstallLocation = packageRoot,
                    IconPath = ResolveAppxLogoPath(packageRoot, manifest?.LogoRelativePath),
                    AssociatedCachePaths = ResolveKnownCachePaths(shortName),
                    IsRunning = IsAnyProcessMatching(shortName, runningProcesses)
                };

                apps[id] = app;
                collectedStore.Add((id, shortName, app));
            }

            // Build authoritative reverse-dependency map from parsed AppxManifest.xml declarations
            var reverseDeps = BuildReverseDependencyMap(
                collectedStore.Select(item => (item.ShortName, item.App.Name, item.App.DeclaredDependencies)));

            foreach (var item in collectedStore)
            {
                if (!reverseDeps.TryGetValue(item.ShortName, out var dependents) || dependents.Count == 0)
                    continue;

                var updatedCategory = ClassifyStorePackage(
                    item.ShortName,
                    item.App.IsFrameworkPackage,
                    item.App.IsResourcePackage,
                    item.App.IsNonRemovable,
                    hasDependents: true);

                apps[item.DictKey] = item.App with
                {
                    DependentPackages = dependents,
                    ReviewCategory = updatedCategory
                };
            }
        }
        catch
        {
            // Ignore restricted AppModel registry branches.
        }
    }

    public static AppxManifestMetadata? TryReadAppxManifest(string? packageRootFolder)
    {
        if (string.IsNullOrWhiteSpace(packageRootFolder))
            return null;

        try
        {
            var manifestPath = Path.Combine(packageRootFolder, "AppxManifest.xml");
            if (!File.Exists(manifestPath))
                return null;

            return ParseAppxManifest(File.ReadAllText(manifestPath));
        }
        catch
        {
            return null;
        }
    }

    public static AppxManifestMetadata ParseAppxManifest(string xmlContent)
    {
        var doc = XDocument.Parse(xmlContent);
        var root = doc.Root;
        if (root is null)
            return new AppxManifestMetadata(false, false, []);

        var properties = root.Elements().FirstOrDefault(e => e.Name.LocalName == "Properties");
        bool isFramework = string.Equals(
            properties?.Elements().FirstOrDefault(e => e.Name.LocalName == "Framework")?.Value?.Trim(),
            "true",
            StringComparison.OrdinalIgnoreCase);
        bool isResource = string.Equals(
            properties?.Elements().FirstOrDefault(e => e.Name.LocalName == "ResourcePackage")?.Value?.Trim(),
            "true",
            StringComparison.OrdinalIgnoreCase);

        var deps = root.Descendants()
            .Where(e => e.Name.LocalName == "PackageDependency")
            .Select(e => e.Attribute("Name")?.Value?.Trim())
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Select(name => name!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        // Prefer the app-list tile logo (Square44x44Logo), then the package logo.
        var logo = root.Descendants()
            .Where(e => e.Name.LocalName == "VisualElements")
            .Select(e => e.Attribute("Square44x44Logo")?.Value)
            .FirstOrDefault(v => !string.IsNullOrWhiteSpace(v))
            ?? properties?.Elements().FirstOrDefault(e => e.Name.LocalName == "Logo")?.Value;

        return new AppxManifestMetadata(isFramework, isResource, deps, string.IsNullOrWhiteSpace(logo) ? null : logo.Trim());
    }

    /// <summary>
    /// Parses an uninstall-key DisplayIcon value such as <c>"C:\App\app.exe",0</c> or <c>%SystemRoot%\x.dll,-101</c>.
    /// Returns null when the value is empty. The path is not checked for existence.
    /// </summary>
    public static (string Path, int Index)? ParseDisplayIcon(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;

        var text = value.Trim();
        string path;
        var index = 0;
        if (text.StartsWith('"'))
        {
            var close = text.IndexOf('"', 1);
            path = close > 0 ? text[1..close] : text.Trim('"');
            var rest = close > 0 ? text[(close + 1)..].Trim() : string.Empty;
            if (rest.StartsWith(',') && int.TryParse(rest[1..].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var i))
                index = i;
        }
        else
        {
            path = text;
            var comma = text.LastIndexOf(',');
            if (comma > 0 && int.TryParse(text[(comma + 1)..].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var i))
            {
                path = text[..comma].Trim();
                index = i;
            }
        }

        path = Environment.ExpandEnvironmentVariables(path.Trim().Trim('"'));
        return string.IsNullOrWhiteSpace(path) ? null : (path, index);
    }

    /// <summary>
    /// Finds the image file for a Store logo reference. Manifests name a logical file (Assets\Logo.png) that is
    /// stored on disk with qualifiers (Logo.targetsize-48_altform-unplated.png, Logo.scale-200.png).
    /// </summary>
    public static string? ResolveAppxLogoPath(string? packageRoot, string? logoRelativePath)
    {
        if (string.IsNullOrWhiteSpace(packageRoot) || string.IsNullOrWhiteSpace(logoRelativePath))
            return null;

        try
        {
            var logical = Path.Combine(packageRoot, logoRelativePath.Replace('/', Path.DirectorySeparatorChar));
            var dir = Path.GetDirectoryName(logical);
            if (dir is null || !Directory.Exists(dir))
                return null;

            var stem = Path.GetFileNameWithoutExtension(logical);
            var ext = Path.GetExtension(logical);
            var best = Directory.EnumerateFiles(dir, stem + ".*" + ext)
                .Where(f => Path.GetFileName(f).Length > stem.Length + 1 + ext.Length)
                .Select(f => (File: f, Score: ScoreLogoVariant(Path.GetFileName(f)[(stem.Length + 1)..^ext.Length])))
                .Where(c => c.Score > int.MinValue)
                .OrderByDescending(c => c.Score)
                .Select(c => c.File)
                .FirstOrDefault();
            return best ?? (File.Exists(logical) ? logical : null);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Ranks a logo file's resource qualifiers; int.MinValue rejects the file.</summary>
    public static int ScoreLogoVariant(string qualifiers)
    {
        var q = qualifiers.ToLowerInvariant();
        if (q.Contains("contrast-"))
            return int.MinValue; // high-contrast variants look wrong in normal themes
        var score = 0;
        var target = ReadQualifierNumber(q, "targetsize-");
        var scale = ReadQualifierNumber(q, "scale-");
        if (target is int t)
            score += 1000 - Math.Abs(t - 48) * 4 - (t < 32 ? 200 : 0);
        else if (scale is int sc)
            score += 500 - Math.Abs(sc - 200);
        if (q.Contains("altform-unplated"))
            score += 50; // transparent background reads better on our surfaces
        if (q.Contains("altform-lightunplated"))
            score -= 20;
        return score;
    }

    private static int? ReadQualifierNumber(string qualifiers, string name)
    {
        var at = qualifiers.IndexOf(name, StringComparison.Ordinal);
        if (at < 0)
            return null;
        var digits = new string(qualifiers[(at + name.Length)..].TakeWhile(char.IsDigit).ToArray());
        return int.TryParse(digits, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : null;
    }

    public static Dictionary<string, IReadOnlyList<string>> BuildReverseDependencyMap(
        IEnumerable<(string ShortName, string DisplayName, IReadOnlyList<string> DeclaredDependencies)> packages)
    {
        var map = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var pkg in packages)
        {
            foreach (var dep in pkg.DeclaredDependencies)
            {
                if (string.IsNullOrWhiteSpace(dep))
                    continue;
                if (!map.TryGetValue(dep, out var dependents))
                {
                    dependents = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    map[dep] = dependents;
                }
                dependents.Add(string.IsNullOrWhiteSpace(pkg.DisplayName) ? pkg.ShortName : pkg.DisplayName);
            }
        }

        return map.ToDictionary(
            kvp => kvp.Key,
            kvp => (IReadOnlyList<string>)kvp.Value.OrderBy(v => v, StringComparer.OrdinalIgnoreCase).ToList(),
            StringComparer.OrdinalIgnoreCase);
    }

    public static bool IsSystemAppLocation(string? packageRootFolder)
    {
        if (string.IsNullOrWhiteSpace(packageRootFolder))
            return false;

        var windowsDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        if (string.IsNullOrWhiteSpace(windowsDir))
            windowsDir = @"C:\Windows";

        return packageRootFolder.StartsWith(Path.Combine(windowsDir, "SystemApps"), StringComparison.OrdinalIgnoreCase) ||
               packageRootFolder.StartsWith(Path.Combine(windowsDir, "ImmersiveControlPanel"), StringComparison.OrdinalIgnoreCase) ||
               packageRootFolder.StartsWith(Path.Combine(windowsDir, "PrintDialog"), StringComparison.OrdinalIgnoreCase);
    }

    public static AppInstallScope ClassifyWin32Scope(RegistryHive hive) => hive switch
    {
        RegistryHive.LocalMachine => AppInstallScope.AllUsers,
        RegistryHive.CurrentUser => AppInstallScope.CurrentUser,
        _ => AppInstallScope.Unknown
    };

    public static AppInstallScope ClassifyStoreScope(string packageShortName, IReadOnlySet<string> provisionedPackageNames) =>
        provisionedPackageNames.Contains(packageShortName)
            ? AppInstallScope.ProvisionedAllUsers
            : AppInstallScope.CurrentUser;

    private static HashSet<string> GetAppxAllUserStorePackageNames(string subKey)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var storeKey = hklm.OpenSubKey(
                $@"SOFTWARE\Microsoft\Windows\CurrentVersion\Appx\AppxAllUserStore\{subKey}",
                writable: false);
            if (storeKey is null)
                return names;

            foreach (var fullName in storeKey.GetSubKeyNames())
            {
                var shortName = fullName.Split('_')[0];
                if (!string.IsNullOrWhiteSpace(shortName))
                    names.Add(shortName);
            }
        }
        catch
        {
            // Ignore restricted AppxAllUserStore registry branch.
        }
        return names;
    }

    public static AppReviewCategory ClassifyStorePackage(
        string packageName,
        bool isFramework = false,
        bool isResource = false,
        bool isNonRemovable = false,
        bool hasDependents = false)
    {
        if (isFramework || isResource || isNonRemovable || hasDependents ||
            ProtectedStoreApps.Contains(packageName) ||
            packageName.StartsWith("Microsoft.VCLibs.", StringComparison.OrdinalIgnoreCase) ||
            packageName.StartsWith("Microsoft.NET.Native.", StringComparison.OrdinalIgnoreCase) ||
            packageName.StartsWith("Microsoft.UI.Xaml.", StringComparison.OrdinalIgnoreCase) ||
            packageName.StartsWith("Microsoft.WindowsAppRuntime.", StringComparison.OrdinalIgnoreCase))
            return AppReviewCategory.ProtectedComponent;

        return OptionalStoreApps.Contains(packageName)
            ? AppReviewCategory.OptionalApp : AppReviewCategory.DependenciesUnknown;
    }

    private static void DetectWellKnownLaunchersAndDevTools(
        Dictionary<string, InstalledApplicationInfo> apps,
        HashSet<string> runningProcesses)
    {
        var probes = new (string Id, string Name, string Publisher, AppKind Kind, AppInstallScope Scope, string ProbePath, string[] Caches)[]
        {
            ("tool:steam", "Steam", "Valve Corporation", AppKind.GamingLauncher, AppInstallScope.AllUsers, @"C:\Program Files (x86)\Steam", [@"C:\Program Files (x86)\Steam\appcache", @"C:\Program Files (x86)\Steam\htmlcache"]),
            ("tool:epic", "Epic Games Launcher", "Epic Games", AppKind.GamingLauncher, AppInstallScope.CurrentUser, @"%LOCALAPPDATA%\EpicGamesLauncher", [@"%LOCALAPPDATA%\EpicGamesLauncher\Saved\webcache"]),
            ("tool:ubisoft", "Ubisoft Connect", "Ubisoft", AppKind.GamingLauncher, AppInstallScope.CurrentUser, @"%LOCALAPPDATA%\Ubisoft Game Launcher", [@"%LOCALAPPDATA%\Ubisoft Game Launcher\cache"]),
            ("tool:battlenet", "Battle.net", "Blizzard Entertainment", AppKind.GamingLauncher, AppInstallScope.AllUsers, @"%ProgramData%\Blizzard Entertainment\Battle.net", [@"%ProgramData%\Blizzard Entertainment\Battle.net\Cache"]),
            ("tool:npm", "npm Cache", "OpenJS Foundation", AppKind.DeveloperTool, AppInstallScope.CurrentUser, @"%LOCALAPPDATA%\npm-cache", [@"%LOCALAPPDATA%\npm-cache"]),
            ("tool:pip", "pip Cache", "Python Packaging Authority", AppKind.DeveloperTool, AppInstallScope.CurrentUser, @"%LOCALAPPDATA%\pip\Cache", [@"%LOCALAPPDATA%\pip\Cache"]),
            ("tool:nuget", "NuGet HTTP Cache", ".NET Foundation", AppKind.DeveloperTool, AppInstallScope.CurrentUser, @"%LOCALAPPDATA%\NuGet\v3-cache", [@"%LOCALAPPDATA%\NuGet\v3-cache"])
        };

        foreach (var p in probes)
        {
            var expanded = Environment.ExpandEnvironmentVariables(p.ProbePath);
            if (!Directory.Exists(expanded))
                continue;

            if (apps.Values.Any(a => a.Name.Contains(p.Name, StringComparison.OrdinalIgnoreCase)))
                continue;

            apps[p.Id] = new InstalledApplicationInfo
            {
                Id = p.Id,
                Name = p.Name,
                Publisher = p.Publisher,
                Version = "Detected",
                Kind = p.Kind,
                InstallScope = p.Scope,
                InstallLocation = expanded,
                AssociatedCachePaths = p.Caches.Select(Environment.ExpandEnvironmentVariables).Where(Directory.Exists).ToList(),
                IsRunning = IsAnyProcessMatching(p.Name, runningProcesses)
            };
        }
    }

    private static AppKind ClassifyAppKind(string name, string publisher)
    {
        if (name.Contains("Steam", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("Epic Games", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("Ubisoft", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("Battle.net", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("EA app", StringComparison.OrdinalIgnoreCase))
            return AppKind.GamingLauncher;

        if (name.Contains("Visual Studio", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("JetBrains", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("Python", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("Node.js", StringComparison.OrdinalIgnoreCase) ||
            publisher.Contains("JetBrains", StringComparison.OrdinalIgnoreCase))
            return AppKind.DeveloperTool;

        return AppKind.Win32;
    }

    private static IReadOnlyList<string> ResolveKnownCachePaths(string appName)
    {
        var list = new List<string>();
        void AddIfExists(string raw)
        {
            var p = Environment.ExpandEnvironmentVariables(raw);
            if (Directory.Exists(p))
                list.Add(p);
        }

        if (appName.Contains("Chrome", StringComparison.OrdinalIgnoreCase))
            AddIfExists(@"%LOCALAPPDATA%\Google\Chrome\User Data\Default\Cache");
        else if (appName.Contains("Edge", StringComparison.OrdinalIgnoreCase))
            AddIfExists(@"%LOCALAPPDATA%\Microsoft\Edge\User Data\Default\Cache");
        else if (appName.Contains("Brave", StringComparison.OrdinalIgnoreCase))
            AddIfExists(@"%LOCALAPPDATA%\BraveSoftware\Brave-Browser\User Data\Default\Cache");
        else if (appName.Contains("Discord", StringComparison.OrdinalIgnoreCase))
            AddIfExists(@"%APPDATA%\discord\Cache");
        else if (appName.Contains("Visual Studio Code", StringComparison.OrdinalIgnoreCase))
            AddIfExists(@"%APPDATA%\Code\Cache");
        else if (appName.Contains("Spotify", StringComparison.OrdinalIgnoreCase))
            AddIfExists(@"%LOCALAPPDATA%\Spotify\Storage");

        return list;
    }

    private static bool IsAnyProcessMatching(string appName, HashSet<string> runningProcesses)
    {
        var token = appName.Split(' ', '.', '-')[0];
        return token.Length >= 3 && runningProcesses.Any(p => p.Contains(token, StringComparison.OrdinalIgnoreCase));
    }

    [System.Runtime.InteropServices.DllImport("shlwapi.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern int SHLoadIndirectString(string pszSource, System.Text.StringBuilder pszOutBuf, int cchOutBuf, IntPtr ppvReserved);

    private static string ResolveStoreDisplayName(string? displayName, string shortName)
    {
        if (!string.IsNullOrWhiteSpace(displayName) && displayName.StartsWith("@{", StringComparison.Ordinal))
        {
            var sb = new System.Text.StringBuilder(512);
            if (SHLoadIndirectString(displayName, sb, sb.Capacity, IntPtr.Zero) == 0 && sb.Length > 0)
            {
                var resolved = sb.ToString().Trim();
                if (!string.IsNullOrWhiteSpace(resolved) && !resolved.StartsWith("@{", StringComparison.Ordinal))
                    return resolved;
            }

            // Fallback: extract friendly component name from ms-resource://ComponentName/...
            int msIdx = displayName.IndexOf("ms-resource://", StringComparison.OrdinalIgnoreCase);
            if (msIdx >= 0)
            {
                var tail = displayName[(msIdx + "ms-resource://".Length)..];
                var seg = tail.Split(['/', '?'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
                if (!string.IsNullOrWhiteSpace(seg))
                    return FormatPackageSlug(seg);
            }
        }

        if (!string.IsNullOrWhiteSpace(displayName) &&
            !displayName.StartsWith("ms-resource:", StringComparison.OrdinalIgnoreCase) &&
            !displayName.StartsWith("@{", StringComparison.Ordinal))
        {
            return displayName.Trim();
        }

        return FormatPackageSlug(shortName);
    }

    private static string FormatPackageSlug(string raw)
    {
        if (Guid.TryParse(raw, out _))
            return "Windows Component";

        return raw.Replace("Microsoft.", "Microsoft ", StringComparison.OrdinalIgnoreCase)
                  .Replace("Windows.", "Windows ", StringComparison.OrdinalIgnoreCase)
                  .Replace('.', ' ')
                  .Trim();
    }

    private static string ExtractAppXVersion(string fullName)
    {
        var parts = fullName.Split('_');
        return parts.Length >= 2 ? parts[1] : "AppX";
    }
}
