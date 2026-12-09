using System.Text;
using CoreRefine.Core.Models;

namespace CoreRefine.Diagnostics;

/// <summary>
/// Lightweight zero-COM MS-SHLLINK binary parser to detect broken Desktop & Start Menu .lnk shortcuts.
/// </summary>
public static class ShellLinkInspector
{
    public static IReadOnlyList<BrokenShortcutInfo> DetectBrokenShortcuts(CancellationToken cancellationToken = default)
    {
        var roots = new (string Path, string Scope)[]
        {
            (Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "User Desktop"),
            (Environment.GetFolderPath(Environment.SpecialFolder.StartMenu), "User Start Menu"),
            (Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu), "Common Start Menu")
        };

        var broken = new List<BrokenShortcutInfo>();
        foreach (var (root, scope) in roots)
        {
            if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
                continue;

            IEnumerable<string> links;
            try
            {
                links = Directory.EnumerateFiles(root, "*.lnk", new EnumerationOptions
                {
                    IgnoreInaccessible = true,
                    RecurseSubdirectories = true,
                    AttributesToSkip = FileAttributes.ReparsePoint
                });
            }
            catch
            {
                continue;
            }

            foreach (var lnk in links)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!TryReadLocalTargetPath(lnk, out var targetPath) || string.IsNullOrWhiteSpace(targetPath))
                    continue;

                // Ignore MSI advertised / shell namespace paths or network shares
                if (!Path.IsPathRooted(targetPath) || targetPath.StartsWith(@"\\", StringComparison.Ordinal))
                    continue;

                if (!File.Exists(targetPath) && !Directory.Exists(targetPath))
                {
                    broken.Add(new BrokenShortcutInfo
                    {
                        ShortcutPath = lnk,
                        TargetPath = targetPath,
                        Scope = scope
                    });
                }
            }
        }

        return broken;
    }

    public static bool TryReadLocalTargetPath(string lnkPath, out string? targetPath)
    {
        targetPath = null;
        try
        {
            using var fs = new FileStream(lnkPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var br = new BinaryReader(fs, Encoding.Default, leaveOpen: false);

            if (fs.Length < 0x4C)
                return false;

            uint headerSize = br.ReadUInt32();
            if (headerSize != 0x4C)
                return false;

            fs.Seek(0x14, SeekOrigin.Begin);
            uint linkFlags = br.ReadUInt32();

            fs.Seek(0x4C, SeekOrigin.Begin);

            // HasLinkTargetIDList (0x01)
            if ((linkFlags & 0x01) != 0)
            {
                if (fs.Position + 2 > fs.Length)
                    return false;
                ushort idListSize = br.ReadUInt16();
                fs.Seek(idListSize, SeekOrigin.Current);
            }

            // HasLinkInfo (0x02)
            if ((linkFlags & 0x02) == 0 || fs.Position + 28 > fs.Length)
                return false;

            long linkInfoStart = fs.Position;
            uint linkInfoSize = br.ReadUInt32();
            uint linkInfoHeaderSize = br.ReadUInt32();
            uint linkInfoFlags = br.ReadUInt32();
            _ = br.ReadUInt32(); // VolumeIDOffset
            uint localBasePathOffset = br.ReadUInt32();
            _ = br.ReadUInt32(); // CommonNetworkRelativeLinkOffset
            _ = br.ReadUInt32(); // CommonPathSuffixOffset

            // VolumeIDAndLocalBasePath (0x01)
            if ((linkInfoFlags & 0x01) == 0)
                return false;

            // Prefer Unicode offset if header >= 0x24
            if (linkInfoHeaderSize >= 0x24 && linkInfoStart + 0x20 <= fs.Length)
            {
                uint localBasePathOffsetUnicode = br.ReadUInt32();
                if (localBasePathOffsetUnicode > 0 && linkInfoStart + localBasePathOffsetUnicode < fs.Length)
                {
                    fs.Seek(linkInfoStart + localBasePathOffsetUnicode, SeekOrigin.Begin);
                    targetPath = ReadNullTerminatedUnicode(br);
                    return !string.IsNullOrWhiteSpace(targetPath);
                }
            }

            if (localBasePathOffset > 0 && linkInfoStart + localBasePathOffset < fs.Length)
            {
                fs.Seek(linkInfoStart + localBasePathOffset, SeekOrigin.Begin);
                targetPath = ReadNullTerminatedAnsi(br);
                return !string.IsNullOrWhiteSpace(targetPath);
            }

            return false;
        }
        catch
        {
            return false;
        }
    }

    private static string ReadNullTerminatedAnsi(BinaryReader br)
    {
        var bytes = new List<byte>(128);
        while (br.BaseStream.Position < br.BaseStream.Length)
        {
            byte b = br.ReadByte();
            if (b == 0)
                break;
            bytes.Add(b);
            if (bytes.Count > 1024)
                break;
        }
        return Encoding.Default.GetString(bytes.ToArray());
    }

    private static string ReadNullTerminatedUnicode(BinaryReader br)
    {
        var chars = new List<char>(128);
        while (br.BaseStream.Position + 2 <= br.BaseStream.Length)
        {
            char ch = (char)br.ReadUInt16();
            if (ch == '\0')
                break;
            chars.Add(ch);
            if (chars.Count > 1024)
                break;
        }
        return new string(chars.ToArray());
    }
}
