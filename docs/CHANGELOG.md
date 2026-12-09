# CoreRefine Changelog

## v0.9.0-beta hybrid validation update

- Added a selected-actions tray shared across review profiles, Clean and Declutter Windows. Confirmation lists eligible changes and counts preview-only selections.
- Added installer-reported size and date to Applications, sorting on both, and a Windows Settings link for eligible Store packages.
- Added four inspection-only candidates for NuGet plugins and JetBrains, Android Studio and Docker Desktop logs. The 22 already enabled rules retain their build restriction.
- Verified selected-action preview on the host and in Sandbox. Added forced process termination after an injected quarantine journal failure and verified same-drive recovery.
- Added stable `artifacts/portable/latest/` output with both portable variants, SHA-256 and build metadata. Earlier local builds are retained.

## v0.9.0-beta follow-up

- Restricted the 22 already enabled rules to live execution on Windows build 26100. Diagnostics and preview remain available within each rule's compatibility range.
- Preserved individual Apply results and the complete rule list. Completion counts verified, skipped and needs-review outcomes separately.
- Scoped file undo to the whole operation manifest. Registry undo preserves later edits and sends legacy backups without expected-value evidence to manual review when the current value differs from the backup.
- Added application review filters, scoped storage estimates, and Windows Settings shortcuts. Duplicate hashing now reuses its open handle for hard-link inspection and keeps full SHA-256 verification.
- Added comparable full scan and hashing measurements, current guest screenshots, and a local index for both portable packages.

## [0.9.0-beta] - 2026-12-09
### Added
- Completed end-to-end **Scan -> Review -> Select -> Confirm -> Apply -> Verify -> Recover** maintenance workflow with explicit authorization dialog, live pipeline execution, genuine post-execution registry/quarantine verification, and per-operation `OperationRecoveryService.UndoOperationAsync`.
- Added 6 researched HKCU rules (`DEB-START-RECS-005`, `DEB-TASKBAR-SEARCH-006`, `DEB-EXPLORER-EXT-007`, `PRI-ADVERTISING-ID-001`, `PRI-TAILORED-EXP-002`, `PRI-APP-TRACKING-003`), expanding catalog to 44 rules.
- Organized **Declutter Windows** into plain-language categories (`Windows Recommendations`, `Privacy`, `Start Menu and Taskbar`, `Background Activity`, `Gaming`, `Advanced Settings`) with expandable technical details.
- Added Application filtering, sorting, detail panel, and `SHLoadIndirectString` Appx display name resolution; surfaced `RepairWizardService` plans in **System Repair** and pending quarantine reconciliation (`QuarantineService.ReconcilePendingEntryAsync`) in **Recovery**.
- Added `--verify-render` automated 17-view UI verification mode and expanded xUnit test suite to 40 passing tests.

### Validated & Fixed
- **Promoted 22 of 44 rules to `ProductionReady` (`executionEnabled: true`)** after passing end-to-end execution, verification, and undo inside Windows Sandbox (Windows 11 24H2 build 26100.0): 12 HKCU Gaming/Debloat/Privacy/StorageSense rules and 10 user-space cleaning rules.
- Fixed `OsEnvironmentInfo.IsManagedDevice` so Windows Sandbox's built-in Windows Update policy key only guards `WindowsUpdate` rules instead of falsely blocking unrelated HKCU user preferences.
- Fixed `SafePipelineServices` and `RegistryDiagnosticsService` target deduplication and credential-skip accounting; fixed `CLN-GAM-LAUNCHERS-009` least-privilege `%LOCALAPPDATA%` path scoping; fixed `<Run>` `TwoWay` read-only crashes in `MainWindow.xaml` and dark/light `ListView` styling.
- Confirmed Windows 11 `UCPD.sys` blocks programmatic `TaskbarDa` writes; `DEB-WIDGETS-COPILOT-003` and all elevated/servicing rules (`WUP-*`, `REP-*`) remain safely disabled (`executionEnabled: false`).

## [0.8.0-alpha] - 2026-12-07
### Fixed
- Separated `RecommendedBytes` (`VerifiedDisposable` / `RegenerableCache`) from `OptionalBytes` (`OptionalCleanup`, e.g., 28.46 GB `NVIDIA\DXCache`) so GPU shader caches no longer inflate routine Quick Scan cleanup totals.
- Removed age-based `IsOriginalReference` bias from `DuplicateFileAnalyzer`; identical files are now presented symmetrically (`CandidateIndex`) so users decide which copies to keep.
- Added canonical path deduplication (`seenPaths`) in `AdvancedSystemScanner` to prevent multi-rule directory double-counting.

### Added
- `RuleCatalogAuthenticator` (ECDSA P-256 detached signature verification for external rule distribution).
- `ShellLinkInspector` (zero-COM MS-SHLLINK `.lnk` broken shortcut detector), `SystemExtensionsProbe` (`Win32_OptionalFeature` + manual AppData leftover review), and `RepairWizardService` (evidence-based troubleshooting plans).
- `WindowsRegistryWriter`, SQLite operation journaling (`InProgress` -> `Completed` / `PartialFailure` / `Interrupted` / `RolledBack`), and multi-target partial-failure rollback.
- Expanded rule catalog to 38 rules (multi-profile browsers, Riot Games, Intel ShaderCache, Zoom, Rust Cargo, Go, Gradle, Blender, DaVinci Resolve, Thumbnails, `netsh winsock reset`, `chkdsk /scan`, `GlobalUserDisabled`).
- Custom `corerefine.ico` asset, `RULE_VALIDATION_MATRIX.md`, and expanded xUnit test suite.

## [0.6.0-alpha] - 2026-12-07
### Added
- **Phase 2 (Scanner & Quarantine):** `AdvancedSystemScanner` supporting Quick, Deep, and Custom scans with bounded concurrency, progress reporting, cancellation, and exclusions; `ApplicationInventoryCollector` (Win32, AppX, Gaming launchers, Dev tools); `FileClassifier` guarding cloud placeholders, hard links (`GetFileInformationByHandle`), and running process locks; 3-stage `DuplicateFileAnalyzer`; `QuarantineService` with same-volume space accounting and restore support.
- **Phase 3 (Debloat, Gaming & Startup):** `StartupManagerProbe` (`HKCU`/`HKLM` `Run`, `RunOnce`, `StartupApproved`, Startup folders); `GamingDiagnosticsService` (`powrprof.dll` active power plan, GPU DriverDesc, Game Mode/Game DVR/`ms-gamingoverlay` mismatch check); expanded Debloat rule catalog.
- **Phase 4 (Windows Update & Repair):** `WindowsUpdateDiagnosticsService` (4 pending-reboot markers, pause expiry check, `WindowsUpdateClient/Operational` event log reader, error-code correlation); `DebloaterRecoveryService`; `AllowlistedCommandRunner` (`System32` allowlist + servicing mutex).
- **Phase 5 (Registry, Storage & Snapshots):** `RegistryDiagnosticsService` (targeted audit + orphaned uninstall check); `StorageAnalysisResult` & dedicated **Storage Analysis** UI view; `SystemSnapshotService` & SQLite schema v2 (`scan_history`, `quarantine_manifest`, `system_snapshots`); rule schema v1.1 with 23 researched rules and SHA-256 verification.
- **Phase 6 (UI, Packaging & Testing):** Virtualized WPF-UI views across all 12 navigation sections, manual `release-prep.yml` staging workflow (`win-x64` / `win-arm64`), expanded xUnit test suite, and benchmark measurements.

## [0.1.0-alpha] - 2026-12-07
### Added
- Initial Phase 1 foundation: `.NET 10` solution, 8-stage `RemediationPipeline`, `SafetyValidator`, `SafeFileScanner`, `SqliteOperationHistoryStore`, initial WPF-UI shell, and 19 passing tests.
