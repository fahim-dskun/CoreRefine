# CoreRefine rule availability and validation

Catalog 2026.12.7 has 62 entries. Each rule records its source, scope, Windows feature requirements, expected effects, and recovery steps in the [catalog](../rules/core-rules.v1.json). Recorded test builds describe evidence. A supported feature can run on a compatible Windows 10 or 11 installation without a matching test build.

| Area | Available in CoreRefine | Evidence and limits |
|---|---|---|
| Temporary files, crash dumps, browser caches, launchers, communication apps, developer caches, shader caches, and named log folders | 20 cleanup actions move eligible files into quarantine. Windows Temp requires administrator access. | Guest fixtures check age, protected files, and restore. Windows Temp uses a disposable directory with the same live rule and guards. Shader caches can cause stutter when rebuilt. NuGet plugins can require reauthentication. |
| Game Mode, capture, Start, taskbar search, privacy, recommendations, and Storage Sense | 12 catalog actions write exact current-user settings. Registry Diagnostics can remove eligible named values and records an Undo entry. | Guest write, readback, and undo cover the catalog targets. A separate synthetic test verifies stale-review refusal, deletion, and restore. |
| System disk and component store | Read-only CHKDSK and DISM analysis. System Repair can also run DISM repair and SFC with administrator access. | CHKDSK ran in the guest. DISM can require an update source or more time. Windows output reports findings and repair results. |
| DNS and Store | DNS flush uses the Windows resolver utility and requires administrator access. Store cache reset uses the Windows Store utility where present. | Real resolver repopulation and Store cache rebuild require representative installations. |
| Service, device policy, classic context menu, thumbnails, and Delivery Optimization | Run targeted checks. Use Windows Settings for the supported controls. | Taskbar and Widgets changes go through Windows Settings because Windows protected the direct registry write. |
| Media and package caches, Windows Update cache reset, Winsock, and packaged-app removal | Scans and Windows handoffs cover the relevant areas. | Broader cleanup or automatic reset needs validated offline recovery, persistent servicing state, or app dependency checks. |

`CLN-NOTES-OBSIDIAN-023` covers only Obsidian's `Cache` and `Code Cache` folders and remains execution-disabled. `ObsidianCacheRuleTests` uses a disposable `%APPDATA%\obsidian` fixture to verify exact matching, the 72-hour age and running-app gates, excluded user data, and quarantine restore. A real-install cache rebuild and the offline behavior of remote images in notes have not been checked.

`CLN-NOTES-NOTION-024` covers only Notion Desktop's `Cache` and `Code Cache` folders and remains execution-disabled. `NotionCacheRuleTests` uses a disposable `%APPDATA%\Notion` fixture to verify exact matching, the 72-hour age and running-app gates, preservation of `notion.db`, `notionAssetCache-v2`, `Preferences`, `IndexedDB`, `Local Storage`, `Session Storage`, and `Network\Cookies`, and quarantine restore. Real-install cache rebuild and offline page reload behavior have not been checked.

See the [safety model](SAFETY_MODEL.md), [research log](RESEARCH.md), and [test procedures and results](SANDBOX_VALIDATION.md).
