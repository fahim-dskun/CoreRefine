# CoreRefine

**Less clutter. More control.**

Developed under **DSKUN.DEV**, CoreRefine is a lightweight, transparent, rule-driven Windows maintenance, diagnostics, cleaning, debloating, optimization, and repair application built on **.NET 10 LTS** and **WPF**.

> **Current build: v0.9.0-beta**
> CoreRefine provides diagnostics, Quick/Deep/Custom scans, application and startup inventory, duplicate analysis, and a guided maintenance workflow with confirmation and per-operation Undo. The catalog contains 48 rules. Twenty-two are eligible for live use on Windows build 26100 after safety checks and confirmation. The other 26 offer inspection or preview.

---

## Key Design Principles

For the current local beta, see `artifacts/portable/latest.json` and the [distribution guide](docs/COMPATIBILITY.md). The 22 enabled rules require Windows build 26100 for live execution. See the [rule matrix](docs/RULE_VALIDATION_MATRIX.md) for evidence and the [feature comparison](docs/FEATURE_COMPARISON.md) for remaining gaps.

See [hybrid validation](docs/HYBRID_VALIDATION.md) for the host findings, Sandbox results and remaining checks. `artifacts/portable/latest/` contains both local portable variants once packaged.

1. **Evidence Before Action:** Every recommendation is backed by an 8-stage diagnostic and remediation pipeline separating evidence collection, issue identification, compatibility/safety validation, user consent, backup preparation, controlled execution, and post-execution verification.
2. **No Snake Oil or Fake Scores:** CoreRefine avoids inflated "system health scores," placebo registry sweeps, and harmful performance myths (such as deleting `C:\Windows\Prefetch` or forcing `DisablePagingExecutive`).
3. **Allowlisted Execution Only:** Declarative, versioned JSON rules reference strongly typed, allowlisted execution handlers—never arbitrary remote scripts.
4. **Least Privilege & Managed-Device Respect:** Runs unprivileged by default for scanning and diagnostics, detects domain/MDM/Group Policy restrictions, and never weakens Windows Defender, Firewall, SmartScreen, or UAC.
5. **Clean Licensing Boundaries:** Independent C# and declarative JSON implementation informed by official Microsoft documentation and permissively licensed community research (see [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md)).

---

## Repository Structure

```text
CoreRefine/
├── .github/workflows/ci.yml      # Windows CI build & xUnit verification
├── docs/
│   ├── ARCHITECTURE.md           # Stack evaluation, solution layout & 8-stage engine
│   ├── CHANGELOG.md              # Release history from v0.1.0-alpha to v0.6.0-alpha
│   ├── COMPATIBILITY.md          # Windows 10/11 & packaging evaluation
│   ├── RESEARCH.md               # Cross-referenced Windows research, sources & status
│   ├── ROADMAP.md                # Phased milestone tracking
│   └── SAFETY_MODEL.md           # Privilege, filesystem, registry & policy guards
├── rules/
│   └── core-rules.v1.json        # Initial versioned catalog of researched rules
├── src/
│   ├── CoreRefine.Core/          # Domain models, 8-stage engine, safety validator
│   ├── CoreRefine.Rules/         # Versioned JSON rule catalog loader & validator
│   ├── CoreRefine.Diagnostics/   # Read-only OS/hardware/WU probes & safe file scanner
│   ├── CoreRefine.Storage/       # SQLite history, audit log & recovery metadata store
│   └── CoreRefine.App/           # WPF (.NET 10) Fluent-style MVVM desktop shell
├── tests/
│   └── CoreRefine.Tests/         # xUnit automated test suite
├── CoreRefine.sln
├── Directory.Build.props
├── LICENSE
└── THIRD_PARTY_NOTICES.md
```

---

## Building & Testing

Prerequisites:
- Windows 10 (19045+) or Windows 11 (22H2+)
- .NET SDK supporting `net10.0` / `net10.0-windows` (.NET 10 LTS SDK or newer)

```powershell
dotnet restore CoreRefine.sln
dotnet build CoreRefine.sln -c Release --no-restore
dotnet test CoreRefine.sln -c Release --no-build
```

To run the desktop UI:

```powershell
dotnet run --project src/CoreRefine.App/CoreRefine.App.csproj
```

See [Windows Sandbox validation](docs/SANDBOX_VALIDATION.md) for the isolated cleanup, recovery and desktop smoke checks.

Start with **Smart Scan**, then open **Review maintenance options** to try the Recommended, Gaming, Minimal Windows or Custom profile. Choose individual options for a preview. Use **Applications** to find installed software and open the Windows-managed repair and uninstall interface. **Recovery** can return an eligible quarantined file after confirmation.
