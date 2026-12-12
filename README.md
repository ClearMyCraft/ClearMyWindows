<div align="center">

<a href="https://clearmycraft.com/clearmywindows">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="docs/brand/banners/clearmywindows-hero-dark.png">
    <source media="(prefers-color-scheme: light)" srcset="docs/brand/banners/clearmywindows-hero-light.png">
    <img alt="ClearMyWindows — Free, open-source Windows 10/11 cleaner, AI & dev cache sweeper, reversible debloat, orphaned AppData uninstaller & Space Lens disk map" src="docs/brand/banners/clearmywindows-hero-dark.png" width="100%">
  </picture>
</a>

<p>
  <a href="https://github.com/ClearMyCraft/ClearMyWindows/actions/workflows/ci.yml"><img alt="CI" src="https://github.com/ClearMyCraft/ClearMyWindows/actions/workflows/ci.yml/badge.svg?style=flat-square"></a>
  <a href="https://github.com/ClearMyCraft/ClearMyWindows/releases"><img alt="Release" src="https://img.shields.io/github/v/release/ClearMyCraft/ClearMyWindows?include_prereleases&sort=semver&style=flat-square&color=7a5af8"></a>
  <img alt=".NET 8 · Windows 10/11" src="https://img.shields.io/badge/.NET%208-Windows%2010%2F11-512BD4?style=flat-square&logo=dotnet&logoColor=white">
  <a href="LICENSE"><img alt="License: GPL-3.0" src="https://img.shields.io/badge/license-GPL--3.0-2563eb?style=flat-square"></a>
</p>

<p>
  <a href="https://github.com/ClearMyCraft/ClearMyWindows/releases"><b>Download (.zip)</b></a> ·
  <a href="https://clearmycraft.com/clearmywindows"><b>Website</b></a> ·
  <a href="docs/ARCHITECTURE.md"><b>Architecture</b></a> ·
  <a href="CONTRIBUTING.md"><b>Contributing</b></a>
</p>

</div>

**ClearMyWindows** is a free, open-source native Windows 10/11 cleaner, developer & AI cache sweeper, reversible privacy/debloat toolkit, orphaned `AppData` uninstaller, and disk space visualizer built in **.NET 8** and hardware-accelerated **DirectX WPF** (self-contained single-file binaries for `x64` & `ARM64`).

Every scan runs **100% locally** with zero telemetry, kernel drivers, or background services (with an explicit **`OFFLINE BY DEFAULT · OPT-IN NETWORK`** boundary around the optional `winget` app update checker), explains **why each item is safe** with exact file and registry paths, supports **6 live-switchable UI languages** (`en`, `es`, `de`, `fr`, `ja`, `zh-Hans`), and moves cleaned items safely to the **Windows Recycle Bin** first (`SHFileOperationW` + `FOF_ALLOWUNDO`).

<p align="center">
  <img src="docs/screenshots/smart-care.png" width="900" alt="ClearMyWindows Smart Care overview">
</p>

## What's Inside

- **Smart Care & Gaming Sweeper** — Sweeps Windows temp folders, CrashDumps, WER, Update downloads, DirectX / NVIDIA / AMD / Intel GPU shader caches, developer package caches (`NuGet`, `npm`, `pnpm`, `Bun`, `Yarn`, `Cargo`, `Gradle`, `uv`, `pip`, `Go`, Visual Studio MEF), and duplicate Steam / Epic / GOG `_CommonRedist` installers & engine crash dumps.
- **AI Tools & Developer Project Purge** — Reclaims space from **Claude & Claude Code**, **ChatGPT & Codex**, **Gemini & Antigravity**, **xAI Grok**, **Cursor / Windsurf / Copilot**, 30+ day dormant `node_modules` / Cargo `target` / Python `.venv` / `.NET` `bin`/`obj` folders (verified by sibling manifests and locked when git repos have uncommitted changes), plus opt-in **Ollama / LM Studio / HuggingFace** weights and parallel agent git worktrees — while protecting `auth.json`, `.env`, SSH keys, and `CLAUDE.md` / `AGENTS.md`.
- **Shield, Reversible Debloat & Privacy** — Blocks browser push-notification scams across Chrome, Edge, Brave, Opera, Vivaldi, Arc & Firefox with profile backups; audits `RunOnce`, non-Microsoft Scheduled Tasks, WinINet `ProxyServer` / `AutoConfigURL` (PAC) hijacks, and `Image File Execution Options` (`IFEO`) `Debugger` overrides; toggles transparent JSON-snapshot-backed `HKCU` switches for **Windows Copilot**, **Windows Recall**, **OneDrive Auto-Launch**, **Edge Sidebar/Shopping**, **Bing Start Search**, and OS ads with **post-Windows-Update drift detection** (never disabling Windows Defender, SmartScreen, or Core Isolation); cleans orphaned Explorer context-menu ghosts; strips JPEG/PNG/WebP EXIF/GPS & `.docx`/`.xlsx`/`.pptx` author metadata offline; and scrubs `utm_*` / `fbclid` / `gclid` tracking URLs from your clipboard.
- **Applications, Orphaned Leftovers & Opt-In `winget` Updater** — Audits 64-bit & `WOW6432Node` Win32 apps, launches official vendor uninstallers, detects orphaned `%APPDATA%` & `%LOCALAPPDATA%` remnants (including newly uninstalled software diffs via `UninstallLeftoverSnapshotTracker`), lists removable preinstalled consumer Store Appx bloatware (hard-protecting Store, Terminal, Calculator, `winget`, and Windows Security), and includes an **`OFFLINE BY DEFAULT · OPT-IN NETWORK`** `winget` App Updater (`Check Without Installing` preview, `Upgrade Selected`, and `Copy winget Command`).
- **Space Lens & Explorer Integration** — Fast async proportional drive map that skips NTFS junctions/symlinks, plus an opt-in `HKCU` Explorer folder right-click menu (`Scan Folder with ClearMyWindows`).
- **My Clutter, Perceptual `dHash` & 2D Laplacian Blurry Photos + Media Squeezer** — Finds 100 MB+ files, 90+ day stale downloads, 3-stage SHA-256 exact duplicates, 64-bit perceptual `dHash` burst/similar photos (keeping the sharpest shot unselected as `"Best Shot"`), and out-of-focus / motion-blurred photos via 2D Laplacian focus variance (always unchecked by default for review), plus a Recycle-Bin-first JPEG/PNG Media Squeezer.
- **6-Language Live UI, System Storage Explainer, History, Trends & CLI** — Live restart-free localization in **English (`en`)**, **Spanish (`es`)**, **German (`de`)**, **French (`fr`)**, **Japanese (`ja`)**, and **Simplified Chinese (`zh-Hans`)**; plain-English `"System & Reserved"` breakdown (`hiberfil.sys`, `pagefile.sys`, `Windows.old`, `WinSxS`) with known Windows 11 storage-bug detection (`CapabilityAccessManager.db-wal` growth fix advisory); Guided `VirtDisk.dll` WSL2/Docker `.vhdx` compactor (works on Windows 11 Home & Pro); `pnputil` superseded `DriverStore` cleaner; Cleanup History with `.txt` audit log export; `"What Grew Since Last Scan"` storage trends; scheduled read-only preview alerts; and a `--cli` headless mode.

<table>
  <tr>
    <td width="50%">
      <img src="docs/screenshots/ai-tools.png" alt="AI Tools and Developer Project Purge view" width="100%">
      <sub><b>AI Tools &amp; Dev Purge</b> — Safe AI caches &amp; 30+ day dormant builds vs. dirty git repos &amp; local LLM weights.</sub>
    </td>
    <td width="50%">
      <img src="docs/screenshots/shield-privacy.png" alt="Shield, Debloat and Privacy view" width="100%">
      <sub><b>Shield &amp; Privacy</b> — Browser Push Nuker, reversible Copilot/Recall HKCU switches with drift detection &amp; EXIF/URL scrubbers.</sub>
    </td>
  </tr>
  <tr>
    <td width="50%">
      <img src="docs/screenshots/applications.png" alt="Applications and orphaned AppData leftovers view" width="100%">
      <sub><b>Applications</b> — Installed Win32 inventory alongside orphaned Roaming &amp; Local AppData remnants.</sub>
    </td>
    <td width="50%">
      <img src="docs/screenshots/space-lens.png" alt="Space Lens disk usage view" width="100%">
      <sub><b>Space Lens</b> — Drill into directories occupying your drive with NTFS reparse-point safety.</sub>
    </td>
  </tr>
</table>

## Install & Headless CLI

1. Download `ClearMyWindows-<version>-win-x64.zip` (or `win-arm64.zip`, or rolling [**Nightly**](https://github.com/ClearMyCraft/ClearMyWindows/releases/tag/nightly)) from [**GitHub Releases**](https://github.com/ClearMyCraft/ClearMyWindows/releases).
2. Extract anywhere and launch **`ClearMyWindows.exe`** (self-contained — no `.NET` install required). If Microsoft Defender SmartScreen pauses first launch of the unsigned community binary, click **More info → Run anyway**.
3. For terminal or scripted preview audits (`--dry-run` is strictly the default and never modifies files):

```powershell
.\ClearMyWindows.exe --cli --dry-run
.\ClearMyWindows.exe --cli --json --low-storage-gb 20
.\ClearMyWindows.exe --cli --clean   # Moves only safe default-selected caches to Recycle Bin
```

## Build from Source

Requires the **.NET 8.0 SDK** on Windows 10 (21H2+) or Windows 11:

```powershell
git clone https://github.com/ClearMyCraft/ClearMyWindows.git
cd ClearMyWindows
dotnet test ClearMyWindows.sln --configuration Release
pwsh scripts/package.ps1 -Version 0.2.0-local
.\publish\win-x64\ClearMyWindows.exe --demo
```

See [`docs/ARCHITECTURE.md`](docs/ARCHITECTURE.md) for package boundaries, `SafetyPolicy` invariants, and CLI / snapshot flags, and [`CONTRIBUTING.md`](CONTRIBUTING.md) to contribute rules or fixes.

Part of [**Clear My Craft**](https://clearmycraft.com) · Licensed under [**GPL-3.0-or-later**](LICENSE).
