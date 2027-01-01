# ChatGate privacy

ChatGate runs on your PC. It has no account, no telemetry, no analytics and no crash upload. Nothing is sent to the ChatGate author.

## What stays on your PC

Everything the app saves is in `%APPDATA%\ChatGate`:

| File | What it holds |
| :--- | :--- |
| `chatgate.json` | Your settings: channel names, filters, bypass rules, appearance, TTS lists |
| `twitch-token.bin` | The Twitch refresh token, encrypted with Windows DPAPI. Created only when you link Twitch for redeems or badges |
| `twitch-badges.json` | Badge image addresses from Twitch (no chat) |
| `twitch_emotes\` | Cached Twitch emote images |
| `debug.log` | A diagnostic log, rotated at 5 MB. Chat messages are not written to it |

To delete all of it, close the app and delete the `%APPDATA%\ChatGate` folder. The installer leaves this folder alone on purpose, so a reinstall keeps your settings.

## What leaves your PC

The app connects only to the services you use:

- **Twitch:** `irc.chat.twitch.tv` on port 6697 for chat, `api.twitch.tv` and `id.twitch.tv` for redeems and badge addresses, `eventsub.wss.twitch.tv` for redeems, and `static-cdn.jtvnw.net` for emotes and badges.
- **YouTube:** YouTube pages and its live-chat endpoint for the channel you enter.
- **Kick:** `kick.com` and its websocket hosts, for the channel you enter.
- **TikTok:** TikTok live-chat endpoints, used by the bundled sidecar for the handle you enter.
- **GitHub:** `api.github.com` to check for updates, and the release download when you accept an update.

The Twitch token is sent only to Twitch, in the `Authorization` header. It is never logged and never sent anywhere else.

## Speech and images

Text-to-speech uses the Windows `System.Speech` engine on your PC. The overlay page has no internet access beyond the emote and badge images listed above.

## Legacy Python app

The 0.4.1-beta Python app is separate. It keeps its own `settings.json` and has its own network use. It is not part of the C# app.
