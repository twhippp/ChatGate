# Third-party notices

ChatGate 1.0 is the C#/WPF app in `src/ChatGate`.

## Components used at build or run time

| Component | Use | Terms |
| :--- | :--- | :--- |
| Microsoft .NET 10 and WPF | Runtime and UI | MIT (Microsoft) |
| Microsoft Edge WebView2 SDK and Runtime | Overlay page | Microsoft terms for the SDK and the Evergreen Runtime |
| `System.Speech` | Text-to-speech | MIT (Microsoft) |
| NSIS 3 | Installer build | zlib/libpng licence |
| xUnit | Tests only, not shipped | Apache License 2.0 |

## Platform names and images

Twitch, YouTube, Kick and TikTok are trademarks of their owners. ChatGate is not affiliated with them.

Twitch badge and emote images are loaded from Twitch's own CDN at run time and are not redistributed with the app, except the small role badge PNGs in `src/ChatGate/Resources/badges`, which are Twitch badge artwork used to label roles in the overlay.

## Legacy Python app

`main.py`, `twitch.py`, `kick.py`, `youtube.py`, `tiktok.py` and `overlay.py` are the 0.4.1-beta Python app. They use PyQt5, which is GPLv3 or a paid commercial licence. They are not part of the C# 1.0 app and are not covered by its licence.
