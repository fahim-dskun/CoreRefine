namespace CoreRefine.Core.Safety;

public static class ProtectedPaths
{
    private static readonly string[] ProtectedSystemSubdirectories =
    [
        @"Windows\System32",
        @"Windows\SysWOW64",
        @"Windows\WinSxS",
        @"Windows\Boot",
        @"Windows\Prefetch",
        @"Windows\servicing",
        @"Windows\Fonts",
        @"Program Files",
        @"Program Files (x86)",
        @"ProgramData\Microsoft\Windows Defender"
    ];

    private static readonly string[] ProtectedUserSubdirectories =
    [
        "Documents",
        "Desktop",
        "Pictures",
        "Videos",
        "Music",
        "Downloads",
        "OneDrive"
    ];

    private static readonly string[] ProtectedRegistryPrefixes =
    [
        @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows Defender",
        @"HKEY_LOCAL_MACHINE\SOFTWARE\Policies\Microsoft\Windows Defender",
        @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\WinDefend",
        @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\mpssvc",
        @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\WaaSMedicSvc",
        @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System"
    ];

    private static readonly HashSet<string> ProtectedCredentialAndSaveFileNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "Login Data",
        "Login Data For Account",
        "Cookies",
        "Network\\Cookies",
        "Bookmarks",
        "Bookmarks.bak",
        "History",
        "Preferences",
        "Secure Preferences",
        "Local State",
        "places.sqlite",
        "logins.json",
        "key4.db",
        "cert9.db",
        "cookies.sqlite",
        "prefs.js",
        "config.vdf",
        "loginusers.vdf"
    };

    private static readonly string[] ProtectedPathFragments =
    [
        @"\userdata\",
        @"\steamapps\",
        @"\Saved Games\",
        @"\.ssh\",
        @"\.gnupg\",
        @"\.git\",
        @"\User\globalStorage\",
        @"\User\workspaceStorage\"
    ];

    public static bool IsProtectedFilesystemPath(string fullPath, string? windowsRoot = null, string? userProfile = null)
    {
        if (string.IsNullOrWhiteSpace(fullPath))
            return true;

        var normalized = NormalizePath(fullPath);

        // Compare with the root as returned. Normalizing it again would turn a bare "C:" into
        // the current directory on drive C, so the drive root would pass as an ordinary folder.
        var root = Path.GetPathRoot(normalized);
        if (!string.IsNullOrEmpty(root) &&
            string.Equals(normalized, root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar), StringComparison.OrdinalIgnoreCase))
            return true;

        var winDir = NormalizePath(windowsRoot ?? Environment.GetFolderPath(Environment.SpecialFolder.Windows));
        if (!string.IsNullOrEmpty(winDir))
        {
            if (string.Equals(normalized, winDir, StringComparison.OrdinalIgnoreCase))
                return true;

            var systemDrive = Path.GetPathRoot(winDir) ?? @"C:\";
            foreach (var sub in ProtectedSystemSubdirectories)
            {
                var candidate = NormalizePath(Path.Combine(systemDrive, sub));
                if (IsSameOrSubPath(normalized, candidate))
                    return true;
            }
        }

        var profileDir = NormalizePath(userProfile ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
        if (!string.IsNullOrEmpty(profileDir))
        {
            if (string.Equals(normalized, profileDir, StringComparison.OrdinalIgnoreCase))
                return true;

            foreach (var sub in ProtectedUserSubdirectories)
            {
                var candidate = NormalizePath(Path.Combine(profileDir, sub));
                if (IsSameOrSubPath(normalized, candidate))
                    return true;
            }
        }

        return false;
    }

    public static bool IsProtectedCredentialOrSaveArtifact(string fullPath)
    {
        if (string.IsNullOrWhiteSpace(fullPath))
            return true;

        var fileName = Path.GetFileName(fullPath);
        if (ProtectedCredentialAndSaveFileNames.Contains(fileName))
            return true;

        return ProtectedPathFragments.Any(fragment =>
            fullPath.Contains(fragment, StringComparison.OrdinalIgnoreCase));
    }

    public static bool IsProtectedRegistryKey(string hive, string subKey)
    {
        var combined = $"{hive.Trim()}\\{subKey.Trim().TrimStart('\\')}";
        return ProtectedRegistryPrefixes.Any(prefix =>
            combined.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
    }

    public static bool ContainsParentTraversal(string rawPath)
    {
        return rawPath.Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries)
            .Any(segment => segment == "..");
    }

    public static bool IsExcluded(string fullPath, IReadOnlyList<string>? exclusions)
    {
        if (exclusions is null || exclusions.Count == 0)
            return false;

        var normalized = NormalizePath(fullPath);
        foreach (var raw in exclusions)
        {
            if (string.IsNullOrWhiteSpace(raw))
                continue;

            var excluded = NormalizePath(Environment.ExpandEnvironmentVariables(raw));
            if (IsSameOrSubPath(normalized, excluded))
                return true;
        }

        return false;
    }

    private static string NormalizePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return string.Empty;

        try
        {
            return Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }
        catch
        {
            return path.Trim().TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }
    }

    private static bool IsSameOrSubPath(string candidate, string protectedBase)
    {
        if (string.IsNullOrEmpty(protectedBase))
            return false;

        return string.Equals(candidate, protectedBase, StringComparison.OrdinalIgnoreCase) ||
               candidate.StartsWith(protectedBase + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }
}
