# Changelog

## Unreleased

- **Report a problem** (Settings → About) opens a GitHub bug form with your Nava version, build type and Windows version filled in, and copies the last lines of the log for you to check before pasting.
- Logged instead of silently ignored: unreadable metadata cache, MKV subtitle blocks that can't be decompressed, folders that can't be listed for the playlist.
- **Builds.**
  - Unit tests (subtitle parsing, file-name recognition, log privacy, the problem report) run in CI; a new compiler warning now fails the build.
  - CodeQL scans C# and the website's JavaScript every week and on every push; Dependabot keeps actions and NuGet packages current.
  - Security policy, code of conduct, issue and pull request templates.
- **Website.** Language alternates for search engines, a FAQ that search results can show, and the video poster loads only when you scroll to it.

## 2.2.0

- **Changes are always kept.** If saved data can't be read (a key from another PC, a damaged file, a file held by another program), Nava keeps the old file as a backup and tells you once. Saving then continues as usual; before, it stopped without notice.
- **In-app updates.** *Install update* downloads the new installer, checks it against GitHub's published SHA-256 (and its signature once releases are signed), and updates and reopens Nava. Portable copies get the verified ZIP.
- **Welcome screen** on a new installation: interface language, opt-in online features (each says what it sends), optional Gemini key.
- **Library.** Overlapping folder scans no longer leave the library empty until the next scan.
- **Screen readers.** Every button, icon-only ones included, has an accessible name.
- **Builds.**
  - GitHub Actions runs the automated checks in English and Persian.
  - Releases are built from source with pinned, SHA-256-verified dependencies and build provenance.
  - winget manifests are generated; optional SignPath code signing is ready ([docs/RELEASING.md](docs/RELEASING.md)).

## 2.1.x

- Security and privacy hardening.
  - Saved state is encrypted for your Windows account.
  - The phone remote uses a stronger key.
  - YouTube sign-in cookies are kept per job.
  - Logs mask private links.
- Opt-in online features.
- Help texts throughout Settings, and update checks in Settings → About.

## 2.0.0 — first public release

- **English interface.** Nava now speaks English and Persian; switch the interface language in Settings (Nava reopens to apply it). The public build starts in English.
- **Translate into your language.** Smart subtitles, the AI voice-over and the online subtitle search work in any of 20 target languages, not only Persian. Right-to-left languages (Persian, Arabic, Urdu) are laid out correctly.
- **Voices for every language.** The AI voice-over offers a female and a male neural voice for each target language.
- **Open source.** Released under the GNU GPL v3.0, with build instructions, automated checks and a script that creates the test clips.
- Clipboard reading is switched off in test mode, so automated captures never show what you copied.
