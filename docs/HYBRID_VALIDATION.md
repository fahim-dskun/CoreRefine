# Hybrid validation

## Main computer

On Windows 11 Pro 26H2 build 26300, CoreRefine reported zero live-eligible rules and successfully previewed one selected action. The selection persisted through a profile change and navigation to Applications and back. Quick Scan inspected 75,243 files in 2.30 seconds of application wall time, found 271 application records and 23 startup entries, and reported 417 MB of routine candidates and 30.83 GB of optional caches. These are logical estimates. Same-drive quarantine would not release that space.

Read-only checks confirmed DirectX, NVIDIA and AMD shader folders, a new Teams cache root, Discord code cache, Spotify storage, npm's content cache, and the NuGet HTTP cache. Game Bar was registered. Windows Update and BITS were stopped with Manual startup at the time of inspection, while Update Orchestrator was running. Those point-in-time observations do not establish a fault. Host tests did not clear caches, change preferences, run repairs or remove applications.

The first host launch reached the window in 3.50 seconds. Working set at first-window detection was about 171 MiB and private memory was 133 MiB. The host render harness captured Simple and Advanced layouts, System, Light and Dark themes, and a 960×640 layout at 96 DPI. It did not complete an interactive keyboard or Narrator pass. Display scaling was not changed.

## Windows Sandbox

On build 26100, the suite exercised 12 registry rules and 10 user-space cleaning rules. These checks cover write/readback and undo for settings and synthetic fixtures for cleaning. The protected Widgets write was refused. The same-drive recovery test stopped a child process after the file moved and an injected SQLite error prevented finalization. A reopened database retained the pending record and CoreRefine recovered the original bytes. Colliding copies remained intact.

The isolated app measured approximately 2.2 seconds to its main window, about 142 MiB of working set after three seconds, and no measurable CPU activity in the two-second idle sample. The harness captured 28 views and verified the selected-action preview. The full Release test suite passed 43 tests.

## Remaining checks

- Run the applicable software with real user profiles, confirm cache rebuild and offline behavior, and verify the visible effects of each settings change on each proposed execution build.
- Test cross-volume transfers with two disposable volumes, hard shutdown during I/O, and Windows servicing with persistent update and Store state before expanding live scope.
- Check 125%, 150%, and 200% scaling, keyboard tab order and Narrator announcements, and confirmation and recovery dialogs with assistive technology.
- Compare workspace artifact sizes before removing obsolete builds. Keep previous packages, checksums, screenshots and validation reports until their retention is decided.
