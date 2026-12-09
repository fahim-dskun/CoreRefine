using System.Globalization;
using CoreRefine.Core.Models;
using Microsoft.Win32;

namespace CoreRefine.Diagnostics;

public static class WindowsRegistryProbe
{
    public static RegistryProbeResult ProbeValue(
        string ruleId,
        string hiveName,
        string subKeyPath,
        string valueName,
        bool isManagedDevice = false)
    {
        var hive = ParseHive(hiveName);
        if (hive is null)
        {
            return new RegistryProbeResult
            {
                RuleId = ruleId,
                Hive = hiveName,
                SubKey = subKeyPath,
                ValueName = valueName,
                Exists = false,
                PolicyManagedNote = $"Unsupported registry hive '{hiveName}'."
            };
        }

        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(hive.Value, RegistryView.Registry64);
            using var key = baseKey.OpenSubKey(subKeyPath, writable: false);
            if (key is null)
            {
                return new RegistryProbeResult
                {
                    RuleId = ruleId,
                    Hive = hiveName,
                    SubKey = subKeyPath,
                    ValueName = valueName,
                    Exists = false
                };
            }

            var value = key.GetValue(valueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
            if (value is null)
            {
                return new RegistryProbeResult
                {
                    RuleId = ruleId,
                    Hive = hiveName,
                    SubKey = subKeyPath,
                    ValueName = valueName,
                    Exists = false
                };
            }

            var kind = key.GetValueKind(valueName);
            return new RegistryProbeResult
            {
                RuleId = ruleId,
                Hive = hiveName,
                SubKey = subKeyPath,
                ValueName = valueName,
                Exists = true,
                ValueKind = kind.ToString(),
                CurrentValue = FormatValue(value, kind),
                PolicyManagedNote = isManagedDevice && subKeyPath.Contains("Policies", StringComparison.OrdinalIgnoreCase)
                    ? "Policy-managed environment detected."
                    : null
            };
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException)
        {
            return new RegistryProbeResult
            {
                RuleId = ruleId,
                Hive = hiveName,
                SubKey = subKeyPath,
                ValueName = valueName,
                Exists = false,
                PolicyManagedNote = "Access denied reading registry key."
            };
        }
    }

    public static RegistryBackupEntry CaptureSnapshot(string hiveName, string subKeyPath, string valueName)
    {
        var hive = ParseHive(hiveName)
            ?? throw new ArgumentException("Unsupported registry hive.", nameof(hiveName));
        using var baseKey = RegistryKey.OpenBaseKey(hive, RegistryView.Registry64);
        using var key = baseKey.OpenSubKey(subKeyPath, writable: false);
        var value = key?.GetValue(valueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
        var kind = value is null ? RegistryValueKind.Unknown : key!.GetValueKind(valueName);
        var serialized = (kind, value) switch
        {
            (RegistryValueKind.Unknown, null) => null,
            (RegistryValueKind.DWord, int number) => number.ToString(CultureInfo.InvariantCulture),
            (RegistryValueKind.QWord, long number) => number.ToString(CultureInfo.InvariantCulture),
            (RegistryValueKind.Binary or RegistryValueKind.None, byte[] bytes) => Convert.ToHexString(bytes),
            (RegistryValueKind.MultiString, string[]) => null,
            (RegistryValueKind.String or RegistryValueKind.ExpandString, string text) => text,
            _ => throw new InvalidOperationException($"Registry backup does not support value kind '{kind}'.")
        };
        return new RegistryBackupEntry
        {
            Hive = hiveName,
            SubKey = subKeyPath,
            ValueName = valueName,
            ExistedBefore = value is not null,
            ValueKind = value is null ? null : kind.ToString(),
            SerializedValue = serialized,
            MultiStringValues = value as string[]
        };
    }

    private static RegistryHive? ParseHive(string hiveName) => hiveName.ToUpperInvariant() switch
    {
        "HKEY_CURRENT_USER" or "HKCU" => RegistryHive.CurrentUser,
        "HKEY_LOCAL_MACHINE" or "HKLM" => RegistryHive.LocalMachine,
        _ => null
    };

    private static string FormatValue(object value, RegistryValueKind kind) => kind switch
    {
        RegistryValueKind.Binary when value is byte[] bytes => Convert.ToHexString(bytes),
        RegistryValueKind.MultiString when value is string[] lines => string.Join(" | ", lines),
        _ => value.ToString() ?? string.Empty
    };
}
