# Beta validation

## Automated tests

The suite passes 64 automated tests covering the rule catalog, file scanning, target safety, execution and undo, SQLite history, fixture-based performance, XAML accessibility (`AccessibilityXamlTests`), and application scope/dependency metadata (`ApplicationInventoryScopeTests`). Run the suite with the [contributor quick start](../CONTRIBUTING.md#quick-start).

## Read-only host checks

On Windows 11 build 26300 x64, the beta launched and ran Quick Scan. The scan took 2.30 seconds for roughly 75,000 files. The app reached its first window in 3.50 seconds with about 171 MiB of working set. These measurements are a single-system baseline. Changing profiles and navigating to Applications preserved the selected action. No rules were eligible to apply on this build.

The render harness exercised System, Light, and Dark themes across all 15 views plus the 960×640 layout at 96 DPI (17 PNGs). A live Windows UI Automation probe on Windows 11 build 26300 x64 confirmed zero unnamed app controls, lists, or inputs across all 15 pages, zero raw `ToString()` `ListViewItem` names, logical sidebar focus order (`Home` through `Settings`, then `Advanced view`), non-focusable `ItemsControl` containers, and zero right-edge button/input clipping at 125% (`1512×800`), 150% (`1256×660`), and 200% (`936×480`) logical viewports. Read-only research confirmed examples of graphics, communication, and development cache layouts. The run did not test real cache removal, settings changes, or repairs.

## Windows Sandbox

The x64 guest on Windows 11 build 26100 passed 22 live checks. Twelve user registry rules passed write, readback, and undo. Ten cleaning rules passed on disposable fixtures, including protected files, active and recently used files, and restore. Windows refused a protected Widgets write. That rule stays preview-only.

An injected SQLite error followed by child process termination left a pending same-drive quarantine record. Reopening the database and running recovery restored the original bytes. In the restore-collision case, recovery preserved both copies. Legacy multi-string backups using the old delimiter can still require manual review.

The final guest reached the main window in 2.30 seconds, used about 143 MiB of working set three seconds later, and produced 28 layout and window captures at 96 DPI. The README screenshots came from this guest. The [Sandbox procedure](SANDBOX_VALIDATION.md) explains how to reproduce the run.

Earlier comparison runs on the same 200-file duplicate fixture measured 44–46 ms for hashing and 952–1,091 ms for full Custom Scan. The revised scan measured 33–50 ms for hashing and 873–1,083 ms for the full scan. The sample does not establish a full-scan speedup.

## Remaining checks

- Confirm visible settings behavior by Windows build and test real application cache regeneration, offline operation, and active-app handling before expanding live eligibility.
- Exercise cross-volume transfers and power loss during I/O with disposable disks. Test servicing, Store repair, and restart-dependent actions with persistent Windows state.
- Run an interactive Narrator pass at OS-level 125%, 150%, and 200% DPI scaling, plus native ARM64 smoke tests and Windows 10 diagnostics where available.
