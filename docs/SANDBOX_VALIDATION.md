# Windows Sandbox validation

Use an x64 Windows development machine with Windows Sandbox enabled and the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0). From the repository root:

```powershell
.\sandbox\Prepare-Sandbox.ps1
```

Open the `CoreRefine-Test.wsb` path printed by the script. The script publishes self-contained Release builds of the app and validator. For offline staging with a complete NuGet cache, pass `-RestoreSource <package-folder>`. Review `Results/validation.json` beside the configuration, then close the guest. A missing report or a report without `passed: true` is an incomplete or unsuccessful run. The guest runner has no host fallback.

The guest receives staged `Input` as read-only and a dedicated empty `Results` directory as its only writable host mapping. Networking, clipboard, printer, microphone, webcam, and vGPU sharing are disabled. The folder mapping has directory-level access. Keep it dedicated to validation output.

The guest runs the shipped catalog against disposable file fixtures and guest user settings. It checks execution gates, registry value types and readback, rollback, active and protected files, same-drive quarantine, recovery conflicts, and restart after forced process termination. It also checks startup, scan, navigation, and theme rendering. See the results and limitations below and the [rule matrix](RULE_VALIDATION_MATRIX.md) for the supported operations.

For a rule review, record the exact build and rule ID, the starting state, result, and restored state. Keep reports and screenshots free of personal paths and installed application inventories before sharing.

## Validation results

The render test checks all app pages, the Review page in all six theme combinations, repair progress in light and dark, and the minimum layout. The host smoke test uses a dedicated history database and previews maintenance. Synthetic cleaning, permanent quarantine deletion, and registry tests run in Windows Sandbox.

Earlier build 26100 runs verified 12 user registry actions, 14 cleaners, read-only CHKDSK, and recovery after forced termination following a journal failure. Windows refused the protected Widgets write. A DISM analysis probe did not finish within two minutes in the isolated guest. System repairs can require Windows Update, a repair source, or a restart.

The maintenance update expanded the guest cleaning suite to 20 rules. It checks targeted registry removal, stale review refusal, and Undo. The separate SFC probe captured 101 percentages and a remaining-time estimate. Windows returned exit code zero while reporting unresolved corruption and asking for a restart. CoreRefine treats that finding as requiring review.

A wider UI Automation pass from the contributor update checked accessible labels and focus order across 15 pages and inspected 125%, 150%, and 200% logical viewport constraints. Narrator at those actual display scaling settings remains a separate test.

## Remaining checks

- Verify servicing with Windows Update or an approved repair source and check outcomes after restart on a persistent test machine.
- Exercise cross-volume transfers and power loss during file moves. Continue testing real app cache regeneration and signed-in and offline behavior.
- Verify native ARM64 and Windows 10 behavior on corresponding systems. Verify the Windows Settings handoffs where Windows versions expose different controls.
