# Contributing to CoreRefine

## Quick start

Use Windows x64, Git, PowerShell, and the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0). Use Visual Studio with the **.NET desktop development** workload, VS Code with C# Dev Kit, or the .NET CLI. Use a Visual Studio release that supports .NET 10. GitHub access is required to clone the private repository.

```powershell
git clone https://github.com/fahim-dskun/CoreRefine.git
Set-Location CoreRefine
dotnet --version
dotnet restore CoreRefine.sln
dotnet build CoreRefine.sln -c Debug --no-restore
dotnet test CoreRefine.sln -c Debug --no-build
dotnet run --project src/CoreRefine.App/CoreRefine.App.csproj --no-build
```

Substitute `Release` in the build and test commands for the same configuration CI checks. To run Release, pass `-c Release` to `dotnet run`. The SDK configuration accepts servicing updates and later feature bands within .NET 10. Direct NuGet dependencies have explicit versions. The validated packages include checksums for the distributed bytes.

Use the [code map](docs/ARCHITECTURE.md) to find UI, diagnostics, and recovery entry points. Follow the [UI guidelines](docs/UI_GUIDELINES.md) for any change to the app's screens; AI coding agents get the same rules from [AGENTS.md](AGENTS.md). Read the [portable build guide](docs/COMPATIBILITY.md#portable-builds) for both ZIP variants and the [Sandbox guide](docs/SANDBOX_VALIDATION.md) before running any live maintenance test. To remove project build outputs, close the app, then use `dotnet clean CoreRefine.sln -c Debug` and `dotnet clean CoreRefine.sln -c Release`. Clean the separate Sandbox validator with `dotnet clean sandbox/Validation/Validation.csproj -c Release`. Preserve current packages and validation evidence when pruning older local stages.

## Branches and pull requests

Start from an up-to-date `main` and use a short branch name such as `fix/recovery-copy`, `feature/keyboard-navigation`, or `docs/cache-evidence`. Use imperative commit subjects, for example `Clarify the recovery collision message`. Keep related changes together and follow the [editor settings](.editorconfig) and nearby code conventions.

Open a pull request against `main`. Describe the behavior and tests, link the issue, and attach sanitized screenshots when they show a UI change. Wait for **Windows build and tests** and a teammate's review before merging. Request explicit maintainer review for any change to execution gates, allowed targets or commands, registry access, quarantine, undo, or compatibility. On a private personal repository, GitHub's enforced branch protection requires an eligible paid plan. If enabled later, require one approval and the Windows check, and keep force pushes and branch deletion blocked. Reviewability and the ability to merge during a teammate's absence are the trade-off. [GitHub branch protection](https://docs.github.com/en/repositories/configuring-branches-and-merges-in-your-repository/managing-protected-branches/about-protected-branches)

Use the [bug report template](.github/ISSUE_TEMPLATE/bug_report.md) to provide steps, expected and observed behavior, and the Windows build and CoreRefine version. Scrub usernames, paths, app inventories, database contents, and credentials before attaching logs or images.

## Adding or changing a rule

1. Check [licensing and research](docs/RESEARCH.md) and the [rule matrix](docs/RULE_VALIDATION_MATRIX.md). Provide evidence for the exact paths or values, application versions, Windows builds, expected effects, and side effects. Update `rules/core-rules.v1.json` with a unique stable ID.
2. Start with `executionEnabled: false`. Use the existing typed handler and describe protected files, active-app behavior, prerequisites, device policy, and the recovery or reinstall path. Add focused regression coverage for new behavior.
3. Run read-only diagnostics on a supported Windows machine. Use disposable fixtures in Windows Sandbox for live changes and verify both resulting state and restoration. Test failures, collisions, and recovery conflicts. Use persistent test systems for servicing, restart-dependent behavior, and real app regeneration.
4. Propose any eligibility change separately. Update the matrix with evidence for each supported build and ask a maintainer to review the [safety model](docs/SAFETY_MODEL.md). Real host mutations require approval for the specific operation and a tested recovery plan.
