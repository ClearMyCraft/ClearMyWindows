<div align="center">

<a href="https://clearmycraft.com/clearmywindows">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="docs/brand/banners/clearmywindows-hero-dark.png">
    <source media="(prefers-color-scheme: light)" srcset="docs/brand/banners/clearmywindows-hero-light.png">
    <img alt="ClearMyWindows — Free, open-source Windows 10/11 cleaner, AI cache sweeper, orphaned AppData uninstaller & Space Lens disk map" src="docs/brand/banners/clearmywindows-hero-dark.png" width="100%">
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

**ClearMyWindows** is a free, open-source native Windows 10/11 cleaner, orphaned `AppData` uninstaller, AI cache sweeper, and disk space visualizer built in **.NET 8** and hardware-accelerated **DirectX WPF** (self-contained single-file binaries for `x64` & `ARM64`).

Every scan runs **100% locally** with zero telemetry, kernel drivers, or background services, reveals exact file paths before touching anything, and moves cleaned items safely to the **Windows Recycle Bin** first (`SHFileOperationW` + `FOF_ALLOWUNDO`).

<p align="center">
  <img src="docs/screenshots/smart-care.png" width="900" alt="ClearMyWindows Smart Care overview">
</p>

## What's Inside

- **Smart Care & Virtual Disk / Gaming Sweepers** — One-click sweep across Windows temp folders, CrashDumps, Windows Error Reporting, Update downloads, DirectX / NVIDIA / AMD / Intel GPU shader caches, developer caches (`NuGet`, `npm`, `pnpm`, `Bun`, `Yarn`, `Cargo`, `Gradle`, `uv`, `pip`, `Go`, Visual Studio MEF), guided **WSL2 & Docker `.vhdx` Virtual Disk Compactor** (native `VirtDisk.dll` on Windows 11 Home & Pro), obsolete GPU/device **`DriverStore`** package cleaner, and **PC Gaming Redistributable (`_CommonRedist`) & Crash-Dump Sweeper** across Steam, Epic, GOG, and Xbox libraries.
- **Shield & Privacy** — Detect and block scareware/spam **Browser Web Push** notification sites across Chrome, Edge, Brave, Opera, Vivaldi, Arc, and Firefox (with automatic profile backups), audit forced browser policy hijacks, toggle **100% reversible Windows 11 `HKCU` De-Nag & OS Ad switches** (backed by JSON state snapshots), clean orphaned Explorer right-click **Context-Menu Ghosts**, strip **EXIF / GPS / Office OpenXML metadata** from photos & `.docx`/`.xlsx`/`.pptx` files, and sanitize `utm_*` / `fbclid` / `gclid` tracking URLs on the clipboard.
- **AI Tools & Worktrees** — Reclaim space from **Claude & Claude Code**, **ChatGPT & Codex**, **Gemini & Antigravity**, **xAI Grok**, **Cursor / Windsurf / Copilot**, opt-in **Ollama / LM Studio / HuggingFace** model stores, and parallel agent git worktrees (with uncommitted dirty-tree warnings) — while keeping `auth.json`, `.env`, SSH keys, and `CLAUDE.md` / `AGENTS.md` untouched.
- **Applications & Orphaned Leftovers** — Audit installed 64-bit & `WOW6432Node` Win32 apps across `HKLM` / `HKCU`, launch official vendor uninstallers, and detect orphaned `%APPDATA%` & `%LOCALAPPDATA%` remnants from previously uninstalled software.
- **Space Lens** — Fast async proportional map of your drive that skips NTFS junctions and symbolic links so scans never loop.
- **Performance & Startup** — Inspect `HKCU` / `HKLM` Registry `Run` entries, Startup folders, and live top memory & CPU processes.
- **My Clutter** — Uncover 100 MB+ files, 90+ day stale downloads, and verified 3-stage SHA-256 exact duplicates (keeping the oldest original unselected).
- **Exclusions & Assistant** — Persistent JSON path & folder exclusions (`Ctrl+,`), instant filter search, right-click Explorer & clipboard actions, and live CPU / RAM / Disk telemetry.

<table>
  <tr>
    <td width="50%">
      <img src="docs/screenshots/ai-tools.png" alt="AI Tools cleanup view" width="100%">
      <sub><b>AI Tools</b> — Safe caches &amp; VM bundles vs. opt-in git worktrees &amp; local LLM weights.</sub>
    </td>
    <td width="50%">
      <img src="docs/screenshots/space-lens.png" alt="Space Lens disk usage view" width="100%">
      <sub><b>Space Lens</b> — Drill into folders filling your drive with reparse-point safety.</sub>
    </td>
  </tr>
</table>

## Install

1. Download `ClearMyWindows-<version>-win-x64.zip` (or `win-arm64.zip`, or rolling [**Nightly**](https://github.com/ClearMyCraft/ClearMyWindows/releases/tag/nightly)) from [**GitHub Releases**](https://github.com/ClearMyCraft/ClearMyWindows/releases).
2. Extract the archive anywhere and run **`ClearMyWindows.exe`** (self-contained — no `.NET` install required).
3. **First launch:** Community builds are not Authenticode-signed with a commercial EV certificate. If Microsoft Defender SmartScreen prompts on first run, click **More info → Run anyway**.

## Build from Source

Requires the **.NET 8.0 SDK** on Windows 10 (21H2+) or Windows 11:

```powershell
git clone https://github.com/ClearMyCraft/ClearMyWindows.git
cd ClearMyWindows
dotnet test ClearMyWindows.sln --configuration Release
pwsh scripts/package.ps1 -Version 0.1.0-local
.\publish\win-x64\ClearMyWindows.exe
```

To preview the UI safely with synthetic Windows data (zero disk reads, zero deletions):

```powershell
.\publish\win-x64\ClearMyWindows.exe --demo
```

See [`docs/ARCHITECTURE.md`](docs/ARCHITECTURE.md) for solution boundaries, `SafetyPolicy` invariants, and headless snapshot flags.

## Contributing & License

Contributions, bug reports, and new Windows cleanup rules are welcome — see [`CONTRIBUTING.md`](CONTRIBUTING.md) or open an [issue](https://github.com/ClearMyCraft/ClearMyWindows/issues).

Part of [**Clear My Craft**](https://clearmycraft.com) · Licensed under [**GPL-3.0-or-later**](LICENSE).
