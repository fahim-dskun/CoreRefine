using System.Diagnostics;
using System.Text;

namespace CoreRefine.Diagnostics;

public sealed record AllowlistedCommandResult(
    bool Executed,
    int ExitCode,
    string StandardOutput,
    string StandardError,
    string? BlockedReason = null);

/// <summary>
/// Executes strictly allowlisted Windows system utilities located inside System32,
/// using ProcessStartInfo.ArgumentList (zero shell interpolation) and a servicing lock
/// to prevent conflicting concurrent repair operations (e.g. DISM + SFC).
/// </summary>
public sealed class AllowlistedCommandRunner
{
    private static readonly SemaphoreSlim ServicingLock = new(1, 1);

    private static readonly HashSet<string> AllowedSystemExecutables = new(StringComparer.OrdinalIgnoreCase)
    {
        "dism.exe",
        "sfc.exe",
        "ipconfig.exe",
        "netsh.exe",
        "wsreset.exe"
    };

    public static bool IsAllowedExecutable(string executableName) =>
        AllowedSystemExecutables.Contains(Path.GetFileName(executableName.Trim()));

    public async Task<AllowlistedCommandResult> RunSystemUtilityAsync(
        string executableName,
        IReadOnlyList<string> arguments,
        bool dryRun,
        TimeSpan timeout,
        CancellationToken cancellationToken = default)
    {
        var fileName = Path.GetFileName(executableName.Trim());
        if (!IsAllowedExecutable(fileName))
        {
            return new AllowlistedCommandResult(
                false,
                -1,
                string.Empty,
                string.Empty,
                $"Executable '{executableName}' is not in the System32 allowlist.");
        }

        string fullExePath = Path.Combine(Environment.SystemDirectory, fileName);
        if (dryRun)
        {
            return new AllowlistedCommandResult(
                false,
                0,
                $"[DRY-RUN] Would invoke '{fullExePath}' with arguments: {string.Join(' ', arguments)}",
                string.Empty);
        }

        if (!File.Exists(fullExePath))
        {
            return new AllowlistedCommandResult(
                false,
                -1,
                string.Empty,
                string.Empty,
                $"Allowlisted executable not found at '{fullExePath}'.");
        }

        if (!await ServicingLock.WaitAsync(TimeSpan.FromSeconds(2), cancellationToken))
        {
            return new AllowlistedCommandResult(
                false,
                -1,
                string.Empty,
                string.Empty,
                "Another Windows servicing/repair operation is already in progress.");
        }

        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = fullExePath,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };

            foreach (var arg in arguments)
                psi.ArgumentList.Add(arg);

            using var process = new Process { StartInfo = psi };
            var stdout = new StringBuilder();
            var stderr = new StringBuilder();

            process.OutputDataReceived += (_, e) => { if (e.Data is not null) stdout.AppendLine(e.Data); };
            process.ErrorDataReceived += (_, e) => { if (e.Data is not null) stderr.AppendLine(e.Data); };

            process.Start();
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(timeout);

            try
            {
                await process.WaitForExitAsync(timeoutCts.Token);
            }
            catch (OperationCanceledException)
            {
                try { process.Kill(entireProcessTree: true); } catch { }
                return new AllowlistedCommandResult(false, -1, stdout.ToString(), stderr.ToString(), "Command cancelled or timed out.");
            }

            return new AllowlistedCommandResult(true, process.ExitCode, stdout.ToString(), stderr.ToString());
        }
        finally
        {
            ServicingLock.Release();
        }
    }
}
