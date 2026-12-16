<div align="center">

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/assets/hero-dark.svg">
  <source media="(prefers-color-scheme: light)" srcset="docs/assets/hero-light.svg">
  <img alt="SoundBar — Media, Volume, Audio Switcher, and Pano Scrobbler for Windows 11" src="docs/assets/hero-dark.svg" width="540">
</picture>

<p>
  <img alt="Version 1.0.0" src="https://img.shields.io/badge/version-1.0.0-38BDF8?style=flat-square&labelColor=0F172A">
  <img alt="Windows 11 x64" src="https://img.shields.io/badge/Windows-11%20x64-0284C7?style=flat-square&labelColor=0F172A">
  <img alt=".NET 10" src="https://img.shields.io/badge/.NET-10%20WPF-6366F1?style=flat-square&labelColor=0F172A">
  <img alt="License GPL-3.0" src="https://img.shields.io/badge/license-GPL--3.0--or--later-22C55E?style=flat-square&labelColor=0F172A">
  <img alt="Tests 95 passing" src="https://img.shields.io/badge/tests-95%20passing-10B981?style=flat-square&labelColor=0F172A">
</p>

**One fast, native Windows 11 audio hub instead of three separate tray apps.**  
Media controls, per-app volume mixer, headphone/mic hotkeys, taskbar widget, and live Pano Scrobbler status — with zero telemetry and zero paywalls.

<br>

<img src="docs/screenshots/flyouts.png" alt="SoundBar Media Flyout with multi-player switcher bar and unified Volume Flyout" width="420">

</div>

<br>

<div align="center">
<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/assets/before-after-dark.svg">
  <source media="(prefers-color-scheme: light)" srcset="docs/assets/before-after-light.svg">
  <img alt="Before: 3 separate tray apps vs After: one lean SoundBar" src="docs/assets/before-after-dark.svg" width="760">
</picture>
</div>

<details>
<summary>Text summary of the Before → After comparison</summary>

- **Before (3 separate tray apps):** A media flyout bundled with telemetry and Store prompts, SoundSwitch running in the background for audio outputs, and guessing whether Pano Scrobbler actually submitted your track.
- **After (1 lean SoundBar):** Unified Media + Volume + Device flyouts that never overlap, separate playback and microphone hotkeys with custom device names, live 4-state Pano status, and zero telemetry.

</details>

<br>

| | | |
| :--- | :--- | :--- |
| [**Media + Volume Flyouts**](#media--volume-that-actually-behave)<br>Multi-player switching & mixer with zero jitter | [**Audio Device Switcher**](#goodbye-soundswitch)<br>Separate playback & mic hotkeys with custom aliases | [**Zero-Config Pano Status**](#zero-config-pano-scrobbler)<br>4-state live scrobble badge — no setup required |
| [**Taskbar Widget & Hub**](#control-center--taskbar-widget)<br>Compact taskbar bar + mouse-wheel volume | [**Built-in Polish**](#everything-else-you-expect-yes-its-built-in)<br>EN/RU, mouse Back/Forward, fullscreen-safe | [**Quick Start**](#quick-start)<br>Run in 30 seconds on Windows 11 (`x64`) |

---

## Media & Volume that actually behave

Most Windows media overlays feel great for five minutes — until you have music playing in one app and a video paused in another. Switch players and the card jumps, disappears, or loses your seekbar. Press volume up and two flyouts collide on top of each other.

**SoundBar fixes the daily friction:**

- **Instant multi-player switching:** Every active player sits in a clean bottom bar inside the Media Flyout. Click between your music app and browser tabs without the panel shrinking, flickering, or vanishing.
- **Play-centered layout:** Enable centered mode and the **Play/Pause** button becomes the true visual anchor — not an off-center text block.
- **Sticky hardware keys:** Your keyboard's media keys stay locked onto the last player you actually used instead of randomly hijacking a background browser tab.
- **Unified, non-overlapping stack:** Media, Volume Mixer (`Ctrl + Alt + V`), and Device Switch cards share the same crisp borderless Fluent surface without muddy drop shadows — and stack cleanly with an exact `8 px` gap.

---

## Goodbye, SoundSwitch

Switching between speakers and headphones — or jumping from a desk mic to a headset mic before a call — shouldn't require a second tray utility with a 2012 interface.

<div align="center">
  <img src="docs/screenshots/settings-audio-devices.png" alt="SoundBar Audio Devices page with Playback and Recording tabs, hotkeys, and custom aliases" width="760">
  <br><br>
  <img src="docs/screenshots/device-switch.png" alt="SoundBar device switch flyout notification showing custom alias" width="360">
</div>

<br>

- **Two independent cycles:** Cycle **Playback** devices (`Ctrl + Alt + F11`) and **Recording** microphones (`Ctrl + Alt + F12`) on completely separate shortcuts.
- **Human names, not driver soup:** Rename `Desktop Monitors (USB Audio DAC)` or `Studio Wireless Headset (Game)` to **Speakers** and **Headphones** inline — press `Enter` to save, `Esc` to cancel.
- **Communications sync:** Optionally switch Windows' default communications device together with the main device so Discord and calls follow you automatically.
- **Native Windows 11 tray audio icon:** Replaces the default sound icon workflow — shows the active device (speakers, headphones with 3-level volume + mute, or monitor), scrolls volume right on the tray icon with customizable step, middle-clicks to mute, and opens Windows Sound (`Playback & Recording`) from the tray menu.
- **Tray quick-switch & 6 flyout positions:** Pick any device directly from the tray menu, set explicit per-device icons (`Auto / Speakers / Headphones / Monitor`), and place the switch notification in any corner or edge of your screen.

---

## Zero-Config Pano Scrobbler

If you scrobble with **Pano Scrobbler** on Windows, you know the pain: either you don't know if a track actually went through, or you have to wire up brittle external keys.

Drop **SoundBar** next to Pano and it just works — tracking live scrobble activity and queued failures automatically in both the Media Flyout and the Taskbar Widget:

| State | Visual | What it means |
| :--- | :--- | :--- |
| **Offline** | Dimmed Pano emblem | Pano Scrobbler is not running (click to launch it) |
| **Waiting** | Crisp white emblem | Track detected — waiting for the scrobble threshold |
| **Scrobbled** | Green check badge | Confirmed submitted by Pano |
| **Queued / Error** | Red cross badge | Delivery failed — queued locally by Pano for retry |

---

## Control Center & Taskbar Widget

Everything lives in one uncluttered Fluent 2 window — no nested promo banners, no dead toggles, and native **mouse Back / Forward** navigation (`XButton1` / `XButton2`) just like a browser.

<div align="center">
  <img src="docs/screenshots/settings-home.png" alt="SoundBar Settings Dashboard" width="760">
</div>

<br>

Pair it with the built-in **Taskbar Widget** for always-visible track info right on your Windows taskbar — with mouse-wheel volume control, smooth marquee scrolling for long titles, cover progress, and one-click flyout expansion.

---

## Everything else you expect (yes, it's built in)

| Experience | Controls | Customization | Hygiene |
| :--- | :--- | :--- | :--- |
| Instant click-to-seek | Per-app Volume Mixer | Album-art accent color | **Zero** telemetry |
| Instant click-to-volume | App whitelist / blacklist | Acrylic opacity slider | **Zero** Store / PRO gates |
| DirectX fullscreen guard | Pause other players | 6 flyout positions | Isolated `%APPDATA%\SoundBar` |
| English & Russian UI | Export / Import settings | Light, Dark & System theme | 95 automated unit tests |

---

## Quick Start

### Requirements
- **Windows 10 (22000+) / Windows 11** (`x64`)
- **[.NET 10 Desktop Runtime (x64)](https://dotnet.microsoft.com/download/dotnet/10.0)**

### Build & Run from Source

```powershell
git clone https://github.com/VoyagerVPN/SoundBar.git
cd SoundBar

# Run the full test suite (95 tests)
dotnet test SoundBar.sln -c Release -p:Platform=x64

# Publish a clean win-x64 build
dotnet publish SoundBar/SoundBar.csproj -c Release -p:Platform=x64 -r win-x64 --self-contained false -o ./publish
```

<details>
<summary>Default hotkeys & isolated data paths</summary>

- `Ctrl + Alt + V` — Toggle Volume Flyout & Mixer
- `Ctrl + Alt + F11` — Cycle selected Playback devices
- `Ctrl + Alt + F12` — Cycle selected Recording devices
- Settings & logs: `%APPDATA%\SoundBar` (never touches FluentFlyout settings)

</details>

---

## License & Attribution

SoundBar is free software licensed under the **GNU General Public License v3.0 or later** (`GPL-3.0-or-later`). See [LICENSE](LICENSE) for the full license text.

- **Based on:** [FluentFlyout](https://github.com/unchihugo/FluentFlyout) — Copyright (c) 2024–2026 The FluentFlyout Authors (Hugo Li and contributors), licensed under `GPL-3.0-or-later`.
- **Modified fork notice:** SoundBar is an independent derivative work created in 2026. Major changes from upstream `v2.17.0` include removing telemetry, Microsoft Store/Premium gates, auto-updater, onboarding, lock-keys/next-up/visualizer modules, and extra locales; adding a built-in Audio Device Switcher and zero-config Pano Scrobbler integration; introducing deterministic multi-session flyout state management, unified borderless flyout styling, and a 78-test automated suite.
