# CoreRefine

**Less clutter. More control.**

CoreRefine is a Windows desktop app for inspecting storage, startup apps, installed software, and system settings. Run a Quick, Deep, or Custom scan, preview individual maintenance actions, and recover supported changes from the Recovery page.

**v0.9.0-beta** has 62 catalog entries for Windows 10 and 11. You can run supported maintenance actions after selecting them. Windows repairs request administrator access and display progress in CoreRefine. Features that depend on a particular Windows version still check for that feature. [Compatibility and limitations](docs/COMPATIBILITY.md)

![CoreRefine Home in Windows Sandbox](docs/screenshots/home.png)

[See the maintenance review screen](docs/screenshots/review.png)

## Install and run

Download [v0.9.0-beta for Windows x64](https://github.com/fahim-dskun/CoreRefine/releases/tag/v0.9.0-beta). Run **Setup.exe** for per-user installation and beta updates. Open **Settings → App updates** to check immediately or install and restart. While the repository is private, sign in with GitHub CLI using an account with repository access. [Update access and channels](docs/COMPATIBILITY.md#installed-updates)

For manual updates, extract the portable ZIP into a folder and open `CoreRefine.App.exe` alongside its bundled files. The self-contained ZIP includes the runtime. The smaller framework-dependent ZIP requires the .NET 10 Desktop Runtime. See the [packaging guide](docs/COMPATIBILITY.md#portable-builds) to create either variant from source.

Start with **Smart Scan**, or select actions directly in **Clean**, **Declutter Windows**, or **System Repair**. Open **Review & Apply** and choose **Run selected actions**. In **Recovery**, restore files, undo registry changes, or permanently delete quarantine copies to reclaim their space.

## Build and contribute

CoreRefine uses C#, .NET 10, WPF, CommunityToolkit.Mvvm, and SQLite. From the repository root on Windows with the .NET 10 SDK:

```powershell
dotnet restore CoreRefine.sln
dotnet build CoreRefine.sln -c Debug --no-restore
dotnet test CoreRefine.sln -c Debug --no-build
dotnet run --project src/CoreRefine.App/CoreRefine.App.csproj --no-build
```

The [contributor guide](CONTRIBUTING.md) covers cloning, setup, pull requests, and rule changes. See the [architecture](docs/ARCHITECTURE.md) for code entry points, the [safety model](docs/SAFETY_MODEL.md) for execution and recovery controls, and the [roadmap](docs/ROADMAP.md) for starter tasks. The [validation summary](docs/SANDBOX_VALIDATION.md) records beta evidence and open checks.

## License and acknowledgment

CoreRefine is developed by DSKUN.DEV under the [MIT License](LICENSE). See [third-party notices](THIRD_PARTY_NOTICES.md) for dependency licenses and research attribution.

**AI - Assisted**
