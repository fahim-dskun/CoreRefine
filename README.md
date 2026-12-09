# CoreRefine

**Less clutter. More control.**

CoreRefine is a Windows desktop app for inspecting storage, startup apps, installed software, and system settings. Run a Quick, Deep, or Custom scan, preview individual maintenance actions, and recover supported changes from the Recovery page.

**v0.9.0-beta** has 48 catalog rules. On Windows 11 24H2 build 26100, 22 user-scope rules can run after compatibility checks and explicit confirmation. The other 26 provide previews or inspection. Other Windows builds can scan and preview where compatible. Windows 10 22H2 diagnostics and native ARM64 behavior still need dedicated testing. [Compatibility and limitations](docs/COMPATIBILITY.md)

![CoreRefine Home in Windows Sandbox](docs/screenshots/home.png)

[See the maintenance review screen](docs/screenshots/review.png)

## Install and run

Extract a portable ZIP into a folder and open `CoreRefine.App.exe` alongside its bundled files. The self-contained ZIP includes the runtime. The smaller framework-dependent ZIP requires the .NET 10 Desktop Runtime. See the [packaging guide](docs/COMPATIBILITY.md#portable-builds) to create either variant from source.

Start with **Smart Scan**, then open **Review & Apply** to preview a maintenance profile. Review and confirm eligible changes individually. Quarantined files stay on disk until permanent removal, so same-volume quarantine does not reclaim their space.

## Build and contribute

CoreRefine uses C#, .NET 10, WPF, CommunityToolkit.Mvvm, and SQLite. From the repository root on Windows with the .NET 10 SDK:

```powershell
dotnet restore CoreRefine.sln
dotnet build CoreRefine.sln -c Debug --no-restore
dotnet test CoreRefine.sln -c Debug --no-build
dotnet run --project src/CoreRefine.App/CoreRefine.App.csproj --no-build
```

The [contributor guide](CONTRIBUTING.md) covers cloning, setup, pull requests, and rule changes. See the [architecture](docs/ARCHITECTURE.md) for code entry points, the [safety model](docs/SAFETY_MODEL.md) for execution and recovery controls, and the [roadmap](docs/ROADMAP.md) for starter tasks. The [validation summary](docs/HYBRID_VALIDATION.md) records beta evidence and open checks.

## License and acknowledgment

CoreRefine is developed by DSKUN.DEV under the [MIT License](LICENSE). See [third-party notices](THIRD_PARTY_NOTICES.md) for dependency licenses and research attribution.

**AI - Assisted**
