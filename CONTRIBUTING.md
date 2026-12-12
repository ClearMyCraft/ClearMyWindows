# Contributing to ClearMyWindows

Thank you for helping keep **ClearMyWindows** fast, honest, and safe for every Windows user!

## Design & Safety Principles

1. **100% Local, Zero Telemetry** — Never add analytics, crash uploaders, remote feature flags, or background services/drivers.
2. **Recycle-Bin-First** — All user-triggered cleanups go through `RecycleBinCleaner` (`SHFileOperationW` with `FOF_ALLOWUNDO`) by default so cleaned items can be restored from the Windows Recycle Bin.
3. **Hard `SafetyPolicy` Invariants** — Never relax protections in `src/ClearMyWindows.Core/Safety/SafetyPolicy.cs` (`C:\Windows\System32`, `C:\Program Files`, registry hives, SSH keys, `.env`, `auth.json`, `.credentials.json`, `CLAUDE.md`, `AGENTS.md`).
4. **Opt-In for Irreplaceable or Expensive Data** — Local LLM model weights (`Ollama`, `LM Studio`, `HuggingFace`), parallel agent git worktrees, large user files, and stale downloads must always default to `IsSelectedByDefault = false`, and WSL2 `ext4.vhdx` virtual disks must remain `CleanupSafetyLevel.ReadOnlyInsight`.
5. **Cross-Platform Testable Core** — `ClearMyWindows.Core` targets `net8.0` and guards Windows Registry / Win32 P/Invoke calls with `RuntimeInformation.IsOSPlatform(OSPlatform.Windows) && OperatingSystem.IsWindows()`, allowing unit tests in `ClearMyWindows.Tests` to run anywhere.

## Local Development

1. Install the **.NET 8.0 SDK**.
2. Run the unit test suite:
   ```powershell
   dotnet test ClearMyWindows.sln --configuration Release
   ```
3. Launch the app in non-destructive synthetic demo mode when iterating on UI:
   ```powershell
   dotnet run --project src/ClearMyWindows.App -- --demo
   ```
4. Export a deterministic `1600x1040` UI snapshot:
   ```powershell
   dotnet run --project src/ClearMyWindows.App -- --demo --demo-section=smartCare --demo-snapshot=smoke.png
   ```

## Adding a Cleanup Rule

- **System, GPU Shader, or Developer Cache**: Add a non-overlapping `JunkRule` in `src/ClearMyWindows.Core/Scanners/JunkScanner.cs` and add an xUnit test in `tests/ClearMyWindows.Tests/ScannersTests.cs`.
- **AI Desktop / CLI / IDE Cache**: Add an `AIRule` in `src/ClearMyWindows.Core/Scanners/AIToolsScanner.cs`. Verify login files, API tokens, and instruction files (`CLAUDE.md`, `AGENTS.md`, `GEMINI.md`) are never targeted.
- **Vendor Allowlist for `AppData`**: Update `SystemVendorAllowlist` in `src/ClearMyWindows.Core/Scanners/AppUninstallerScanner.cs` if a core Windows or hardware driver vendor creates a shared `AppData` folder.

## License

By contributing to ClearMyWindows, you agree that your contributions will be licensed under [**GPL-3.0-or-later**](LICENSE).
