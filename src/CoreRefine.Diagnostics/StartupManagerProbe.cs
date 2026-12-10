using CoreRefine.Core.Models;
using Microsoft.Win32;

namespace CoreRefine.Diagnostics;

public sealed class StartupManagerProbe
{
    public IReadOnlyList<StartupEntryInfo> CollectStartupEntries()
    {
        var entries = new List<StartupEntryInfo>();

        var approvedHkcu = ReadStartupApprovedMap(RegistryHive.CurrentUser, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run");
        var approvedHklm = ReadStartupApprovedMap(RegistryHive.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run");
        var approvedHklm32 = ReadStartupApprovedMap(RegistryHive.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run32");
        var approvedUserFolder = ReadStartupApprovedMap(RegistryHive.CurrentUser, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\StartupFolder");
        var approvedCommonFolder = ReadStartupApprovedMap(RegistryHive.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\StartupFolder");

        ReadRunKey(RegistryHive.CurrentUser, RegistryView.Registry64, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", "HKCU Run", "Current User", approvedHkcu, entries);
        ReadRunKey(RegistryHive.CurrentUser, RegistryView.Registry64, @"SOFTWARE\Microsoft\Windows\CurrentVersion\RunOnce", "HKCU RunOnce", "Current User", approvedHkcu, entries);
        ReadRunKey(RegistryHive.LocalMachine, RegistryView.Registry64, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", "HKLM Run (64-bit)", "All Users", approvedHklm, entries);
        ReadRunKey(RegistryHive.LocalMachine, RegistryView.Registry32, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", "HKLM Run (32-bit)", "All Users", approvedHklm32, entries);

        ReadStartupFolder(Environment.GetFolderPath(Environment.SpecialFolder.Startup), "User Startup Folder", "Current User", approvedUserFolder, entries);
        ReadStartupFolder(Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup), "Common Startup Folder", "All Users", approvedCommonFolder, entries);

        return entries
            .OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static Dictionary<string, bool> ReadStartupApprovedMap(RegistryHive hive, string path)
    {
        var map = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
            using var key = baseKey.OpenSubKey(path, writable: false);
            if (key is null)
                return map;

            foreach (var valueName in key.GetValueNames())
            {
                if (key.GetValue(valueName) is byte[] bytes && bytes.Length >= 1)
                {
                    // Even low nibble (0x02, 0x06) indicates enabled; odd (0x03, 0x07) indicates disabled by user/Task Manager.
                    bool enabled = (bytes[0] & 0x01) == 0;
                    map[valueName] = enabled;
                }
            }
        }
        catch
        {
            // Ignore restricted branches.
        }
        return map;
    }

    private static void ReadRunKey(
        RegistryHive hive,
        RegistryView view,
        string subKeyPath,
        string sourceLabel,
        string scope,
        Dictionary<string, bool> approvedMap,
        List<StartupEntryInfo> entries)
    {
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(hive, view);
            using var runKey = baseKey.OpenSubKey(subKeyPath, writable: false);
            if (runKey is null)
                return;

            foreach (var name in runKey.GetValueNames())
            {
                var command = runKey.GetValue(name)?.ToString()?.Trim();
                if (string.IsNullOrWhiteSpace(command))
                    continue;

                var exePath = ExtractExecutablePath(command);
                bool enabled = !approvedMap.TryGetValue(name, out var state) || state;

                entries.Add(new StartupEntryInfo
                {
                    Id = $"{hive}:{view}:{subKeyPath}:{name}",
                    Name = string.IsNullOrWhiteSpace(name) ? "(Default)" : name,
                    Publisher = GuessPublisherFromPath(exePath),
                    Command = command,
                    ExecutablePath = exePath,
                    SourceLocation = sourceLabel,
                    Scope = scope,
                    IsEnabled = enabled,
                    ImpactNote = EstimateImpactNote(exePath, command)
                });
            }
        }
        catch
        {
            // Skip inaccessible keys.
        }
    }

    private static void ReadStartupFolder(
        string folderPath,
        string sourceLabel,
        string scope,
        Dictionary<string, bool> approvedMap,
        List<StartupEntryInfo> entries)
    {
        if (string.IsNullOrWhiteSpace(folderPath) || !Directory.Exists(folderPath))
            return;

        try
        {
            foreach (var file in Directory.EnumerateFiles(folderPath))
            {
                var name = Path.GetFileNameWithoutExtension(file);
                if (name.Equals("desktop", StringComparison.OrdinalIgnoreCase))
                    continue;

                entries.Add(new StartupEntryInfo
                {
                    Id = $"folder:{file}",
                    Name = name,
                    Publisher = "Startup Shortcut",
                    Command = file,
                    ExecutablePath = file,
                    SourceLocation = sourceLabel,
                    Scope = scope,
                    IsEnabled = !approvedMap.TryGetValue(Path.GetFileName(file), out var folderState) || folderState,
                    ImpactNote = "Shortcut launches on user logon."
                });
            }
        }
        catch
        {
            // Ignore restricted folder.
        }
    }

    private static string? ExtractExecutablePath(string command)
    {
        if (string.IsNullOrWhiteSpace(command))
            return null;

        if (command.StartsWith('"'))
        {
            int endQuote = command.IndexOf('"', 1);
            if (endQuote > 1)
                return Environment.ExpandEnvironmentVariables(command[1..endQuote]);
        }

        var firstSpace = command.IndexOf(' ');
        var candidate = firstSpace > 0 ? command[..firstSpace] : command;
        return Environment.ExpandEnvironmentVariables(candidate);
    }

    private static string GuessPublisherFromPath(string? exePath)
    {
        if (string.IsNullOrWhiteSpace(exePath))
            return "Unknown";

        if (exePath.Contains("Microsoft", StringComparison.OrdinalIgnoreCase) ||
            exePath.Contains(@"\Windows\", StringComparison.OrdinalIgnoreCase))
            return "Microsoft Corporation";

        var parts = exePath.Split('\\', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length >= 3 ? parts[^2] : "Third-Party";
    }

    private static string EstimateImpactNote(string? exePath, string command)
    {
        if (command.Contains("--minimized", StringComparison.OrdinalIgnoreCase) ||
            command.Contains("--background", StringComparison.OrdinalIgnoreCase))
            return "Background helper / tray client.";

        if (!string.IsNullOrWhiteSpace(exePath) &&
            (exePath.Contains("Discord", StringComparison.OrdinalIgnoreCase) ||
             exePath.Contains("Steam", StringComparison.OrdinalIgnoreCase) ||
             exePath.Contains("Epic", StringComparison.OrdinalIgnoreCase) ||
             exePath.Contains("Teams", StringComparison.OrdinalIgnoreCase) ||
             exePath.Contains("Adobe", StringComparison.OrdinalIgnoreCase)))
            return "Heavy Electron / launcher client (elevated logon memory/CPU impact).";

        return "Standard logon entry.";
    }
}
