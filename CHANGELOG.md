# Changelog

All notable changes to **ClearMyWindows** are documented in this file.
Format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/) and [Semantic Versioning](https://semver.org/).

## [Unreleased]

### Added
- **Accessibility pass**: Narrator now names the caption buttons, sidebar items, scan and stop orbs, overview cards and every result-row checkbox (they used to read as an unnamed glyph or checkbox). With Windows *Animation effects* off, the drifting aurora, breathing orb and section transitions stop (the scan spinner keeps turning so long scans still show progress). Under a Windows contrast theme the glass palette switches to system colors and the decorative aurora is hidden.
- **Coding Agents in AI Tools**: Aider, Cline, Roo Code (in VS Code, Insiders, VSCodium, Cursor and Windsurf), Continue, goose, OpenCode and Zed. Rebuildable caches and logs are selected by default; task history, workspace checkpoints, chat sessions and undo snapshots are opt-in with an "Opt-in · Agent history" badge in all six languages. `oauth-keys.env` joins the SafetyPolicy protected list.

## [0.2.1] - 2026-12-13

### Changed
- **100% Whole-App Live Localization (`AppLocalizer`, `MainShellControl.xaml`, `ExclusionsWindow`, `MainViewModel`, `SectionTheme`)**: Expanded the 6-language catalog (`en`, `es`, `de`, `fr`, `ja`, `zh-Hans`) to 410 keys per locale covering every XAML context menu, Space Lens navigation button, Performance header, System & History explainer/compactor/scheduler/DriverStore toolbar, Shield & Privacy debloat/ghost/metadata panel, Hero feature card, Bento category card, warning badge, safety reason, dialog title, and footer summary.
- **Instant In-Place Language Refresh on Scanned Views**: Switching languages live immediately re-localizes already-scanned `MainViewModel` results, `SystemDataExplainer` storage buckets & bug alerts, `WindowsDebloatManager` `HKCU` switches, `ScanCategoryGroup` titles/descriptions, cleanup history & trend rows, and status banners without re-scanning disk paths or losing item selections.

## [0.2.0] - 2026-12-12

### Added
- **Opt-In `winget` App Updater (`WingetUpdaterManager`)**: Strictly disabled by default behind an explicit **`OFFLINE BY DEFAULT · OPT-IN NETWORK`** consent switch; never touches the network on startup or Smart Care scans. Supports non-destructive `"Check Without Installing"` (`winget upgrade --include-unknown --accept-source-agreements --disable-interactivity`) across English and localized UTF-8 tables, `< 1.0` version comparisons, `"Upgrade Selected"`, `"Copy winget Command"`, and synthetic `--demo` previews.
- **2D Laplacian Blurry Photo Detector & Sharpest Burst Selection (`PhotoSimilarityScanner`)**: Adds discrete 2D Laplacian focus variance scoring (`ComputeLaplacianSharpness` & `ScanBlurryPhotosAsync`) to flag out-of-focus / motion-blurred photos unchecked by default for safe review while keeping the sharpest frame in each 64-bit `dHash` burst cluster unselected as `"Best Shot"`.
- **Expanded Persistence Rules & Newly Uninstalled Leftover Diffing (`PersistenceAuditor`, `UninstallLeftoverSnapshotTracker`)**: Extends `PersistenceAuditor` to inspect `HKCU\Software\Microsoft\Windows\CurrentVersion\Internet Settings` (`ProxyEnable` / `ProxyServer` / `AutoConfigURL` PAC redirections) and `Image File Execution Options` (`IFEO`) `Debugger` hijack keys with transparent per-flag reasons; adds `UninstallLeftoverSnapshotTracker` to diff installed Registry Uninstall snapshots and highlight newly uninstalled applications that left behind orphaned `%APPDATA%` / `%LOCALAPPDATA%` directories.
- **6-Language Live Localization (`AppLocalizer`)**: Complete translations for **English (`en`)**, **Spanish (`es`)**, **German (`de`)**, **French (`fr`)**, **Japanese (`ja`)**, and **Simplified Chinese (`zh-Hans`)**, auto-detecting `CultureInfo.CurrentUICulture` on first run, persisting explicit user language overrides, and switching languages live in the UI without restarting.
- **Headless CLI & Scheduled Preview Scans (`CliRunner`, `TaskSchedulerManager`)**: `--cli` terminal mode defaulting strictly to non-destructive preview (`--dry-run`), structured `--json` output, `--low-storage-gb <N>` alerts, `--notify` desktop toast notifications, Recycle-Bin-only safe `--clean`, and Off / Daily / Weekly scheduled preview registration via `schtasks.exe`.
- **Plain-Language `"System & Reserved"` Explainer & Known Bug Detector (`SystemDataExplainer`)**: Breaks down `hiberfil.sys`, `pagefile.sys`, `Windows.old`, `WinSxS`, `DriverStore`, Delivery Optimization, and `.vhdx` virtual disks, and detects runaway `CapabilityAccessManager.db-wal` growth (advising installing `KB5095093` rather than unsafe manual deletion) and `CBS.log` / `cab_*` loops.
- **Developer Project Purge (`ProjectPurgeScanner`)**: Discovers manifest-verified `node_modules`, `target`, `.venv`/`venv`, `.next`/`.nuxt`/`.turbo`/`dist`/`build`, `.gradle`, `Pods`, and `.NET` `bin`/`obj` folders — pre-selecting only clean projects untouched for 30+ days while locking projects with uncommitted git changes.
- **Expanded Reversible Debloat & Drift Detection (`WindowsDebloatManager`)**: Transparent JSON-snapshot-backed `HKCU` switches for Windows Copilot, Windows Recall, OneDrive Auto-Launch, Edge Background/Sidebar/Shopping, Bing Start Search, and OS ads, post-Windows-Update drift detection (`Re-apply Drifted`), and removable consumer Appx bloatware scanning with hard-coded protection for Windows Defender, SmartScreen, Core Isolation, Store, Terminal, Calculator, and `winget`.
- **Browser Notification Scam Nuker, VHDX Compactor, DriverStore & Gaming Sweepers (`BrowserPushScanner`, `VhdxCompactor`, `DriverStoreScanner`, `GamingJunkScanner`)**: Chromium `Preferences` & Firefox `permissions.sqlite` scareware scoring and backup-first revocation; Win32 `VirtDisk.dll` WSL2/Docker `.vhdx` compaction on Windows 11 Home & Pro; `pnputil` superseded `DriverStore` cleanup with latest-driver lock; and Steam `libraryfolders.vdf` / Epic `_CommonRedist` & crash-dump sweeping.
- **History, Trends, Perceptual `dHash` Photos, Media Squeezer & Explorer Menu**: `"Why this is safe"` reasons on every scan item, `CleanupHistoryStore` with `.txt` audit log export, `StorageTrendStore` `"What Grew Since Last Scan"` deltas, Recycle-Bin-first `MediaSqueezer`, `PrivacyScrubber` (JPEG/PNG/WebP/OpenXML), `ClipboardSanitizer`, and opt-in `HKCU` `ExplorerIntegrationManager`.

## [0.1.0] - 2026-12-12

### Added
- Initial `.NET 8` + DirectX WPF release with Smart Care, AI Tools, Applications & Orphaned `AppData` Leftovers, Space Lens, Performance & Startup, My Clutter, `SafetyPolicy`, `ExclusionStore`, and Win32 `SHFileOperationW` Recycle-Bin-first cleaning.
