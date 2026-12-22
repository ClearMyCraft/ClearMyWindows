<div align="center">

<a href="https://clearmycraft.com/clearmywindows">
  <picture>
    <source media="(prefers-color-scheme: dark)" srcset="docs/brand/banners/clearmywindows-hero-dark.png">
    <source media="(prefers-color-scheme: light)" srcset="docs/brand/banners/clearmywindows-hero-light.png">
    <img alt="ClearMyWindows — Free, open-source Windows 10/11 cleaner, reversible debloat & disk space visualizer" src="docs/brand/banners/clearmywindows-hero-dark.png" width="100%">
  </picture>
</a>

<p>
  <a href="https://github.com/ClearMyCraft/ClearMyWindows/actions/workflows/ci.yml"><img alt="CI" src="https://github.com/ClearMyCraft/ClearMyWindows/actions/workflows/ci.yml/badge.svg?style=flat-square"></a>
  <a href="https://github.com/ClearMyCraft/ClearMyWindows/releases"><img alt="Release" src="https://img.shields.io/github/v/release/ClearMyCraft/ClearMyWindows?include_prereleases&sort=semver&style=flat-square&color=7a5af8"></a>
  <img alt=".NET 10 · Windows 10/11" src="https://img.shields.io/badge/.NET%2010-Windows%2010%2F11-512BD4?style=flat-square&logo=dotnet&logoColor=white">
  <a href="LICENSE"><img alt="License: GPL-3.0" src="https://img.shields.io/badge/license-GPL--3.0-2563eb?style=flat-square"></a>
</p>

<p>
  <a href="https://github.com/ClearMyCraft/ClearMyWindows/releases"><b>Download (.zip)</b></a> ·
  <a href="https://clearmycraft.com/clearmywindows"><b>Website</b></a> ·
  <a href="docs/ARCHITECTURE.md"><b>Architecture</b></a> ·
  <a href="CONTRIBUTING.md"><b>Contributing</b></a>
</p>

</div>

**ClearMyWindows** is a free, open-source Windows 10/11 cleaner, reversible privacy toolkit, app leftover finder, and disk space map built natively with .NET 10 and WPF (portable single-file builds for x64 and ARM64).

- **Offline by default** — Zero telemetry, kernel drivers, or background services (the optional `winget` app update checker is off unless you turn it on).
- **Nothing hidden** — Every item shows its exact file or registry path and a plain-English reason why it is safe before you confirm.
- **Recycle Bin first** — The app asks before it cleans, then moves files to the Windows Recycle Bin. If the Recycle Bin is turned off for a drive, the item stays where it is. Every Windows 11 debloat toggle has a 1-click undo snapshot.
- **6 languages** — Switch live between English, Spanish, German, French, Japanese, and Simplified Chinese.

<p align="center">
  <img src="docs/screenshots/smart-care.png" width="900" alt="ClearMyWindows Smart Care overview">
</p>

## What It Does

- **Smart Care & Gaming Caches** — Cleans Windows temp folders, crash dumps, Update downloads, GPU shader caches (DirectX, NVIDIA, AMD, Intel), developer package caches (`NuGet`, `npm`, `pnpm`, `Cargo`, `Gradle`, `pip`, `Go`), and duplicate Steam/Epic/GOG redistributables.
- **AI Tools & Developer Project Purge** — Reclaims caches and optional local models from Claude, ChatGPT/Codex, Gemini, Cursor, Windsurf, Ollama, and LM Studio, plus stale `node_modules` / `target` / `.venv` / `bin`/`obj` build folders (only pre-selecting projects untouched for 30+ days and locking repos with uncommitted git changes).
- **Shield, Reversible Debloat & Privacy** — Silences scam browser push notifications (with profile backups); audits startup entries, proxies, and scheduled tasks offline; provides reversible switches for Windows Copilot, Recall, OneDrive auto-launch, Edge clutter, and OS ads (never touching Windows Defender, SmartScreen, or Core Isolation); cleans orphaned Explorer context menus; strips hidden EXIF/GPS and Office author metadata; and cleans tracking parameters from copied links.
- **Applications & Opt-In `winget` Updater** — Lists installed Win32 and removable preinstalled Store apps, finds orphaned `AppData` leftovers after uninstalls, and includes an opt-in `winget` updater to preview or upgrade apps on demand.
- **Space Lens & Explorer Integration** — Visual drive map that safely skips NTFS junctions/symlinks, plus an optional right-click *"Scan Folder with ClearMyWindows"* menu entry.
- **My Clutter & Media Squeezer** — Finds large/old files, exact duplicates, similar burst photos (keeping the sharpest shot unselected), and blurry photos for review, plus a Recycle-Bin-first image squeezer.
- **System Storage, Virtual Disks & History** — Explains Windows' "System & Reserved" storage (including known Windows 11 storage bugs), compacts WSL2/Docker `.vhdx` disks on Home & Pro, removes superseded old drivers, and tracks Cleanup History, storage trends, and optional read-only scheduled previews.

<table>
  <tr>
    <td width="50%">
      <img src="docs/screenshots/ai-tools.png" alt="ClearMyWindows AI Tools view" width="100%">
      <sub><b>AI Tools &amp; Dev Purge</b> — Safe caches and stale builds vs. dirty git repos and local models.</sub>
    </td>
    <td width="50%">
      <img src="docs/screenshots/shield-privacy.png" alt="ClearMyWindows Shield and Privacy view" width="100%">
      <sub><b>Shield &amp; Privacy</b> — Push-notification shield, reversible Windows 11 switches, and metadata scrubbers.</sub>
    </td>
  </tr>
  <tr>
    <td width="50%">
      <img src="docs/screenshots/applications.png" alt="ClearMyWindows Applications view" width="100%">
      <sub><b>Applications</b> — Installed apps alongside orphaned AppData leftovers.</sub>
    </td>
    <td width="50%">
      <img src="docs/screenshots/space-lens.png" alt="ClearMyWindows Space Lens view" width="100%">
      <sub><b>Space Lens</b> — Drill down to see which folders are filling your drive.</sub>
    </td>
  </tr>
</table>

## Install

1. Download `ClearMyWindows-<version>-win-x64.zip` (or `win-arm64.zip`, or rolling [**Nightly**](https://github.com/ClearMyCraft/ClearMyWindows/releases/tag/nightly)) from [**GitHub Releases**](https://github.com/ClearMyCraft/ClearMyWindows/releases).
2. Extract anywhere and launch **`ClearMyWindows.exe`** (self-contained — no `.NET` install required).
3. **First launch:** Community builds are unsigned. If Microsoft Defender SmartScreen pauses the first launch, click **More info → Run anyway**.

## Command Line (CLI)

Run scriptable scans from PowerShell or Terminal. Dry-run is the default; nothing is moved unless you explicitly pass `--clean` (and removals still go to the Recycle Bin). `--dry-run` always wins, and an unknown option stops the run with exit code 64:

```powershell
.\ClearMyWindows.exe --cli --dry-run
.\ClearMyWindows.exe --cli --json --low-storage-gb 20
.\ClearMyWindows.exe --cli --clean
```

## Build from Source

Requires the **.NET 10 SDK** on Windows 10 (21H2+) or Windows 11:

```powershell
git clone https://github.com/ClearMyCraft/ClearMyWindows.git
cd ClearMyWindows
dotnet test ClearMyWindows.sln --configuration Release
pwsh scripts/package.ps1 -Version 0.3.0-local
.\publish\win-x64\ClearMyWindows.exe --demo
```

## Documentation & Community

- [Architecture & safety guarantees](docs/ARCHITECTURE.md)
- [Contributing](CONTRIBUTING.md) · [Issues](https://github.com/ClearMyCraft/ClearMyWindows/issues)
- **Clear My Craft family:** [Mac](https://github.com/ClearMyCraft/ClearMyMac) · [Windows](https://github.com/ClearMyCraft/ClearMyWindows) · [iPhone](https://github.com/ClearMyCraft/ClearMyiPhone) · [Android](https://github.com/ClearMyCraft/ClearMyAndroid) · [clearmycraft.com](https://clearmycraft.com)

Licensed under [**GPL-3.0-or-later**](LICENSE).
