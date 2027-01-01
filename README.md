# ChatGate

**Dynamic transparent overlay & smart filter for Twitch, YouTube, Kick & TikTok**

ChatGate is a Windows live-chat overlay for streamers. A transparent window sits over the game, and a controller window filters out spam and low-value messages in real time. Twitch, YouTube and Kick are read natively; TikTok is still a Python sidecar.

## Platform Status

| Platform | Status | Notes |
| :--- | :--- | :--- |
| **Twitch** | Stable | IRC over `SslStream`, anonymous. Channel-point redeems need a broadcaster authorization |
| **YouTube** | Stable | Resolves `@handle/live` and polls the public live chat |
| **Kick** | Not in 1.0 | Kick replaced its Pusher transport with a token websocket that a plain socket cannot join, and its official API delivers chat only through webhooks, which need a public URL. The Kick tab reports `KICK ERROR`; the browser transport is planned after 1.0 (C15 in `RELEASE-PLAN.md`) |
| **TikTok** | Beta | Runs on a private Python runtime with TikTokLive that the installer includes, so no system Python is needed. The API is unreliable |

The Twitch, Kick and YouTube integrations are unofficial: they read public chat, and those services can change or block them without notice.

## Requirements

- Windows 10 version 2004 (build 19041) or Windows 11 — the overlay depends on the WebView2 composition control
- The **Microsoft Edge WebView2 Runtime** (the installer offers the download if it is missing)
- The app is published self-contained, so a .NET runtime is not needed

## Build and run

```bash
dotnet build src/ChatGate/ChatGate.csproj -c Release
```

Run `ChatGate.exe` from `src/ChatGate/bin/Release/net10.0-windows10.0.19041.0/win-x64/`. For a single-file build:

```bash
dotnet publish src/ChatGate/ChatGate.csproj -c Release -o dist/app
```

Tests cover the filter, the updater, settings migration, the overlay sanitizer and line limit, badge lookup, watch streaks and Kick's formatting:

```bash
dotnet test src/ChatGate.Tests/ChatGate.Tests.csproj -c Release
```

CI (`.github/workflows/ci.yml`) runs that build and those tests on `windows-latest`.

## Features

- **Transparent overlay:** a `WebView2CompositionControl` page with no background, so game pixels show through and only the chat panel is painted
- **Smart filter gate:** when chat speed reaches your messages-per-second limit, the gate closes and hides short low-value messages; questions, longer messages and bypassed roles still pass. Below the limit all normal messages pass. Combined MPS measures Twitch, Kick and YouTube together on one shared speed
- **Filtering:** user whitelist and blacklist, always-block words, high-volume block words, minimum words, question exceptions
- **Role bypass:** Mod, VIP, Sub, YouTube member, Kick verified and TikTok follower each get Always / Normal / Never
- **One overlay:** Twitch, Kick and YouTube share one overlay, each line tagged with its platform symbol (Twitch and YouTube connect today; Kick is C15)
- **Real Twitch badges:** the badges from the chat tags (sub tier, bits, prime, mod, VIP) are shown as Twitch's own images, with local role PNGs and emoji only as fallbacks. Needs a linked Twitch account for the badge image list
- **Platform badges:** SVG badges for Twitch, YouTube, Kick and TikTok, with local PNG fallbacks
- **Emotes:** Twitch emote images from its CDN, cached and bounded
- **Announcements and events:** subs, raids, bits, gifts, watch streaks and channel-point redeems as banners
- **Shared watch streaks:** when a viewer shares their streak, Twitch posts the number in chat and the banner shows it to everyone. ChatGate keeps no streak count of its own
- **Moderator sync:** a deleted Twitch message or a timeout removes the matching line from the overlay
- **TTS:** speaks only chat, skips event banners, has per-user nicknames and a TTS-only blacklist
- **MPS readout:** the header shows messages per second and turns when the gate opens
- **Customizable appearance:** opacity, width, font size, dark and light theme, overlay position, per-user colours
- **Global hotkey:** `Ctrl+Shift+O` toggles the overlay; if another app owns the hotkey the header says so
- **Tray:** minimise to the tray, right-click to restore or quit
- **Single instance:** a second launch tells you ChatGate is already running
- **Auto-reconnect:** each connected platform reconnects on its own; a channel that is not live stays offline with a message
- **Updates:** checks GitHub releases on startup, accepts prereleases, and verifies the installer's SHA-256 before running it

## Installation

Build and package in one step:

```bat
BuildInstaller-CSharp.bat
```

It publishes to `dist\app\`, builds the private TikTok Python runtime into `dist\app\Python\`, and writes the installer to `dist\ChatGate_Setup.exe`. The installer creates `dist` itself, so a clean checkout needs nothing else.

`ChatGate_Setup.exe` installs into `%LOCALAPPDATA%\ChatGate`, kills a running copy when upgrading, creates Start-menu and desktop shortcuts, and keeps `%APPDATA%\ChatGate` on uninstall.

The installer is not code-signed yet, so Windows SmartScreen may warn on first run. Compare the SHA-256 of `ChatGate_Setup.exe` with the release page before you run it.

## Connecting

- **Twitch:** enter a channel name on the Twitch tab and click **Connect**. No login.
- **YouTube:** enter `@handle`, a full stream URL, or a video ID.
- **Kick:** enter a channel name.
- **TikTok:** enter `@handle`. The installer includes the private Python runtime with TikTokLive that the sidecar needs.
- Several platforms can be connected at once; **Disconnect** stops one without closing the app.

## Settings

Settings live in `%APPDATA%\ChatGate\chatgate.json`. On first launch the app also reads a legacy `settings.json` — snake_case from the 0.4.1-beta Python app or camelCase from an earlier C# build — migrates it, and leaves that file untouched so the legacy app keeps working.

## Updates

The app asks GitHub for the latest release and installs it when it is newer, prereleases included. The downloaded `ChatGate_Setup.exe` is only run when its published SHA-256 matches.

## The 0.4.1-beta Python app

`main.py` and its `twitch.py`, `kick.py`, `youtube.py`, `tiktok.py` and `overlay.py` are the 0.4.1-beta Python app and stay in the repository for current users. The C# app in `src/ChatGate` is the 1.0 line; `ChatGate.nsi` still builds the Python installer. The C# app copies only `python/tiktok_chat.py` and builds it a private Python runtime with TikTokLive.

## Repository layout

- `src/ChatGate` — the C# app (`App.xaml`, `MainWindow.xaml`, `OverlayHost.cs`, the platform services, `SettingsService`, `UpdateService`)
- `src/ChatGate.Tests` — tests for the pure services; it compiles those sources directly instead of referencing the WPF project
- `installer/ChatGate-CSharp.nsi` — the installer for the C# app
- `BuildInstaller-CSharp.bat` — publishes the app and builds that installer
- `python/tiktok_chat.py` — the TikTok sidecar the C# app ships
- `build-tiktok-runtime.ps1` — builds the private Python + TikTokLive runtime that the installer ships for TikTok
- `RELEASE-PLAN.md` — the 1.0 plan: what is done, what was verified, and what still needs a human
- `PRIVACY.md`, `SECURITY.md`, `NOTICE.md` — data, vulnerability reporting and third-party notices

## Licence

MIT — see `LICENSE`. The legacy 0.4.1-beta Python app is not covered by it (PyQt5 is GPLv3 or a paid commercial licence).
