# Windows Sandbox validation

Use an x64 Windows development machine with Windows Sandbox enabled and the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0). From the repository root:

```powershell
.\sandbox\Prepare-Sandbox.ps1
```

Open the `CoreRefine-Test.wsb` path printed by the script. The script publishes self-contained Release builds of the app and validator. For offline staging with a complete NuGet cache, pass `-RestoreSource <package-folder>`. Review `Results/validation.json` beside the configuration, then close the guest. A missing report or a report without `passed: true` is an incomplete or unsuccessful run. The guest runner has no host fallback.

The guest receives staged `Input` as read-only and a dedicated empty `Results` directory as its only writable host mapping. Networking, clipboard, printer, microphone, webcam, and vGPU sharing are disabled. The folder mapping has directory-level access. Keep it dedicated to validation output.

The guest runs the shipped catalog against disposable file fixtures and guest user settings. It checks execution gates, registry value types and readback, rollback, active and protected files, same-drive quarantine, recovery conflicts, and restart after forced process termination. It also checks startup, scan, navigation, and theme rendering. See the [latest report summary](HYBRID_VALIDATION.md) and [rule matrix](RULE_VALIDATION_MATRIX.md) for the tested scope.

For a rule review, record the exact build and rule ID, the starting state, result, and restored state. Keep reports and screenshots free of personal paths and installed application inventories before sharing.
