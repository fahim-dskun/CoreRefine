# Third-Party Notices & Licensing Boundaries

CoreRefine (DSKUN.DEV) is licensed under the **MIT License**. This document tracks both runtime dependencies and external research references examined during design and rule authoring.

---

## 1. Runtime & Test Dependencies (NuGet)

| Package | Purpose | License |
| :--- | :--- | :--- |
| `Velopack` | Windows installer and app updates (Velopack Ltd., Caelan Sayler and Kevin Bost) | MIT |
| `WPF-UI` | Fluent Design window chrome, navigation, and theme integration for WPF | MIT |
| `CommunityToolkit.Mvvm` | Source-generated MVVM observables and commands | MIT |
| `Microsoft.Data.Sqlite` | Embedded SQLite ADO.NET provider for local history and recovery metadata | MIT |
| `Microsoft.Extensions.DependencyInjection` | Lightweight IoC container | MIT |
| `xunit` / `xunit.runner.visualstudio` / `Microsoft.NET.Test.Sdk` | Automated test framework | Apache-2.0 / MIT |

---

## 2. External Research Projects & Licensing Policy

During initial research, several established open-source and community projects were studied to understand Windows maintenance patterns, failure modes, and safety pitfalls. **No source code or rule files with incompatible licenses are copied into CoreRefine.**

| Project | Repository / Origin | License | Usage Policy in CoreRefine |
| :--- | :--- | :--- | :--- |
| **WinUtil** | `ChrisTitusTech/winutil` | MIT | Studied documented PowerShell/registry patterns and common user-reported breakages (e.g., aggressive service/Edge tweaks). |
| **Win11Debloat** | `Raphire/Win11Debloat` | MIT | Studied Windows 11 AppX/UI configuration patterns and documented revert workflows. |
| **Bloatynosy** | `builtbybel/Bloatynosy` | MIT | Studied modular Windows 11 diagnostic & feature-toggle UX concepts. |
| **BleachBit** | `bleachbit/bleachbit` | **GPLv3** | **Conceptual reference only.** No CleanerML XML definitions or Python code are copied or ported, preserving MIT licensing cleanliness. |
| **Winapp2** | `MoscaDotTo/Winapp2` | **CC-BY-SA-4.0** | **Conceptual reference only.** No `Winapp2.ini` entries are bundled or redistributed; CoreRefine ships original JSON rules derived from vendor/OS documentation. |
| **Microsoft Sysinternals** | `learn.microsoft.com/en-us/sysinternals/` | Proprietary (No Redistribution) | **Never bundled or redistributed.** CoreRefine implements native C#/.NET inspection and documents Sysinternals tools solely as external operator references. |
| **Microsoft Learn** | `learn.microsoft.com` | Microsoft Documentation | Authoritative reference for DISM, SFC, Windows Update servicing, Storage Sense, and Group Policy/CSP behavior. |
