# BatteryNotifier

A tray app that warns when the battery is full or low. Avalonia UI on .NET 10. **Windows is the main platform.**

```bash
dotnet build BatteryNotifier.sln -c Release                          # compiler and linter, a warning is an error
dotnet build BatteryNotifier.sln -c Release -p:IsWindowsTarget=true  # the same for the code in #if WINDOWS
dotnet test BatteryNotifier.sln -c Release
dotnet run --project BatteryNotifier.Avalonia
./verification/verify.sh                                             # the notification model, needs Java 11
```

CI runs the same build and tests on Windows, macOS and Linux, and checks the model. The UI tests save
screenshots in `TestResults/screenshots`, and CI uploads them.

## Rules

The code is the memory. People and agents copy what is already here, so bad code left in place spreads.
The rules follow [pstack](https://github.com/cursor/plugins/tree/main/pstack) by Lauren Tan (@poteto).

| Rule | What enforces it |
|---|---|
| Comment only what another system forces on us | `CommentRuleTests` |
| No unused code, no ignored tasks, no leaked resources | Build: `.editorconfig` |
| No nested ternaries, empty catch blocks or changing log templates, and every other default SonarQube rule | Build: Sonar, Roslynator, Meziantou and Serilog analyzers |
| One naming style | Build: IDE1006 in `.editorconfig` |
| Windows-only calls are guarded, system DLLs load from the system folder | Build: CA1416, CA5392 |
| Start processes with `ProcessRunner`, find the data folder with `Constants` | Build: `BannedSymbols.txt` |
| Tests never touch real settings | `TestDataDirectory` |
| This file names only code that exists | `RepositoryDocsTests` |
| Any order of clicks keeps the window, the settings file and the pause sheet correct | `UiTests` |
| Any battery history alerts on time and not too often | `AlertProperties` |
| Damaged settings, sounds and logs never break the app | `UntrustedInputProperties` |
| A pause is silent and no queued alert is lost, in every order of events | `verification/verify.sh` |
| Delete before you add. Make the smallest change that solves the problem | Judgment |
| Fix the cause, not the symptom | Judgment |
| Each fact has one owner. Derive the rest | Judgment |
| Prove it in the running app. For speed, give before, after and the spread of several runs | Judgment |

When a mistake happens twice, make it impossible: change the design first, then a type, then a build
check whose message names the fix, then a test. Write a rule here last. Plant the mistake to prove that the
check fails. Turn a lint rule off only in `.editorconfig`, with the reason.

## Design decisions

- **When and how are separate.** `AlertEvaluationService` decides when to notify. `NotificationService` only
  delivers, pauses and removes duplicates. `NotificationDisplayService` draws the card and the flash.
- **Closing an alert means "I know", a timeout means "nobody saw it".** After a timeout, reminders come after
  2, 5, 10 and 15 minutes, and sooner on a low battery. After a close, or a pause on the card, the alert
  stays quiet for 30 minutes, 15 below 21% and 5 below 11%.
- **`BatteryAlert.Tone` is the only classifier.** The wording, the color and the charger check all use it.
- **The window must never depend on the tray on Linux.** GNOME has none by default, so the window minimizes
  to the dock there and hides on Windows and macOS. `MainWindow.HideToTray` is the only way to hide it.
- **macOS is native code, Windows is not.** WMI does not support Native AOT. Keep the WMI fallback, because
  some battery drivers need it.
- **ReactiveUI.Avalonia stays on 12.0.x.** Later versions drop System.Reactive.
- **Sound files are untrusted.** `CustomSoundsLibrary` checks them on import, `AppSettings` on load, and
  `SoundManager` before it plays them.

## Feature map

Use this to check a change in the running app.

| Feature | How to reach it | What to check |
|---|---|---|
| Tray icon | Left click, then right click | The window opens and closes (Linux: only opens). The menu opens |
| Auto-hide | Open the window, then click another app | The window hides, but not while a dialog is open |
| Alert, flash and sound | Settings, then preview on an alert | The card, the glow and the sound start together. Closing the card stops all three at once |
| Alert editing | Settings: add, rename, change the range, remove | The change survives a restart |
| Sound picker | Settings, then the sound of an alert | Play, pick, import and delete a custom sound |
| Theme and card position | Settings | Both change at once and survive a restart |
| Pause | Tray menu, the bell in the window, or the bell on an alert | The banner shows, and Resume clears it |
| Battery health | Click the health bar in the main window | The sheet slides in with values |
| Do Not Disturb | Turn on Focus or Do Not Disturb | The banner shows, and an alert stays silent unless it is critical |
| Launch at startup | Settings, then sign in again | One instance starts, in the tray (Linux: in the dock) |
