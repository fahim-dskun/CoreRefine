using System.Security.Cryptography;
using CoreRefine.Core.Models;
using CoreRefine.Core.Safety;

namespace CoreRefine.Diagnostics;

public static class DuplicateFileAnalyzer
{
    public static IReadOnlyList<DuplicateGroup> FindDuplicates(
        IEnumerable<FileInfo> candidateFiles,
        long minSizeBytes = 64 * 1024,
        int maxGroups = 100,
        CancellationToken cancellationToken = default)
    {
        // Stage 1: Group by exact file length (> minSizeBytes), excluding reparse points, cloud placeholders & protected artifacts.
        var sizeGroups = candidateFiles
            .Where(f => f.Exists &&
                        f.Length >= minSizeBytes &&
                        !f.Attributes.HasFlag(FileAttributes.ReparsePoint) &&
                        !NativeFileMetadata.IsCloudPlaceholder(f.Attributes) &&
                        !ProtectedPaths.IsProtectedFilesystemPath(f.FullName))
            .GroupBy(f => f.Length)
            .Where(g => g.Count() > 1)
            .OrderByDescending(g => g.Key * (g.Count() - 1));

        var duplicateGroups = new List<DuplicateGroup>();

        foreach (var sizeGroup in sizeGroups)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (duplicateGroups.Count >= maxGroups)
                break;

            // Stage 2: Fast partial signature (first 4KB + last 4KB)
            var partialBuckets = new Dictionary<string, List<FileInfo>>(StringComparer.Ordinal);
            foreach (var file in sizeGroup)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var partial = ComputePartialHash(file.FullName, file.Length);
                if (partial is null)
                    continue;

                if (!partialBuckets.TryGetValue(partial, out var bucket))
                {
                    bucket = [];
                    partialBuckets[partial] = bucket;
                }
                bucket.Add(file);
            }

            // Stage 3: Full SHA-256 verification only for partial-hash matches
            foreach (var bucket in partialBuckets.Values.Where(b => b.Count > 1))
            {
                var fullBuckets = new Dictionary<string, List<FileInfo>>(StringComparer.Ordinal);
                foreach (var file in bucket)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var fullHash = ComputeFullSha256(file.FullName, sizeGroup.Key);
                    if (fullHash is null)
                        continue;

                    if (!fullBuckets.TryGetValue(fullHash, out var list))
                    {
                        list = [];
                        fullBuckets[fullHash] = list;
                    }
                    list.Add(file);
                }

                foreach (var (hash, matches) in fullBuckets.Where(kv => kv.Value.Count > 1))
                {
                    var ordered = matches
                        .OrderBy(f => f.FullName, StringComparer.OrdinalIgnoreCase)
                        .ToList();

                    var entries = ordered.Select((f, idx) => new DuplicateFileEntry
                    {
                        FullPath = f.FullName,
                        LastModifiedUtc = new DateTimeOffset(f.LastWriteTimeUtc, TimeSpan.Zero),
                        // Treat all identical files symmetrically as duplicate candidates; users decide which copy to keep.
                        CandidateIndex = idx + 1,
                        IsSelectedForRemoval = false
                    }).ToList();

                    duplicateGroups.Add(new DuplicateGroup
                    {
                        FileSizeBytes = sizeGroup.Key,
                        Sha256Hash = hash,
                        Files = entries
                    });
                }
            }
        }

        return duplicateGroups
            .OrderByDescending(g => g.PotentialSavingsBytes)
            .ToList();
    }

    private static string? ComputePartialHash(string path, long fileSize)
    {
        try
        {
            const int sampleSize = 4096;
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (stream.Length != fileSize || !NativeFileMetadata.IsConfirmedSingleLink(stream.SafeFileHandle))
                return null;

            Span<byte> buffer = stackalloc byte[2 * sampleSize];
            int bytes = (int)Math.Min(sampleSize, fileSize);
            stream.ReadExactly(buffer[..bytes]);

            if (fileSize > sampleSize * 2)
            {
                stream.Seek(-sampleSize, SeekOrigin.End);
                stream.ReadExactly(buffer.Slice(sampleSize, sampleSize));
                bytes += sampleSize;
            }

            Span<byte> digest = stackalloc byte[32];
            SHA256.HashData(buffer[..bytes], digest);
            return Convert.ToHexString(digest);
        }
        catch
        {
            return null;
        }
    }

    private static string? ComputeFullSha256(string path, long fileSize)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, bufferSize: 65536);
            if (stream.Length != fileSize || !NativeFileMetadata.IsConfirmedSingleLink(stream.SafeFileHandle))
                return null;
            var hash = SHA256.HashData(stream);
            return Convert.ToHexString(hash);
        }
        catch
        {
            return null;
        }
    }
}
