---
paths:
  - "src/**"
  - "tests/**"
---

# Safety rules

The family-wide standard is [SAFETY.md](https://github.com/ClearMyCraft/.github/blob/main/SAFETY.md). This is how it applies on Windows.

## Preselecting

An item may be selected before the person has looked at it only when an app or tool rebuilds it without them noticing.

- Never preselect AI chats, model weights, Git worktrees, leftovers of uninstalled programs, blurry or similar photos, large files or old downloads.
- A folder name proves nothing: `.gemini\tmp` holds saved chats. Check the vendor's documentation and link it in the pull request.
- Doubt counts as a reason not to select. `GitWorkingTree` says "may have changes" when Git is missing, fails or is slow; do the same in new checks.

## Removing

- Nothing is removed without a confirmation that says where the items go. Cancel is the default button.
- Remove files only through `RecycleBinCleaner`. It checks `SafetyPolicy.IsRemovalBlocked`, exclusions inside the item, and whether the drive has a Recycle Bin at all.
- Recycle Bin first. Permanent deletion happens only when the person turned "Move to Recycle Bin" off, or emptied the bin.
- Set `KeepsFolder` when an app expects its folder to exist, and `OnlyOlderThan` when something may be using the files right now.
- Before changing a file in place, move the original to the Recycle Bin. If that fails, leave the original alone.
- `--cli` previews unless `--clean` is passed, `--dry-run` wins, and an unknown option is an error.

## Windows settings

- Every switch saves the old value first and can put it back.
- Never touch Windows Defender, SmartScreen, the firewall, Core Isolation or Windows Update.

## Starting programs

The app is portable and often runs from Downloads, where anyone can drop a `git.exe`. Start programs only by the full path from `SystemTools`, and pass arguments as a list, never as one string.

## Network

The app works offline. The one feature that uses the network is the `winget` updater, which is off until the person turns it on. Do not add another without the maintainer's agreement, and never send anything about the person or their files.

## Honest numbers

Moving files to the Recycle Bin does not free space until it is emptied, so say "moved". Count and record `CleanOperationResult.CleanedItems`, not what was selected.

Every rule above that code can check has a test in `RemovalSafetyTests.cs`. Add one when you add a rule.
