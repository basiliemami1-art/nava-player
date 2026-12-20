# Security policy

## Supported versions

Only the [latest release](https://github.com/basiliemami1-art/nava-player/releases/latest) receives security fixes. Nava checks for updates from **Settings → About**, and verifies each installer against the SHA-256 that GitHub publishes before running it.

## Reporting a vulnerability

Please report security problems privately, not in a public issue:

1. Open [Report a vulnerability](https://github.com/basiliemami1-art/nava-player/security/advisories/new) (GitHub private vulnerability reporting).
2. Describe the problem, the affected version and the steps to reproduce it. A proof of concept helps.
3. Leave out API keys, playlist credentials and other private data. Nava's log (`%LOCALAPPDATA%\NavaPlayer\logs\nava.log`) already hides addresses, keys and tokens.

You'll get a reply within 7 days. Once a fix is released, the advisory is published with credit to you, unless you'd rather stay anonymous.

## Scope

In scope: the Nava Player app, its installer and portable build, the in-app updater, the phone remote, and this repository's release workflows.

Out of scope: problems in third-party services Nava can connect to (Google Translate, Gemini, Microsoft speech, subtitle sites, IPTV lists) and in bundled upstream projects (mpv, yt-dlp). Report those upstream; tell us too if Nava should change how it uses them.
