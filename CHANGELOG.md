# Changelog

All notable changes to **ClearMyWindows** are documented in this file.
Format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/) and [Semantic Versioning](https://semver.org/).

## [Unreleased]

## [0.4.0] - 2026-12-22

### Added
- The app now asks before it cleans, deletes permanently, empties the Recycle Bin, compacts a virtual disk (which shuts down WSL) or removes drivers. It says where the items go and warns when they may hold uncommitted Git changes.

### Changed
- Moved to .NET 10, which Microsoft supports until November 2028. Support for .NET 8 ended in November 2026.
- Cache and temp folders are emptied instead of removed, and files in `%TEMP%` that are younger than a day stay, because a running installer may still need them.
- After a cleanup the app says that items were moved and that emptying the Recycle Bin frees the space.
- Saved Gemini CLI chats and checkpoints are no longer selected by default, and neither are folders of programs that seem to be uninstalled. They can hold game saves or the data of a portable app.
- `--dry-run` wins over `--clean`, and an unknown command line option stops the run.

### Fixed
- An exclusion inside a folder was ignored when the whole folder was cleaned. The folder now stays.
- If the Recycle Bin is turned off for a drive, items stay where they are. Windows used to delete them permanently.
- The image squeezer and the metadata scrubber replaced the original even when it could not be moved to the Recycle Bin.
- Git folders counted as clean when Git was missing, failed or was slow. They now count as having uncommitted changes.
- Cleanup History listed selected items that had not been removed.

### Security
- System folders are protected on every drive, not only on `C:`. Browser password files, `.kube` and `.azure` are protected too, and shared folders such as Documents can never be removed as a whole.
- Windows tools are started by their full path, so a program placed next to the portable app cannot take their place.

## [0.3.0] - 2026-12-18

### Added
- **Coding Agents in AI Tools**: Added Aider, Cline, Roo Code (VS Code, Insiders, VSCodium, Cursor, Windsurf), Continue, goose, OpenCode, and Zed, with rebuildable caches selected by default, history/checkpoints opt-in, and `oauth-keys.env` protected in `SafetyPolicy`.
- **Accessibility pass**: Added Narrator names for window buttons, sidebar items, scan orbs, overview cards, and result checkboxes; respects Windows *Animation effects* off and Windows high-contrast themes.

## [0.2.2] - 2026-12-18

### Changed
- Rewrote `README.md` and `CONTRIBUTING.md` for clarity and readability.
- Added GitHub issue templates, pull request template, release-notes categories, and Dependabot configuration.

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
