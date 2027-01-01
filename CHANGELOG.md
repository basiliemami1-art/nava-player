# Changelog

## 2.6.0

- **Gemini Helium translates your subtitles.** With your own free Gemini key, Google's newest free model now writes every line. When its daily allowance is used up, or it is busy, Gemini 3.8 Flash goes on with the next lines, and Helium returns when the allowance is renewed. The YouTube page does the same. In *Settings → Smart subtitles* it can also help only with difficult lines, or stay off. If you had switched the earlier model off, it stays off.
- **Subtitles from the sound** for films, clips and live channels that have none: press `Shift+C`. Nava listens on your PC, writes down what is said and translates it into your language. A language pack (about 36 MB) is downloaded once. The sound stays on your PC. Only if you have entered a Groq or Gemini key can the sound of films go to that service; *This computer* in the settings keeps it here too. Live channels are always heard on your PC.
- **Small window**, **bookmarks**, **saving a part of a film** and **lyrics** that follow the song. Lyrics are looked up online only after you allow it.
- **Your own media server**: films from WebDAV and Jellyfin.
- **Recording of live TV** goes on after a lost connection and warns you before the disk is full.
- **Translation goes on by itself** after the internet was gone; lines that were missed are translated first.
- **Nava opens at once** also when a network drive of your library is switched off, and says what to do when its playback engine is missing.
- In Persian, long Latin names in the song table and file names in messages are no longer cut or shown out of order.
- **Privacy policy.** What stays on your device, what each feature sends and to whom: [one page](https://basiliemami1-art.github.io/nava-player/privacy/) for Windows, Android and the website.
- **Builds.** WebView2 1.0.4443.33.

## Android 1.2.1

- **Gemini Helium translates your subtitles** when you use your own free Gemini key. When its daily allowance is used up, or it is busy, Gemini 3.8 Flash goes on with the next lines.
- A key that Google refuses is reported at once, without trying the second model.
- Kotlin serialization 1.13.0.
- Installs over 1.2.0 and 1.1.0; history, settings and lists stay.

## 2.5.2

- **Films start without gaps in the sound.** While a film opened, the sound could run dry several times in its first seconds. Nava now keeps a full second ready, and goes back to a fifth of a second while you move an equalizer or sound setting, so you hear the change at once.
- **The first film opens steadily.** All picture settings reach the engine in one step. Before, it could build its picture filters two or three times in a row, up to a second each.
- **When a disk is full, Nava says so** once, and keeps the settings and history it saved before.
- On battery, the file that speeds up old-film restore is prepared later, when the PC is plugged in.
- **Updates.** Releases of Nava for Android are never offered to the Windows app, whatever GitHub calls the latest release.

## Android 1.2.0

- **Live TV at the quality you choose.** Pick the highest, automatic or one resolution, for one channel or for all; Nava remembers it. On most channels the new quality joins at the edge of a segment, without a pause. Lost connections come back by themselves, and *Go to live* is closer to the broadcast.
- **Programme guide** for your own lists (XMLTV, plain or gz): what is on now, what comes next, and search in it.
- **A new picture enhancement** in steps from Natural to Maximum quality, plus one for live TV and your own settings. Hold a button to compare with the original. It follows the phone's heat, battery and lost frames, and leaves work out before a film stutters.
- **No more grid pattern.** On graphics chips without floating-point textures the old enhancement covered the picture with a fine grid. The new one is made for them.
- **English and Persian everywhere.** Timeline, buttons, gestures, notifications and messages follow the language of the app at once, whatever language the phone uses.
- **Upright films use about half the processor time** of 1.1.0 (measured on Android's emulator).
- The keyboard no longer covers the field you type in. Every button is large enough to hit and has a name for screen readers.
- Fixed: a shifted picture after turning the phone while paused, and a cut title in Live TV on foldables.
- Installs over 1.1.0; history, settings and lists stay.

## Android 1.1.0

The first public version of [Nava for Android](docs/ANDROID.md), written natively for the phone.

- Subtitles translated into 20 languages while the film plays, with the original under them, word meanings, the whole script and voice-over.
- Library for films, series and songs, live TV lists, floating window, sound in the background, gestures and a sleep timer.
- Picture enhancement for old films and anime, clear dialogue, night mode and an equalizer.
- Pages that take their light and colour from the film, in ten skins or your phone's own colours, in English and Persian.
- Android 8 or newer. Tested on Android's emulator, not yet on real phones.

## 2.5.1

- **Smoother start.** On graphics built into the processor, an ordinary 720p or 1080p film in a large window lost dozens of frames in its first seconds while Nava tried picture filters that could not fit. It now works that out from the time the light scaler takes and leaves them off. 4K at 50 frames and up, and HDR, start at the lightest level there. A few frames can still drop in the first moment of 4K60 and HDR.
- **No pause two seconds in.** On fast graphics cards (RTX, Radeon RX, Arc) the first film of each kind gets its final picture before the first frame. That film opens up to a second later; before, it froze for 0.6 to 1 second shortly after the start.
- What a video size needs on your graphics card is remembered, and a step already measured as too heavy is not tried again every few seconds.
- **Live TV.** Changing quality no longer stalls when a channel numbers the segments of its qualities differently. The new quality is lined up by its time stamps while the old one keeps playing.
- **Home.** In small windows *Open file* and the other actions come before the *What's new* card, so they are visible without scrolling.
- **Setup.** An update removes up to 15 files (about 33 MB) that earlier versions of Nava had left in the program folder. Your own files there are not touched.
- New tests for live quality changes and for the first seconds of a film.

## 2.5.0

- **A new look.** The new *Nava* skin in turquoise and lapis; Home opens with the film you watched last, and its picture lights the window. Glass panes, one clear main button per page, calmer player bar. All the other skins are still there.
- **A new icon.** *Echo*: the play mark sending out rings of light, drawn separately for small sizes so it stays clear on the taskbar. Setup makes Windows drop the old icon it had remembered. The phone remote wears the same mark and colours.
- **Library.** Opens with posters: one per series, with rating, progress and watch state. Details appear when you choose something. An empty library says what to do.
- **Settings.** The side index follows the page as you scroll, *Picture quality* has its Auto, Light and High buttons, skins can be chosen from the keyboard.
- **Live TV.** Channel tools appear once there is a channel.
- **Easier to read.** Text has a contrast of at least 4.5:1 in every skin, and Windows high contrast themes are followed. A selected row in a list is no longer black on dark.
- **Persian interface.** `4K/8K`, `SHA-256`, `Ctrl+0` and file paths keep their order inside Persian sentences.
- After Stop, the player page stays clear of the control bar and the main button offers *Play* again.
- Films watched to the end say so in the history instead of asking you to continue.
- After Stop, the clock no longer keeps the time of the film that was closed.
- **English interface.** The TV guide runs from left to right with its arrows and the *now* line in the right place; film details, YouTube arrows and titles on the phone remote sit on the correct side.
- Automated checks for contrast, mixed text, the settings index, skins, empty pages and the direction of the TV guide.
- **Website.** Rebuilt around the new mark in 3D, with every picture and the film made from this version. No libraries, no trackers; visitors who prefer less motion get a plain page with the same content.

## 2.4.1

- Press **Q → Highest quality** to keep the top available resolution across channels and restarts. Select Auto to adapt to bandwidth again. A fixed resolution applies to the current channel.
- On compatible live HLS playlists, change at aligned MPEG-TS segment boundaries while the previously buffered frames finish playing. Other formats continue through native playback.
- Online films on sites that cap each connection: when the buffer runs low because one connection is slower than playback, Nava continues over three connections at once (fewer if the site refuses). Links that keep up, playlists and live channels are unchanged.
- Online links and channels continue after a connection that stays open but goes silent; before, the buffer ran out and playback stood still with no message.
- A channel with several feeds reconnects after a network outage that made all of them unreachable; before, automatic backup used up every feed and stopped.
- Persian picture monitor and quality menu: the arrow between resolutions points the way the text is read, and the picture profile no longer shares its name with the picture mode.
- Added checks for reconnecting after an outage, timeline continuity, timestamp wraparound and pinned quality under congestion, plus a bilingual website guide.

## 2.4.0

- **Live TV quality and buffering.** Switch between automatic rate control and a locked resolution on multi-quality HLS and DASH channels. Press **Q** (or open *Quality*) for *Low latency* (3 s), *Balanced* (8 s) or *Stable* (20 s) buffering, picture profiles and automatic backup feeds for the same station.
- **Live TV layout and guide.** Wider desktop preview column, collapsible channel groups with quick filters, still-frame hold while tuning, option to hide duplicate stream addresses, quality menu in compact windows, and 1–6 hour guide zoom with *Yesterday*, *Today* and *Tomorrow*.
- **Picture profiles and GPU monitoring.** *Automatic*, *Natural*, *Cinema*, *Sports* and *Maximum detail* profiles (with channel genre detection for sports, news, cinema and animation), live scene/GPU/P99 frame-time readout, remembered eco hints per device and frame rate, and experimental 5-frame temporal denoise for local SDR files on AC power.
- **Website and builds.** Interactive 480p upscaling comparison and Live TV / Guide preview on the site; deterministic POSIX entry paths in the portable ZIP across Windows PowerShell 5.1 and PowerShell 7.

## 2.3.1

- **Faster opening.** The chosen file plays first; the rest of its folder (up to 1,000 neighbouring files) joins the queue in the background.
- **Film, dub and subtitles together.** Sound files opened with a video become its dubs; subtitles stay attached to their video in the queue, and Nava asks when the match is unclear.
- **Errors.** With autoplay off, a failed file no longer skips ahead; the message offers *Try again* and *Next*. Events from a previous file can't affect a newly picked one.
- **Controls.** Focus mode, simple controls, mirrored order, size and opacity (*⋯* on the player bar); a second row in small windows; **F6** focuses the timeline, which screen readers read as a slider.
- **Library and music.** List, grid or poster view; choosing an album filters its tracks; paste a link from Home.
- **Picture and sound.** Simple, Advanced and Expert picture levels with per-filter render time; equalizer presets for headphones, TV and speakers; a newly prepared picture model is switched in at a pause or the next file.
- **TV.** The group picker sits next to search in narrow windows.
- **Home.** Quick-access tiles with the icon beside the title and a one-line description, two rows of two in narrow windows; a progress bar on the continue-watching card.
- **Persian interface.** Status lines use the Persian comma; the middle dot read as the digit zero (۰) next to Persian numbers.
- **Builds.** WebView2 1.0.4402.50, Vortice.DXGI 3.9.0, upload-pages-artifact 5.0.1 and the SignPath action 3.3 (the open Dependabot updates).

## 2.3.0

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
