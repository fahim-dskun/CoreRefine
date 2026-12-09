# Safety model

## Execution gates

1. **No Arbitrary Script Execution:** Rules cannot carry raw PowerShell, batch, or remote URLs. Every rule must bind to an enum value in `AllowlistedExecutionMethod` (e.g., `ReadOnlyInspection`, `DeleteTempFilesInAllowlistedRoot`, `SetRegistryDword`, `RunDismRestoreHealth`, `RunSfcScanNow`, `ResetWindowsUpdateCache`).
2. **Production Maturity Gate:** Rules pass through four lifecycle stages:
   - `DocumentedCandidate`: Researched from official docs; **execution blocked**.
   - `CommunitySupportedCandidate`: Cross-referenced across community trackers; **execution blocked**.
   - `ExperimentallyValidated`: Tested in isolated VMs, pending full regression/recovery verification; **execution blocked**.
   - `ProductionReady`: Full safety checks, backup/rollback, and isolated execution and recovery checks complete; eligible for explicit user-approved execution only when `ExecutionEnabled = true`.
3. **Dry-Run First:** Every remediation plan supports full dry-run simulation showing exact target paths, registry keys, commands, reversibility, and estimated impact without mutating the OS.
4. **Live build evidence:** Catalog rules with recorded live validation builds can apply only on those exact builds. Matching a minimum diagnostic build is sufficient for preview where other safety checks pass.
5. **Conflict-aware recovery:** Registry undo compares the current value with the saved before and expected applied states. Later edits and changed legacy entries without applied-state evidence remain for manual review. Pending file records are finalized only when the expected same-drive quarantine copy is present and the compare-and-update succeeds. Failed rechecks preserve the pending entry.

## Filesystem safety

`SafetyValidator` and `SafeFileScanner` enforce the following before scanning or modifying any path:

- **Protected System & Credential Roots Blocked:** `%SystemRoot%\System32`, `%SystemRoot%\SysWOW64`, `%SystemRoot%\WinSxS`, `%SystemRoot%\Boot`, `%SystemRoot%\Prefetch`, `%SystemRoot%\Fonts`, `%ProgramFiles%`, `%ProgramFiles(x86)%`, `%USERPROFILE%\Documents`, `Desktop`, `Pictures`, `Videos`, `Music`, `Downloads`, `OneDrive`, drive roots, browser credential/profile artifacts (`Login Data`, `Cookies`, `Bookmarks`, `places.sqlite`, `logins.json`, `key4.db`), and game save/code paths (`\userdata\`, `\steamapps\`, `\Saved Games\`, `\.ssh\`, `\.git\`) can never be targeted for cleanup.
- **Cloud Placeholders & Hard Links:** Files carrying `FILE_ATTRIBUTE_RECALL_ON_OPEN` (`0x00040000`), `FILE_ATTRIBUTE_RECALL_ON_DATA_ACCESS` (`0x00400000`), or `FILE_ATTRIBUTE_OFFLINE` (`0x00001000`) are skipped to avoid hydrating OneDrive/Cloud Files. Hard-linked files (`GetFileInformationByHandle` `nNumberOfLinks > 1`) are flagged and never auto-selected.
- **Reparse Points, Junctions & Symbolic Links:** Any directory or file carrying `FileAttributes.ReparsePoint` is skipped during recursive traversal and rejected as a cleanup target.
- **Path Canonicalization & Traversal Prevention:** Targets are resolved with `Path.GetFullPath`, checked against `..` traversal or wildcard escaping, and must reside under an explicitly allowlisted root for that rule.
- **Target Revalidation Immediately Before Mutation:** Before moving or removing a file, the target path, reparse attributes, and file lock/timestamp age buffer (e.g., avoiding files modified in the last 24–72 hours in active temp directories) are re-checked immediately prior to the OS call.
- **No Unclassified Auto-Deletion:** Unknown file extensions or unrecognized user directories are never auto-classified as disposable.

## Registry and configuration

- **No Indiscriminate Registry Sweeps:** CoreRefine never runs heuristic "broken registry cleaner" scans over `CLSID`/`TypeLib`/`SharedDLLs`. Only targeted, documented, reversible keys are inspected or modified.
- **State-Preserving Snapshots:** Before modifying a registry value, CoreRefine records:
  - Hive & subkey path
  - Value name
  - `ExistedBefore` (`true`/`false`)
  - Original `RegistryValueKind` (`DWord`, `String`, `ExpandString`, `QWord`, `MultiString`, `Binary`)
  - Serialized original value (allowing exact restoration or deletion if the value did not originally exist).
- **Security Posture Protection:** Rules may never disable Windows Defender (`WinDefend`), Firewall (`mpssvc`), UAC (`EnableLUA`), SmartScreen, Windows Update security patches, or Virtualization-Based Security (VBS).

## Privilege and managed devices

- CoreRefine launches **without** a `requireAdministrator` manifest so read-only scans, UI browsing, and per-user diagnostics run under standard user privileges.
- Elevated maintenance requires a separate approval and compatibility check. Shipped live beta rules run at user scope.
- During evidence collection, CoreRefine checks domain join status, MDM enrollment registry keys (`HKLM\SOFTWARE\Microsoft\Enrollments`), and Group Policy override keys (`Policies\Microsoft\Windows\WindowsUpdate`, etc.). When a setting is policy-managed, CoreRefine surfaces a warning and blocks conflicting modifications.
