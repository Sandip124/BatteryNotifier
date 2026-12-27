# Battery Notifier

A cross-platform battery monitoring app that notifies you when your battery is full or low. Runs in the system tray with customizable sounds, themes, and notification thresholds.

Built with **Avalonia UI** and **.NET 10** — works on **Windows**, **macOS**, and **Linux**.

Screenshot:

![Screenshot](BatteryNotifierBanner.png)

## Features

- **Battery notifications** — alerts when battery is full (while charging) or low (while discharging)
- **Customizable thresholds** — set your own full/low battery percentage triggers
- **Battery health dashboard** — capacity, cycle count, temperature, power draw, charge history sparkline, and wear trend
- **Sound library** — built-in synthesized tones, bundled Editor's Choice sounds, or import your own
- **System tray** — runs quietly in the background, click to show/hide
- **DND-aware** — respects Do Not Disturb / Focus mode on all platforms
- **Themes** — System, Light, and Dark mode
- **Launch at startup** — auto-start with your OS
- **Escalating notifications** — Duolingo-inspired backoff so you're not spammed

## Download

Grab the latest release from [GitHub Releases](https://github.com/Sandip124/BatteryNotifier/releases).

| Platform | Download |
|---|---|
| Windows x64 | `BatteryNotifier-win-Setup-win-x64.exe`, or `BatteryNotifier-win-x64.zip` without an installer |
| Windows ARM64 | `BatteryNotifier-win-Setup-win-arm64.exe`, or `BatteryNotifier-win-arm64.zip` without an installer |
| macOS Apple Silicon | `BatteryNotifier-osx-Setup-osx-arm64.pkg` |
| Linux x64 | `BatteryNotifier-linux-x64.AppImage`, or `BatteryNotifier-linux-x64.tar.gz` |
| Linux ARM64 | `BatteryNotifier-linux-arm64.AppImage`, or `BatteryNotifier-linux-arm64.tar.gz` |

## Uninstall

- **Windows, installer:** uninstall it in Settings > Apps. This also removes your settings, history and the startup entry.
- **Windows, zip:** turn off **Launch at startup** first, then delete the app folder and `%APPDATA%\BatteryNotifier`.
- **macOS:** move the app to the Trash. The startup entry removes itself at the next login. To remove your settings too,
  delete `~/Library/Application Support/BatteryNotifier`. With Homebrew, `brew uninstall --zap battery-notifier` removes everything.
- **Linux:** delete the app, `~/.config/BatteryNotifier` and `~/.config/autostart/BatteryNotifier.desktop`.

## Build from Source

Requires [.NET 10 SDK](https://dotnet.microsoft.com/download).

```bash
# Build
dotnet build BatteryNotifier.sln

# Run
dotnet run --project BatteryNotifier.Avalonia/BatteryNotifier.Avalonia.csproj

# Test
dotnet test BatteryNotifier.Tests/

# Publish (self-contained)
dotnet publish BatteryNotifier.Avalonia/BatteryNotifier.Avalonia.csproj -c Release
```

## Sound Options

| Category | Sounds | Description |
|---|---|---|
| Silent | No sound | The card and screen flash still appear |
| Built-in (synthesized) | Zen, Harp, Breeze, Bloom, Pulse, Klaxon, Rattle, Chime, Alert, Beacon | Short tones generated at runtime |
| Editor's Choice (bundled) | Rock N Roll, Admonition, Snowy Glow, Legacy | Curated music clips shipped with the app |
| Custom (imported) | Your files | Import any `.wav`, `.mp3`, `.m4a`, `.ogg`, `.flac`, or `.aac` file |

## License

[MIT](LICENSE)
