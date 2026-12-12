# ClearMyWindows Architecture

`ClearMyWindows` separates all scanning, safety, and Win32 cleanup logic from the DirectX WPF presentation shell so every scanner and safety invariant is deterministically unit-tested.

## Solution Layout

```text
ClearMyWindows.sln
├── src/
│   ├── ClearMyWindows.Core/        # net8.0 — Cross-platform testable scanners, SafetyPolicy, ExclusionStore, RecycleBinCleaner
│   └── ClearMyWindows.App/         # net8.0-windows (WPF) — DirectX Aurora-Glass shell, MVVM state, headless snapshot renderer
├── tests/
│   └── ClearMyWindows.Tests/       # net8.0 (xUnit) — Unit tests across scanners, duplicate hashing, exclusions & safety blocks
├── scripts/
│   └── package.ps1                 # Publishes self-contained single-file win-x64 & win-arm64 .zip archives + SHA256SUMS.txt
└── Resources/
    ├── app.ico                     # Multi-resolution Windows executable & taskbar icon
    └── LogoMark.png                # 3D 4-pane window & squeegee brand mark
```

## Core Engines (`ClearMyWindows.Core`)

1. **`SafetyPolicy` (`Safety/SafetyPolicy.cs`)**
   Hard-blocks critical Windows system trees (`C:\Windows\System32`, `SysWOW64`, `WinSxS`, `C:\Program Files`, `C:\Program Files (x86)`), user & system registry hives (`NTUSER.DAT`, `SAM`, `SYSTEM`, `SOFTWARE`), SSH/GPG keys (`.ssh`, `id_ed25519`, `id_rsa`, `.pem`, `.pfx`), developer secrets (`.env*`, `.npmrc`, `.pypirc`), AI tool credentials (`auth.json`, `.credentials.json`), and agent instruction files (`CLAUDE.md`, `AGENTS.md`, `GEMINI.md`).

2. **`ExclusionStore` (`Safety/ExclusionStore.cs`)**
   Persists user exclusions to `%LOCALAPPDATA%\ClearMyWindows\exclusions.json`. Performs case-insensitive exact path matching and boundary-safe directory prefix matching (excluding `C:\Users\Alex\Projects` matches `C:\Users\Alex\Projects\App` without falsely matching `C:\Users\Alex\ProjectsBackup`).

3. **`RecycleBinCleaner` (`Cleaning/RecycleBinCleaner.cs`)**
   Uses Win32 `shell32.dll` `SHFileOperationW` (`FO_DELETE` with `FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_NOERRORUI | FOF_SILENT` and double-null-terminated `\0\0` UTF-16 buffers) so cleaned files and folders move to the Windows Recycle Bin by default. Re-verifies `SafetyPolicy` and `ExclusionStore` immediately prior to every operation and acts as a strict no-op when `IsDemoMode` is active.

4. **`JunkScanner` (`Scanners/JunkScanner.cs`)**
   Deduplicates candidate paths via `DirectorySizer.DeduplicateNonOverlappingRoots` so overlapping `%TEMP%` and `%LOCALAPPDATA%\Temp` roots are never double-counted. Gracefully skips locked GPU shaders and active temp files (`IOException` / `UnauthorizedAccessException`), and inspects WSL2 `ext4.vhdx` virtual disks strictly with `CleanupSafetyLevel.ReadOnlyInsight`.

5. **`AIToolsScanner` (`Scanners/AIToolsScanner.cs`)**
   Separates rebuildable caches (`CleanupSafetyLevel.Safe`, checked by default) from high-value local LLM tensor stores (`~/.ollama/models`, `~/.lmstudio/models`, `~/.cache/huggingface/hub` — `CleanupSafetyLevel.OptIn`, unchecked by default) and parallel agent git worktrees (`.claude/worktrees`, `.codex/worktrees`, `.cursor/worktrees`), running `git -C <path> status --porcelain` to flag worktrees with uncommitted edits (`CleanupSafetyLevel.WarningDirtyWorktree`).

6. **`AppUninstallerScanner` (`Scanners/AppUninstallerScanner.cs`)**
   Reads `HKLM` and `HKCU` `Software\Microsoft\Windows\CurrentVersion\Uninstall` across both 64-bit and `WOW6432Node` views. Cross-references top-level `%APPDATA%` (`Roaming`) and `%LOCALAPPDATA%` (`Local`) folders against normalized installed app names, publishers, install folders, active `Process.GetProcesses()` names, and a strict system vendor allowlist (`Microsoft`, `Packages`, `Windows`, `NVIDIA`, `AMD`, `Intel`, `Google`, `Mozilla`, etc.) to pinpoint orphaned leftovers.

7. **`SpaceLensScanner` (`Scanners/SpaceLensScanner.cs`)**
   Uses `EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint }` plus explicit `FileAttributes.ReparsePoint` guards on root and child directories so NTFS junctions, OneDrive reparse folders, and directory symlinks never loop.

8. **`ClutterScanner` (`Scanners/ClutterScanner.cs`)**
   Finds large files (`>= 100 MB`), stale downloads (`>= 90 days`), and exact byte-identical duplicates via a 3-stage pipeline:
   - **Stage 1**: Group non-empty files by exact byte size.
   - **Stage 2**: Compute a fast 16 KB head + 16 KB tail + length SHA-256 pre-hash.
   - **Stage 3**: Stream full `SHA256.HashDataAsync` across remaining collisions, sorting each verified cluster by earliest timestamp so the oldest original remains unselected (`Original · Keep`).

## Presentation & Headless Snapshot Pipeline (`ClearMyWindows.App`)

- **DirectX Hardware Acceleration**: Uses `WindowChrome` (`WindowStyle="None"`, `AllowsTransparency="False"`) so Windows Desktop Window Manager (`dwm.exe`) composites the rounded dark window natively on DirectX without layered-window GDI software fallback.
- **CLI Flags**:
  - `--demo`: Runs with synthetic `DemoData` (`C:\Users\Alex\...`), zero disk reads, and zero deletions.
  - `--demo-section=<smartCare|aiTools|applications|spaceLens|myClutter|performance|assistant>`: Opens directly into the specified tool section.
  - `--demo-snapshot=<path.png>`: Renders a `1600x1040` showcase frame offscreen on the WPF STA thread via `RenderTargetBitmap` without requiring an interactive monitor session (used in CI smoke verification).
