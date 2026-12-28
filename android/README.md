# Nava for Android

The Android edition of [Nava Player](../README.md): the look and the ideas of the Windows app, written natively for the phone. Download and features:
[Nava for Android](../docs/ANDROID.md).

- Kotlin, Jetpack Compose, Material 3 Expressive, Navigation 3, Media3 session
- Playback: libmpv (`dev.jdtech.mpv:libmpv`), hardware decoding through MediaCodec
- Android 8.0 (API 26) and newer; arm64, armv7 and x86_64

## Build

JDK 21 or newer and an Android SDK with platform 37 are needed.

```
./gradlew :app:assembleDebug            # app/build/outputs/apk/debug
./gradlew :app:assembleRelease          # shrunk by R8
./gradlew :app:testDebugUnitTest
./gradlew :app:lintDebug
python3 tools/check_texts.py            # every text in English and Persian
python3 tools/ui_test.py <apk>          # walks through the app on an emulator; erases the app's data there
./gradlew -Pnava.abi=x86_64 :app:assembleRelease   # one processor only: quicker for an emulator
```

`app/src/main/baselineProfiles` holds two profiles recorded from the running app. They tell the phone what to compile ahead, so the
first start and the first scroll are smooth. Record them again after large changes to the start or the main pages: R8 takes exact
names only, no wildcards.

Where Google's Maven repository cannot be reached, put a mirror into `~/.gradle/gradle.properties`:
`nava.googleMirror=https://…`

A release you build yourself is signed with your test key, so it can be installed, but not over the published app: phones accept an
update only when it carries the key of the version already there. The published files carry Nava's permanent key, which is kept
outside this source. Its owner names it once in `~/.gradle/gradle.properties`: `nava.signing=/path/to/signing.properties`
(`storeFile`, `storePassword`, `keyAlias`, `keyPassword`).

## How it looks

A film's own colours light the page, falling through a lattice of stars and crosses as through the coloured panes of an *orosi* window
(`ui/theme/LightField.kt`). Pictures end in panes of the same glass (`ui/components/Glass.kt`; Android 13 and newer, a plain fade
before that). On the page of a film or a record the buttons take its colour; everywhere else the chosen skin decides. Saffron is kept
for ratings.

Rules that keep it quick: animate in the layout or drawing phase, not by composing again; keep brushes and shaders in a cache; load
nothing that is not on the screen during the first moments of a start.

## Where things are

| Folder | What it holds |
| --- | --- |
| `core` | language, Persian numbers and dates, settings, network |
| `media` | the library, file name parser, posters and ratings, scenes from files |
| `playback` | the mpv engine, the queue, sound tools, picture enhancement, the media notification |
| `subs` | subtitle parsers, Matroska reader, translation, online search |
| `voice` | voice-over: the online voices, then the phone's own |
| `tv` | M3U lists and channels |
| `ui` | skins, the light behind the pages, the pages, the player |

## What leaves the phone

Nothing, until you switch it on or ask for it: translation sends subtitle text to Google (or Gemini), posters send the film's name to
TVmaze, IMDb or TMDB, a search for online subtitles sends the film's name and the file's fingerprint to OpenSubtitles, and voice-over sends the translated
line to Microsoft. Live TV loads the chosen channel list.

## Licence

GNU GPL v3, like the Windows app. Parts by others are named in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
