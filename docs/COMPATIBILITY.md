# Compatibility and portable builds

| Platform | Beta status |
|---|---|
| Windows 11 x64 | Supported individual actions run where the Windows feature is present. The current host and guest tests used builds 26300 and 26100. |
| Windows 10 x64 | Shared rules target builds supported by the required Windows APIs. Windows 11 features such as Widgets still have a Windows 11 minimum. Dedicated Windows 10 testing remains open. |
| Windows ARM64 | CI stages native packages. Startup, scan, and recovery still need validation on ARM64 hardware. |

The read-only disk check uses Windows' built-in CHKDSK on the system volume. It can run on a compatible Windows version when CoreRefine is started as administrator. Windows Sandbox verified the command on build 26100. [Microsoft CHKDSK documentation](https://learn.microsoft.com/en-us/windows-server/administration/windows-commands/chkdsk)

Packaged-app changes can be made through Windows Settings. DISM and SFC run as administrator. If selected together, DISM runs first. The progress bar uses reported Windows percentages and shows elapsed time when a reliable estimate is unavailable. [System File Checker guidance](https://support.microsoft.com/en-us/windows/experience/backup-recovery/use-the-system-file-checker-tool-to-repair-missing-or-corrupted-system-files)

See the [rule matrix](RULE_VALIDATION_MATRIX.md) and [remaining tests](SANDBOX_VALIDATION.md#remaining-checks). The .NET runtime has its own Windows support matrix. [Windows and .NET support](https://learn.microsoft.com/en-us/dotnet/core/install/windows#supported-versions)

## Portable builds

For a local development package, run these commands from the repository root:

```powershell
dotnet publish src/CoreRefine.App/CoreRefine.App.csproj -c Release -r win-x64 --self-contained false -o artifacts/dev-portable/framework-dependent
dotnet publish src/CoreRefine.App/CoreRefine.App.csproj -c Release -r win-x64 --self-contained true -o artifacts/dev-portable/self-contained
```

Keep the executable, DLLs, and `rules/` directory together. The framework-dependent version requires the .NET 10 Desktop Runtime. Both ZIP formats can be staged by the private repository's [manual packaging workflow](../.github/workflows/release-prep.yml).

For a verified x64 distribution, complete [Windows Sandbox validation](SANDBOX_VALIDATION.md), then pass the successful `sandbox-<id>` directory name to `sandbox/Package-Portable.ps1 -ValidatedRun <sandbox-folder-name>`. That script checks both ZIPs and writes `artifacts/portable/latest.json`, the executables, and SHA-256 sums. These beta ZIPs are unsigned. The Windows x64 installer is also unsigned.

### Runtime mode comparison (`win-x64`)

Baseline comparison staged with the exact `release-prep.yml` commands (`-c Release -r win-x64 -p:PublishSingleFile=false`, commit `a9055ee`, .NET 10 SDK):

| Metric | `framework-dependent` | `self-contained` |
|---|---|---|
| Files staged | 28 files | 423 files |
| Unpacked size | 10.24 MB | 149.42 MB |
| ZIP size | 4.35 MB | 66.30 MB |
| `runtimeconfig.json` | `"frameworks"`: `Microsoft.NETCore.App` 10.0.0, `Microsoft.WindowsDesktop.App` 10.0.0 | `"includedFrameworks"`: `Microsoft.NETCore.App` 10.0.10, `Microsoft.WindowsDesktop.App` 10.0.10 |
| Runtime prerequisite | Windows 10/11 + [.NET 10 Desktop Runtime (x64)](https://dotnet.microsoft.com/download/dotnet/10.0) | Windows 10/11 only (no pre-installed .NET runtime needed) |

**Required contents in both ZIPs**:
- `CoreRefine.App.exe`, `CoreRefine.App.dll`, `CoreRefine.Core.dll`, `CoreRefine.Diagnostics.dll`, `CoreRefine.Rules.dll`, `CoreRefine.Storage.dll`
- `rules/core-rules.v1.json` (must stay alongside the executable; `release-prep.yml` fails if missing)
- Bundled SQLite libraries (`e_sqlite3.dll`, `Microsoft.Data.Sqlite.dll`, `SQLitePCLRaw.batteries_v2.dll`, `SQLitePCLRaw.core.dll`, `SQLitePCLRaw.provider.e_sqlite3.dll`)
- `CoreRefine.App.deps.json`, `CoreRefine.App.runtimeconfig.json`, `LICENSE`, and `THIRD_PARTY_NOTICES.md`
- `self-contained` additionally bundles the .NET 10 CLR, WPF native/managed assemblies, and satellite culture directories.

**Checksum verification**:
Each staged ZIP in `release-prep.yml` and `sandbox/Package-Portable.ps1` is paired with an ASCII `<archive>.zip.sha256` file (`<SHA256>  <filename>`). Because ZIP entry timestamps vary per build, compare each downloaded ZIP against its matching `.sha256` file from the same CI run:

```powershell
$expected = (Get-Content .\CoreRefine-win-x64-framework-dependent.zip.sha256).Split(' ')[0]
$actual = (Get-FileHash .\CoreRefine-win-x64-framework-dependent.zip -Algorithm SHA256).Hash
$actual -eq $expected
```

## Installed updates

Setup installs CoreRefine for the current user in a separate CoreRefineDesktop directory. History, settings and recovery data stay outside the installation. Installed copies check at startup and every five minutes. Use **Settings → App updates → Check for updates** for an immediate check. Choose **Install and restart** after maintenance finishes. Elevated and portable copies do not check for updates.

Beta versions follow published GitHub pre-releases with a Windows feed. Stable versions use GitHub Latest. The installed version determines the channel. Use the corresponding Setup to change channels. Both use the Velopack win feed and the CoreRefineDesktop package ID.

For a private repository, sign in with GitHub CLI installed under Program Files (gh auth login for github.com), or supply COREREFINE_GITHUB_TOKEN to the process with a fine-grained token limited to this repository with Contents read access. That variable takes precedence. The updater uses GitHub API asset URLs. No shared token ships with the app.

### Publishing

Run **Publish CoreRefine** on main with the exact tag for Directory.Build.props. Include docs/releases/<tag>.md with each release. Use increasing versions such as 0.9.0-beta.1 for the next beta. Reusing a version does not trigger updates. The workflow runs tests, verifies the ZIP and full package, and publishes beta versions as pre-releases without changing Latest.

For an offline packaging check with the matching vpk tool installed, run ./tools/Package-Release.ps1 in PowerShell 7. Choose a new directory with -Output for repeat builds. Release packaging is separate from Windows Sandbox validation.
