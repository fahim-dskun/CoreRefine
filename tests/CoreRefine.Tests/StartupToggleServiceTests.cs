using CoreRefine.Core;
using CoreRefine.Core.Interfaces;
using CoreRefine.Core.Models;
using CoreRefine.Diagnostics;
using CoreRefine.Storage;
using Xunit;

namespace CoreRefine.Tests;

public sealed class StartupToggleServiceTests : IDisposable
{
    private const string Approved = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\";
    private readonly string _sandbox = Path.Combine(Path.GetTempPath(), $"CoreRefine_Startup_{Guid.NewGuid():N}");

    public StartupToggleServiceTests() => Directory.CreateDirectory(_sandbox);

    [Theory]
    [InlineData("HKCU Run", "HKEY_CURRENT_USER", "Run", "Discord", false)]
    [InlineData("HKLM Run (64-bit)", "HKEY_LOCAL_MACHINE", "Run", "Discord", true)]
    [InlineData("HKLM Run (32-bit)", "HKEY_LOCAL_MACHINE", "Run32", "Discord", true)]
    [InlineData("User Startup Folder", "HKEY_CURRENT_USER", "StartupFolder", "Discord.lnk", false)]
    [InlineData("Common Startup Folder", "HKEY_LOCAL_MACHINE", "StartupFolder", "Discord.lnk", true)]
    public void SwitchLivesWhereTaskManagerKeepsIt(string source, string hive, string key, string valueName, bool admin)
    {
        var target = StartupToggleService.TargetFor(Entry(source, source.Contains("Folder") ? @"C:\Start\Discord.lnk" : @"C:\Apps\Discord.exe"));

        Assert.NotNull(target);
        Assert.Equal(hive, target!.Hive);
        Assert.Equal(Approved + key, target.SubKey);
        Assert.Equal(valueName, target.ValueName);
        Assert.Equal(admin, target.NeedsAdministrator);
    }

    [Fact]
    public void OneTimeEntriesHaveNoSwitch() =>
        Assert.Null(StartupToggleService.TargetFor(Entry("HKCU RunOnce", @"C:\Apps\setup.exe")));

    [Fact]
    public void StateBytesMatchTaskManager()
    {
        var on = StartupToggleService.StateBytes(true, DateTime.UtcNow);
        var off = StartupToggleService.StateBytes(false, new DateTime(2026, 12, 10, 0, 0, 0, DateTimeKind.Utc));

        Assert.Equal(12, on.Length);
        Assert.Equal(0x02, on[0]);
        Assert.All(on.Skip(1), b => Assert.Equal(0, b));
        Assert.Equal(0x03, off[0]);
        Assert.Equal(new DateTime(2026, 12, 10, 0, 0, 0, DateTimeKind.Utc).ToFileTimeUtc(), BitConverter.ToInt64(off, 4));
    }

    [Fact]
    public async Task TurningOffIsRecordedAndUndoPutsItBack()
    {
        var registry = new FakeRegistry();
        var store = new SqliteOperationHistoryStore(Path.Combine(_sandbox, "history.db"));
        await store.InitializeAsync();
        var service = new StartupToggleService(registry, store);
        var entry = Entry("HKCU Run", @"C:\Apps\Discord.exe");

        var (ok, _) = await service.SetEnabledAsync(entry, "Discord", enabled: false);

        Assert.True(ok);
        Assert.StartsWith("03", registry.Get("HKEY_CURRENT_USER", Approved + "Run", "Discord"));
        var record = (await store.GetRecentOperationsAsync(5)).Single(r => r.RuleId == StartupToggleService.RuleId);
        Assert.Equal(OperationStatus.Completed, record.Status);
        Assert.Equal("Start-up: Discord turned off", record.RuleTitle);

        var recovery = new OperationRecoveryService(store, registry, new QuarantineService(store, Path.Combine(_sandbox, "q")));
        var (undone, message) = await recovery.UndoOperationAsync(record);

        Assert.True(undone, message);
        Assert.Null(registry.Get("HKEY_CURRENT_USER", Approved + "Run", "Discord"));
    }

    private static StartupEntryInfo Entry(string source, string path) => new()
    {
        Id = $"{source}:{path}",
        Name = "Discord",
        Publisher = "Discord Inc.",
        Command = $"\"{path}\" --start-minimized",
        ExecutablePath = path,
        SourceLocation = source,
        Scope = "Current User",
        IsEnabled = true
    };

    public void Dispose()
    {
        try { Directory.Delete(_sandbox, recursive: true); } catch (IOException) { }
    }

    private sealed class FakeRegistry : IRegistryWriter
    {
        private readonly Dictionary<string, (string Kind, string Value)> _values = new(StringComparer.OrdinalIgnoreCase);
        private static string Key(string hive, string subKey, string name) => $"{hive}\\{subKey}\\{name}";
        public string? Get(string hive, string subKey, string name) => _values.TryGetValue(Key(hive, subKey, name), out var v) ? v.Value : null;

        public RegistryBackupEntry CaptureSnapshot(string hiveName, string subKeyPath, string valueName)
        {
            bool exists = _values.TryGetValue(Key(hiveName, subKeyPath, valueName), out var item);
            return new RegistryBackupEntry
            {
                Hive = hiveName, SubKey = subKeyPath, ValueName = valueName, ExistedBefore = exists,
                ValueKind = exists ? item.Kind : null, SerializedValue = exists ? item.Value : null
            };
        }

        public (bool Exists, string? ValueKind, string? Value) ReadValue(string hiveName, string subKeyPath, string valueName) =>
            _values.TryGetValue(Key(hiveName, subKeyPath, valueName), out var v) ? (true, v.Kind, v.Value) : (false, null, null);

        public bool SetBinary(string hiveName, string subKeyPath, string valueName, byte[] value)
        {
            _values[Key(hiveName, subKeyPath, valueName)] = ("Binary", Convert.ToHexString(value));
            return true;
        }

        public bool SetDword(string hiveName, string subKeyPath, string valueName, int value) => false;
        public bool SetString(string hiveName, string subKeyPath, string valueName, string value) => false;
        public bool DeleteValue(string hiveName, string subKeyPath, string valueName) => _values.Remove(Key(hiveName, subKeyPath, valueName)) || true;

        public bool RestoreSnapshot(RegistryBackupEntry snapshot)
        {
            if (!snapshot.ExistedBefore)
                return DeleteValue(snapshot.Hive, snapshot.SubKey, snapshot.ValueName);
            _values[Key(snapshot.Hive, snapshot.SubKey, snapshot.ValueName)] = (snapshot.ValueKind!, snapshot.SerializedValue!);
            return true;
        }
    }
}
