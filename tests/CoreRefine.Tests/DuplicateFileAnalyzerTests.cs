using CoreRefine.Diagnostics;
using Xunit;

namespace CoreRefine.Tests;

public sealed class DuplicateFileAnalyzerTests : IDisposable
{
    private readonly string _sandbox;

    public DuplicateFileAnalyzerTests()
    {
        _sandbox = Path.Combine(Path.GetTempPath(), $"CoreRefine_Dup_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_sandbox);
    }

    [Fact]
    public void FindDuplicates_DetectsIdenticalFiles_PreservesOriginalAndDoesNotAutoSelect()
    {
        byte[] sharedPayload = new byte[128 * 1024];
        new Random(42).NextBytes(sharedPayload);

        byte[] differentPayload = new byte[128 * 1024];
        new Random(99).NextBytes(differentPayload);

        var original = Path.Combine(_sandbox, "original.bin");
        var copy = Path.Combine(_sandbox, "copy.bin");
        var uniqueSameSize = Path.Combine(_sandbox, "unique.bin");

        File.WriteAllBytes(original, sharedPayload);
        File.WriteAllBytes(copy, sharedPayload);
        File.WriteAllBytes(uniqueSameSize, differentPayload);

        File.SetLastWriteTimeUtc(original, DateTime.UtcNow.AddDays(-5));
        File.SetLastWriteTimeUtc(copy, DateTime.UtcNow.AddDays(-1));

        var files = Directory.EnumerateFiles(_sandbox).Select(p => new FileInfo(p));
        var groups = DuplicateFileAnalyzer.FindDuplicates(files, minSizeBytes: 64 * 1024);

        Assert.Single(groups);
        Assert.Equal(2, groups[0].Files.Count);
        Assert.Equal(1, groups[0].Files[0].CandidateIndex);
        Assert.Equal(2, groups[0].Files[1].CandidateIndex);
        Assert.All(groups[0].Files, f => Assert.False(f.IsSelectedForRemoval));
    }

    public void Dispose()
    {
        if (Directory.Exists(_sandbox))
            Directory.Delete(_sandbox, recursive: true);
    }
}
