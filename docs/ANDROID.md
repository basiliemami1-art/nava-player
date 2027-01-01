<p align="center"><strong>English</strong> · <a href="ANDROID.fa.md">فارسی</a></p>

![Nava on a phone: the home page, a film with two languages under the picture, and a song](images/android/hero.jpg)

# Nava for Android

Watch any film in your own language, on your phone. Nava translates the subtitles while the film plays, keeps the original line under the translation, and can read it aloud. It finds the films, series and songs on the phone, plays live TV lists, and is free: no ads, no account, no statistics.

**Version <!--android-->1.2.1<!--/-->** · Android 8.0 or newer · [What's new](../CHANGELOG.md) · [Page on the website](https://basiliemami1-art.github.io/nava-player/android/?utm_source=github&utm_medium=readme)

<a href="https://github.com/basiliemami1-art/nava-player/releases/download/android-v1.2.1/Nava-Android-1.2.1-arm64-v8a.apk"><img width="242" src="images/android.svg" alt="Download Nava for Android (.apk)"></a>

## Which file do I need?

| File | For |
| --- | --- |
| [Nava-Android-1.2.1-arm64-v8a.apk](https://github.com/basiliemami1-art/nava-player/releases/download/android-v1.2.1/Nava-Android-1.2.1-arm64-v8a.apk) | **Recommended: ARM64.** Nearly every phone and tablet sold since 2017 |
| [Nava-Android-1.2.1-armeabi-v7a.apk](https://github.com/basiliemami1-art/nava-player/releases/download/android-v1.2.1/Nava-Android-1.2.1-armeabi-v7a.apk) | ARMv7: older 32-bit phones, if the first file says "App not installed" |
| [Nava-Android-1.2.1-x86_64.apk](https://github.com/basiliemami1-art/nava-player/releases/download/android-v1.2.1/Nava-Android-1.2.1-x86_64.apk) | Emulators and some Chromebooks |

## Install

1. Open this page on the phone and download the file.
2. Tap the finished download. Android asks once whether your browser may install apps: open **Settings**, allow it, and go back.
3. Tap **Install**.
4. At the first start choose English or Persian, and decide whether Nava may translate and fetch posters. Both are off until you want them.

### Why Android shows a notice

Android shows a notice for every app that comes from outside Google Play. Nava isn't on Google Play yet, so its signature can't make that notice disappear. Depending on the phone you may see one of these:

- **"Your phone isn't allowed to install unknown apps from this source."** That is step 2 above.
- **Google Play Protect says it doesn't know the app**, or offers to scan it. Let it scan. If you trust the file, continue under **More details**.
- **In some countries** Android has begun to ask for developers registered with Google. Nava's isn't registered yet, so more steps may be needed there.

Don't install a copy of Nava from another website. Take it from this page and, if you like, [check it](#check-your-download) first.

### Updating

Download the newer file and open it: your history, settings and lists stay. Every version carries the same signature, so Android accepts an update only if it really comes from here.

## What it does

![A night city fills the phone; the Spanish translation stands over the English line](images/android/wide.jpg)

### Subtitles in your language

- **Live translation** into 20 languages, line by line and ahead of the picture. Google needs no key; Gemini reads more naturally with your own free key: Helium first, and Gemini 3.8 Flash when its free allowance is used up.
- **Two languages at once**, with the original under the translation. Tap a word to see its meaning.
- **The whole script** below the picture. Tap a line to jump there, search it, or share both languages as a file.
- **Voice-over**: the translation is read aloud while the film's own sound steps back. Which voice you hear [depends on the phone](#good-to-know).
- Subtitles inside the file, beside it, or found on OpenSubtitles. Size, colour, backing, position and timing are yours to set.

### The picture and the sound

- Plays what [mpv](https://mpv.io) plays: MKV, MP4, HEVC, AV1 and nearly everything else, with the phone's hardware decoder.
- **[Picture enhancement](#clearer-picture)** for old films, soft copies, live TV and anime. Hold a button to compare with the original.
- **Clear dialogue, even loudness and night mode**, an equalizer, and sound that can be moved against the picture.
- Swipe for brightness, volume and position, double-tap to skip, hold to speed up. Screen lock, floating window, sound in the background, sleep timer, loop a part, snapshots.

### Library, music and live TV

![Four pages of Nava: the library, a film, live TV and picture enhancement](images/android/pages.jpg)

- Films, series and songs sort themselves by file name. Nava resumes where you stopped and shows which episodes are missing.
- Scenes you haven't reached yet stay covered, so nothing is given away.
- Songs by album and artist, with a sound wave to move through.
- [Live TV](#live-tv) from open channel lists or your own M3U list, with a programme guide, favourites and the quality you choose.

### Live TV

Nava sells no channels and includes no subscription. Use lists you may watch.

1. Open **Live TV**. Nava offers lists of channels that their broadcasters made freely available.
2. For a list of your own tap **⋯**, then **Add my own list**. Paste its M3U or M3U8 address, or choose a file. The address stays on the phone.
3. **Programme guide**: many lists name their own. If yours doesn't, give an XMLTV address, plain or compressed (gz). Nava then shows what is on now and what comes next, and searches programmes too.
4. **Quality** in the player: *Highest*, *Auto* or one resolution, for this channel or for all of them. Nava remembers it. On most channels the new quality joins at the edge of a segment, so the picture doesn't stop for it.

If the connection drops, Nava comes back by itself. **Go to live** jumps to the newest moment. A channel that doesn't open may not be on air all day, or may play only in some countries. If every channel of a list fails, its address may have changed.

### Clearer picture

**Picture** in the player, then **Enhance**:

| Choice | What it does |
| --- | --- |
| Auto | Follows the film's quality, the phone's power, its heat and its battery |
| Natural, Cinematic, More detail | Clean and sharpen in different strengths; skin keeps its colour |
| Live TV (IPTV), Old film | Take away the blocks, noise and grain of broadcasts and worn copies |
| Anime, Clean lines, Maximum quality | Run small neural networks, Anime4K and ArtCNN, when the film is small enough for the phone |

All of it runs on the phone's own graphics chip, without the internet, and nothing is uploaded. Nava leaves steps out before a film stutters. If yours does, choose *Auto* or *Off*. [Before and after, on the website](https://basiliemami1-art.github.io/nava-player/android/#picture)

### The look

The film lights the page. Its colours fall through a lattice of stars and crosses, like daylight through the coloured panes of an *orosi* window, and the buttons take the same colour. There are ten skins, light and dark, and one that follows your phone's colours. Persian is a full right-to-left interface.

## What leaves your phone

Nava has no server and collects nothing ([privacy policy](https://basiliemami1-art.github.io/nava-player/privacy/)). These things are sent only if you turn them on or ask for them:

| When you use | What is sent, and to whom |
| --- | --- |
| Translation | Subtitle text, to Google Translate or Gemini |
| Voice-over | The translated line, to Microsoft's voice service |
| Posters and ratings | The title, to TVmaze, IMDb or TMDB |
| Subtitle search | The film's name and a fingerprint of the file, to OpenSubtitles |
| Word meanings | The word you tapped, to Google |
| Live TV and links | A request to the list, channel or site you open |

**Permissions.** Nava asks for your videos and songs, to build the library, and for notifications, to show the controls while playing. "All files access" is optional: Android shows subtitle files lying beside films only with it.

## Good to know

- Nava was tested on Android's emulator, as a phone, a foldable and a tablet, but **not yet on real phones**. If something is wrong on yours, please [tell us](https://github.com/basiliemami1-art/nava-player/issues/new?template=bug.yml) the model and the Android version, and leave out private addresses of TV lists.
- **Voice-over** asks Microsoft's online voices first. In December 2026 they refused our test requests. Nava then reads with the phone's own voice, so the phone needs a text-to-speech voice for your language. We couldn't try that part on the emulator.
- YouTube, subtitles made from speech, the AI assistant and the phone remote are in the [Windows app](../README.md) only.
- HDR films are shown in the phone's normal range.
- How heavy a picture filter may be depends on the phone. If a filter can't run, Nava switches it off by itself.

## Check your download

The SHA-256 of every file is in [SHA256SUMS.txt](https://github.com/basiliemami1-art/nava-player/releases/download/android-v1.2.1/SHA256SUMS.txt) and beside each file on the [release page](https://github.com/basiliemami1-art/nava-player/releases/tag/android-v1.2.1). In PowerShell:

```powershell
Get-FileHash .\Nava-Android-1.2.1-arm64-v8a.apk -Algorithm SHA256
```

All versions are signed with one certificate, `CN=Nava Player, O=Nava Player`. Its SHA-256 fingerprint is:

```
AF:F6:DB:5D:DB:31:BF:02:E4:92:6A:48:FC:02:30:66
D3:6D:F8:67:51:2F:D0:74:D2:64:BE:FF:19:67:4C:08
```

With the Android SDK, `apksigner verify --print-certs` shows it. The files are built and signed on the owner's computer from the [source in this repository](../android).

## Source and licence

Nava for Android is written in Kotlin with Jetpack Compose and uses libmpv for playback. [Build it yourself](../android/README.md) · [Parts by others](../android/THIRD-PARTY-NOTICES.md) · [GNU GPL v3](../LICENSE)
