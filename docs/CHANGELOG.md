# Changelog

## Unreleased

## 0.9.0-beta distribution update

- Added per-user Windows x64 Setup alongside the portable ZIP. Installed builds check GitHub for updates at startup and every five minutes. Choose Install and restart in Settings when ready.

- Fixed drive-root protection in `ProtectedPaths` so drive roots are blocked regardless of the current working directory, with a test covering the active drive root (PR #1).
- Fixed the startup scan counting optional caches as routine cleanup. It now splits sizes by the rule's classification, as the full Smart Scan does, so `OptionalCleanup` locations show under Optional with the optional-cleanup note, and Review summaries no longer call them routine reclaimable.
- Completed GUI and accessibility pass across all 15 pages: added `AutomationProperties.Name` to all remaining inputs, lists, and progress bars (following PR #2), added readable `ListViewItem` automation names across all 11 `ListView`s, moved `Advanced view` to the end of sidebar tab order, made `ItemsControl` display containers non-focusable (`IsTabStop="False"` and `Focusable="False"`), added work-area clamping and responsive 125%/150%/200% viewport sizing (`MinWidth="760"`, `MinHeight="480"`), and added `AccessibilityXamlTests`.
- Gave the rows of all 16 `ItemsControl` lists readable screen-reader names, such as Smart Scan locations, maintenance options, recommendations, drives and services. Narrator previously read them as the bound object, for example `FileScanRowViewModel { RuleId = ... }` or `CoreRefine.App.ViewModels.MaintenanceOption`. `AccessibilityXamlTests` now checks every `ItemsControl`.
- Improved Applications inventory with install/package scope (`Current user`, `All users (machine)`, `Provisioned (all users)`), authoritative `AppxManifest.xml` framework/resource and forward/reverse dependency graph parsing, `InboxApplications`/`SystemApps` non-removable detection, repair/reinstall path summaries, scope/dependent filters, and explicit gated-removal notices (PR #4).
- Added the `CLN-NOTES-OBSIDIAN-023` candidate for Obsidian's `Cache` and `Code Cache` folders, with execution disabled, and a disposable fixture test for exact matching, recent files, a running app, excluded user data and restore. Catalog `2026.12.5` has 49 rules.
- Added Material 3 theming with three switchable light/dark color palettes, restyled pages, application icons, and [UI_GUIDELINES.md](UI_GUIDELINES.md) (PR #5).
- Made default PC care easier to understand with a guided Check-up view and drill-down pages, startup app insights (icon, real name, measured impact, suggestion), and toggling startup apps on/off from CoreRefine with undo (PR #9).
- Added fixed small (200-file) and large (2,000-file) Quick vs. Custom scan performance benchmarks with identical measurement boundaries (`PerformanceBenchmarkTests`) and recorded the Release timing baseline in [SANDBOX_VALIDATION.md](SANDBOX_VALIDATION.md).
- Added the `CLN-NOTES-NOTION-024` candidate for Notion Desktop's `Cache` and `Code Cache` folders (`%APPDATA%\Notion`), with execution disabled, and a disposable fixture test (`NotionCacheRuleTests`) covering exact matching, 72-hour age and running-app gates, excluded offline/session user data, and quarantine restore. Catalog `2026.12.6` has 50 rules.
- Documented the `framework-dependent` vs. `self-contained` portable package comparison (file counts, unpacked/ZIP sizes, required contents, runtime prerequisites, and SHA-256 checksum verification) in [COMPATIBILITY.md](COMPATIBILITY.md).
- Added 12 safe, reversible HKCU WinUtil-style tweak candidates to Declutter Windows (End Task on taskbar, Show Hidden Files, Launch to This PC, Left-align Taskbar, Hide Task View, Disable Aero Shake, Disable Feedback prompts, Disable Lock Screen tips, Disable Windows tips, Dark Mode, Disable Transparency Effects, and Disable Sticky Keys 5x Shift prompt) as preview-only `DocumentedCandidate` rules with automated validation and in-memory rollback tests (`WinUtilTweaksPackTests`). Catalog `2026.12.7` has 62 rules.

## 0.9.0-beta

- Removed exact tested-build checks and repeated build notices. Routine actions start from the explicit selection.
- Added DISM and SFC with progress, elapsed time, estimates when available, and displayed Windows output. Added uninstall-safe targeted registry value removal with Recovery undo.
- Added more scoped cleaners and application and system icons to the maintenance and startup lists.
- Added permanent deletion for selected quarantine copies. Recovery keeps the deletion record and protects the file's original location.
- Let previously validated, reversible user-level actions run on newer compatible Windows builds after a compatibility warning. Added evidence to previews and Windows Settings shortcuts for applicable manual operations.
- Restricted system utilities to fixed commands and arguments and added a read-only system-volume diagnostic handler.
- Added a guided scan, review, confirmation, apply, verification, and undo flow. Selections persist across relevant views and profiles during a session.
- Expanded the rule catalog to 48 entries. Twenty-two user-scope rules passed isolated execution and undo checks on build 26100. The other rules remain inspection or preview only.
- Added application filters, installer-reported size and date, supported Windows Settings links, and task-oriented maintenance profiles.
- Added conflict-aware registry undo, operation-scoped quarantine history, and verification after a forced interruption. Recovery preserves uncertain or colliding copies for manual review.
- Improved duplicate hashing without dropping full content verification. Added a stable local portable build path with SHA-256 checksums.
- Added contributor setup, collaboration templates, and cleaned up the validation and packaging documentation.

## 0.8.0-alpha

- Separated routine cleanup estimates from optional caches, including shader caches. Removed duplicate reference bias and suppressed double-counting across catalog paths.
- Added detached ECDSA P-256 catalog verification, broken shortcut inspection, optional-feature diagnostics, an evidence-based repair wizard, and failure recovery journaling.
- Expanded the catalog to 38 research candidates with live execution disabled.

## Earlier alpha builds

- Added the WPF shell, typed remediation pipeline, rule validator, and SQLite history.
- Added Quick, Deep, and Custom scans, app and startup inventory, storage analysis, duplicate detection, and quarantine. Added Windows Update, gaming, and targeted registry diagnostics.
- Introduced x64 and ARM64 package staging, virtualized list views, and synthetic performance tests.
