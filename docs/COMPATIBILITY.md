# Compatibility and portable builds

| Platform | Beta status |
|---|---|
| Windows 11 24H2, build 26100, x64 | Validated for 22 eligible user-scope rules, subject to per-rule safety checks and confirmation. |
| Other Windows 11 builds | Scanning and preview where a rule's requirements are met. Live catalog changes stay gated. |
| Windows 10 22H2, build 19045 | Diagnostics target. Dedicated desktop and diagnostics testing is still open. |
| Windows ARM64 | CI stages native packages. Startup, scan, and recovery still need validation on ARM64 hardware. |

Packaged app removal and system repairs involving Windows servicing remain gated. The [rule matrix](RULE_VALIDATION_MATRIX.md) records the evidence by operation. See the [validation summary](HYBRID_VALIDATION.md#remaining-checks) for current limitations.

## Portable builds

For a local development package, run these commands from the repository root:

```powershell
dotnet publish src/CoreRefine.App/CoreRefine.App.csproj -c Release -r win-x64 --self-contained false -o artifacts/dev-portable/framework-dependent
dotnet publish src/CoreRefine.App/CoreRefine.App.csproj -c Release -r win-x64 --self-contained true -o artifacts/dev-portable/self-contained
```

Keep the executable, DLLs, and `rules/` directory together. The framework-dependent version requires the .NET 10 Desktop Runtime. Both ZIP formats can be staged by the private repository's [manual packaging workflow](../.github/workflows/release-prep.yml).

For a verified x64 distribution, complete [Windows Sandbox validation](SANDBOX_VALIDATION.md), then pass the successful `sandbox-<id>` directory name to `sandbox/Package-Portable.ps1 -ValidatedRun <sandbox-folder-name>`. That script checks both ZIPs and writes `artifacts/portable/latest.json`, the executables, and SHA-256 sums. These beta ZIPs are unsigned. Installer distribution and signing are tracked in the [roadmap](ROADMAP.md).
