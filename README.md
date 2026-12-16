# SoundBar

A lightweight, native-feeling Windows 11 media control center, volume mixer, taskbar widget, audio device switcher, and Pano Scrobbler companion — built with .NET 10 and WPF.

> **Fork notice (GPL-3.0):** SoundBar is an independent, substantially modified fork of [FluentFlyout](https://github.com/unchihugo/FluentFlyout) (originally based on `v2.17.0`). It is not affiliated with or endorsed by the FluentFlyout authors. See [License & Attribution](#license--attribution) below.

## Features

- **Media Flyout**
  - Album art, track title/artist, Play-centered layout option, playback controls, Repeat/Shuffle, and instant click-to-seek timeline.
  - Multi-session bottom bar for switching between active media players (e.g. browser + desktop music app) with deterministic state management.
  - Sticky media key routing so hardware play/pause keys continue controlling the last active player.
- **Volume Flyout & App Mixer**
  - Clean unified flyout without harsh window drop shadows, expandable into a per-application volume mixer (`Ctrl + Alt + V`).
  - Automatic non-overlapping vertical stacking with Media Flyout and Device Switch notifications.
- **Taskbar Widget**
  - Compact media widget embedded on the Windows taskbar with configurable position, padding, marquee scrolling, playback controls, cover progress, and mouse-wheel volume control.
- **Audio Device Switcher**
  - Built-in replacement for SoundSwitch: separate cycles and global hotkeys for **Playback** (`Ctrl + Alt + F11`) and **Recording** (`Ctrl + Alt + F12`) devices.
  - Custom device display names (aliases), optional communications device sync, 6-position switch notification flyout, and quick-switch tray submenus.
- **Zero-Config Pano Scrobbler Integration**
  - Automatically detects a local Pano Scrobbler installation and displays live scrobbling status (dimmed / waiting / scrobbled / queued-error) with smooth animated transitions in both Media Flyout and Taskbar Widget.
- **Lean & Fast**
  - English and Russian localization (`en-US`, `ru`).
  - No telemetry, no Store/Premium gates, no background update checkers, and isolated configuration/logs in `%APPDATA%\SoundBar`.
  - Native mouse Back/Forward (`XButton1`/`XButton2`) navigation in Settings.

## Requirements

- Windows 10 (build 22000+) / Windows 11 (`x64`)
- [.NET 10 Desktop Runtime (x64)](https://dotnet.microsoft.com/download/dotnet/10.0) (for framework-dependent builds)

## Building & Testing

```powershell
# Build and run unit tests
dotnet test SoundBar.sln -c Release -p:Platform=x64

# Publish framework-dependent win-x64 build
dotnet publish SoundBar/SoundBar.csproj -c Release -p:Platform=x64 -r win-x64 --self-contained false -o ./publish
```

## Project Structure

- `SoundBar/` — main WPF application (`net10.0-windows10.0.22000.0`, `win-x64`).
- `SoundBar.Tests/` — xUnit test suite covering the Media Flyout state machine, layout invariants, sticky command router, audio device cycle selector, Pano log/SQLite status pipeline, and settings navigation history.

## License & Attribution

SoundBar is licensed under the **GNU General Public License v3.0 or later** (`GPL-3.0-or-later`). See [LICENSE](LICENSE) for the full text.

- **Original project:** [FluentFlyout](https://github.com/unchihugo/FluentFlyout) — Copyright (c) 2024–2026 The FluentFlyout Authors (Hugo Li and contributors), licensed under GPL-3.0-or-later.
- **Modifications in SoundBar (2026):**
  - Removed telemetry, experiments, Microsoft Store / Premium licensing gates, auto-updater, onboarding, toast notifications, lock-keys flyout, next-up flyout, audio visualizer, settings search source generator, and extra locales.
  - Added built-in Audio Device Switcher (Playback & Recording cycles, aliases, global hotkeys, flyout, and tray submenus).
  - Added resilient zero-config Pano Scrobbler integration with log tailing, WAL-safe SQLite pending scrobble checks, and 4-state animated indicator.
  - Replaced ad-hoc media session UI updates with a deterministic state machine (`MediaFlyoutStateMachine`), unified flyout window styling, and unit test coverage.
