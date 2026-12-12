# Changelog

All notable changes to **ClearMyWindows** are documented in this file.
Format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/) and [Semantic Versioning](https://semver.org/).

## [Unreleased]

### Added
- **Headless CLI & Scheduled Preview Scans (`CliRunner`, `TaskSchedulerManager`)**: `--cli` terminal mode defaulting strictly to non-destructive preview (`--dry-run`), structured `--json` output, `--low-storage-gb <N>` alerts, `--notify` desktop toast notifications, Recycle-Bin-only safe `--clean`, and Off / Daily / Weekly scheduled preview registration via `schtasks.exe`.
- **Plain-Language `"System & Reserved"` Explainer & Known Bug Detector (`SystemDataExplainer`)**: Breaks down `hiberfil.sys`, `pagefile.sys`, `Windows.old`, `WinSxS`, `DriverStore`, Delivery Optimization, and `.vhdx` virtual disks, and detects runaway `CapabilityAccessManager.db-wal` growth (advising installing `KB5095093` rather than unsafe manual deletion) and `CBS.log` / `cab_*` loops.
- **Developer Project Purge (`ProjectPurgeScanner`)**: Discovers manifest-verified `node_modules`, `target`, `.venv`/`venv`, `.next`/`.nuxt`/`.turbo`/`dist`/`build`, `.gradle`, `Pods`, and `.NET` `bin`/`obj` folders — pre-selecting only clean projects untouched for 30+ days while locking projects with uncommitted git changes.
- **Expanded Reversible Debloat & Drift Detection (`WindowsDebloatManager`)**: Transparent JSON-snapshot-backed `HKCU` switches for Windows Copilot, Windows Recall, OneDrive Auto-Launch, Edge Background/Sidebar/Shopping, Bing Start Search, and OS ads, post-Windows-Update drift detection (`Re-apply Drifted`), and removable consumer Appx bloatware scanning with hard-coded protection for Windows Defender, SmartScreen, Core Isolation, Store, Terminal, Calculator, and `winget`.
- **Browser Notification Scam Nuker, VHDX Compactor, DriverStore & Gaming Sweepers (`BrowserPushScanner`, `VhdxCompactor`, `DriverStoreScanner`, `GamingJunkScanner`)**: Chromium `Preferences` & Firefox `permissions.sqlite` scareware scoring and backup-first revocation; Win32 `VirtDisk.dll` WSL2/Docker `.vhdx` compaction on Windows 11 Home & Pro; `pnputil` superseded `DriverStore` cleanup with latest-driver lock; and Steam `libraryfolders.vdf` / Epic `_CommonRedist` & crash-dump sweeping.
- **History, Trends, Perceptual `dHash` Photos, Media Squeezer, Persistence Audit & Explorer Menu**: `"Why this is safe"` reasons on every scan item, `CleanupHistoryStore` with `.txt` audit log export, `StorageTrendStore` `"What Grew Since Last Scan"` deltas, 64-bit `dHash` `PhotoSimilarityScanner`, Recycle-Bin-first `MediaSqueezer`, offline `PersistenceAuditor`, `PrivacyScrubber` (JPEG/PNG/WebP/OpenXML), `ClipboardSanitizer`, and opt-in `HKCU` `ExplorerIntegrationManager`.

## [0.1.0] - 2026-12-12

### Added
- Initial `.NET 8` + DirectX WPF release with Smart Care, AI Tools, Applications & Orphaned `AppData` Leftovers, Space Lens, Performance & Startup, My Clutter, `SafetyPolicy`, `ExclusionStore`, and Win32 `SHFileOperationW` Recycle-Bin-first cleaning.
