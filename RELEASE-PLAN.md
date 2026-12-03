# ChatGate 1.0 — C# Release Plan

*As of 2026-12-02 · Freebuff · this file is the source of truth; the Freebuff doc is a mirror*

**Decision:** 1.0 ships as the **C#/WPF app** in `src/ChatGate`. The Python app is legacy: keep its last release at `0.4.1-beta`, do not tag it 1.0, and use it only as the feature baseline and a reference for behaviour.

## Status at a glance

Work is at commit `df24ee4`; the working tree has `.gitignore`, `ChatGate.csproj` and this plan uncommitted. The first two commits landed before the plan had a status section:

| Commit | Title | Scope |
| :--- | :--- | :--- |
| `75f1965` | Add Twitch channel point redeems through EventSub (untested) | C14 |
| `6c2ab92` | Render the overlay transparently and sanitize injected chat HTML (untested) | C1, C2, Q1 |

Both are marked **(untested)** because the code is written, reviewed and built, but the behaviour has not been exercised on a real desktop or against Twitch:

- **C1** — the overlay now uses `WebView2CompositionControl`, a transparent controller background and an `rgba()` panel; an offscreen smoke host initialised the control, reported a transparent body and applied an opacity change. **Nobody has looked at the overlay over a game yet.**
- **C2** — all injected markup is filtered by an allowlist sanitizer (`OverlaySanitizer.cs`); a 16-case harness passed. **No malicious payload has been sent through a live chat connection into the running overlay.**
- **C14** — device-code authorization, DPAPI token storage and EventSub subscriptions are implemented. **No authorization has been run against Twitch.**

A Priority-1 batch landed on 2026-12-03: Q2, Q3, Q6, Q7, Q11 and Q18 in code, plus `MessageFilter` and the new `ChatGate.Tests` project, whose 11 tests pass. Four commits landed on 2026-12-02/03, all untested in the same way: `122d1ee` (C3, C6, C12, C13), `983a516` (the review simplifications), `d89038a` (the opacity slider now fades chat text; the redeem banner is slimmer) and `df24ee4` (Q8 passes `Startup`, so the error handlers register). `a703d94` copied the sidecars next to the exe, `f5e2ae5` is the Priority-1 batch, and `d15143a` replaced the YouTube sidecar with the native `YouTubeService`; only `tiktok_chat.py` is copied now. A second 2026-12-03 batch landed as `b453805` (18 files) and closed C5, C8, C10, C11, Q4, Q10, Q13, Q14 and Q16 in code, wrote `installer/ChatGate-CSharp.nsi` for C9, and took the tests to 33. Two follow-ups landed with them: `settings.json` may be snake_case **or** camelCase and both load (the earlier C# builds wrote camelCase there), and `OverlaySanitizer` keeps a message-id-shaped `data-cg-msg`, which is what a single-message delete needs. On top of it (uncommitted): Q5's Kick parity, Q9's single instance, Q12's manifest and Q15's token lifetime, a CI workflow, a C# README, a CHANGELOG entry, and the tests at 43. The project rebuilds with **0 errors and 62 warnings**. The first audit of that batch found four build blockers, now fixed (2026-12-03): `dist` is created by the `.nsi` itself and by CI, the installer carries `VIProductVersion` 1.0.0 and excludes PDB/XML docs, an upgrade deletes 0.4.1-beta's icon, badges and OBS launcher, a tag workflow publishes the `ChatGate_Setup.exe.sha256` the updater fetches, and README/CHANGELOG no longer call Kick stable (C15). A second audit then closed four more: the installer refuses Windows 10 before build 19041, the updater reads the releases API so a draft release is invisible, assembly and installer versions come from `<Version>` plus the tag's two defines, and the output moved to `dist\app` so no new ignore rule is needed. A missing Python now says `TIKTOK UNAVAILABLE` and a failed update says so, instead of failing silently (C13). A third audit then found that the new release parsing was case-sensitive, so the draft filter and the asset lookup never ran: `PickUpdate` now deserializes case-insensitively, four tests cover a draft, the asset lookup and the URL fallback, and `CurrentVersion` comes from the assembly version instead of a second literal. Still open: C9's clean-VM install (the installer itself is built: `dist\ChatGate_Setup.exe`, 66,280,089 bytes), C15's viewer-websocket port, TikTok's half of C4, the Q5/Q9/Q12/Q15/Q17-Q19 desktop checks, CI's first run, LICENSE/PRIVACY/SECURITY/NOTICE, and the verification list below.

## Verdict

The C# app builds and publishes a self-contained executable, and the two release-defining defects (opaque overlay, raw-HTML injection) plus Twitch redeems now have implementations in the tree. What remains before 1.0 is not design work but *proof and plumbing*: TikTok's route, the installer/update path, TikTok attribution, settings migration, and a runtime pass over what has already been written — the YouTube source, the Kick loop, live settings and tray Quit now all have implementations.

Do not cut the 1.0 tag until the verification list below has been run on the published exe. Budget the milestone dates from the spike results, not from this document: the three closed blockers were closed by code, and code that has never run is not a closed blocker.

> [!IMPORTANT]
> The next action is the one-day spike, starting with **C1 and C2 on a real desktop** and **C14 with the broadcaster account**. Until those three pass, treat the overlay and redeems as unimplemented for release planning.

## Work landed on 2026-12-02 (fixed in code, unverified)

- **C3 — Kick lifetime.** `ConnectWebSocket` now subscribes and then awaits `ReceiveLoop` itself instead of `Task.WhenAny`, so the linked CTS is not disposed under a running loop. `ReceiveLoop` reports one `Disconnected` from `Run`'s `finally` and only while `IsRunning`. A failed channel lookup clears `IsRunning` and reports `KICK UNAVAILABLE` once, so a bad channel stays offline instead of entering the reconnect loop; only a socket that actually opened schedules a reconnect, and the lookup itself no longer writes API status text to the label. `HandleMessage` answers `pusher:ping` with `pusher:pong` and reports `pusher:error`. A failed subscribe is a connection failure, not "connected".
- **C6 — tray Quit.** `TrayIconService` raises `RightClicked` on `WM_RBUTTONUP`; `MainWindow` opens a menu with **Show ChatGate** and **Quit ChatGate**. Quit sets `_forceClose` so `OnClosing` runs the full teardown (services, overlay, TTS, bridge, hotkey, tray icon) and then shuts down.
- **C12 — live settings.** Both services gained `UpdateSettings`. `SaveSettings` now calls `ApplyLiveSettings`, so MPS, block/volume words, bypass rules and Twitch event flags reach a live connection within a save; removing a filter bubble persists and re-pushes (and refreshes the TTS nickname/blacklist maps, which closes Q3's staleness).
- **C13 — sidecar lifecycle.** `StopProcess` unregisters the process before it sends `disconnect`, so `Exited` only reconnects on a crash, and does the wait/kill off the UI thread; `Dispose` waits for pending stops so no sidecar outlives the app. `Exited` only acts when the exiting process is still the registered one. Bridge `Disconnected`/`StatusChanged`/`StatsUpdated` now carry the platform, so a TikTok exit no longer drives the YouTube tab (the remaining half of C5).
- **Q8 — error handlers.** `App.xaml` now sets `Startup="Application_Startup"`, so the domain, dispatcher and task-scheduler handlers are registered before the window opens; `App.Log` creates `%APPDATA%\ChatGate` first, so a crash on a fresh install is actually written to `debug.log`.

What still needs a human: the C1/C2/C14 spike, a 10-minute Kick session (C3), a live settings pass (C12), a sidecar kill/stop pass (C13), and a right-click on the tray icon (C6).

## Definition of done

1. **Clean install** on a fresh Windows 10/11 x64 machine with no system Python, .NET SDK, or developer tools; WebView2 is present or bootstrapped.
2. **Every platform in the declared 1.0 scope** connects, renders, filters, and reconnects unattended. YouTube/TikTok are either shipped or visibly labelled beta — never silently missing.
3. **The overlay** is transparent, click-through, movable, and above borderless-windowed games.
4. **No unhandled exceptions** in a four-hour soak; memory is flat; logs are bounded.
5. **Settings survive** restart, upgrade from `0.4.1-beta`, and coexistence with the legacy app; nothing is silently reset.
6. **The installer** is versioned and, if a certificate is available (Decision #4), signed; otherwise it ships with a published SHA-256 and clear SmartScreen guidance.
7. **Docs, changelog, the chosen licence (Decision #5), and release assets** match the binary.
8. **CI builds the artifact** and runs `ChatGate.Tests` unit tests for the filter, IRC parser, settings migration, and update comparison.

## What is already solid

- **Build and publish:** `dotnet build -t:Rebuild` succeeds in Debug and Release with **0 errors and 62 warnings**; `dotnet publish -c Release` produces a 141,873,058-byte self-contained `ChatGate.exe` plus a PDB, three WebView2 XML docs, and `Resources/`.
- **Target framework:** `net10.0-windows10.0.19041.0` (`ChatGate.csproj:6`). The Windows SDK projections are required by the composition control, so **Windows 10 version 2004 (build 19041) is now the minimum supported OS**.
- **Controller UI:** four platform tabs, filters, bypass rules, TTS controls, themes, opacity/font/MPS controls, hotkey label, disconnect buttons, update label, and the new Twitch redeems authorize/enable/re-authorize controls.
- **`TwitchService`:** the strongest component — IRC parsing, tags, role detection, event notices, emotes, filtering heuristics, reconnect plumbing, stat tracking. CAP is now requested before `NICK`, and Debug builds log CAP/`USERNOTICE` raw lines for the announcement diagnosis.
- **Overlay:** composition-hosted, transparent page, sanitized markup, badges, banners, drag handle, click-through toggle, bounded DOM history.
- **Twitch redeems:** public-client device-code flow, DPAPI token storage, broadcaster/channel validation, EventSub custom + automatic reward subscriptions, dedupe, keepalive, reconnect handoff, reauthorization on 401/revocation, IRC heuristics suppressed while EventSub is live.
- **Services:** `SettingsService`, `TTSService`, `HotkeyService`, `TrayIconService`, `UpdateService` all establish the right shape and can be finished rather than replaced.
- **Assets:** icon, badge PNGs, platform SVGs, and the settings model are in place.

## Evidence and confidence

| Check | Result | How verified |
| :--- | :--- | :--- |
| `dotnet build -t:Rebuild` | 0 errors, 62 warnings (Debug and Release) | **Build** |
| `dotnet test src/ChatGate.Tests` | 43 passed: filter, colours, updater, settings (snake and camel), sanitizer, Kick emotes and subscriber, and release picking | **Run** |
| CI | `.github/workflows/ci.yml` builds, tests, publishes, builds the installer (installs NSIS via Chocolatey) and uploads `ChatGate_Setup` | **Code-read** — GitHub Actions has not run it |
| `dotnet publish -c Release -o dist/app` | 167,457,394-byte single-file `ChatGate.exe`, PDB, three WebView2 XML docs, `Resources/`, and `Python/tiktok_chat.py`; 161 MB, all under the ignored `dist\` | **Run** (2026-12-03) |
| Installer build | NSIS 3.11 `makensis installer/ChatGate-CSharp.nsi` from a deleted `dist`: the script creates `dist` and writes `dist/ChatGate_Setup.exe`, 66,280,089 bytes, 14 files with no PDB or XML docs, `FileVersion` 1.0.0, with the 19041 minimum compiled in | **Run** — compiled, never installed; the OS check is untested |
| Release assets | `.github/workflows/release.yml` runs on `v*`: tests, publish, builds the installer with `/DAPP_VERSION`, writes `ChatGate_Setup.exe.sha256`, creates a draft release with both files | **Code-read** — no tag has run it |
| Overlay surface | `WebView2CompositionControl`, `DefaultBackgroundColor = Transparent`, transparent `html/body`, `rgba(14,14,16,var(--overlay-alpha))` panel | **Build/code-read**; offscreen smoke: core init OK, body `rgba(0,0,0,0)`, alpha 0.5 → 0.9. **Not visually verified over a game** |
| Composition-control initialization | Needs `Microsoft.Windows.SDK.NET`; absent under plain `net10.0-windows`, which threw `FileNotFoundException` during layout. Assembly confirmed in output and `ChatGate.deps.json` after the TFM bump | **Build** |
| Fake overlay chrome | Header ("STREAM CHAT", dead status dot) and dead input footer removed | **Code-read** |
| Font slider (Q1) | `#messages` CSS is templated on the size and `SetStyle` sets `m.style.fontSize` | **Code-read** — not visually verified |
| Opacity slider | `--overlay-alpha` declared on `:root` (it was shadowed on `#chat`, so the slider did nothing); panel background and message text consume it | **Code-read**; offscreen smoke confirmed the variable change reaches the panel |
| Chat HTML injection | Platform services still emit HTML; `OverlayHost.AddMessage` sanitizes it, `AddRedeem` encodes every field, `AppendHtml` passes a JSON literal | **Harness** 16/16 cases (script, `onerror`, `<img>`, `<iframe>`, `javascript:`, `url()`, off-site source, event handlers neutralized; `<b>`, colored `<span>`, Twitch/Kick emotes, data-PNG, SVG badge, unbalanced-tag repair preserved) — **not verified through a live message** |
| Real platform markup compatibility | Twitch/Kick badge styles (e.g. `background-color:#9146FF22; border-left:3px solid #9146FF`) pass the style allowlist | **Run** (harness with real service output) |
| Twitch redeems | Device code + DPAPI + EventSub custom/automatic subscriptions; heuristics suppressed while EventSub is active (`TwitchService.cs:382, 670`) | **Build/code-read** — no live authorization |
| Kick reconnect | Subscribes, then awaits the receive loop itself; `pusher:ping` is answered with `pusher:pong`; `pusher:error` is surfaced; `Disconnected` fires once from `Run`'s `finally`, and only while `IsRunning`; a failed channel lookup reports unavailable once and stays offline | **Build/code-read** — not exercised against Kick |
| Live settings | `TwitchService.UpdateSettings` and `KickService.UpdateSettings` swap filters, bypass, event flags and threshold; `SaveSettings` pushes them through `ApplyLiveSettings`, including filter-bubble removals; each message snapshots the settings once | **Build/code-read** — no live edit observed |
| Sidecar lifecycle | `StopProcess` sends `disconnect` before forgetting the process, finishes off the UI thread, marks the stop intentional, and no longer blocks 2 s; an `Exited` for a replaced process no longer evicts its successor; `Disconnected` carries the platform | **Build/code-read** |
| Announcements | `USERNOTICE` `msg-id=announcement` parser (`TwitchService.cs:630`); CAP/raw logging added for Debug builds (`:17`); live `/announce` test pending | **Code-read/build** |
| Twitch transport | `TcpClient("irc.chat.twitch.tv", 6697)` plus `SslStream` and default certificate validation | **Code-read**; a live `/announce` arrived over it on 2026-12-03 |
| Settings collision | CamelCase JSON through Python `migrate_settings` reset `twitch_channel`, `always_block_words`, `dark_mode`; `mps`/`opacity` survived | **Run** |
| Prerelease tag parsing | `[version]::TryParse("0.4.1-beta")` → `False`; `"0.4.1"` → `True` | **Run** |
| Badge assets | Files are `[m].png`, `[v].png`, …; loader now maps those tokens | **Build/code-read** — not verified visually |
| GitHub release state | Latest `0.4.1-beta` with `ChatGate_Setup.exe`; tags `0.1.0-beta` … `0.4.1-beta`; no `v1.0.0` | **Run** |
| Installer | `ChatGate.nsi:75` packages `dist\ChatGate.exe` (the Python build); OBS cleanup remains at `:122-126` | **Code-read** |
| Licence | No `LICENSE` file | **Run** |

**Confidence legend:** **Run** = executed; **Build** = compiler/publish output; **Code-read** = static analysis against the source; **Not verified** = needs the spike.

## Release blockers (P0)

| ID | Blocker | Status | Done when | Size |
| :-- | :--- | :--- | :--- | :--- |
| **C1** | Overlay was opaque and showed fake chat chrome | **Implemented, untested** (`6c2ab92`) | Game pixels visible between messages; text stays opaque at 50%; no fake input box | M |
| **C2** | Chat HTML/JS could execute in the overlay | **Implemented, untested** (`6c2ab92`) | `<img src=x onerror=...>` and `<script>` payloads render as literal text; no dialog, navigation, or network request | M |
| **C3** | Kick lifetime: `WhenAny(sendTask, recvTask)` returns after the subscribe sends, then `Disconnected` fires; `HandleMessage` never answers `pusher:ping` | **Fixed in code, unverified** (2026-12-02) | Kick stays connected for 10+ minutes with pong replies; messages arrive; no reconnect churn | S |
| **C4** | YouTube/TikTok cannot ship: scripts are not in the publish output and a system Python is required | Open | On a clean VM the chosen platforms connect, or are visibly labelled unavailable | L |
| **C5** | TikTok events are attributed to YouTube (one bridge, one event set) | Fixed in code (2026-12-03): `IChatSource` is the one lifecycle and event shape, implemented by Twitch, Kick and YouTube, and `StopAllThreads` stops through it. TikTok still goes through the bridge, which has no argument-free `Start` | TikTok-only connection updates only the TikTok tab; YouTube stays OFFLINE | S |
| **C6** | No way to quit from the tray | **Fixed in code, unverified** (2026-12-02) | Right-click offers Quit; threads stop and the process exits | S |
| **C7** | Badge images never loaded | Fixed in code, unverified | Mod/VIP/sub badges render as images; no literal `[M]`/`[B]` text | S |
| **C8** | Updater rejects prerelease tags and downloads unverified | Fixed in code + tests (2026-12-03): `IsNewer` compares prereleases (1.1.0-beta beats 0.9.0, 0.4.1-beta loses to 1.0.0), and `DownloadAndInstall` fetches `ChatGate_Setup.exe.sha256` and refuses a mismatch | Same cases now pass as tests; the GitHub call itself is still unverified | S |
| **C9** | No installer for the C# app; WebView2 runtime not bootstrapped; installer still packages the Python exe | Written (2026-12-03): `installer/ChatGate-CSharp.nsi` installs the self-contained publish output, kills a running copy for the upgrade, checks the WebView2 runtime and offers its download, and keeps `ChatGate_Setup.exe` as the asset name. **Built** on 2026-12-03 with a portable NSIS 3.11, from a deleted `dist` and the 167 MB `dist\app\ChatGate.exe`: `dist\ChatGate_Setup.exe`, 66,280,061 bytes, with `FileVersion` 1.0.0, no PDB/XML docs, a 19041 minimum and a WebView2 check that reads the 32-bit view and HKCU | Clean VM install launches; uninstall removes the app; upgrade from `0.4.1-beta` works | M |
| **C10** | Settings collide with the legacy Python app and lose multi-word keys | Fixed in code + tests (2026-12-03): the app keeps its own `chatgate.json` and migrates `settings.json` once, loading **either** shape — snake_case from 0.4.1-beta and the camelCase a C# build before `chatgate.json` wrote into the same file, so nobody is reset to defaults. Multi-word list entries survive and the legacy file is never written | Same cases now pass as tests; the on-disk install over 0.4.1-beta is still unverified | S |
| **C11** | Moderator deletion is broken | Fixed in code (2026-12-03): a single-message delete (`CLEARMSG` with `target-msg-id`) removes that one line through `OverlayHost.RemoveMessage`, the sanitizer keeps the `data-cg-msg` id it targets (tested), and a timeout or ban (`CLEARCHAT`) still clears every message by the user | A delete/timeout removes the right message(s) within a second | S |
| **C12** | Filters, bypass rules, and MPS are snapshotted at connect (Twitch also snapshots event flags) | **Fixed in code, unverified** (2026-12-02) | Changing MPS, block words, bypass, or events while connected takes effect within a second; the UI gate matches behaviour | M |
| **C13** | Sidecar stop/reconnect is broken: `StopProcess` removes the process before sending `disconnect`, waits 2 s on the UI thread, and `Exited` always schedules a reconnect | **Fixed in code, unverified** (2026-12-02); a missing Python now reports `TIKTOK UNAVAILABLE - install Python` and a failed update reports its error, instead of both vanishing (2026-12-03) | Disconnect stays disconnected; an unexpected sidecar exit still reconnects; no loop | S |
| **C14** | Twitch channel-point redeems never arrived (IRC-only listener) | **Implemented, untested** (`75f1965`) | A test custom reward and an automatic reward each show one banner within ~2 s; reconnect/replay does not duplicate; a non-broadcaster token is rejected | L |
| **C15** | Kick's transport is dead: Kick's viewer now uses `wss://websockets.kick.com/viewer/v1/connect?token=…`, the Pusher key `32cbd69e4b950bf97679` is rejected on every cluster, and `KickService` can only report `KICK ERROR` (found by the 2026-12-03 audit) | **Open — needs a browser transport** (2026-12-03). The protocol is mapped from Kick's bundles: `GET https://websockets.kick.com/viewer/v1/token` with the page's public `X-CLIENT-TOKEN` (and optional `X-REQUEST-ID`) answers `200 {"data":{"token":…}}`; the socket is `wss://websockets.kick.com/viewer/v1/connect?token=…`; it is Pusher-shaped (`pusher:connection_established`, `pusher:subscribe` to `chatrooms.{id}.v2`, `App\Events\ChatMessageEvent`), and `https://kick.com/api/v2/channels/{slug}` still gives `chatroom.id` (200, room 668 for `xqc`). **A plain socket cannot join:** `ClientWebSocket` gets `403` with `Origin: https://kick.com`, upgrades but is aborted without it, and a raw curl upgrade is `400 {\"message\":\"Internal server error\"}`. Cloudflare fingerprints the client, so the port must run inside the app's WebView2 (load `kick.com/{slug}` and relay the rendered chat), not in `KickService` | Kick connects for 10 minutes through the browser transport, messages read and render, and reconnects after a drop | L |

### C1 — overlay transparency (implemented, untested)

Three faults were fixed together:

1. `MakeWebView2Transparent()` reflected on a `BackgroundColor` property that does not exist; the overlay now hosts a `WebView2CompositionControl` (`OverlayHost.cs:41, 62`) and sets `DefaultBackgroundColor = System.Drawing.Color.Transparent` (`:162`). The composition control avoids the HWND airspace limitation that makes `AllowsTransparency=true` plus a child HWND unreliable.
2. The page CSS no longer paints `html, body`; they are `background: transparent`, and the visible panel is `#chat` with `rgba(14,14,16,var(--overlay-alpha))`.
3. Opacity is no longer applied to the top-level window; the `--overlay-alpha` custom property is declared on `:root` (it had been declared on `#chat`, shadowing the root value, which is why the slider did nothing).

The fake "STREAM CHAT" header (with a permanently green dot) and the dead input footer are gone. Dragging uses a dedicated handle rather than chrome that pretends to be a chat client.

**Remaining:** confirm on a real desktop over a borderless game that pixels show through between messages, the panel is translucent rather than painted, text stays fully opaque at 50 %, dragging does not jitter, and click-through still toggles. If DWM compositing misbehaves, the fallbacks are a layered child window or a screen-space overlay — decide from the spike, not from theory.

### C2 — chat HTML and WebView2 lockdown (implemented, untested)

Every platform still builds HTML by string concatenation, so the fix sits at the boundary rather than in eight places:

- `OverlaySanitizer.Sanitize` (`OverlaySanitizer.cs:52`) parses the markup and rebuilds it from an allowlist: `b, strong, i, em, span, img, svg, path, br, div`. Text is encoded, unknown and script-like tags are dropped as literal text, and unbalanced input is repaired. One attribute survives the rebuild: `data-cg-msg`, only when it matches a message-id shape, so a single-message delete can find its line without giving markup a way through.
- Styles are parsed against a property/value allowlist (colors, numeric sizes, borders/none/box-shadow), image sources are limited to `data:` PNG/JPEG/GIF/WebP or the Twitch/Kick/7TV/BTTV/FFZ CDNs, and SVG `path` data is limited to a coordinate/command pattern.
- `AddRedeem` HTML-encodes user, reward and cost. `AppendHtml` passes markup to `insertAdjacentHTML` as a `JsonSerializer.Serialize` literal, so it cannot break out of the script.
- WebView2 is locked down: devtools, default context menus, host objects, web messages, dialogs, status bar and browser accelerators are off; navigation and new-window requests are cancelled unless internal; permissions are denied.

**Remaining:** send real payloads through a live chat connection and confirm they render as text with no dialog, navigation, or outbound request. Then decide Decision #8: the durable fix is still structured events across the platform boundary, with formatting owned in C#, which also removes the duplicated formatter and makes TTS extraction exact. The sanitizer is a correct stopgap, not the architecture.

### C3 — Kick lifetime

`SendSubscribeMessages` completes after two sends, so `Task.WhenAny(sendTask, recvTask)` returns immediately; `Disconnected` fires and the `using` linked CTS is disposed while `ReceiveLoop` is still using its token. The result is a 5-second reconnect loop and lost messages. Separately, `HandleMessage` never answers `pusher:ping` with `pusher:pong`, so Pusher closes an otherwise healthy socket when the heartbeat goes unanswered. Await the receive loop; reply to `pusher:ping`; treat send failure as a connection failure; only dispose after the loop exits.

### C4 — the YouTube/TikTok decision

**YouTube is native now (2026-12-03), so C4 is down to TikTok.** `YouTubeService` resolves a handle to the live video, opens `live_chat?v=` for a continuation and polls `youtubei/v1/live_chat/get_live_chat`. Two facts shape the resolver: `/@handle/live` answers 200 whether or not a stream is live (only the live watch page carries `"isLive":true`; an offline channel still returns a page of other video ids), and `live_chat` has no continuation when chat is disabled. A console probe of the same source read real messages from `@LofiGirl` (4 messages in 40 s), reported `No live stream found` for `@MrBeast` and `@DailyDoseOfInternet`, and `Chat is disabled on this stream` for a live stream with chat off. `MainWindow` builds the service in `LaunchYt` instead of calling `PythonBridge.StartYouTube`; the bridge no longer starts or stops YouTube, and only `tiktok_chat.py` is copied next to the exe.

TikTok still goes through `PythonBridge` → `python/tiktok_chat.py`, which shells out to a system `python` a clean machine does not have, with `TikTokLive` not installed. `python/youtube_chat.py` stays as the reference for the native port.

Options for TikTok in 1.0:

- **Sidecar (if TikTok must ship in 1.0):** bundle a private Python runtime, `tiktok_chat.py` and its wheels; point the bridge at it; add ~100 MB to the installer.
- **Beta/disabled:** ship 1.0 with Twitch, Kick and YouTube native, and hide TikTok behind a clear "beta, requires Python" notice; the legacy README already labels it in development, so this regresses nothing else.
- **Native port:** TikTok's signed WebSocket makes this a multi-week project, not a 1.0 task.

Whichever route you choose, the bridge must fail loudly with a link to setup instructions when the runtime or dependency is missing. Today it silently does nothing.

### C12 — live settings

The UI writes `_settings`, but `TwitchService` copies `_filters`, `_bypass`, `_eventFlags`, and the threshold at construction; `KickService` copies `_filters`, `_bypassMember`, and the threshold. `MpsSpinner.ValueChanged` only saves (`MainWindow.xaml.cs:157`); the `Threshold` setters are never called; `LaunchIrc` (`:414`) and `LaunchKick` (`:860`) pass the values once. A streamer who raises the MPS limit or adds a blocked word while connected sees no behaviour change, while `FlushMpsUi` (`:1002`) displays the new limit — the UI and the filter disagree. Add a `RuntimeSettings` owner, give each source an `UpdateSettings` method, and test live edits.

### C13 — sidecar lifecycle

`StopProcess` removes the process from `_processes` (`PythonBridge.cs:98`) and then calls `SendCommand`, which looks the process up again (`:120`) — the graceful `disconnect` is never delivered. It blocks the UI thread for two seconds, kills the process, and the `Exited` handler unconditionally raises `Disconnected` (`:73`). The YouTube disconnect handler therefore schedules a reconnect after a user disconnect, and the start path calls `StopYouTube` before every launch, adding another cycle. Fix the ordering and suppress the event for intentional stops; this is independent of whether the sidecar ships.

### C14 — Twitch redeems (implemented, untested)

Twitch delivers channel-point redemptions only through EventSub, so IRC heuristics can never be authoritative. The implementation:

- `TwitchAuthService` runs the public-client **Device Code Grant** (no client secret), stores the refresh token with DPAPI at `%APPDATA%\ChatGate\twitch-token.bin`, refreshes under a lock, and treats refresh failures as transient unless Twitch says otherwise.
- `TwitchEventSubService` connects to `wss://eventsub.wss.twitch.tv/ws`, handles welcome/keepalive/reconnect/revocation, reuses the session on reconnect without resubscribing, treats 409 as "already subscribed", and dedupes by redemption ID.
- Subscriptions: `channel.channel_points_custom_reward_redemption.add` v1 and `channel.channel_points_automatic_reward_redemption.add` v1, with scope `channel:read:redemptions`.
- `MainWindow` validates that the authorized account **is** the channel in the app, exposes Authorize / Enable / Disable / Re-authorize, and forces `TwitchService.SuppressRedeemHeuristics` while EventSub is connected so a redeem cannot be reported twice.
- Custom **Power-ups** are deliberately out of scope: they need `channel.custom_power_up_redemption.add` v1 and the `bits:read` scope.

**Remaining:** authorize as the broadcaster, trigger one custom reward and one automatic reward, and confirm a single banner each within ~2 s; disable/re-enable and confirm no duplicates after reconnect; confirm a non-broadcaster token is rejected rather than silently authorized.

## Priority 1 — fix before 1.0 where possible

| ID | Finding | Status |
| :-- | :--- | :--- |
| **Q1** | Font-size slider did not affect messages | Fixed in code (`6c2ab92`): `#messages` size is templated and `SetStyle` sets it — unverified visually |
| **Q2** | Per-user colours change every launch: `string.GetHashCode()` is randomized per process | Fixed in code (2026-12-03): FNV-1a in `ChatMessage.GetUserColor`, used by Twitch, Kick and both sidecar scripts; the test pins two hues — not seen on screen |
| **Q3** | Removing a filter bubble is not saved immediately; TTS nickname/blacklist maps stay stale | Fixed in code (2026-12-03): `AddBubbleItem` now runs its callback too, so adding and removing both save and re-push — unverified |
| **Q4** | Combined MPS is cosmetic, and stale values persist after disconnect | Fixed in code (2026-12-03): the combined gate reads only live sources, so a disconnected platform's last sample cannot keep it closed, and all three tabs show the same number |
| **Q5** | Kick parity: no emote images, no subscriber role, "Never" bypass ignored for question/min-word messages, API lookup has no fallback | Fixed in code + tests (2026-12-03): `[emote:id:name]` becomes a `files.kick.com` image the sanitizer keeps (tested), a `sender.identity.badges` subscriber badge renders `SUB` (tested), a "Never" member is decided before the question/length exception, and a payload without `chatroom` falls back to `/api/v2/channels/{slug}/chatroom` (that endpoint answered 200 here) — unreachable while Kick's transport is dead (C15) |
| **Q6** | Twitch shows "Connected" immediately after `JOIN`, before the server acknowledges | Fixed in code (2026-12-03): "Connected" waits for the server's `JOIN` line, with a 10 s "No JOIN acknowledgement" timeout — unverified against Twitch |
| **Q7** | `debug.log` is unbounded and logs full message HTML | Fixed in code (2026-12-03): `TwitchLog` rotates at 5 MB into `.1`-`.3`, every writer shares it, and neither the message HTML nor the raw `USERNOTICE` line is logged |
| **Q8** | Global error handlers are never wired: `App.xaml` has `StartupUri` but no `Startup="Application_Startup"` | Fixed in code (2026-12-02): `Startup` is set and the log directory is created — no crash was triggered to confirm |
| **Q9** | No single-instance guard: two overlays, two tray icons, competing saves | Fixed in code (2026-12-03): `Application_Startup` takes the named `Local\ChatGate.SingleInstance` `Mutex`, and a second copy says ChatGate is already running, then exits — needs a second launch to verify |
| **Q10** | TTS reads event banners (subs/raids/bits) as if they were chat | Fixed in code (2026-12-03): TTS only takes a line that ends with the `</b></span>: ` chat separator, so banners, redeems and announcements are not spoken — unverified with a real sub |
| **Q11** | `_htmlContent` retains deleted messages; a re-render would resurrect them | Fixed in code (2026-12-03): the stored HTML is an entry list and a deletion removes matching entries, so a rebuild cannot resurrect them — unverified |
| **Q12** | No application manifest; mixed-DPI/multi-monitor placement can be wrong | Fixed in code (2026-12-03): `app.manifest` declares `PerMonitorV2`, `longPathAware` and Windows 10/11 support, wired through `ApplicationManifest` — not checked on a mixed-DPI desk |
| **Q13** | Dead controls: link previews (never called), metrics (persisted only), emote progress (never raised), OBS (setting only) | Partly fixed (2026-12-03): link previews are removed end to end (checkbox, setting, overlay method), and `EmoteProgress` is now raised during the emote download. Metrics and OBS remain persisted-only, by design |
| **Q14** | Hotkey registration failure is silent | Fixed in code (2026-12-03): `HotkeyService.Register` returns the Win32 result and the header says `Ctrl+Shift+O UNAVAILABLE (another app owns it)` — unverified by taking the hotkey |
| **Q15** | `CancellationTokenSource` is disposed while worker threads may still read it | Fixed in code (2026-12-03): Twitch, Kick and YouTube join their worker threads (2 s each) before disposing the source, so a shutdown reader cannot hit `ObjectDisposedException` — not observed at shutdown |
| **Q16** | Twitch emote cache grows without cleanup | Fixed in code (2026-12-03): `CacheEmote` clears a cache at 4096 entries before adding a new one — unverified |
| **Q17** | Messages arriving during WebView2 initialization were discarded by a late `_setHtml("")` | Fixed in code with the overlay rewrite — unverified |
| **Q18** | Twitch IRC uses plaintext port 6667, so chat, tags and tokens crossed the network in the clear | Fixed in code (2026-12-03): port 6697 through `SslStream` with default certificate validation, and the plaintext path is gone; the 2026-12-03 `/announce` run connected through it |
| **Q19** | Announcements are parsed (`TwitchService.cs:630`) but unverified | **Verified live** (2026-12-03): one `/announce` arrived on the overlay through the new 6697 `SslStream` transport |

### Link previews, if you implement them

The legacy app fetches any URL from chat and inserts the remote `<title>`/description raw. Do not port that as-is. For the C# app: allow only public `http`/`https` URLs, resolve and reject loopback/private/link-local addresses before connecting, cap response size and time, escape all metadata, and cache results. Do not fetch from the UI thread.

## Priority 2 — after 1.0

TLS is covered in Q18; the rest is post-1.0: reconnect on Twitch `RECONNECT`, configurable Kick Pusher settings, crash reporting, overlay resize handles, streaming-mode badges for YouTube/TikTok, BTTV channel emotes, settings export/import, and a proper about/credits panel. Keep these out of the 1.0 critical path.

## Architecture and duplication

- **One filter, not eight.** `TwitchService` and `KickService` now share `MessageFilter` (user and word rules, the question/min-word gate) with 11 tests in `ChatGate.Tests`; their role bypass order and Twitch's substantive check stay local. The two C#-facing Python scripts and four legacy Python modules still carry their own copies.
- **One rate gate.** Combined vs separate MPS is currently a UI label. Create a shared `RateGate` that services report into and read from; reset a platform's samples on disconnect.
- **One settings owner.** `AppSettings`, `MainWindow`, and each service hold copies. Introduce `RuntimeSettings` with change notification; every source gets `UpdateSettings` (C12).
- **One source contract.** `TwitchService`, `KickService`, and `PythonBridge` expose different lifecycle and event shapes. Define `IChatSource` (`Start`/`Stop`/`UpdateSettings`; message/stats/status/disconnect events with a platform field). That fixes C5, C12, and C13 together.
- **Less MainWindow.** `MainWindow.xaml.cs` is now 1,328 lines and `TwitchService.cs` 1,022; connection lifecycle, timers, settings, overlay, TTS, theme, redeems, and updates all live in the window. Do not rewrite for 1.0, but move the filter, rate gate, runtime settings, and bridge identity out now.
- **OverlayHost stays mixed for 1.0.** It owns the window, WebView2 lifecycle, HTML, sanitization, badges, dragging, click-through, and banners (504 lines). Accept it for 1.0; split presentation from window behavior in 1.1.

## Security and trust

- **XSS** is C2: mitigated at the boundary by the allowlist sanitizer; the architectural fix (structured IPC, escaping by default) is still Decision #8.
- **WebView2 lockdown:** devtools, context menus, status bar, and browser accelerators off; navigation and new-window requests cancelled; host objects, web messages and dialogs disabled. Pin the `Microsoft.Web.WebView2` and `System.Speech` package versions — `1.0.*` and `8.*` are not reproducible builds.
- **Twitch transport:** 6697 with `SslStream` and the platform certificate validation (Q18); the plaintext 6667 path is removed.
- **Tokens:** the Twitch refresh token is DPAPI-protected and never leaves the machine; it must not be logged, and a 401 must lead to reauthorization rather than a retry loop.
- **Updates:** verify a SHA-256 and, ideally, an Authenticode signature before executing the installer.
- **Logs:** chat content is user data; bound retention and strip it from info-level logs. The temporary Debug-only CAP/`USERNOTICE` logging must not ship enabled.
- **No secrets** in the client; the Kick Pusher key and the Twitch client ID are public identifiers, but do not add API keys to source.
- **Platform risk:** Twitch IRC/EventSub, Kick's Pusher channels, YouTube's live chat, and TikTok's endpoints are unofficial integration surfaces. They can change or be blocked without notice; document that risk and keep platform code isolated.

## Packaging and distribution

1. **Publish profile:** self-contained `win-x64`, single file, `Resources/` copied; exclude PDB/XML docs from the installer unless needed.
2. **Installer:** NSIS, WiX, or MSIX; per-user install; Start-menu/desktop shortcuts; uninstall entry; clean upgrade from the Python installer; keep settings unless the user opts out.
3. **WebView2:** run the Evergreen bootstrapper silently during install; detect the runtime and explain the download if it is missing.
4. **Minimum OS:** Windows 10 2004 (build 19041) because of the composition control. State it in the installer and README; do not attempt to install on 1809/17763.
5. **Signing:** if a certificate is available (Decision #4), Authenticode-sign the exe and installer with a timestamp; either way publish a SHA-256 and have the updater verify it.
6. **Version:** one source for assembly/file version, installer version, UI version, and updater comparison. The `1.0.0` literals in `MainWindow`, `ChatGate.nsi`, and the assembly defaults are already a drift hazard.
7. **Upgrade path:** test `0.4.1-beta` → `1.0.0`; keep the release asset name `ChatGate_Setup.exe` so the legacy updater can resolve it; import settings; remove the old Python-installed files.
8. **Docs:** rewrite README and CHANGELOG for the C# app; add LICENSE, PRIVACY, SECURITY, and NOTICE. Documentation is part of 1.0, not an afterthought.
9. **CI:** GitHub Actions on `windows-latest`; install .NET 10 SDK, build, test, publish, upload artifact; sign on tags.

## Verification list (run before committing to 1.0 dates)

Record pass/fail for each. The first three cover work that is already written.

1. **C1:** launch the app over a borderless game. Confirm the overlay is transparent (game pixels visible between messages), the panel is translucent rather than painted, text is opaque at 50 %, it is click-through and topmost, and dragging does not jitter.
2. **C2:** send `<img src=x onerror=alert(1)>`, `<script>alert(1)</script>`, an `<iframe>`, and a `javascript:` link through a live chat connection. Confirm all render as text, with no dialog, navigation, or outbound request.
3. **C14:** authorize as the broadcaster, trigger one custom and one automatic reward, confirm one banner each within ~2 s, no duplicate after reconnect, and a rejection for a non-broadcaster token.
4. **Q1/Q17:** move the font slider and confirm live messages resize; send a message during WebView2 startup and confirm it is not lost.
5. **C3:** connect Kick to a live channel for 10 minutes; confirm `pusher:pong` replies, no reconnect loop, and continuous messages.
6. **C12:** change MPS, a blocked word, and a bypass rule while connected; confirm each takes effect without reconnect.
7. **C13:** disconnect YouTube/TikTok and confirm the app stays disconnected; kill the sidecar and confirm it reconnects.
8. **C6:** right-click the tray icon; confirm Quit exists and exits cleanly.
9. **C9:** install on a clean Windows 11 VM without WebView2 pre-installed; confirm the bootstrapper or a clear message.
10. **Q19:** ✅ run on 2026-12-03 — one `/announce` arrived on the overlay.

## Milestones

| Milestone | Contents | Exit |
| :--- | :--- | :--- |
| **M0 — Spike + decisions (1–2 days)** | Run the verification list, starting with C1/C2/C14; choose YouTube/TikTok route; confirm licence, signing, and Twitch access | Pass/fail recorded; scope written down |
| **M1 — Alpha (weeks 1–3)** | C1, C2, C3, C6, C7, C12, C13; Q2/Q19; create `ChatGate.Tests`; filter/rate-gate extraction | Overlay proven on a real desktop; Twitch + Kick stable for an hour with pong; live settings work; no XSS; announcement path diagnosed |
| **M2 — Beta (weeks 4–8)** | C4/C5, C8, C9, C10, C11; Q18; `IChatSource` contract; sidecar packaging or beta labelling; installer skeleton; upgrade path | Clean VM runs the declared platform set; upgrade from 0.4.1-beta; redemption banners verified live |
| **M3 — RC (week 9)** | Signing, CI, docs rewrite, soak, release notes, link-preview decision; tests green | Full matrix passes; no P0 open; Priority-1 either closed or documented |
| **1.0 (week 10)** | Tag `v1.0.0`, publish signed assets + checksum, verify update from 0.4.1-beta | `v1.0.0` live |

This is the full-scope track: **10 weeks**, or roughly **35–55 developer-days** at S ≈ 1–2 days, M ≈ 3–5, L ≈ 8–10. The overlay and redeems work has already consumed its implementation estimate; the composition-control contingency (~3–5 days) has been spent, not avoided, so the remaining risk is verification rather than rework. The **minimum track** — Twitch + Kick only, YouTube/TikTok labelled beta, no filter/rate-gate extraction — fits in **5–6 weeks**; it still needs C3, C12's minimal `RuntimeSettings`/`UpdateSettings` work, C13's stop fix, and the test project.

## Release checklist

- [x] C1 implemented — *visual confirmation pending*.
- [x] C2 implemented — *live-payload confirmation pending*.
- [x] C14 implemented — *live authorization pending*.
- [ ] C3–C13 closed and verified on the published exe.
- [x] Priority-1 items closed in code (Q2-Q4/Q6-Q11/Q13/Q14/Q16/Q18) — *only Q19 verified live*.
- [x] Updater and settings-migration cases covered by `ChatGate.Tests` (26 passing).
- [x] Installer built: `dist/ChatGate_Setup.exe` (NSIS 3.11, 2026-12-03, 66,279,559 bytes).
- [ ] A tag publishes the installer and its `.sha256` through `.github/workflows/release.yml`, and the app installs that release.
- [ ] Installer installed on a clean VM, and an upgrade from `0.4.1-beta` tried.
- [x] README and CHANGELOG describe the C# app.
- [x] CI workflow written (`.github/workflows/ci.yml`) — its first run is still pending.
- [ ] LICENSE, PRIVACY, SECURITY and NOTICE (the licence itself is still an open decision).
- [ ] Priority-1 items verified, or explicitly accepted in the release notes.
- [ ] `dotnet build` clean; warnings reviewed; package versions pinned.
- [ ] Clean Windows 10/11 VM install without **system** Python or .NET SDK, on Windows 10 2004+.
- [ ] Declared platforms tested alone and together; 10-minute Kick with pong replies; 4-hour soak.
- [x] `/announce` (Q19) arrived on 2026-12-03.
- [ ] Twitch redeems (C14) tested on the authorized broadcaster account; one banner per event; no duplicate after reconnect.
- [ ] Live settings (C12), sidecar disconnect/reconnect (C13), XSS payloads, link-preview SSRF (if enabled), and settings migration tested.
- [ ] Installer versioned and signed if a certificate is available (Decision #4); SHA-256 published; update from `0.4.1-beta` verified; legacy `ChatGate_Setup.exe` asset still resolvable.
- [ ] README, CHANGELOG, LICENSE, PRIVACY, SECURITY, NOTICE accurate and C#-specific.
- [ ] Git tag `v1.0.0`; release assets attached; rollback build kept.
- [ ] CI green; artifact produced by CI, not by hand.

## Decisions needed

1. **YouTube/TikTok route:** YouTube is native in C# as of 2026-12-03 and reads live chat. TikTok is still bundled-sidecar vs beta/disabled vs a later native port. **TikTok open.**
2. **TikTok in 1.0?** If yes, it needs the bundled runtime or a beta label and a live-account test; if no, hide it and move it to 1.1. **Open.**
3. **Minimum OS:** resolved in practice to **Windows 10 2004 (19041)** by the composition control's SDK requirement. Reopen only if someone reworks the overlay to avoid the composition control.
4. **Code-signing certificate:** available for 1.0, or ship with SmartScreen warnings and a published checksum? **Open.**
5. **Licence:** MIT/Apache/proprietary for the C# app; add the matching `LICENSE` and third-party notices. **Open.**
6. **OBS auto-launch:** remove from docs and installer (recommended), or restore the launcher? **Open.**
7. **Legacy Python app:** keep the `0.4.1-beta` tag available and move the code to `legacy/` at 1.0 (recommended); do not tag it 1.0. **Open.**
8. **Structured IPC:** replace the scripts' HTML output with structured events (recommended; fixes XSS at the source, plus TTS and formatting duplication). **Open** — the sanitizer covers 1.0 if this slips.
9. **Twitch access:** resolved for custom and automatic rewards — public client app, Device Code Grant, `channel:read:redemptions`, broadcaster authorization. **Custom Power-ups stay out of 1.0** (they need a second subscription and `bits:read`).

## Appendix A — feature baseline vs `0.4.1-beta`

| Feature | `0.4.1-beta` | C# 1.0 target | Note |
| :--- | :--- | :--- | :--- |
| Twitch chat, roles, events | Yes | **Must** | Port is already strong |
| Twitch emotes (global/channel/BTTV) | Yes | **Must** | Verify channel/BTTV coverage |
| Twitch redeems | Heuristic (broken) | **Must** | EventSub implemented; live test pending (C14) |
| Twitch mod deletion | Broken | **Must fix** | C11 |
| Kick chat | Yes | **Must** | Fix reconnect loop first |
| Kick emotes/roles | Partial | **Should** | Q5 |
| YouTube | Native Python | **Must** | Native C# source (2026-12-03); reads live chat, verifies only by console probe |
| TikTok | Native (dev) | **Beta or Out** | Still the Python sidecar; needs a bundled runtime or a beta label |
| Link previews | Yes (unsafe) | **Out for 1.0** | Remove the dead control |
| TTS + nicknames/blacklist | Yes | **Must** | Fix removal persistence |
| Tray with Quit | Yes | **Must** | C6 |
| Themes | Yes | **Must** | Controller only is fine |
| Badges | Yes | **Must** | C7 |
| Combined MPS | UI-only | **Must fix or rename** | Q4 |
| Overlay transparency | N/A (PyQt) | **Must** | Implemented; verify on a real desktop |
| OBS auto-launch | Removed | **Out** | Remove docs/installer residue |
| Installer | NSIS (Python) | **Must** | C9 |
| Updates | Prerelease-aware | **Must match** | C8 |
| Settings | `snake_case` | **Must migrate** | C10 |
| Hotkey | Yes | **Must** | Add failure feedback |
| Single instance | No | **Should** | Q9 |

## Appendix B — code-location index

*Line numbers are as of commit `6c2ab92`.*

| Area | Location |
| :--- | :--- |
| Overlay surface | `OverlayHost.cs:41` (`WebView2CompositionControl` field), `:62` (creation), `:162` (`MakeWebViewTransparent`) |
| Overlay page CSS | `OverlayHost.cs:266-268` (`--overlay-alpha` on `:root`, `#chat` rgba panel, templated `#messages` font size) |
| Opacity and font updates | `OverlayHost.cs:370-385` (`SetStyle`) |
| Sanitizer | `OverlaySanitizer.cs:52-176` (`Sanitize`), `:9-50` (allowlists and value patterns) |
| HTML injection boundary | `OverlayHost.cs:387` (`AddMessage`), `:399` (`AddRedeem`), `:283-293` (`AppendHtml`, JSON literal) |
| Overlay drag / click-through | `OverlayHost.cs:341-367` |
| Badges | `OverlayHost.cs:180-258` |
| Message removal | `OverlayHost.cs:424` (`RemoveMessageByUser`) |
| Target framework floor | `ChatGate.csproj:6` |
| Redeems UI | `MainWindow.xaml` (`TwitchRedeemsBtn`, `TwitchRedeemsStatusLabel`, `TwitchReauthBtn`); `MainWindow.xaml.cs` `StartRedeemsAsync`, `StopRedeemsAsync`, `AuthorizeRedeemsAsync`, `ValidateRedeemChannel` |
| Redeems services | `TwitchAuthService.cs` (device flow, DPAPI), `TwitchEventSubService.cs` (session, subscriptions), `TwitchConfig.cs` (client ID, scope), `Dpapi.cs`, `TwitchLog.cs` |
| Redeem heuristic suppression | `TwitchService.cs:50, 382, 670` |
| Kick reconnect + heartbeat | `KickService.cs` (`Run`, `ConnectWebSocket`, `ReceiveLoop`, `SendPong`, `HandleMessage`) |
| Live settings | `MainWindow.xaml.cs` (`SaveSettings`, `ApplyLiveSettings`, `BuildTwitchBypass`, `BuildTwitchEvents`, `FlushMpsUi`); `TwitchService.UpdateSettings`; `KickService.UpdateSettings` |
| Sidecar lifecycle | `PythonBridge.cs` (`StartProcess`, `StopProcess`, `Exited`, `Dispose`); `MainWindow.xaml.cs` YouTube/TikTok connect/disconnect handlers |
| WebView init | `OverlayHost.cs:129-171` |
| Twitch transport | `TwitchService.cs:255` |
| Announcements | `TwitchService.cs:630`; diagnostics at `:17` and the CAP/`USERNOTICE` branches |
| Mod deletion | `TwitchService.cs:325, 340` |
| Python bridge | `PythonBridge.cs:46, 184`; `ChatGate.csproj` `..\..\python\*.py` link |
| TikTok routing | `MainWindow.xaml.cs` bridge event wiring near the constructor |
| Tray quit | `TrayIconService.cs` (`RightClicked`); `MainWindow.xaml.cs` (`ShowTrayMenu`, `QuitFromTray`, `OnClosing`) |
| Updater | `UpdateService.cs:11-28, 40, 74` |
| Settings | `SettingsService.cs:10, 60` |
| Installer | `ChatGate.nsi:75, 122-126` |
| Stable colour | `ChatMessage.cs:11`; `TwitchService.cs` per-user colour |
| Error handling | `App.xaml`, `App.xaml.cs` |
| Combined MPS | `MainWindow.xaml.cs:1002` (`FlushMpsUi`) |
| Release state | Git tags/releases |

## Appendix C — legacy Python app

Treat it as legacy; do not ship it as 1.0. Its value is the feature baseline and a reference for behaviour (filter semantics, event formatting, TTS, link previews). It also contains flaws that must not be ported:

- Raw chat HTML is inserted into the overlay (`overlay.py`), and link previews fetch arbitrary chat URLs, which is an SSRF path into localhost/private networks and inserts remote metadata unescaped. If the C# app implements previews, use the link-preview note above.
- `requirements.txt` does not reproduce the working environment: it is missing `pyttsx3`, `pywin32`, `requests`, `TikTokLive`, and `PyInstaller`, and its pins do not match the tested venv. Fresh source installs fail at startup.
- PyQt5 is GPLv3 or a paid commercial licence; the repo has no `LICENSE`. This is why keeping it legacy is the right call.
- Moderator deletion has the same IRC-prefix bug as the C# service.
- Keep the final legacy build/tag (`0.4.1-beta`) available for users who need the old four-platform app, and state in the 1.0 release notes which build replaces it.
