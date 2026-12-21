# Development roadmap

CoreRefine is in beta. Use the [validation summary](SANDBOX_VALIDATION.md) for current evidence and file a focused issue for each task. Tasks marked **Maintainer review** touch system state, safety boundaries, or recovery and need isolated evidence before any eligibility change.

| Area | Next task | Review |
|---|---|---|
| GUI and accessibility | **Completed** (pending live Narrator/OS-DPI sign-off): all 15 pages have UIA labels, readable `ListViewItem` names, logical sidebar tab order (`Home` through `Settings`, then `Advanced view`), non-focusable `ItemsControl` containers, and responsive layout verified at 125%, 150%, and 200% logical viewports with automated XAML accessibility tests. | Completed |
| Cleaning coverage | **Completed (pattern & fixtures)**: `CLN-NOTES-OBSIDIAN-023` (`ObsidianCacheRuleTests`) and `CLN-NOTES-NOTION-024` (`NotionCacheRuleTests`) verify exact matching, 72-hour age and running-app gates, excluded user data, and quarantine restore with execution disabled. Additional app caches can follow the same pattern. | Completed (ongoing for new apps) |
| Windows debloating | Compare visible Start or taskbar behavior before apply and after undo on build 26100. Record setting-level evidence. | Maintainer review |
| Application management | **Read-only scope & authoritative metadata complete**: surfaces `Current user` / `All users` / `Provisioned` scope, `AppxManifest.xml` framework/resource flags, `InboxApplications`/`SystemApps` non-removable status, reverse-dependency counts and dependents, and repair/reinstall path availability with scope/dependent filters. Live in-app removal stays gated pending isolated VM removal and reinstall validation. | Maintainer review for live removal |
| Gaming | Document shader-cache rebuild, network needs, and stutter on a disposable profile. Keep GPU caches optional. | Maintainer review for cleanup |
| Windows Update and repair | Capture before/after servicing state and restart behavior for one existing repair plan on a persistent test system. | Maintainer review |
| Recovery and reliability | Test quarantine and restore across two disposable volumes, including interruption and destination conflicts. | Maintainer review |
| Compatibility | Record startup, scan, and preview results on Windows 10 22H2 or native Windows ARM64, using the current compatibility gates. | Good first task with suitable hardware |
| Performance | **Completed**: fixed small (200-file) and large (2,000-file) Quick vs. Custom scan benchmarks with identical measurement boundaries added to `PerformanceBenchmarkTests` and recorded in [SANDBOX_VALIDATION.md](SANDBOX_VALIDATION.md). Next optional optimization: skip host-wide shortcut/leftover sweeps during targeted Custom folder scans (~3.45 s fixed overhead). | Completed |
| Packaging | **Completed (portable comparison)**: `framework-dependent` (28 files, 10.24 MB unpacked / 4.35 MB ZIP) vs. `self-contained` (423 files, 149.42 MB unpacked / 66.30 MB ZIP) contents, runtime prerequisites, and SHA-256 verification documented in [COMPATIBILITY.md](COMPATIBILITY.md#runtime-mode-comparison-win-x64). Velopack Setup and the portable ZIP now ship together on Windows x64. Authenticode signing remains open. | Completed |

See the [feature comparison](FEATURE_COMPARISON.md) for research gaps and the [changelog](CHANGELOG.md) for completed milestones.
