using System.Security.Principal;
using System.Text.Json;
using CoreRefine.Core;
using CoreRefine.Core.Interfaces;
using CoreRefine.Core.Models;

namespace CoreRefine.Diagnostics;

/// <summary>Where Windows stores the on/off switch for one start-up entry.</summary>
public sealed record StartupSwitchTarget(string Hive, string SubKey, string ValueName, bool NeedsAdministrator);

/// <summary>
/// Turns start-up apps on and off the same way Task Manager and Windows Settings do: by writing the
/// entry's StartupApproved value. The app itself, its Run entry and its shortcut are never touched,
/// and the previous value is saved first so Undo & history can put it back.
/// </summary>
public sealed class StartupToggleService(IRegistryWriter registry, IOperationHistoryStore history)
{
    public const string RuleId = "STARTUP-ONOFF";
    private const string ApprovedRoot = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\";

    public static bool IsElevated
    {
        get
        {
            using var identity = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        }
    }

    /// <summary>The switch for an entry, or null when Windows has no switch for it (for example a one-time RunOnce entry).</summary>
    public static StartupSwitchTarget? TargetFor(StartupEntryInfo entry)
    {
        if (string.IsNullOrWhiteSpace(entry.Name) || entry.Name == "(Default)")
            return null;
        string fileName = Path.GetFileName(entry.ExecutablePath ?? entry.Command);
        return entry.SourceLocation switch
        {
            "HKCU Run" => new("HKEY_CURRENT_USER", ApprovedRoot + "Run", entry.Name, false),
            "HKLM Run (64-bit)" => new("HKEY_LOCAL_MACHINE", ApprovedRoot + "Run", entry.Name, true),
            "HKLM Run (32-bit)" => new("HKEY_LOCAL_MACHINE", ApprovedRoot + "Run32", entry.Name, true),
            "User Startup Folder" when fileName.Length > 0 => new("HKEY_CURRENT_USER", ApprovedRoot + "StartupFolder", fileName, false),
            "Common Startup Folder" when fileName.Length > 0 => new("HKEY_LOCAL_MACHINE", ApprovedRoot + "StartupFolder", fileName, true),
            _ => null
        };
    }

    /// <summary>
    /// The value Task Manager writes: first byte 0x02 means on, 0x03 means off,
    /// followed by the time it was switched off (zero when on).
    /// </summary>
    public static byte[] StateBytes(bool enabled, DateTime utcNow)
    {
        var bytes = new byte[12];
        bytes[0] = enabled ? (byte)0x02 : (byte)0x03;
        if (!enabled)
            BitConverter.GetBytes(utcNow.ToFileTimeUtc()).CopyTo(bytes, 4);
        return bytes;
    }

    /// <summary>Switches one entry on or off and records it so it can be undone.</summary>
    public async Task<(bool Succeeded, string Message)> SetEnabledAsync(
        StartupEntryInfo entry, string displayName, bool enabled, CancellationToken cancellationToken = default)
    {
        if (TargetFor(entry) is not { } target)
            return (false, "Windows doesn't offer an on/off switch for this entry.");
        if (target.NeedsAdministrator && !IsElevated)
            return (false, "This app starts for everyone on this PC, so Windows needs administrator permission to change it.");

        var newValue = StateBytes(enabled, DateTime.UtcNow);
        var before = registry.CaptureSnapshot(target.Hive, target.SubKey, target.ValueName) with
        {
            ProposedValue = Convert.ToHexString(newValue),
            ExpectedAppliedKind = "Binary"
        };

        var operationId = Guid.NewGuid();
        string verb = enabled ? "turned on" : "turned off";
        var recovery = new RecoverySnapshot
        {
            OperationId = operationId,
            RuleId = RuleId,
            CreatedAtUtc = DateTimeOffset.UtcNow,
            IsReversible = true,
            RecoveryNotes = $"Start-up switch for {displayName}",
            RegistryBackups = [before]
        };
        await history.RecordOperationAsync(new OperationHistoryRecord
        {
            Id = operationId,
            TimestampUtc = DateTimeOffset.UtcNow,
            RuleId = RuleId,
            RuleTitle = $"Start-up: {displayName} {verb}",
            Mode = OperationMode.Live,
            Status = OperationStatus.InProgress,
            Succeeded = false,
            Summary = "Changing the start-up switch.",
            Reversible = true,
            RecoveryJson = JsonSerializer.Serialize(recovery)
        }, cancellationToken);

        bool written;
        try
        {
            written = registry.SetBinary(target.Hive, target.SubKey, target.ValueName, newValue);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            written = false;
        }

        var after = registry.CaptureSnapshot(target.Hive, target.SubKey, target.ValueName);
        bool verified = written && after.ExistedBefore &&
                        string.Equals(after.ValueKind, "Binary", StringComparison.OrdinalIgnoreCase) &&
                        string.Equals(after.SerializedValue, before.ProposedValue, StringComparison.OrdinalIgnoreCase);

        // Written but not as expected stays undoable (PartialFailure); not written at all changed nothing (Skipped).
        await history.UpdateOperationStatusAsync(operationId,
            verified ? OperationStatus.Completed : written ? OperationStatus.PartialFailure : OperationStatus.Skipped,
            verified,
            verified ? $"{displayName} {verb} at sign-in." : $"Couldn't change the start-up switch for {displayName}.",
            cancellationToken);

        return verified
            ? (true, enabled ? "Turned on. It opens next time you sign in." : "Turned off. It won't open next time you sign in.")
            : (false, "Windows didn't accept the change, so nothing was changed.");
    }
}
