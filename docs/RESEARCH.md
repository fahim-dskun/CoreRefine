# Rule research

Use this log to find sources and known side effects. See the [rule validation matrix](RULE_VALIDATION_MATRIX.md) for current execution eligibility and [third-party notices](../THIRD_PARTY_NOTICES.md) for licensing.

## Reference projects

| Resource | URL | License | Key Takeaways & Boundaries |
| :--- | :--- | :--- | :--- |
| **ChrisTitusTech/winutil** | https://github.com/ChrisTitusTech/winutil | MIT | Comprehensive Win10/11 tweaks & AppX/WinGet integration. Community issue trackers show recurring pitfalls when disabling core services, removing Edge/WebView2, or forcing Windows Update pauses that block security updates. |
| **Raphire/Win11Debloat** | https://github.com/Raphire/Win11Debloat | MIT | Clean, opt-in PowerShell toggles for Explorer, Search/Bing, Taskbar, and reversible registry defaults. Good reference for reversible UI tweaks. |
| **builtbybel/Bloatynosy** | https://github.com/builtbybel/Bloatynosy | MIT | Modular C#/.NET UI approach to Windows 11 diagnostics and feature toggles. |
| **bleachbit/bleachbit** | https://github.com/bleachbit/bleachbit | **GPLv3** | Conceptual reference for safe path filtering, shred/age considerations, and browser/app cache taxonomy. **No GPLv3 code or CleanerML files are reused.** |
| **MoscaDotTo/Winapp2** | https://github.com/MoscaDotTo/Winapp2 | **CC-BY-SA-4.0** | Conceptual reference for application cache discovery patterns. **No Winapp2.ini entries are bundled or redistributed** in CoreRefine. |
| **Microsoft Learn** | https://learn.microsoft.com/ | Official Docs | Authoritative source for DISM, SFC, `UsoSvc`/`WaaSMedicSvc`, Storage Sense, `WinSxS`, and error codes (`0x800f081f`, `0x800f0831`, `0x80070002`, `0x80242006`). |
| **Microsoft Sysinternals** | https://learn.microsoft.com/en-us/sysinternals/ | Proprietary (No Redistribution) | Reference patterns for Autoruns, Process Explorer, and RAMMap. **Never redistributed**; CoreRefine implements native C# inspection. |
| **Community Forums** | r/Windows11, r/WindowsHelp, r/techsupport, r/pcmasterrace, ElevenForum, TenForums, SuperUser | Community | Used to cross-reference real-world side effects (e.g., `ms-gamingoverlay` popup after Xbox Game Bar removal, WebView2 breakage, Prefetch/HPET myths). |

---

## Excluded tweaks

Research across Microsoft Learn, SuperUser, ElevenForum, and Reddit identified widely circulated tweaks that CoreRefine **explicitly rejects or flags as unsafe**:

| Disqualified Tweak | Common Claim | Evidence & Reason for Rejection |
| :--- | :--- | :--- |
| **Deleting `%SystemRoot%\Prefetch`** | "Frees RAM and speeds up Windows boot/app launches" | **Counterproductive myth.** Windows manages Prefetch automatically; wiping it forces SysMain/Windows to relearn launch patterns, temporarily *slowing* app startup. |
| **Forcing `DisablePagingExecutive = 1`** | "Locks kernel in RAM for higher FPS" | **Outdated XP/7-era tweak.** Prevents modern Windows memory manager from paging idle kernel memory under pressure, risking RAM exhaustion/instability. |
| **Forcing HPET (`bcdedit /set useplatformclock`)** | "Reduces input lag / boosts FPS" | **Placebo / Risky.** Modern Windows dynamically selects TSC/hardware timers; forcing `useplatformclock` can introduce timer drift or audio/video desync. |
| **Force-removing Microsoft Edge WebView2** | "Eliminates background Edge usage" | **Breaks OS & third-party apps.** Widgets, Store components, and Win32/WPF apps depend on WebView2; Windows Update servicing also attempts self-healing. Prefer disabling Edge Startup Boost / background mode instead. |
| **Removing Xbox Game Bar (`Microsoft.XboxGamingOverlay`) blindly** | "Improves gaming FPS" | **Triggers `ms-gamingoverlay` protocol errors** when games or shortcuts invoke Game DVR unless GameDVR registry triggers are also suppressed or Game Bar is kept with Captures disabled. |
| **Indiscriminate Registry Cleaners** | "Fixes hundreds of registry errors" | **Unsafe.** Heuristic sweeps over `CLSID`, `TypeLib`, and `SharedDLLs` frequently break MSI installers, COM registrations, and shell integrations with zero measurable speedup. |
| **Disabling Defender, Firewall, UAC, or Security Updates** | "Reduces background CPU usage" | **Violates CoreRefine security policy.** CoreRefine never weakens Windows security posture. |
| **Direct file deletion inside `%SystemRoot%\WinSxS`** | "Reclaims gigabytes of disk space" | **Corrupts Windows servicing stack.** Component store cleanup must go through `DISM.exe /Online /Cleanup-Image /StartComponentCleanup`. |

---

## Rule research by area

The tables below preserve the original research and its findings at the time. The [rule validation matrix](RULE_VALIDATION_MATRIX.md) records current availability. Definitions and promotion criteria are in the [safety model](SAFETY_MODEL.md#execution-gates).

### Cleaning & Storage Rules

| Rule ID | Title | Windows Support | Sources | Limitations & Side Effects | Implementation Status | Validation Result |
| :--- | :--- | :--- | :--- | :--- | :--- | :--- |
| `CLN-TEMP-USER-001` | User Temporary Files (`%TEMP%`) | Win 10 19045+, Win 11 22H2+ | Microsoft Learn (Storage Sense) | Must skip locked files, reparse points, and files modified within the last 48 hours to avoid breaking active installers. Irreversible once purged outside quarantine. | Read-only scanner implemented; execution disabled | Host read-only scan verified; live delete unvalidated |
| `CLN-TEMP-WIN-002` | Windows Temp Directory (`%SystemRoot%\Temp`) | Win 10 19045+, Win 11 22H2+ | Microsoft Learn | Requires Administrator elevation; active Windows Update/installer locks common; must apply 48h age filter and skip junctions. | Read-only scanner implemented; execution disabled | Host read-only scan verified; live delete unvalidated |
| `CLN-DUMP-CRASH-003` | User Crash Dumps & Minidumps | Win 10 19045+, Win 11 22H2+ | Microsoft Learn (WER) | Deleting `.dmp` files prevents post-mortem BSOD/crash debugging. Should be opt-in only. | Read-only scanner implemented; execution disabled | Host read-only scan verified |
| `CLN-DX-SHADER-004` | DirectX Shader Cache Inspection | Win 10 19045+, Win 11 22H2+ | Microsoft Learn, ElevenForum | **Trade-off:** Clearing shader cache causes temporary game stuttering while shaders recompile. Recommended only for driver/rendering glitches. | DocumentedCandidate (read-only size scan only) | Shader recompilation and gameplay impact untested |
| `CLN-DO-CACHE-005` | Delivery Optimization Cache | Win 10 19045+, Win 11 22H2+ | Microsoft Learn (Delivery Optimization) | Safe to clear; peer-to-peer LAN update cache will re-download from Microsoft if needed. | DocumentedCandidate (read-only scan) | Download recovery and update history behavior untested |

### Gaming Optimization Rules

| Rule ID | Title | Windows Support | Sources | Limitations & Side Effects | Implementation Status | Validation Result |
| :--- | :--- | :--- | :--- | :--- | :--- | :--- |
| `GAM-MODE-001` | Windows Game Mode (`AutoGameModeEnabled`) | Win 10 19045+, Win 11 22H2+ | Microsoft Learn, ElevenForum | Per-user HKCU (`Software\Microsoft\GameBar`); reversible. Usually enabled by default; disabling only needed if specific workloads misbehave. | CommunitySupportedCandidate (read-only probe active) | Read-only HKCU probe verified |
| `GAM-DVR-002` | Game DVR Background Capture (`AppCaptureEnabled` & `GameDVR_Enabled`) | Win 10 19045+, Win 11 22H2+ | ElevenForum, TenForums, r/Windows11 | Disabling stops background video recording without uninstalling Xbox Game Bar, avoiding `ms-gamingoverlay` errors. Reversible via original DWORD snapshot. | CommunitySupportedCandidate (read-only probe active) | Read-only HKCU probe verified |

### Debloat & Shell Configuration Rules

| Rule ID | Title | Windows Support | Sources | Limitations & Side Effects | Implementation Status | Validation Result |
| :--- | :--- | :--- | :--- | :--- | :--- | :--- |
| `DEB-SEARCH-BING-001` | Disable Start Menu Web/Bing Search Suggestions | Win 10 19045+, Win 11 22H2+ | Microsoft Learn (Explorer Policy), Win11Debloat | Policy key `HKCU\Software\Policies\Microsoft\Windows\Explorer\DisableSearchBoxSuggestions`. Requires Explorer restart or sign-out. May be overridden by MDM/GPO on managed PCs. | CommunitySupportedCandidate (read-only probe active) | Read-only check verified |
| `DEB-CTX-CLASSIC-004` | Classic File Explorer Context Menu | Win 11 22H2+ only | ElevenForum, Win11Debloat, r/Windows11 | HKCU CLSID `{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}\InprocServer32` empty `(Default)` string. Win11-only; requires Explorer restart. | CommunitySupportedCandidate (read-only probe active) | Read-only check verified |

### Windows Update & System Repair Rules

| Rule ID | Title | Windows Support | Sources | Limitations & Side Effects | Implementation Status | Validation Result |
| :--- | :--- | :--- | :--- | :--- | :--- | :--- |
| `WUP-SVC-HEALTH-001` | Windows Update Core Services Audit (`wuauserv`, `bits`, `UsoSvc`, `WaaSMedicSvc`, `cryptsvc`) | Win 10 19045+, Win 11 22H2+ | Microsoft Learn | Read-only service startup/status check. `WaaSMedicSvc` is protected and should not be force-disabled. | Read-only diagnostic active | Verified via `ServiceController` on host |
| `WUP-RESET-CACHE-002` | Reset Windows Update Cache (`SoftwareDistribution` & `catroot2`) | Win 10 19045+, Win 11 22H2+ | Microsoft Learn (WU Reset), error codes `0x8007000D` / `0x80242006` | Requires Administrator elevation; clears Windows Update download cache and history UI list; preserves installed updates. Must stop `bits`/`wuauserv`/`cryptsvc` cleanly first. | DocumentedCandidate (execution disabled) | Update download recovery and restart behavior untested |
| `REP-DISM-ANALYZE-001` | Component Store Analysis (`DISM /AnalyzeComponentStore`) | Win 10 19045+, Win 11 22H2+ | Microsoft Learn (Clean Up WinSxS) | Read-only servicing analysis; requires Administrator privileges; takes 30–120 seconds. | DocumentedCandidate (execution disabled) | Elevated output, error handling and restart behavior untested |
| `REP-DISM-RESTORE-002` | Component Store Repair (`DISM /Online /Cleanup-Image /RestoreHealth`) | Win 10 19045+, Win 11 22H2+ | Microsoft Learn (Repair a Windows Image) | Requires elevation and network access to Windows Update (or `/Source` WIM/ESD to avoid `0x800f081f`). Run **before** `sfc /scannow`. | DocumentedCandidate (execution disabled) | Elevated output, error handling and restart behavior untested |
| `REP-SFC-SCAN-003` | System File Checker (`sfc /scannow`) | Win 10 19045+, Win 11 22H2+ | Microsoft Learn | Requires elevation; run after DISM `/RestoreHealth`; review `%SystemRoot%\Logs\CBS\CBS.log` for unrepaired files. | DocumentedCandidate (execution disabled) | Elevated output, error handling and restart behavior untested |
| `REP-NET-DNS-004` | Flush DNS Resolver Cache (`ipconfig /flushdns`) | Win 10 19045+, Win 11 22H2+ | Microsoft Learn | Minimal side effect (brief DNS re-query); non-destructive network diagnostic step. | DocumentedCandidate (execution disabled) | Resolver repopulation and client behavior untested |
| `REP-STORE-WSRESET-005` | Reset Microsoft Store Cache (`wsreset.exe`) | Win 10 19045+, Win 11 22H2+ | Microsoft Learn / r/WindowsHelp | Clears Store local cache without removing installed apps. | DocumentedCandidate (execution disabled) | Store relaunch and cache rebuild untested |

### Optimization & Targeted Registry Audit Rules

| Rule ID | Title | Windows Support | Sources | Limitations & Side Effects | Implementation Status | Validation Result |
| :--- | :--- | :--- | :--- | :--- | :--- | :--- |
| `OPT-STORAGE-SENSE-001` | Windows Storage Sense Policy Inspection | Win 10 19045+, Win 11 22H2+ | Microsoft Learn (Storage Policy CSP) | Read-only probe of `StoragePolicy\01`; respects user/GPO configuration. | Read-only probe active | Read-only HKCU probe verified |
| `REG-TARGETED-AUDIT-001` | Targeted Windows Update Policy Override Audit | Win 10 19045+, Win 11 22H2+ | Microsoft Learn (WU Settings) | Read-only probe of `HKLM\...\WindowsUpdate\AU\UseWUServer`; must never be modified on domain/WSUS-managed machines. | Read-only probe active | Read-only HKLM probe verified |

### Application and diagnostics coverage

| Rule ID | Coverage | Windows Support | Sources | Safety Notes & Limitations | Status |
| :--- | :--- | :--- | :--- | :--- | :--- |
| `CLN-BRW-CHROME-004`, `CLN-BRW-EDGE-005`, `CLN-BRW-BRAVE-006`, `CLN-BRW-OPERA-007`, `CLN-BRW-FIREFOX-008` | Browser caches (`Cache`, `Code Cache`, Firefox `cache2`) | Win 10/11 | Chromium Docs, Microsoft Learn, Mozilla Support | Strictly skips `Login Data`, `Cookies`, `Bookmarks`, `places.sqlite`, `logins.json`, `key4.db`; flags running browser processes. | **ProductionReady (`Enabled`)** |
| `CLN-GAM-LAUNCHERS-009` | Steam, Epic, Ubisoft user `%LOCALAPPDATA%` caches | Win 10/11 | EA Help, Ubisoft Help | Excludes `userdata`, `steamapps`, and `Program Files (x86)` protected directories. | **ProductionReady (`Enabled`)** |
| `CLN-COM-APPS-010` | Discord, New Teams, Slack caches | Win 10/11 | Microsoft Learn (Teams), Discord Support | Preserves chat sessions and tokens; checks active process locks. | **ProductionReady (`Enabled`)** |
| `CLN-DEV-TOOLS-011` | VS Code, JetBrains, npm, pip, NuGet HTTP caches | Win 10/11 | Microsoft Learn (NuGet), npm Docs | Classified `OptionalCleanup`; preserves extensions, workspace storage, and repos. | Read-only scanner active; quarantine disabled |
| `CLN-MEDIA-OFFICE-012` | Spotify, OBS Browser, Adobe Media Cache, Office Wef | Win 10/11 | Adobe Help, OBS Wiki | Classified `OptionalCleanup`; skips running media editors. | Read-only scanner active; quarantine disabled |
| `CLN-NOTES-OBSIDIAN-023` | Obsidian `Cache` and `Code Cache` in `%APPDATA%\obsidian` | Win 10/11 | [Obsidian Help](https://obsidian.md/help/Files+and+folders/How+Obsidian+stores+data), [Electron `app.getPath`](https://www.electronjs.org/docs/latest/api/app#appgetpathname), [Chromium disk cache](https://www.chromium.org/developers/design-documents/network-stack/disk-cache/) | Obsidian keeps global settings in `%APPDATA%\Obsidian` and its metadata cache in IndexedDB, so only the two Chromium cache folders are targeted. `obsidian.json`, IndexedDB, Local Storage, `*.asar` update packages and vaults stay outside. Remote images embedded in notes need a connection until cached again. Layout matched Obsidian 1.15.1 on Windows 11 build 26300 x64. | DocumentedCandidate; quarantine disabled |
| `CLN-NOTES-NOTION-024` | Notion Desktop `Cache` and `Code Cache` in `%APPDATA%\Notion` | Win 10/11 | [Notion Help (Reset Notion)](https://www.notion.com/help/reset-notion), [Electron `app.getPath`](https://www.electronjs.org/docs/latest/api/app#appgetpathname), [Chromium disk cache](https://www.chromium.org/developers/design-documents/network-stack/disk-cache/) | Notion Desktop is an Electron app that keeps offline SQLite workspace data (`notion.db`), `notionAssetCache-v2`, settings, IndexedDB, Local Storage, and Cookies in `%APPDATA%\Notion`, so only `Cache` and `Code Cache` are targeted. Verified via disposable fixture (`NotionCacheRuleTests`); real-install rebuild and offline reload remain unchecked. | DocumentedCandidate; quarantine disabled |
| `DEB-CONTENT-SILENT-002` | `ContentDeliveryManager` (`SilentInstalledAppsEnabled`, `SoftLandingEnabled`, `SystemPaneSuggestionsEnabled`) | Win 10/11 | Raphire/Win11Debloat, Microsoft CSP | Reversible HKCU DWORDs; blocked on managed devices. | **ProductionReady (`Enabled`)** |
| `DEB-WIDGETS-COPILOT-003` | `TaskbarDa` & `TurnOffWindowsCopilot` | Win 11 22000+ | ElevenForum, Win11Debloat | **Blocked by `UCPD.sys` kernel driver** (`UnauthorizedAccessException` on `TaskbarDa`); CoreRefine never disables kernel security drivers. | Read-only probe active; disabled |
| `DEB-START-RECS-005`, `DEB-TASKBAR-SEARCH-006`, `DEB-EXPLORER-EXT-007` | Start recommendations (`Start_IrisRecommendations`), Taskbar search icon (`SearchboxTaskbarMode`), File Explorer extensions (`HideFileExt`) | Win 10/11 | Win11Debloat, ElevenForum | Reversible HKCU DWORDs with SQLite backup & Undo. | **ProductionReady (`Enabled`)** |
| `PRI-ADVERTISING-ID-001`, `PRI-TAILORED-EXP-002`, `PRI-APP-TRACKING-003` | Advertising ID (`AdvertisingInfo\Enabled`), Tailored Experiences, App Launch Tracking (`Start_TrackProgs`) | Win 10/11 | Microsoft Privacy CSP, ElevenForum | Per-user HKCU privacy toggles; managed-device guarded. | **ProductionReady (`Enabled`)** |
| `DEB-TASKBAR-ENDTASK-008`, `DEB-EXPLORER-HIDDEN-009`, `DEB-EXPLORER-THISPC-010`, `DEB-TASKBAR-ALIGN-011`, `DEB-TASKBAR-TASKVIEW-012`, `DEB-EXPLORER-SHAKE-013`, `PRI-FEEDBACK-FREQ-004`, `DEB-LOCKSCREEN-TIPS-014`, `DEB-TIPS-SUGGESTIONS-015`, `OPT-UI-DARKMODE-002`, `OPT-UI-TRANSPARENCY-003`, `OPT-INPUT-STICKYKEYS-004` | Safe WinUtil-style reversible HKCU tweaks (End Task on taskbar, hidden files, This PC launch, left taskbar, Task View, Aero Shake, feedback prompts, lock screen & Windows tips, Dark Mode, transparency, Sticky Keys prompt) | Win 10/11 (Win 11 for End Task / left align) | [ChrisTitusTech/winutil](https://github.com/ChrisTitusTech/winutil), [Raphire/Win11Debloat](https://github.com/Raphire/Win11Debloat), Microsoft Support, ElevenForum | Per-user HKCU-only reversible DWORD/String tweaks; excludes unsafe tweaks listed in **Excluded tweaks**. Preview-only (`DocumentedCandidate`, execution disabled) with automated in-memory rollback tests (`WinUtilTweaksPackTests`) until build-level behavioral validation is completed. | DocumentedCandidate; execution disabled |
| `REP-DISM-ANALYZE-001` | `DISM /Online /Cleanup-Image /AnalyzeComponentStore` | Win 10/11 | Microsoft Learn | Read-only WinSxS sizing & health check requiring elevation. | DocumentedCandidate (allowlisted, disabled) |


## Guided maintenance interface

The new inspection candidates use documented default folders for the [NuGet plugins cache](https://learn.microsoft.com/en-us/nuget/consume-packages/managing-the-global-packages-and-cache-folders), [JetBrains logs](https://www.jetbrains.com/help/idea/directories-used-by-the-ide-to-store-settings-caches-plugins-and-logs.html), [Android Studio logs](https://developer.android.com/studio/intro/studio-config#log-directory), and [Docker Desktop host logs](https://docs.docker.com/desktop/troubleshoot-and-support/faqs/general/). Size inspection leaves those folders intact. App details distinguish installer estimates from files actually measured during a scan. An MSI date can reflect an installation, patch or repair. [Windows Installer registry fields](https://learn.microsoft.com/windows/win32/msi/uninstall-registry-key)

Profile previews use individual choices and leave all options unselected on entry. Applications are shown as inventory, with Windows Settings handling supported repair and uninstall choices. This follows the usefulness of distinguishing optional apps from system dependencies in [O&O AppBuster's app categories](https://manuals.oo-software.com/ooappbuster/en/docs/features/overview/) and uses the documented [Windows Settings URI](https://learn.microsoft.com/en-us/windows/apps/develop/launch/launch-settings#apps).

The first interface pass groups maintenance tasks around what the user wants to do and exposes technical tools in Advanced view. The Declutter Windows page presents individual options, their effects and expandable safety details. The separation between task groups and individually reviewable choices draws on [WinUtil](https://github.com/ChrisTitusTech/winutil) and [Win11Debloat](https://github.com/Raphire/Win11Debloat). This pass adds no execution handlers or external scripts.

## Current implementation and remaining evidence

| Research area | Available now | Outstanding work |
|---|---|---|
| User temp and crash dumps | Recoverable quarantine for old files. Preview shows counts and exclusions. | Check additional application profiles and cross-volume restore. |
| Windows temp, DirectX shaders, and Delivery Optimization | Quarantine older Windows Temp files with administrator access or optional shader-cache files. Open Windows Storage settings for Delivery Optimization and other items Windows exposes. [Windows Settings reference](https://learn.microsoft.com/en-us/windows/apps/develop/launch/launch-settings) | Direct elevated cleanup, vendor shader regeneration, and servicing cache recovery. |
| Browsers, launchers, and communications apps | Scoped recoverable cache cleanup where enabled. Zoom can quarantine aged .log files. | Check actual app releases, signed-in state, and offline behavior. |
| Developer, media, and creative tools | Developer caches and NuGet plugin data can be quarantined. JetBrains, Android Studio, Docker Desktop, and DaVinci Resolve can quarantine aged .log files. Other media and creative caches stay available for inspection. | Preserve offline dependencies, Office add-ins, Spotify downloads, and creative settings before any broader automation. |
| Game Mode, Capture, Start, and privacy | Selected reversible user settings can run with the stated build evidence. Game Mode, Capture, Taskbar and Widgets, and Storage Sense have Windows Settings shortcuts. | Measure visible behavior, login/restart requirements, and performance. Windows rejected the direct Widgets write. |
| Classic Explorer context menu | Inspect the exact registry target. File Explorer exposes **Show more options** for the full menu. | Treat the Explorer registry override as an inspection candidate. [File Explorer guidance](https://support.microsoft.com/en-us/windows/experience/fileexplorer/file-explorer-in-windows) |
| Windows Update service audit and targeted registry inspection | Read-only probes show service health and managed policy evidence. Use Windows Update or Windows troubleshooters for next steps. | Cache reset needs a service and folder transaction, rollback verification, real update history, and post-restart testing. |
| Disk and component store | CHKDSK offers a read-only system-volume check. System Repair runs DISM and SFC with administrator access and shows progress. | DISM analysis took longer than the earlier isolated test allowed. Confirm repair outcomes with a repair source and restart where needed. [Microsoft CHKDSK documentation](https://learn.microsoft.com/en-us/windows-server/administration/windows-commands/chkdsk) |
| DNS, Winsock, and Store | Run DNS flush or Store cache reset where supported. Use Windows troubleshooters for connectivity and Installed apps for repair and reinstall. | Verify DNS repopulation, Winsock provider recovery after restart, and Store relaunch and cache rebuild on a persistent system. |
| Packaged app management | Inspect app scope, framework/resource flags, dependencies, and repair and reinstall paths. Open Windows Settings for eligible apps. | Validate actual removal and reinstallation with disposable profiles and working Store or deployment state. |

The tweaks under **Excluded tweaks** remain excluded from implementation.
