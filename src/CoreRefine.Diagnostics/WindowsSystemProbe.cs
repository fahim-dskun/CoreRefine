using System.Runtime.InteropServices;
using System.Security.Principal;
using System.ServiceProcess;
using CoreRefine.Core.Models;
using Microsoft.Win32;

namespace CoreRefine.Diagnostics;

public static partial class WindowsSystemProbe
{
    public static OsEnvironmentInfo CollectOsEnvironment()
    {
        using var localMachine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
        using var currentVersion = localMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");

        var edition = currentVersion?.GetValue("EditionID")?.ToString() ?? "Unknown";
        var productName = currentVersion?.GetValue("ProductName")?.ToString() ?? "Windows";
        var displayVersion = currentVersion?.GetValue("DisplayVersion")?.ToString()
            ?? currentVersion?.GetValue("ReleaseId")?.ToString()
            ?? string.Empty;

        int buildNumber = Environment.OSVersion.Version.Build;
        if (int.TryParse(currentVersion?.GetValue("CurrentBuildNumber")?.ToString(), out int regBuild))
        {
            buildNumber = regBuild;
        }

        // Windows 11 uses builds >= 22000 even when ProductName in registry still says "Windows 10"
        string normalizedProduct = buildNumber >= 22000 && productName.Contains("Windows 10", StringComparison.OrdinalIgnoreCase)
            ? productName.Replace("Windows 10", "Windows 11", StringComparison.OrdinalIgnoreCase)
            : productName;

        string versionString = string.IsNullOrWhiteSpace(displayVersion)
            ? $"{normalizedProduct} (Build {buildNumber})"
            : $"{normalizedProduct} {displayVersion} (Build {buildNumber})";

        bool isElevated = IsCurrentProcessElevated();
        bool isDomainJoined = IsMachineDomainJoined();
        bool isMdmEnrolled = CheckMdmEnrollment(localMachine);
        bool hasWuPolicy = CheckWindowsUpdatePolicyOverride(localMachine);

        return new OsEnvironmentInfo
        {
            Edition = edition,
            BuildNumber = buildNumber,
            VersionString = versionString,
            Architecture = RuntimeInformation.OSArchitecture.ToString(),
            IsElevated = isElevated,
            IsDomainJoined = isDomainJoined,
            IsMdmEnrolled = isMdmEnrolled,
            HasWindowsUpdatePolicyOverride = hasWuPolicy
        };
    }

    public static HardwareSummary CollectHardwareSummary()
    {
        string cpuName = "Unknown Processor";
        using (var localMachine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
        using (var cpuKey = localMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0"))
        {
            cpuName = cpuKey?.GetValue("ProcessorNameString")?.ToString()?.Trim() ?? cpuName;
        }

        var memStatus = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        long totalRam = 0;
        long availRam = 0;
        if (GlobalMemoryStatusEx(ref memStatus))
        {
            totalRam = (long)memStatus.ullTotalPhys;
            availRam = (long)memStatus.ullAvailPhys;
        }

        return new HardwareSummary
        {
            MachineName = Environment.MachineName,
            CpuName = cpuName,
            LogicalProcessors = Environment.ProcessorCount,
            TotalMemoryBytes = totalRam,
            AvailableMemoryBytes = availRam,
            SystemUptime = TimeSpan.FromMilliseconds(Environment.TickCount64)
        };
    }

    public static IReadOnlyList<DriveSummary> CollectFixedDrives()
    {
        var drives = new List<DriveSummary>();
        foreach (var drive in DriveInfo.GetDrives())
        {
            if (drive.DriveType != DriveType.Fixed || !drive.IsReady)
                continue;

            try
            {
                drives.Add(new DriveSummary
                {
                    RootPath = drive.Name,
                    VolumeLabel = string.IsNullOrWhiteSpace(drive.VolumeLabel) ? "Local Disk" : drive.VolumeLabel,
                    FileSystem = drive.DriveFormat,
                    TotalBytes = drive.TotalSize,
                    FreeBytes = drive.AvailableFreeSpace
                });
            }
            catch (IOException)
            {
                // Skip transiently unavailable volumes.
            }
            catch (UnauthorizedAccessException)
            {
                // Skip restricted volumes.
            }
        }

        return drives;
    }

    public static IReadOnlyList<ServiceDiagnostic> InspectServices(IEnumerable<string> serviceNames)
    {
        var results = new List<ServiceDiagnostic>();
        var distinctNames = serviceNames
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Distinct(StringComparer.OrdinalIgnoreCase);

        foreach (var name in distinctNames)
        {
            bool isProtected = name.Equals("WaaSMedicSvc", StringComparison.OrdinalIgnoreCase) ||
                               name.Equals("WinDefend", StringComparison.OrdinalIgnoreCase) ||
                               name.Equals("mpssvc", StringComparison.OrdinalIgnoreCase);

            try
            {
                using var sc = new ServiceController(name);
                var status = sc.Status.ToString();
                var displayName = sc.DisplayName;
                var startMode = ReadServiceStartMode(name);

                results.Add(new ServiceDiagnostic
                {
                    ServiceName = name,
                    DisplayName = displayName,
                    Status = status,
                    StartMode = startMode,
                    Exists = true,
                    IsProtectedSecurityOrMedicService = isProtected
                });
            }
            catch (InvalidOperationException)
            {
                results.Add(new ServiceDiagnostic
                {
                    ServiceName = name,
                    DisplayName = name,
                    Status = "NotFound",
                    StartMode = "Unknown",
                    Exists = false,
                    IsProtectedSecurityOrMedicService = isProtected
                });
            }
        }

        return results;
    }

    private static string ReadServiceStartMode(string serviceName)
    {
        try
        {
            using var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var svcKey = hklm.OpenSubKey($@"SYSTEM\CurrentControlSet\Services\{serviceName}");
            if (svcKey?.GetValue("Start") is int startValue)
            {
                return startValue switch
                {
                    0 => "Boot",
                    1 => "System",
                    2 => "Automatic",
                    3 => "Manual",
                    4 => "Disabled",
                    _ => $"Unknown ({startValue})"
                };
            }
        }
        catch
        {
            // Ignore restricted service registry keys under standard user privileges.
        }

        return "Unknown";
    }

    private static bool IsCurrentProcessElevated()
    {
        using var identity = WindowsIdentity.GetCurrent();
        var principal = new WindowsPrincipal(identity);
        return principal.IsInRole(WindowsBuiltInRole.Administrator);
    }

    private static bool CheckMdmEnrollment(RegistryKey localMachine)
    {
        try
        {
            using var enrollments = localMachine.OpenSubKey(@"SOFTWARE\Microsoft\Enrollments");
            if (enrollments is null)
                return false;

            foreach (var subName in enrollments.GetSubKeyNames())
            {
                using var sub = enrollments.OpenSubKey(subName);
                var upn = sub?.GetValue("UPN")?.ToString();
                if (!string.IsNullOrWhiteSpace(upn))
                    return true;
            }
        }
        catch
        {
            // Ignore inaccessible enrollment subkeys.
        }

        return false;
    }

    private static bool CheckWindowsUpdatePolicyOverride(RegistryKey localMachine)
    {
        try
        {
            using var wuPolicy = localMachine.OpenSubKey(@"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate");
            return wuPolicy is not null && (wuPolicy.ValueCount > 0 || wuPolicy.SubKeyCount > 0);
        }
        catch
        {
            return false;
        }
    }

    private static bool IsMachineDomainJoined()
    {
        int status = NetGetJoinInformation(null, out nint nameBuffer, out int joinStatus);
        if (nameBuffer != nint.Zero)
            NetApiBufferFree(nameBuffer);

        const int NetSetupDomainName = 3;
        return status == 0 && joinStatus == NetSetupDomainName;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MEMORYSTATUSEX
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);

    [LibraryImport("netapi32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int NetGetJoinInformation(string? lpServer, out nint lpNameBuffer, out int bufferType);

    [LibraryImport("netapi32.dll")]
    private static partial int NetApiBufferFree(nint buffer);
}
