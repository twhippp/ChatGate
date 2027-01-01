# ChatGate Changelog

## v1.0 — the C# app

ChatGate 1.0 is a Windows C#/WPF app instead of the Python 0.4.1-beta app. The old Python app is no longer in `main`; it stays available at the `0.4.1-beta` tag and release.

### New
- **Native Twitch and YouTube:** no Python for those two. Kick's client is written, but its old Pusher transport is rejected by Kick (C15), so the Kick tab reports `KICK ERROR`
- **TikTok with no Python install:** the installer carries a private Python 3.14 runtime and TikTokLive 6.6.5 under `Python\` (about 39 MB unpacked), and the bridge runs that runtime before any system Python. TikTok stays beta because its API is unreliable
- **Composition overlay:** a transparent `WebView2CompositionControl` page, with an allowlist sanitizer between chat and the overlay
- **Single instance and per-monitor DPI:** a second launch explains itself, and the overlay follows each monitor's real scale
- **C# installer:** `installer/ChatGate-CSharp.nsi`, upgrading over a 0.4.1-beta install and checking the WebView2 runtime
- **Settings migration:** reads a legacy `settings.json` in either the snake_case or the camelCase shape, then keeps `chatgate.json`
- **Verified updates:** prerelease-aware version comparison, and a SHA-256 check on the downloaded installer
- **Single-message deletes:** a moderator's delete removes that one line, while a timeout or ban clears the user's lines
- **Real Twitch badge images:** sub tiers, bits and prime come from the chat tags and Twitch's badge API, not from fixed role icons. The image list is cached for 12 hours. Local role PNGs and emoji remain as fallbacks
- **Shared watch streaks:** a viewer's shared streak shows as a banner for everyone. ChatGate uses only the number Twitch posts and keeps no count of its own

### Fixed
- Link previews are removed (the code no longer fetched them)
- TTS no longer reads sub, raid, bits or redeem banners
- Combined MPS filters every live platform on one shared speed window, so the gate label and the filter always agree; a disconnected platform cannot hold the gate closed
- A YouTube member set to Never stays hidden while the gate is closed, the same as on Twitch and Kick
- The gate header no longer replaces "Connecting...", "Loading emotes..." or reconnect text with a gate label
- The overlay names a hotkey that another app has taken instead of failing silently
- The overlay no longer clears the whole chat at 500 lines; it drops the oldest lines and keeps the newest
- A chat line can no longer stay invisible until the next message: the overlay checks each insert, rebuilds when the page was still loading, and asks WPF to draw the new frame
- A shared streak with no typed message no longer shows the IRC line as its text
- Twitch role badges now load from the shipped `[m].png` names instead of missing `mod.png` files
- The Twitch emote cache is bounded
- `CancellationTokenSource` is disposed only after Twitch, Kick and YouTube workers exit

## v1.0 — legacy Python app

### New Features
- **Kick.live Support**: New platform integration with Kick.live chat monitoring - green accent color
- **TikTok Support**: New platform integration with TikTok live chat monitoring - black accent color
- **Disconnect Button**: Quick way to stop streaming on any platform without closing the app
- **Link Previews**: Automatically fetches and displays metadata (title, description) for URLs in chat messages (removed in the C# app)
- **Moderator Message Removal**: Automatically removes messages from overlay when Twitch mods delete them in real-time
- **Badges Support**: Local badge icons for moderator/VIP/subscriber
- **Channel Points Redeems**:
- **/me (ACTION) Formatting**: Properly strip control characters and render `/me` messages in italics.
- **Emote Replacement Fixes**: Token-aware, length-sorted regex emote replacement to avoid accidental username→emoji substitutions.
- **MPS Throttling**: UI updates for Messages-Per-Second.
- **TTS for long messages**: Users may now have TTS read messages that pass through the gate and are of a certain word length they pick.
- **TTS nickname overrides**: Map usernames to spoken nicknames via `username:nickname` entries.
- **TTS-only blacklist**: Block specific usernames from being spoken while still displaying their chat messages.
- **Platform badge fallback fixes**: Kick and TikTok now show visible fallback badge indicators if SVG rendering is unavailable.
- **Installer bundles badge assets**: `badges/*.png` are included in the installer so end users receive local badge resources.

### Platform Support
- **Kick**: Channel input, verified user filtering (Always/Normal/Never), MPS-based filtering, auto-reconnection
- **TikTok**: Handle input (@username), follower filtering (Always/Normal/Never), event support (comments, likes, gifts, follows, shares), auto-reconnection

---

## v0.4.1-beta

### New Features
- **Launch with OBS**: Auto-launches with OBS (enabled by default) - runs with `--obs-launch` flag and waits for OBS to start before showing
- **OBS Launch Checkbox**: Toggle option in controller to enable/disable auto-launch with OBS
- **YouTube Subscriber Bypass**: Added separate bypass option for free YouTube subscribers (distinct from paid Members)

### Changes
- **MPS Calculation**: YouTube now updates MPS every second (matching Twitch behavior)

### Bug Fixes
- Fixed app not fully closing when clicking X with "Minimize to tray on close" unchecked
- Various stability improvements

---

## v0.4.0-beta

# 📦 ChatGate v0.4.0-beta — Patch Notes

## ✨ New Features

### 🔍 Advanced Chat Filtering System

* Added **word-based filtering**:

  * **Always Block Words** (hard filter)
  * **High Volume Block Words** (only during spam)
* Added **User Whitelist / Blacklist**

---

### 🎛️ Granular Role Controls

* Replaced simple checkboxes with **3-state bypass system**:

  * `Always` → always show
  * `Normal` → respects filter
  * `Never` → always hide
* Applies to:

  * Broadcaster
  * Mods
  * VIPs
  * Subs
  * YouTube Members

---

### 🎉 Twitch Event Rendering

Added rich, styled event messages:

* Raids
* Subscriptions / Resubs
* Gift subs & gift bombs
* Bits / Cheers
* Announcements
* First-time chatters
* Watch streaks

All with:

* Colored highlight blocks
* Icons (🚨 ⭐ 🎁 💎 📢 🔥 👋)

---

### 🧩 Filters Tab UI

* New dedicated **Filters tab**
* Includes:

  * Bubble-style editable lists
  * Inline removal (✕ buttons)
  * Scrollable containers
* Real-time updates to filtering behavior

---

### 🎨 Dynamic Theming System

* Theme now supports **accent colors per tab**:

  * Twitch → Purple
  * YouTube → Red
  * Filters → Purple
* Fully rebuilt stylesheet system (modular + reusable)

---

### 📊 Improved MPS System

* Added **Combined vs Separate MPS modes**

  * Combined: both platforms share one limit
  * Separate: each platform tracked independently
* Visual gate indicator:

  * 🟢 Gate Open
  * 🔴 Gate Closed
* More accurate MPS calculation using background thread

---

### 🔔 Built-in Auto-Updater (Major)

* Background update check via GitHub tags
* Clickable version label → triggers update flow
* Features:

  * Installer auto-download with progress bar
  * Automatic launch after download
  * Fallback to browser if no installer found

---

### 🧠 Settings System Overhaul

* Settings now stored in:

  * `%APPDATA%/ChatGate/settings.json`
* Added **migration system**:

  * Converts old boolean bypass → new 3-state system
* Expanded settings:

  * Event toggles
  * Filters
  * UI preferences

---

### 📺 YouTube Backend Rewrite

* Switched from `pytchat` → `chat-downloader`
* Improved:

  * Stability
  * Compatibility
* Better member detection via badges

---

### 🛠️ UX Improvements

* Tooltip system added across UI
* Borderless window warning for overlays
* Clickable version label
* Cleaner layout and spacing
* Better status messaging

---

## 🐛 Fixes

* Fixed inconsistent YouTube connection reliability
* Fixed overlay opacity not applying correctly
* Fixed settings not persisting in some cases
* Fixed reconnect edge cases
* Improved error handling across threads
* Reduced UI freezing during heavy chat spikes

---

## ⚠️ Breaking / Notable Changes

* ❗ **Dependency change**:

  * `pytchat` → `chat-downloader`
* ❗ **Settings reset/migration** may occur on first launch
* ❗ Old bypass settings converted to new system

---

## v0.3.0-beta
- Previous version
