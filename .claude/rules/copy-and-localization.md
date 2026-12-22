---
paths:
  - "src/ClearMyWindows.App/**"
  - "src/ClearMyWindows.Core/Localization/**"
  - "src/ClearMyWindows.Core/Demo/**"
  - "README.md"
---

# Text and localization

- Every visible string is a key in `AppLocalizer` with a value in all six languages: `en`, `es`, `de` in `AppLocalizer.Catalog.Western.cs`, and `fr`, `ja`, `zh-Hans` in `AppLocalizer.Catalog.Global.cs`. Placeholders must match. Tests fail on a missing key or an untranslated value.
- Write what happens to the person's things, in plain words, and say why something is safe to remove.
- Buttons name the action ("Move to Recycle Bin"). In a system message box, where the buttons are fixed, the title is the question.
- Alarm is not a feature. No "threat" or "critical" unless the app measured it.
- Mark machine-written translations in the pull request so a native speaker can check them.
- Give icon-only buttons an `AutomationProperties.Name`, keep every action reachable by keyboard, and respect high contrast and the Windows animation setting.
