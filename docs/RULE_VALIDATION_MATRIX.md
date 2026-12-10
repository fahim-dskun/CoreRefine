# CoreRefine Rule Validation Matrix

> **Version:** `0.9.0-beta` • **Catalog:** `2026.12.3` (`schemaVersion: 1.1`, 49 rules: **22 enabled / ProductionReady**, **27 inspection or preview only**)
> **Safety Policy:** No rule is promoted to `ProductionReady` (`executionEnabled: true`) unless its execution handler, verification step, and recovery/rollback procedure have been verified inside an isolated Windows Sandbox or VM environment without weakening system security protections.

**Sandbox validation summary (`Windows 11 24H2 build 26100.0`):**

The four new developers' cache and diagnostic-folder candidates are inspection only. No live eligibility was added in this cycle.

| Candidate | Scope | Why it stays inspection only |
|---|---|---|
| `CLN-DEV-NUGET-PLUGIN-019` | NuGet plugin cache | Plugin and offline restore behavior after cleanup has not been checked |
| `CLN-DEV-JETBRAINS-LOG-020` | JetBrains log subfolders | Logs and thread dumps can be needed for active support cases |
| `CLN-DEV-ANDROID-LOG-021` | Android Studio log subfolders | IDE releases and custom system paths can vary |
| `CLN-DEV-DOCKER-LOG-022` | Docker Desktop host log folder | Logs can be needed for active startup and networking investigations |

`CLN-NOTES-OBSIDIAN-023` covers Obsidian's `Cache` and `Code Cache` folders with execution disabled. `ObsidianCacheRuleTests` builds a disposable copy of the `%APPDATA%\obsidian` layout and checks that only the two cache folders match, that files changed in the last 72 hours and a running app are skipped, and that `obsidian.json`, IndexedDB, Local Storage, the downloaded `*.asar` package and vault files stay byte-identical. A test-only promotion of the rule quarantines just the aged cache files and restores them. Cache rebuild in a real Obsidian install and offline behavior for remote images in notes have not been checked.

All 22 execution-enabled catalog entries now specify build `26100` as their live validation scope. The **Supported Windows** column describes intended diagnostics and review compatibility. Live execution outside build 26100 is blocked, including on later builds. Registry evidence covers write, readback and undo. It does not establish every Windows UI effect. Cache tests use synthetic paths and contents. They do not establish compatibility with every installed app release.
- **22 user-scope rules promoted (`ProductionReady`):** 12 HKCU configuration rules and 10 user-space cleaning rules passed end-to-end live execution, post-execution verification, and full undo/quarantine restoration inside Windows Sandbox (`validation.json`: `passed: true`, 2,193 ms suite execution).
- **`DEB-WIDGETS-COPILOT-003` kept disabled (`UCPD.sys` Finding):** Windows 11's kernel-mode UserChoice Protection Driver (`UCPD.sys`) blocks non-whitelisted modification of `HKCU\...\Explorer\Advanced\TaskbarDa` with `UnauthorizedAccessException`. CoreRefine safely aborts with zero partial mutations and does not disable `UCPD.sys`.
- **Elevated / servicing / unvalidated rules kept disabled (`executionEnabled: false`):** Windows Update cache resets (`WUP-*`), DISM/SFC/Winsock/Store/chkdsk (`REP-*`), elevated Windows temp/shader caches, and optional developer/creative caches need applicable servicing state, real-app cache coverage or verified recovery before live activation.

| Rule ID | Research Sources | Supported Windows | Execution Handler | Risk | Recovery | Sandbox / Test Status | Production Ready |
| :--- | :--- | :--- | :--- | :--- | :--- | :--- | :--- |
| `CLN-TEMP-USER-001` | Microsoft Learn | Win 10 19045+, Win 11 | `QuarantineClassifiedFiles` | Low | Quarantine restore | Sandbox passed (48h filter, restore verified) | **Yes (`Enabled`)** |
| `CLN-DUMP-CRASH-003` | Microsoft Learn (WER) | Win 10 19045+, Win 11 | `QuarantineClassifiedFiles` | Low | Quarantine restore | Sandbox passed (168h filter, restore verified) | **Yes (`Enabled`)** |
| `CLN-BRW-CHROME-004` | Chromium Docs | Win 10 19045+, Win 11 | `QuarantineClassifiedFiles` | Low | Quarantine + process lock | Sandbox passed (`Login Data` preserved, restore ok) | **Yes (`Enabled`)** |
| `CLN-BRW-EDGE-005` | Microsoft Learn | Win 10 19045+, Win 11 | `QuarantineClassifiedFiles` | Low | Quarantine + process lock | Sandbox passed (`Login Data` preserved, restore ok) | **Yes (`Enabled`)** |
| `CLN-BRW-BRAVE-006` | Brave Support | Win 10 19045+, Win 11 | `QuarantineClassifiedFiles` | Low | Quarantine + process lock | Sandbox passed (`Login Data` preserved, restore ok) | **Yes (`Enabled`)** |
| `CLN-BRW-OPERA-007` | Opera Docs | Win 10 19045+, Win 11 | `QuarantineClassifiedFiles` | Low | Quarantine + process lock | Sandbox passed (`Login Data` preserved, restore ok) | **Yes (`Enabled`)** |
| `CLN-BRW-FIREFOX-008` | Mozilla Support | Win 10 19045+, Win 11 | `QuarantineClassifiedFiles` | Low | Quarantine + process lock | Sandbox passed (wildcard `cache2`, restore ok) | **Yes (`Enabled`)** |
| `CLN-GAM-LAUNCHERS-009` | EA / Ubisoft Help | Win 10 19045+, Win 11 | `QuarantineClassifiedFiles` | Low | Quarantine + process lock | Sandbox passed (`%LOCALAPPDATA%` scoped, saves safe) | **Yes (`Enabled`)** |
| `CLN-COM-APPS-010` | Microsoft Learn, Discord | Win 10 19045+, Win 11 | `QuarantineClassifiedFiles` | Low | Quarantine + process lock | Sandbox passed (`Login Data` preserved, restore ok) | **Yes (`Enabled`)** |
| `CLN-GAM-RIOT-013` | Riot Support | Win 10 19045+, Win 11 | `QuarantineClassifiedFiles` | Low | Quarantine + process lock | Sandbox passed (quarantine + restore ok) | **Yes (`Enabled`)** |
| `GAM-MODE-001` | ElevenForum | Win 10 19045+, Win 11 | `SetRegistryDword` | Low | SQLite snapshot undo | Sandbox passed (apply + verify + undo ok) | **Yes (`Enabled`)** |
| `GAM-DVR-002` | ElevenForum, r/Windows11 | Win 10 19045+, Win 11 | `SetRegistryDword` | Low | Multi-key snapshot undo | Sandbox passed (apply + verify + undo ok) | **Yes (`Enabled`)** |
| `DEB-SEARCH-BING-001` | Win11Debloat, MS CSP | Win 10 19045+, Win 11 | `SetRegistryDword` | Low | SQLite snapshot undo | Sandbox passed (apply + verify + undo ok) | **Yes (`Enabled`)** |
| `DEB-CONTENT-SILENT-002` | Win11Debloat, MS CSP | Win 10 19045+, Win 11 | `SetRegistryDword` | Low | 3-key snapshot undo | Sandbox passed (apply + verify + undo ok) | **Yes (`Enabled`)** |
| `DEB-START-RECS-005` | Win11Debloat, ElevenForum | Win 11 22621+ | `SetRegistryDword` | Low | SQLite snapshot undo | Sandbox passed (apply + verify + undo ok) | **Yes (`Enabled`)** |
| `DEB-TASKBAR-SEARCH-006` | ElevenForum, MS Learn | Win 11 22000+ | `SetRegistryDword` | Low | SQLite snapshot undo | Sandbox passed (apply + verify + undo ok) | **Yes (`Enabled`)** |
| `DEB-EXPLORER-EXT-007` | ElevenForum, Win11Debloat | Win 10 19045+, Win 11 | `SetRegistryDword` | Low | SQLite snapshot undo | Sandbox passed (apply + verify + undo ok) | **Yes (`Enabled`)** |
| `PRI-ADVERTISING-ID-001` | MS Learn Privacy CSP | Win 10 19045+, Win 11 | `SetRegistryDword` | Low | SQLite snapshot undo | Sandbox passed (apply + verify + undo ok) | **Yes (`Enabled`)** |
| `PRI-TAILORED-EXP-002` | MS Learn Privacy CSP | Win 10 19045+, Win 11 | `SetRegistryDword` | Low | SQLite snapshot undo | Sandbox passed (apply + verify + undo ok) | **Yes (`Enabled`)** |
| `PRI-APP-TRACKING-003` | Win11Debloat, ElevenForum | Win 10 19045+, Win 11 | `SetRegistryDword` | Low | SQLite snapshot undo | Sandbox passed (apply + verify + undo ok) | **Yes (`Enabled`)** |
| `OPT-STORAGE-SENSE-001` | Microsoft Learn | Win 10 19045+, Win 11 | `SetRegistryDword` | Low | SQLite snapshot undo | Sandbox passed (apply + verify + undo ok) | **Yes (`Enabled`)** |
| `REG-BG-APPS-AUDIT-002` | Microsoft Learn | Win 10 19045+, Win 11 | `SetRegistryDword` | Low | SQLite snapshot undo | Sandbox passed (apply + verify + undo ok) | **Yes (`Enabled`)** |
| `DEB-WIDGETS-COPILOT-003` | ElevenForum, Win11Debloat | Win 11 22000+ | `SetRegistryDword` | Low | Snapshot restore | **Blocked by `UCPD.sys`** (`UnauthorizedAccessException`) | No (`Disabled`) |
| `DEB-CTX-CLASSIC-004` | ElevenForum, Win11Debloat | Win 11 22000+ | `ReadOnlyInspection` | Low | Delete CLSID key | Read-only probe only | No (`Disabled`) |
| `CLN-TEMP-WIN-002` | Microsoft Learn | Win 10 19045+, Win 11 | `QuarantineClassifiedFiles` | Low | Quarantine restore | Requires elevation (`%SystemRoot%\Temp`) | No (`Disabled`) |
| `CLN-DEV-TOOLS-011` | Microsoft Learn, npm | Win 10 19045+, Win 11 | `QuarantineClassifiedFiles` | Low | Quarantine restore | Pending dev-tool profile validation | No (`Disabled`) |
| `CLN-MEDIA-OFFICE-012` | Adobe, OBS Wiki | Win 10 19045+, Win 11 | `QuarantineClassifiedFiles` | Low | Quarantine restore | Pending media-app validation | No (`Disabled`) |
| `CLN-COM-ZOOM-015` | Zoom Support | Win 10 19045+, Win 11 | `QuarantineClassifiedFiles` | Low | Quarantine restore | Pending Zoom profile validation | No (`Disabled`) |
| `CLN-DEV-POLYGLOT-016` | Cargo, Go, Gradle Docs | Win 10 19045+, Win 11 | `QuarantineClassifiedFiles` | Low | Quarantine restore | Pending toolchain validation | No (`Disabled`) |
| `CLN-CREATIVE-VFX-017` | Blender, Blackmagic | Win 10 19045+, Win 11 | `QuarantineClassifiedFiles` | Low | Quarantine restore | Pending VFX cache validation | No (`Disabled`) |
| `CLN-NOTES-OBSIDIAN-023` | Obsidian Help, Electron, Chromium | Win 10 19045+, Win 11 | `QuarantineClassifiedFiles` | Low | Quarantine restore | Disposable fixture test passed; real-app cache rebuild unchecked | No (`Disabled`) |
| `CLN-DX-SHADER-004` | Microsoft Learn | Win 10 19045+, Win 11 | `ReadOnlyInspection` | Moderate | Driver auto-rebuild | Read-only optional inspection | No (`Disabled`) |
| `CLN-DX-INTEL-014` | Intel Support | Win 10 19045+, Win 11 | `ReadOnlyInspection` | Moderate | Driver auto-rebuild | Read-only optional inspection | No (`Disabled`) |
| `CLN-DO-CACHE-005` | Microsoft Learn | Win 10 19045+, Win 11 | `ReadOnlyInspection` | Low | Auto-rebuild | Requires elevated DeliveryOptimization svc | No (`Disabled`) |
| `CLN-WIN-THUMB-018` | Microsoft Learn | Win 10 19045+, Win 11 | `ReadOnlyInspection` | Low | Auto-rebuild | Explorer active-lock handling pending | No (`Disabled`) |
| `WUP-SVC-HEALTH-001` | Microsoft Learn | Win 10 19045+, Win 11 | `ReadOnlyInspection` | Low | None required | Host read-only probe ok | No (`Disabled`) |
| `WUP-RESET-CACHE-002` | Microsoft Learn | Win 10 19045+, Win 11 | `ResetWindowsUpdateCache` | Moderate | `.bak` folder rename | Update download recovery and history behavior untested | No (`Disabled`) |
| `REP-DISM-ANALYZE-001` | Microsoft Learn | Win 10 19045+, Win 11 | `RunDismAnalyzeComponentStore` | Low | Read-only | Elevated servicing result and restart behavior untested | No (`Disabled`) |
| `REP-DISM-RESTORE-002` | Microsoft Learn | Win 10 19045+, Win 11 | `RunDismRestoreHealth` | Moderate | `CBS.log` | Elevated servicing result and restart behavior untested | No (`Disabled`) |
| `REP-SFC-SCAN-003` | Microsoft Learn | Win 10 19045+, Win 11 | `RunSfcScanNow` | Moderate | `CBS.log` | Elevated servicing result and restart behavior untested | No (`Disabled`) |
| `REP-NET-DNS-004` | Microsoft Learn | Win 10 19045+, Win 11 | `FlushDnsCache` | Low | Auto-repopulate | DNS cache repopulation and client behavior untested | No (`Disabled`) |
| `REP-STORE-WSRESET-005` | Microsoft Learn | Win 10 19045+, Win 11 | `ResetMicrosoftStoreCache` | Low | Non-destructive | Store relaunch and cache rebuild untested | No (`Disabled`) |
| `REP-NET-WINSOCK-006` | Microsoft Learn | Win 10 19045+, Win 11 | `ResetWinsockCatalog` | Moderate | LSP driver reinstall | Reboot and network-provider recovery untested | No (`Disabled`) |
| `REP-DISK-CHKDSK-SCAN-007` | Microsoft Learn | Win 10 19045+, Win 11 | `ReadOnlyInspection` | Low | Online scan | Online scan permissions and output untested | No (`Disabled`) |
| `REG-TARGETED-AUDIT-001` | Microsoft Learn | Win 10 19045+, Win 11 | `ReadOnlyInspection` | Moderate | Snapshot restore | Read-only HKLM WU policy probe | No (`Disabled`) |
