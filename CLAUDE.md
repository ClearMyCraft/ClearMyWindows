# ClearMyWindows

Windows 10/11 cleaner, reversible privacy toolkit and disk explorer. .NET 10, WPF, one NuGet package at run time (`Microsoft.Data.Sqlite`). Part of [Clear My Craft](https://clearmycraft.com), alongside ClearMyMac, ClearMyiPhone and ClearMyAndroid.

People run this app on the only copy of their work. When speed, polish or a bigger "junk found" number competes with safety, safety wins.

## Commands

```powershell
dotnet build ClearMyWindows.sln -c Release      # works on Linux and macOS too
dotnet test ClearMyWindows.sln -c Release       # works on Linux and macOS too
pwsh scripts/package.ps1 -Version 0.3.0-local   # portable x64 and ARM64 zips, Windows only
dotnet run --project src/ClearMyWindows.App -- --demo   # sample data, touches nothing on disk
```

Run the build and the tests before opening a pull request. Warnings are errors.

## Where things live

- `src/ClearMyWindows.Core`: decisions. What to offer, what is selected by default, what may be removed. No WPF here, so all of it can be tested on any system.
  - `Safety/SafetyPolicy.cs` and `Cleaning/RecycleBinCleaner.cs`: the only way a file leaves the disk.
  - `Utilities/SystemTools.cs`: full paths of the programs the app starts.
  - `Localization/`: every visible string in six languages.
- `src/ClearMyWindows.App`: the WPF shell. `MainViewModel` asks for confirmation and shows results.
- `tests/ClearMyWindows.Tests`: xUnit. Each test works in its own `TempTestSandbox`.
- `docs/ARCHITECTURE.md` explains how the pieces fit.

Put a new decision in Core with a test, and keep the App project free of judgement. Guard Windows-only calls with `OperatingSystem.IsWindows()` so the tests keep running everywhere.

## Rules

Read these before touching the matching code:

- `.claude/rules/safety.md`: selecting, removing, Git checks, starting programs, network use.
- `.claude/rules/copy-and-localization.md`: any text a person can see.

## Finishing a change

- Add a line under **Unreleased** in `CHANGELOG.md` when a user would notice the change.
- The version lives only in `Directory.Build.props` and must equal the newest release in `CHANGELOG.md`; a test checks it.
- Take screenshots with `--demo --demo-section=<name> --demo-snapshot=<file>.png`. Never commit one from a real PC.
