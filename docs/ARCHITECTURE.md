# ClearMyWindows Architecture

`ClearMyWindows` separates all scanning, diagnostics, reversible registry/profile operations, and Win32 cleanup engines from the DirectX WPF presentation shell so every invariant is deterministically unit-tested.

## Solution Layout

```text
ClearMyWindows.sln
├── src/
│   ├── ClearMyWindows.Core/        # net10.0 — Cross-platform testable scanners, debloat, history, CLI & Win32 guards
│   └── ClearMyWindows.App/         # net10.0-windows (WPF) — DirectX Aurora-Glass shell, MVVM state & headless renderer
├── tests/
│   └── ClearMyWindows.Tests/       # net10.0 (xUnit) — Unit tests across scanners, safety blocks, SQLite/JSON, EXIF, dHash & CLI
├── scripts/
│   └── package.ps1                 # Publishes self-contained single-file win-x64 & win-arm64 .zip archives + SHA256SUMS.txt
└── Resources/
    ├── app.ico                     # Multi-resolution Windows executable & taskbar icon
    └── LogoMark.png                # 3D 4-pane window & squeegee brand mark
```

## Core Engines (`ClearMyWindows.Core`)

1. **`SafetyPolicy` & `ExclusionStore` (`Safety/`)**
   Hard-blocks critical Windows system trees on every drive (`C:\Windows\System32`, `SysWOW64`, `WinSxS`, `C:\Program Files`, `C:\Program Files (x86)`), registry hives (`NTUSER.DAT`, `SAM`, `SYSTEM`, `SOFTWARE`), SSH/GPG keys (`.ssh`, `.pem`, `.pfx`), browser password files, `.kube` and `.azure`, developer secrets (`.env*`, `.npmrc`, `.pypirc`), AI tool credentials (`auth.json`, `.credentials.json`), and agent instruction files (`CLAUDE.md`, `AGENTS.md`, `GEMINI.md`). User exclusions persist in `%LOCALAPPDATA%\ClearMyWindows\exclusions.json` with boundary-safe directory prefix matching.
   - `IsProtectedPath` decides what scanners may enter or list. `IsRemovalBlocked` is stricter and is what the cleaner asks: it also refuses shared folders as a whole, such as Documents, the profile itself or `AppData\Roaming`, while things inside them can still be offered.
   - Paths are normalised first, so `..` and `\\?\` spellings cannot get around a rule.
   - Every program the app starts (`git`, `pnputil`, `schtasks` and so on) is started by its full path through `SystemTools`, never from the app's own folder.

2. **`RecycleBinCleaner` (`Cleaning/RecycleBinCleaner.cs`)**
   Uses Win32 `shell32.dll` `SHFileOperationW` (`FO_DELETE` + `FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_NOERRORUI | FOF_SILENT | FOF_WANTNUKEWARNING` with double-null-terminated `\0\0` UTF-16 paths) so cleaned files and directories move to the Windows Recycle Bin first. It refuses when the Recycle Bin is turned off for the drive, because Windows would delete the item for good. An exclusion inside an item keeps the item. Items marked `KeepsFolder` (caches, `%TEMP%`) lose their contents entry by entry while the folder stays, and `OnlyOlderThan` leaves files alone that a running installer may still need. `CleanOperationResult.CleanedItems` lists what was removed, and only that goes into Cleanup History. Every `ScanItem` carries a plain-English `SafetyReason` (*"Why this is safe"*).

3. **`JunkScanner` & `GamingJunkScanner` (`Scanners/`)**
   Deduplicates overlapping candidate paths, sweeps Windows temp/WER/Update & GPU shader caches (DirectX, NVIDIA, AMD, Intel) while skipping locked files, scans developer package stores (`NuGet`, `npm`, `pnpm`, `Bun`, `Yarn`, `Cargo`, `Gradle`, `pip`, `uv`, `Go`, Visual Studio MEF), and parses Steam `libraryfolders.vdf` across drives + Epic `LauncherInstalled.dat` to locate duplicate `_CommonRedist` installers and Unreal/Unity crash dumps.

4. **`AIToolsScanner` & `ProjectPurgeScanner` (`Scanners/`)**
   Separates safe AI desktop/CLI/editor caches (checked by default) from opt-in local LLM weights (`Ollama`, `LM Studio`, `HuggingFace`) and parallel agent git worktrees (flagged when uncommitted edits exist). `ProjectPurgeScanner` scans developer workspaces for manifest-verified `node_modules`, `target`, `.venv`/`venv`, `.next`/`.nuxt`/`.turbo`/`dist`/`build`, `.gradle`, `Pods`, and `.NET` `bin`/`obj` folders — pre-selecting **only** clean projects untouched for `30+` days while locking projects whose parent git repository has uncommitted changes. `GitWorkingTree` answers that question and says "yes" whenever Git is missing, fails or is slow. Saved Gemini CLI chats in `.gemini/tmp` are opt-in history, not a cache.

5. **`BrowserPushScanner` & `PersistenceAuditor` (`Scanners/`)**
   Scans Chromium `Preferences` JSON (Chrome, Edge, Brave, Opera, Vivaldi, Arc) and Firefox `permissions.sqlite` (`moz_perms`) for allowed desktop push notifications, scores origins offline for scareware/captcha-lure patterns, checks running browser processes, backs up profile files under `%LOCALAPPDATA%\ClearMyWindows\Backups\BrowserPush\`, and sets selected grants to Blocked (`2`). `PersistenceAuditor` performs a transparent offline audit of `RunOnce`, WinINet `ProxyEnable` / `ProxyServer` / `AutoConfigURL` (PAC) redirections under `HKCU\Software\Microsoft\Windows\CurrentVersion\Internet Settings`, `Image File Execution Options` (`IFEO`) `Debugger` hijack keys, non-Microsoft Scheduled Tasks, and forced Browser Policies with explicit flag reasons.

6. **`WindowsDebloatManager` & `WindowsHygieneManager` (`Hygiene/`)**
   Manages 100% reversible, JSON-snapshot-backed `HKCU` switches for Windows Copilot, Windows Recall, OneDrive Auto-Launch, Edge Background/Sidebar/Shopping, Bing Start Search, and OS ads, plus orphaned Explorer context-menu ghost cleanup and removable consumer Appx bloatware discovery.
   - **Post-Windows-Update Drift Detection**: Compares persisted user preferences against live `HKCU` values to detect and re-apply settings reset by Windows Updates.
   - **Hard Security Invariant**: Explicitly blocks touching Windows Defender (`Microsoft.SecHealthUI`), SmartScreen, Windows Firewall, Core Isolation / HVCI, Microsoft Store, Windows Terminal, Calculator, `winget`, and `.NET`/VCLibs frameworks.

7. **`SystemDataExplainer`, `VhdxCompactor` & `DriverStoreScanner` (`Diagnostics/`, `VirtualDisks/`, `Scanners/`)**
   - `SystemDataExplainer` breaks down opaque `"System & Reserved"` disk usage (`hiberfil.sys`, `pagefile.sys`, `Windows.old`, `WinSxS`, `DriverStore`, `.vhdx`) and detects known Windows storage bugs such as runaway `CapabilityAccessManager.db-wal` growth (advising installing `KB5095093` rather than unsafe manual deletion).
   - `VhdxCompactor` shrinks sparse WSL2 `ext4.vhdx` and Docker `docker_data.vhdx` blocks via Win32 `VirtDisk.dll` (`OpenVirtualDisk` + `CompactVirtualDisk`) on both Windows 11 Home and Pro.
   - `DriverStoreScanner` parses `pnputil /enum-drivers`, locks active/Microsoft and latest driver packages per provider + class + INF, and removes superseded older packages via `pnputil /delete-driver oemXX.inf`.

8. **`ClutterScanner`, `PhotoSimilarityScanner`, `MediaSqueezer`, `PrivacyScrubber` & `ClipboardSanitizer`**
   - 3-stage exact SHA-256 duplicate finder + 64-bit perceptual `dHash` similar/burst photo clustering (preserving the sharpest shot via 2D Laplacian focus variance as `"Best Shot"`) + 2D Laplacian blurry photo detector (`ComputeLaplacianSharpness` & `ScanBlurryPhotosAsync`, strictly unchecked by default) + Recycle-Bin-first lossless/quality `MediaSqueezer`.
   - Offline `PrivacyScrubber` stripping JPEG `APP1`/`APP13`/`COM` (EXIF/GPS/XMP/IPTC), PNG `eXIf`/`tEXt`/`iTXt`/`zTXt`, WebP `EXIF`/`XMP `, and Office OpenXML (`docProps/core.xml` & `app.xml`) author/company tags.
   - 1-click `ClipboardSanitizer` stripping `utm_*`, `fbclid`, `gclid`, `igshid`, `si`, `_hsenc`, and `mkt_tok` parameters.

9. **`CleanupHistoryStore`, `StorageTrendStore`, `CliRunner`, `TaskSchedulerManager`, `ExplorerIntegrationManager` & `UninstallLeftoverSnapshotTracker`**
   - Logs every cleanup batch with restore guidance and `.txt` export; tracks category growth deltas (*"What Grew Since Last Scan"*); provides `--cli` headless preview (`--dry-run` default), `--json`, `--low-storage-gb <N>`, `--notify`, and `--clean` (`--dry-run` wins, unknown options exit with 64); manages optional Daily/Weekly read-only preview tasks via `schtasks.exe`; provides an opt-in `HKCU` Explorer folder context-menu toggle; and diffs installed Registry Uninstall display names against the last saved snapshot (`UninstallLeftoverSnapshotTracker`) to highlight newly uninstalled apps leaving orphaned `%APPDATA%` / `%LOCALAPPDATA%` folders.

10. **`WingetUpdaterManager` (`Updater/`) & `AppLocalizer` (`Localization/`)**
    - `WingetUpdaterManager` enforces an **`OFFLINE BY DEFAULT · OPT-IN NETWORK`** boundary (`IsOptInEnabled = false` by default in `%LOCALAPPDATA%\ClearMyWindows\winget-updater.json`), never running automatically on startup or Smart Care scans. When explicitly enabled, `"Check Without Installing"` executes `winget upgrade --include-unknown --accept-source-agreements --disable-interactivity`, parses fixed-width English and UTF-8 tables (including spinner lines and `< 1.0` version comparisons), and offers `"Upgrade Selected"` and `"Copy winget Command"`.
    - `AppLocalizer` implements `INotifyPropertyChanged` (`this[string key]`) across **English (`en`)**, **Spanish (`es`)**, **German (`de`)**, **French (`fr`)**, **Japanese (`ja`)**, and **Simplified Chinese (`zh-Hans`)**, auto-detecting `CultureInfo.CurrentUICulture` on first run and persisting explicit live language overrides in `%LOCALAPPDATA%\ClearMyWindows\localization.json`.
