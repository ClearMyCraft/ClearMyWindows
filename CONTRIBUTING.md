# Contributing to ClearMyWindows

Thanks for helping keep **ClearMyWindows** fast, honest, and safe for Windows users! Bug reports, cleanup rule proposals, translations, docs, and C# pull requests are welcome.

## Local Setup

Requirements: **.NET 10 SDK**. The tests run and the whole solution builds on any OS; running the app needs Windows 10/11.

```powershell
git clone https://github.com/ClearMyCraft/ClearMyWindows.git
cd ClearMyWindows

# Run the unit test suite
dotnet test ClearMyWindows.sln --configuration Release

# Launch the UI in non-destructive demo mode
dotnet run --project src/ClearMyWindows.App -- --demo
```

To capture a synthetic `1600x1040` screenshot for docs or PRs (never screenshot real personal folders):

```powershell
dotnet run --project src/ClearMyWindows.App -- --demo --demo-section=smartCare --demo-snapshot=smoke.png
```

## Project Layout

| Path | Purpose |
| --- | --- |
| `src/ClearMyWindows.Core` | Cross-platform testable scanners, safety policy, debloat, history, localization, and CLI |
| `src/ClearMyWindows.App` | Native WPF UI and ViewModels |
| `tests/ClearMyWindows.Tests` | xUnit tests for scanners, safety rules, privacy tools, and CLI |
| `scripts/package.ps1` | Builds portable single-file `win-x64` / `win-arm64` zips and checksums |

## Adding a Cleanup Rule

- **System, gaming, or developer cache:** Add a rule in `src/ClearMyWindows.Core/Scanners/JunkScanner.cs` and an xUnit test in `tests/ClearMyWindows.Tests/ScannersTests.cs`.
- **AI tool cache:** Add a rule in `src/ClearMyWindows.Core/Scanners/AIToolsScanner.cs` (never target logins, API keys, `.env`, or `CLAUDE.md` / `AGENTS.md` / `GEMINI.md`).
- **Shared vendor `AppData` allowlist:** Update `SystemVendorAllowlist` in `src/ClearMyWindows.Core/Scanners/AppUninstallerScanner.cs` if a core Windows or driver vendor shares an `AppData` directory.

## Safety Rules

Every PR must follow the family-wide [SAFETY.md](https://github.com/ClearMyCraft/.github/blob/main/SAFETY.md) and these rules, which [`.claude/rules/safety.md`](.claude/rules/safety.md) explains in detail:

1. **Offline by default.** Never add analytics, crash reporters, remote flags, or background services/drivers. Optional network tools (like the `winget` updater) must remain opt-in and off by default.
2. **Ask, then Recycle Bin first.** Show a confirmation that says where the items go, then remove them only through `RecycleBinCleaner` so they can be restored.
3. **Never weaken `SafetyPolicy`.** Keep `C:\Windows\System32`, `C:\Program Files`, registry hives, SSH keys, `.env`, credentials, Windows Defender, SmartScreen, and Core Isolation protected.
4. **Keep risky or large items opt-in.** AI chats, local LLM weights, git worktrees, blurry photos, large files, and stale downloads must default to unselected.
5. **Keep Core cross-platform testable.** Guard Windows-only APIs in `ClearMyWindows.Core` so `dotnet test` keeps passing everywhere.

## Pull Requests

1. Fork the repo and branch from `main`.
2. Make sure `dotnet test ClearMyWindows.sln --configuration Release` passes.
3. Add a line under **Unreleased** in `CHANGELOG.md` for user-facing changes.
4. Follow our [Code of Conduct](https://github.com/ClearMyCraft/.github/blob/main/CODE_OF_CONDUCT.md).

## License

ClearMyWindows is licensed under [**GPL-3.0-or-later**](LICENSE). By submitting a contribution, you agree to license it under the same terms.
