# Changelog

All notable changes to **ClearMyWindows** are documented in this file.
Format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/) and [Semantic Versioning](https://semver.org/).

## [Unreleased]

## [0.1.0] - 2026-12-12

### Added
- **Smart Care (`JunkScanner`)**: System junk (`%TEMP%`, `C:\Windows\Temp`, CrashDumps, WER, ThumbCache insights, Windows Update & Delivery Optimization), GPU shader caches (DirectX `D3DSCache`, NVIDIA `DXCache`/`GLCache`/`NV_Cache`, AMD, Intel), non-overlapping developer caches (`NuGet`, `npm`, `pnpm`, `Bun`, `Yarn`, `Cargo`, `Gradle`, `pip`, `uv`, `Go`, Visual Studio `ComponentModelCache`), and read-only WSL2 `ext4.vhdx` virtual disk size inspection.
- **AI Tools & Worktrees (`AIToolsScanner`)**: Safe cache cleanup for Claude Desktop & Claude Code, ChatGPT & OpenAI Codex, Gemini & Antigravity, xAI Grok, and Cursor / Windsurf / Copilot; strictly opt-in local LLM weight detection (`Ollama`, `LM Studio`, `HuggingFace Hub`) and parallel agent git worktrees with uncommitted dirty-tree warnings.
- **Applications & Orphaned Leftovers (`AppUninstallerScanner`)**: `HKLM` / `HKCU` 64-bit and `WOW6432Node` Win32 inventory, official vendor uninstaller launcher, and orphaned `%APPDATA%` / `%LOCALAPPDATA%` folder detection cross-referenced against installed apps, active processes, and system vendor allowlists.
- **Space Lens (`SpaceLensScanner`)**: Fast async hierarchical directory tree mapper skipping NTFS junctions and reparse points.
- **Performance & Startup (`StartupScanner`)**: Registry `Run` & Startup folder audit plus live Working Set memory & CPU process consumers and `GlobalMemoryStatusEx` / `GetSystemTimes` header telemetry.
- **My Clutter (`ClutterScanner`)**: Large files (`100 MB+`), stale downloads (`90+ days`), and 3-stage SHA-256 exact duplicate finder preserving the oldest original unselected.
- **Hard Safety & Recycle-Bin-First Cleaning (`SafetyPolicy`, `ExclusionStore`, `RecycleBinCleaner`)**: Blocks `System32`, `Program Files`, registry hives, `.ssh`, `.env`, `auth.json`, `.credentials.json`, and `CLAUDE.md` / `AGENTS.md`; moves cleaned items to the Windows Recycle Bin via Win32 `SHFileOperationW` (`FOF_ALLOWUNDO`); persists exclusions to `%LOCALAPPDATA%\ClearMyWindows\exclusions.json`.
- **Aurora-Glass DirectX WPF UI & Headless Snapshot Mode**: Borderless `WindowChrome` window, drifting per-section ambient aurora transitions, floating glass sidebar, 3-stage Hero / Scanning / Bento workflow, `--demo` synthetic dataset, and `--demo-snapshot=<out.png>` headless STA `RenderTargetBitmap` exporter.
