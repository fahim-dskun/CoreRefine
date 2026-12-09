# CoreRefine Compatibility & Distribution Guide

## 1. Operating System Support

| Platform | Support Status | Notes |
| :--- | :--- | :--- |
| **Windows 11 24H2 (build 26100)** | **Live beta scope** | 22 already enabled user-scope rules are eligible subject to per-rule, device, and approval checks. Settings readback and synthetic cache fixtures passed in the guest. |
| **Other compatible Windows 11 builds** | **Review and preview** | Per-rule diagnostic compatibility still applies. Live catalog changes are gated until new isolated validation is available. |
| **Windows 10 22H2 (build 19045)** | **Diagnostics target** | Desktop and diagnostics require dedicated validation. Catalog changes remain preview-only outside build 26100. |
| **x64 (`win-x64`)** | **Primary Architecture** | Built, tested, and verified on Windows x64 (.NET 10.0.14). |
| **ARM64 (`win-arm64`)** | **Staged in CI** | Configured in `.github/workflows/release-prep.yml`; Native ARM64 startup, scan, and recovery tests remain open. |

---

## 2. Packaging & Distribution Evaluation

| Option | Pros | Cons | Recommendation |
| :--- | :--- | :--- | :--- |
| **Framework-Dependent Portable ZIP (`win-x64`)** | Tiny footprint (~5–15 MB vs ~70+ MB self-contained), fast updates, zero installer lock-in | Requires .NET 10 Desktop Runtime on target PC | **Primary portable release format** alongside SHA-256 checksums. |
| **Self-Contained Portable ZIP** | Zero runtime prerequisites on fresh Windows 11 machines | Larger archive (~70–90 MB) | Optional fallback build supported in `release-prep.yml`. |
| **Traditional Installer (Inno Setup / WiX)** | Start Menu shortcuts and uninstall registration | Install, upgrade and removal validation plus an authorized signing process | Candidate after persistent install, upgrade, and removal tests. |

Run `sandbox/Package-Portable.ps1 -ValidatedRun <sandbox-folder-name>` from the repository root after the guest report passes. The script keeps the validated self-contained binaries, builds the framework-dependent variant, verifies both ZIPs, and records the current executable and ZIP paths in `artifacts/portable/latest.json`. Keep the executable and its adjacent files together. The framework-dependent variant requires the .NET 10 Desktop Runtime. See the [feature comparison](FEATURE_COMPARISON.md) for single-file, installer and signing considerations.
