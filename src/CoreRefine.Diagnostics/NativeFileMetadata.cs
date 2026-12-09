using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace CoreRefine.Diagnostics;

public static partial class NativeFileMetadata
{
    private const uint FileAttributeOffline = 0x00001000;
    private const uint FileAttributeRecallOnOpen = 0x00040000;
    private const uint FileAttributeRecallOnDataAccess = 0x00400000;

    public static bool IsCloudPlaceholder(FileAttributes attributes)
    {
        uint raw = (uint)attributes;
        return (raw & FileAttributeRecallOnOpen) != 0 ||
               (raw & FileAttributeRecallOnDataAccess) != 0 ||
               (raw & FileAttributeOffline) != 0;
    }

    public static bool IsHardLinked(string filePath)
    {
        try
        {
            using SafeFileHandle handle = File.OpenHandle(
                filePath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete,
                FileOptions.None);

            if (GetFileInformationByHandle(handle, out var info))
                return info.nNumberOfLinks > 1;
        }
        catch
        {
            // Locked or restricted files cannot be queried; fail safe (treat as not safely removable anyway).
        }

        return false;
    }

    public static bool IsFileLockedByOtherProcess(string filePath)
    {
        try
        {
            using var stream = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.None);
            return false;
        }
        catch (IOException)
        {
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            return true;
        }
    }

    internal static bool IsConfirmedSingleLink(SafeFileHandle handle) =>
        GetFileInformationByHandle(handle, out var info) && info.nNumberOfLinks == 1;

    [StructLayout(LayoutKind.Sequential)]
    private struct FILETIME
    {
        public uint dwLowDateTime;
        public uint dwHighDateTime;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BY_HANDLE_FILE_INFORMATION
    {
        public uint dwFileAttributes;
        public FILETIME ftCreationTime;
        public FILETIME ftLastAccessTime;
        public FILETIME ftLastWriteTime;
        public uint dwVolumeSerialNumber;
        public uint nFileSizeHigh;
        public uint nFileSizeLow;
        public uint nNumberOfLinks;
        public uint nFileIndexHigh;
        public uint nFileIndexLow;
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetFileInformationByHandle(
        SafeFileHandle hFile,
        out BY_HANDLE_FILE_INFORMATION lpFileInformation);
}
