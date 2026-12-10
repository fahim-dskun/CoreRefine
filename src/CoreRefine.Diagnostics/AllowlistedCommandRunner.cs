using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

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
    private static readonly Regex Percentage = new(@"(?<![\d.,])(?<value>\d{1,3}(?:[.,]\d+)?)\s*%",
        RegexOptions.CultureInvariant);

    internal static double? ReadPercent(string output)
    {
        var match = Percentage.Match(output.Replace("\0", ""));
        if (!match.Success || !double.TryParse(match.Groups["value"].Value.Replace(',', '.'),
                NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double percent) ||
            percent is < 0 or > 100)
            return null;
        return percent;
    }

    private static bool IsAllowedInvocation(string fileName, IReadOnlyList<string> arguments) =>
        fileName.ToLowerInvariant() switch
        {
            "dism.exe" => Matches(arguments, "/Online", "/Cleanup-Image", "/AnalyzeComponentStore") ||
                          Matches(arguments, "/Online", "/Cleanup-Image", "/RestoreHealth"),
            "sfc.exe" => Matches(arguments, "/scannow"),
            "ipconfig.exe" => Matches(arguments, "/flushdns"),
            "netsh.exe" => Matches(arguments, "winsock", "reset"),
            "wsreset.exe" => arguments.Count == 0,
            "chkdsk.exe" => Matches(arguments, Path.GetPathRoot(Environment.SystemDirectory)!.TrimEnd('\\')),
            _ => false
        };

    private static bool Matches(IReadOnlyList<string> arguments, params string[] expected) =>
        arguments.SequenceEqual(expected, StringComparer.OrdinalIgnoreCase);

    public async Task<AllowlistedCommandResult> RunSystemUtilityAsync(
        string executableName,
        IReadOnlyList<string> arguments,
        bool dryRun,
        TimeSpan timeout,
        CancellationToken cancellationToken = default,
        Action<double, TimeSpan?>? reportProgress = null)
    {
        var fileName = executableName.Trim();
        if (!IsAllowedInvocation(fileName, arguments))
        {
            return new AllowlistedCommandResult(
                false,
                -1,
                string.Empty,
                string.Empty,
                "This executable and argument combination is outside the System32 allowlist.");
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

            var timer = Stopwatch.StartNew();
            double lastPercent = -1;
            process.OutputDataReceived += (_, e) =>
            {
                if (e.Data is not { } line)
                    return;
                line = line.Replace("\0", "");
                lock (stdout)
                    stdout.AppendLine(line);
                if (reportProgress is null || ReadPercent(line) is not double percent || percent <= lastPercent)
                    return;
                lastPercent = percent;
                var elapsed = timer.Elapsed.TotalSeconds;
                TimeSpan? remaining = percent >= 100 ? TimeSpan.Zero :
                    percent >= 5 && elapsed >= 5 ? TimeSpan.FromSeconds(elapsed * (100 - percent) / percent) : null;
                reportProgress(percent, remaining);
            };
            process.ErrorDataReceived += (_, e) =>
            {
                if (e.Data is { } line)
                {
                    lock (stderr)
                        stderr.AppendLine(line.Replace("\0", ""));
                }
            };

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
                cancellationToken.ThrowIfCancellationRequested();
                lock (stdout)
                lock (stderr)
                    return new AllowlistedCommandResult(true, -1, stdout.ToString(), stderr.ToString(),
                        "Windows did not finish in time. Check its servicing logs before retrying.");
            }

            return new AllowlistedCommandResult(true, process.ExitCode, stdout.ToString(), stderr.ToString());
        }
        finally
        {
            ServicingLock.Release();
        }
    }
}
