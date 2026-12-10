# Security policy

## Supported versions

| Version | Supported |
| :--- | :--- |
| 1.0.x (C# app) | Yes |
| 0.4.1-beta and older (Python app) | No |

## Reporting a vulnerability

Please do not open a public issue for a security problem. Use the repository's **Security** tab and choose **Report a vulnerability** (GitHub private advisory). Include the version, what you did, and what happened.

## What the app does to protect you

- **Overlay markup:** every chat line passes an allowlist sanitizer before it reaches the overlay page. Scripts, event handlers, frames and other hosts' images are removed. Badge and emote images are limited to Twitch's own CDN.
- **Token storage:** the Twitch refresh token is encrypted with Windows DPAPI for your Windows account. It is not written to logs.
- **Updates:** the app downloads the installer only from a GitHub release, and runs it only when its published SHA-256 matches.
- **WebView2:** devtools, context menus, host objects, web messages, dialogs, navigation and new windows are disabled or cancelled in the overlay.
- **No secrets in the client:** the Twitch client ID is a public identifier. No client secret, API key or password is stored in the source.

## Known limits

- The Twitch, YouTube and Kick integrations are unofficial. They read public data through interfaces those services can change.
- The installer is not code-signed at this time. Windows SmartScreen may warn on first run. Compare the published SHA-256 of `ChatGate_Setup.exe` with the release page.
