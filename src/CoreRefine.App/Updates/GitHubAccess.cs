using System.Diagnostics;
using System.IO;

namespace CoreRefine.App.Updates;

internal static class GitHubAccess
{
    public static async Task<string?> ReadAsync()
    {
        var token = Environment.GetEnvironmentVariable("COREREFINE_GITHUB_TOKEN");
        if (!string.IsNullOrWhiteSpace(token)) return token.Trim();

        // Use the official CLI in Program Files. Never look up executables in the working directory.
        var cli = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "GitHub CLI", "gh.exe");
        if (!File.Exists(cli)) return null;
        using var process = Process.Start(new ProcessStartInfo(cli, "auth token --hostname github.com")
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true,
            RedirectStandardError = true, Environment = { ["GH_PROMPT_DISABLED"] = "1" }
        });
        if (process is null) return null;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        process.BeginErrorReadLine();
        var output = process.StandardOutput.ReadToEndAsync();
        try { await process.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException)
        {
            process.Kill();
            return null;
        }
        return process.ExitCode == 0 ? (await output).Trim() : null;
    }
}
