using System.Globalization;
using CoreRefine.Core.Interfaces;
using CoreRefine.Core.Models;
using CoreRefine.Core.Safety;
using Microsoft.Win32;

namespace CoreRefine.Diagnostics;

public sealed class WindowsRegistryWriter : IRegistryWriter
{
    public RegistryBackupEntry CaptureSnapshot(string hiveName, string subKeyPath, string valueName)
        => WindowsRegistryProbe.CaptureSnapshot(hiveName, subKeyPath, valueName);

    public (bool Exists, string? ValueKind, string? Value) ReadValue(string hiveName, string subKeyPath, string valueName)
    {
        var probe = WindowsRegistryProbe.ProbeValue("VERIFY", hiveName, subKeyPath, valueName);
        return (probe.Exists, probe.ValueKind, probe.CurrentValue);
    }

    public bool SetBinary(string hiveName, string subKeyPath, string valueName, byte[] value)
    {
        if (ProtectedPaths.IsProtectedRegistryKey(hiveName, subKeyPath))
            return false;

        var hive = ParseHive(hiveName);
        if (hive is null)
            return false;

        using var baseKey = RegistryKey.OpenBaseKey(hive.Value, RegistryView.Registry64);
        using var key = baseKey.CreateSubKey(subKeyPath, writable: true);
        if (key is null)
            return false;

        key.SetValue(valueName, value, RegistryValueKind.Binary);
        return true;
    }

    public bool SetDword(string hiveName, string subKeyPath, string valueName, int value)
    {
        if (ProtectedPaths.IsProtectedRegistryKey(hiveName, subKeyPath))
            return false;

        var hive = ParseHive(hiveName);
        if (hive is null)
            return false;

        using var baseKey = RegistryKey.OpenBaseKey(hive.Value, RegistryView.Registry64);
        using var key = baseKey.CreateSubKey(subKeyPath, writable: true);
        if (key is null)
            return false;

        key.SetValue(valueName, value, RegistryValueKind.DWord);
        return true;
    }

    public bool SetString(string hiveName, string subKeyPath, string valueName, string value)
    {
        if (ProtectedPaths.IsProtectedRegistryKey(hiveName, subKeyPath))
            return false;

        var hive = ParseHive(hiveName);
        if (hive is null)
            return false;

        using var baseKey = RegistryKey.OpenBaseKey(hive.Value, RegistryView.Registry64);
        using var key = baseKey.CreateSubKey(subKeyPath, writable: true);
        if (key is null)
            return false;

        key.SetValue(valueName, value, RegistryValueKind.String);
        return true;
    }

    public bool DeleteValue(string hiveName, string subKeyPath, string valueName)
    {
        if (ProtectedPaths.IsProtectedRegistryKey(hiveName, subKeyPath))
            return false;

        var hive = ParseHive(hiveName);
        if (hive is null)
            return false;

        using var baseKey = RegistryKey.OpenBaseKey(hive.Value, RegistryView.Registry64);
        using var key = baseKey.OpenSubKey(subKeyPath, writable: true);
        if (key is null)
            return true;

        key.DeleteValue(valueName, throwOnMissingValue: false);
        return true;
    }

    public bool RestoreSnapshot(RegistryBackupEntry snapshot)
    {
        if (ProtectedPaths.IsProtectedRegistryKey(snapshot.Hive, snapshot.SubKey))
            return false;

        if (!snapshot.ExistedBefore)
            return DeleteValue(snapshot.Hive, snapshot.SubKey, snapshot.ValueName);

        var hive = ParseHive(snapshot.Hive);
        if (hive is null)
            return false;

        if (!Enum.TryParse<RegistryValueKind>(snapshot.ValueKind, out var kind))
            return false;

        object? restoredValue = kind switch
        {
            RegistryValueKind.DWord when int.TryParse(snapshot.SerializedValue, NumberStyles.Integer,
                CultureInfo.InvariantCulture, out int d) => d,
            RegistryValueKind.QWord when long.TryParse(snapshot.SerializedValue, NumberStyles.Integer,
                CultureInfo.InvariantCulture, out long q) => q,
            RegistryValueKind.Binary or RegistryValueKind.None when snapshot.SerializedValue is not null
                => Convert.FromHexString(snapshot.SerializedValue),
            RegistryValueKind.MultiString => snapshot.MultiStringValues ??
                (snapshot.SerializedValue == string.Empty ? [] : snapshot.SerializedValue?.Split(" | ")),
            RegistryValueKind.String or RegistryValueKind.ExpandString => snapshot.SerializedValue,
            _ => null
        };
        if (restoredValue is null)
            return false;

        using var baseKey = RegistryKey.OpenBaseKey(hive.Value, RegistryView.Registry64);
        using var key = baseKey.CreateSubKey(snapshot.SubKey, writable: true);
        if (key is null)
            return false;
        key.SetValue(snapshot.ValueName, restoredValue, kind);
        return true;
    }

    private static RegistryHive? ParseHive(string hiveName) => hiveName.ToUpperInvariant() switch
    {
        "HKEY_CURRENT_USER" or "HKCU" => RegistryHive.CurrentUser,
        "HKEY_LOCAL_MACHINE" or "HKLM" => RegistryHive.LocalMachine,
        _ => null
    };
}
