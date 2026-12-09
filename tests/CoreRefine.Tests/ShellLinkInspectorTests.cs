using CoreRefine.Diagnostics;
using Xunit;

namespace CoreRefine.Tests;

public sealed class ShellLinkInspectorTests : IDisposable
{
    private readonly string _sandbox;

    public ShellLinkInspectorTests()
    {
        _sandbox = Path.Combine(Path.GetTempPath(), $"CoreRefine_Lnk_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_sandbox);
    }

    [Fact]
    public void TryReadLocalTargetPath_RejectsMalformedOrTruncatedShortcutSafely()
    {
        var badLnk = Path.Combine(_sandbox, "corrupt.lnk");
        File.WriteAllBytes(badLnk, [0x01, 0x02, 0x03, 0x04]);

        bool ok = ShellLinkInspector.TryReadLocalTargetPath(badLnk, out var target);
        Assert.False(ok);
        Assert.Null(target);
    }

    [Fact]
    public void DetectBrokenShortcuts_RunsReadOnlyWithoutThrowing()
    {
        var broken = ShellLinkInspector.DetectBrokenShortcuts();
        Assert.NotNull(broken);
    }

    public void Dispose()
    {
        if (Directory.Exists(_sandbox))
            Directory.Delete(_sandbox, recursive: true);
    }
}
