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

## TikTok sidecar runtime

The installer ships a private Python runtime and TikTokLive so TikTok needs no system Python. These components are redistributed inside `Python\`:

| Component | Version | Terms |
| :--- | :--- | :--- |
| Python embeddable runtime | 3.14.3 | Python Software Foundation Licence Agreement Version 2 (PSF-2.0) |
| TikTokLive | 6.6.5 | MIT |
| anyio | 4.13.0 | MIT |
| async-timeout | 5.0.1 | Apache-2.0 |
| betterproto | 2.0.0b7 | MIT |
| certifi | 2026.2.25 | MPL-2.0 |
| ffmpy | 1.0.0 | MIT |
| grpclib | 0.4.9 | BSD-3-Clause |
| h2 | 3.2.0 | MIT |
| h11 | 0.16.0 | MIT |
| hpack | 3.0.0 | MIT |
| httpcore | 1.0.9 | BSD-3-Clause |
| httpx | 0.28.1 | BSD-3-Clause |
| hyperframe | 5.2.0 | MIT |
| idna | 3.19 | BSD-3-Clause |
| mashumaro | 3.20 | Apache-2.0 |
| multidict | 6.7.1 | Apache-2.0 |
| packaging | 26.4 | Apache-2.0 or BSD-2-Clause |
| protobuf | 5.29.6 | BSD-3-Clause |
| protobuf3-to-dict | 0.1.5 | Public domain |
| pyee | 13.0.1 | MIT |
| python-dateutil | 2.9.0.post0 | Apache-2.0 or BSD-3-Clause |
| python-socks | 2.8.1 | Apache-2.0 |
| six | 1.17.0 | MIT |
| typing-extensions | 4.15.0 | PSF-2.0 |
| websockets | 13.1 | BSD-3-Clause |
| websockets-proxy | 0.1.3 | MIT |

Each package keeps its own licence files in its `*.dist-info` folder under `Python\Lib\site-packages`.

## Platform names and images

Twitch, YouTube, Kick and TikTok are trademarks of their owners. ChatGate is not affiliated with them.

Twitch badge and emote images are loaded from Twitch's own CDN at run time and are not redistributed with the app, except the small role badge PNGs in `src/ChatGate/Resources/badges`, which are Twitch badge artwork used to label roles in the overlay.

## Legacy Python app

`main.py`, `twitch.py`, `kick.py`, `youtube.py`, `tiktok.py` and `overlay.py` are the 0.4.1-beta Python app. They use PyQt5, which is GPLv3 or a paid commercial licence. They are not part of the C# 1.0 app and are not covered by its licence.
