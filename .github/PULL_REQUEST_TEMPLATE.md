## Summary

<!-- Briefly describe what this PR changes and why. Link related issues (e.g. "Closes #12"). -->

## Testing

- [ ] `dotnet test ClearMyWindows.sln --configuration Release` passes
- [ ] Verified in `--demo` mode (or manually on Windows 10/11)

## Screenshots

<!-- For UI changes, add before/after screenshots taken in `--demo` mode. -->

## Safety Checklist

- [ ] Nothing is deleted without user confirmation, and removals go to the Recycle Bin where possible
- [ ] `SafetyPolicy` boundaries (System32, Program Files, Defender, credentials, keys, user documents) are untouched
- [ ] No analytics, telemetry, background services, or unexpected network calls were added
- [ ] `CHANGELOG.md` updated under **Unreleased** (if user-facing)
- [ ] I agree to license my contribution under GPL-3.0-or-later
