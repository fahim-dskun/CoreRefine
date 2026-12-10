# Architecture

CoreRefine is a .NET 10 desktop application. WPF and WPF-UI provide the shell, CommunityToolkit.Mvvm binds commands and state, and SQLite stores operation history and recovery records.

| Project | Responsibility and entry points |
|---|---|
| [CoreRefine.App](../src/CoreRefine.App) | `App.xaml.cs` wires services and starts the app. `MainWindow.xaml` defines views. `ViewModels/MainViewModel.cs` owns navigation, scan commands, selection, confirmation, and results. `Theming/` holds the Material 3 design system ([UI guidelines](UI_GUIDELINES.md)) and `Icons/` loads installed apps' icons. |
| [CoreRefine.Core](../src/CoreRefine.Core) | Platform-neutral models and contracts. `Engine/RemediationPipeline.cs` coordinates changes and `Safety/SafetyValidator.cs` enforces policy and eligibility. |
| [CoreRefine.Diagnostics](../src/CoreRefine.Diagnostics) | `SystemEvidenceCollector.cs` coordinates read-only probes. `AdvancedSystemScanner.cs` and `SafeFileScanner.cs` cover inventory and file scanning. `SafePipelineServices.cs` coordinates allowed writes, `OperationRecoveryService.cs` handles undo, and `QuarantineService.cs` handles file transfers. |
| [CoreRefine.Rules](../src/CoreRefine.Rules) | `JsonRuleCatalogProvider.cs` reads and validates the bundled [rule catalog](../rules/core-rules.v1.json). `RuleCatalogAuthenticator.cs` verifies detached signatures for external catalogs. |
| [CoreRefine.Storage](../src/CoreRefine.Storage) | `SqliteOperationHistoryStore.cs` owns schema migration, operation history, and quarantine journal persistence. |
| [CoreRefine.Tests](../tests/CoreRefine.Tests) | xUnit tests for the catalog, scanning, safety, rollback, persistence, and synthetic performance. |
| [Sandbox Validator](../sandbox/Validation) | Separate executable that exercises live guest rule workflows and recovery. Build and stage it using the [Sandbox scripts](SANDBOX_VALIDATION.md). |

The app composes the modules. The rules, diagnostics, and storage libraries depend on core contracts. The core has no WPF or database dependency.

## Remediation flow

1. Collect read-only evidence and match it against the catalog.
2. Build recommendations with impact, risk, and recovery details.
3. Check Windows feature requirements, permissions, device policy, and exact targets.
4. Run actions explicitly selected by the user. Preview is optional, and Windows servicing has a separate confirmation.
5. Persist recovery data before writing a setting or moving a file.
6. Execute the typed, allowlisted operation and verify the result by reading back state.
7. Record the outcome and expose safe undo or manual review in Recovery.

See the [safety model](SAFETY_MODEL.md) for execution and recovery requirements and the [rule matrix](RULE_VALIDATION_MATRIX.md) for current coverage.
