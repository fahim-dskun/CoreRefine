# Windows Sandbox validation

From the repository root on a Windows x64 development machine with Windows Sandbox enabled, run:

```powershell
.\sandbox\Prepare-Sandbox.ps1
```

The script builds self-contained Release binaries and prints the path to a new `CoreRefine-Test.wsb`. For an offline staging build with cached dependencies, pass `-RestoreSource "$env:USERPROFILE\.nuget\packages"`. Open the generated configuration. After the checks finish, read `Results\validation.json` beside it. A missing report means the guest run is incomplete or failed before reporting. Close the Sandbox when finished.

Windows Sandbox gets two mappings per run. `Input` contains only staged binaries and the guest runner and is mounted read-only. The empty `Results` directory is the sole writable host mapping. It receives a JSON report, a progress log and application screenshots. Windows Sandbox folder mappings grant directory-level access, so the mapping itself has no byte quota or file allowlist. Networking, clipboard, printer, microphone, webcam and vGPU sharing are disabled. The runner copies the binaries to guest-local storage before launching them. Setup and launch failures stop validation.

The guest verifies enabled rules are marked ProductionReady, exercises the existing live rule suite, and checks synthetic file safety, registry readback and conflict-aware undo. It then measures startup and captures visible window and rendered-layout evidence. Full servicing, behavioral verification of each Windows setting, real-app cache compatibility, abrupt process termination, cross-volume transfers, Narrator and scaling beyond 100% require separate testing.

The current beta follow-up passed 43 Release tests and the guest suite on build 26100. There are 11 visible window captures and 17 rendered images, including System, Dark at 960×640 and Light with a selected-rule preview. The native guest window reported 96 DPI. Startup was 2.19 s, with 141 MiB working set and 64 MiB private memory at three seconds. The two-second idle sample observed 0 ms of process CPU time.

On the same 200-file fixture, three runs before the duplicate change measured 46, 44 and 46 ms for hashing and 1,091, 970 and 952 ms for the full Custom Scan. Three final runs measured 37, 50 and 33 ms for hashing and 1,057, 1,083 and 873 ms for the full scan. The earlier 48 ms and roughly one-second numbers align with different measurement scopes. These short runs show that hashing accounts for a small part of scan time. The full scan also inventories applications and startup items and looks for leftovers and broken shortcuts. No full-scan speedup is established.

On December 9, 2026, the synthetic checks passed on Windows 11 24H2 (build 26100). The Overview rendered at its default size and showed that read-only diagnostics had completed. The first successful run measured 2.3 seconds to the main window and about 144 MiB of working set three seconds later.

A follow-up run on the same Windows build passed the journal migration and failure checks. The test preserved the restored status and timestamp of a legacy manifest entry and confirmed that both kinds of pending transfer remained visible after a failed final update.

Registry verification uses a fresh synthetic HKCU key created and removed inside the guest. It compares value types and exact serialized values after restoration, including multi-strings containing the old display delimiter. It also verifies disabled rules and incomplete backups cannot write, and checks that a forced partial write rolls back and that a forced restore failure is reported. Historical multi-string backups still use their original delimiter format and may be ambiguous. Production registry targets, concurrent edits, and cleanup of keys created by a rule remain outside this evidence.

Quarantine and restore now write a pending record to the SQLite manifest before moving a file. The Recovery view lists pending entries first and shows both paths for inspection. If a transfer fails or the app stops before it finalizes the record, inspect those paths and verify the contents before taking any recovery action. A file at either path may have been recreated, and a cross-volume move may have left both paths populated. Pending records stay visible for review. The guest checks schema migration and injects SQLite failures after each move to verify that the content and pending records survive a failed final update. Abrupt process termination and cross-volume behavior still need separate validation.

The duplicate analyzer reads partial hashes and then full content for surviving candidates. The current synthetic benchmark intentionally puts all 200 files into two repeated-content groups, so it exercises the full-hash path heavily. Measure comparable workloads before attributing a timing change to a regression.

The rule-specific user temp test loads the shipped catalog and resolves the original path template against a disposable guest profile. It checks the shipped execution gate, explicit pipeline approval, the age cutoff, path verification, same-drive accounting, and restore. Only a guest-test copy of the rule is enabled in memory. Each multi-target synthetic registry rule is also checked for current-state evidence from both targets.

The desktop smoke test covers Home, Quick Scan, individual profile selection, Dark theme switching, and the profile layout near the minimum window size. The earlier Dec 9 guest run opened the main window in 2.20 seconds and used about 138 MiB of working set three seconds later.

### Final v0.9.0-beta End-to-End Validation (`Windows 11 24H2 build 26100.0`)

A subsequent Windows Sandbox validation pass executed end-to-end live workflows against the 44-rule catalog:
- **12 promoted HKCU registry rules** (`GAM-MODE-001`, `GAM-DVR-002`, `DEB-SEARCH-BING-001`, `DEB-CONTENT-SILENT-002`, `DEB-START-RECS-005`, `DEB-TASKBAR-SEARCH-006`, `DEB-EXPLORER-EXT-007`, `PRI-ADVERTISING-ID-001`, `PRI-TAILORED-EXP-002`, `PRI-APP-TRACKING-003`, `OPT-STORAGE-SENSE-001`, `REG-BG-APPS-AUDIT-002`) passed live execution, post-execution native registry verification, and `OperationRecoveryService.UndoOperationAsync` restoration.
- **`DEB-WIDGETS-COPILOT-003` kernel guard confirmed:** Writing `TaskbarDa` triggered `UnauthorizedAccessException` due to Windows 11's `UCPD.sys` UserChoice Protection Driver; the rule cleanly aborted without partial side effects and remains disabled (`executionEnabled: false`).
- **10 user-space cleaning rules** (`CLN-TEMP-USER-001`, `CLN-DUMP-CRASH-003`, `CLN-BRW-CHROME-004`, `CLN-BRW-EDGE-005`, `CLN-BRW-BRAVE-006`, `CLN-BRW-OPERA-007`, `CLN-BRW-FIREFOX-008`, `CLN-GAM-LAUNCHERS-009`, `CLN-COM-APPS-010`, `CLN-GAM-RIOT-013`) passed disposable profile cleanup (including wildcard Firefox `cache2`), active/recent file preservation, `Login Data` credential protection, and full quarantine restoration.
- **Quarantine reconciliation:** Interrupted `QuarantinePending` transfers resolve safely to `Active`, while `RestorePending` collisions preserve both copies without data loss.
- **UI render verification (`CoreRefine.App.exe --verify-render`):** Captured 17 PNGs inside Windows Sandbox (`7,171 ms` pass) covering all navigation views, Dark mode at minimum `960x640`, and Light mode (`1280x820`). All 40 xUnit automated tests passed in Release (`0 warnings, 0 errors`), and the host benchmark completed a 75,273-file Quick Scan in `1,750 ms` (`149 MB` test working set).
