<p align="center">
  <img src="src/NavaPlayer/Assets/logo-256.png" width="112" alt="Nava Player logo">
</p>

<h1 align="center">Nava Player</h1>

<p align="center">
  <b>Everything you watch — in your language.</b><br>
  A media player for Windows with smart translated subtitles, an AI voice-over, real-time picture enhancement,<br>
  YouTube, online links, live TV and a library for your movies, series and music.
</p>

<p align="center">
  <a href="../../releases/latest"><b>Download for Windows</b></a> ·
  <a href="#features">Features</a> ·
  <a href="#build-from-source">Build from source</a> ·
  <a href="#privacy">Privacy</a>
</p>

<p align="center">
  <a href="../../releases/latest/download/nava-player-intro.mp4">
    <img src="docs/images/video-poster.jpg" width="860" alt="Watch the two-minute introduction video">
  </a><br>
  <sub>▶ Two-minute introduction (the film playing inside the player is generated, not real footage)</sub>
</p>

---

## Features

![Smart subtitles: Spanish translated live into English](docs/images/smart-subtitles.jpg)

### Smart subtitles, in your language
- Any subtitle — a file next to the video, an embedded track, an online link or YouTube — is **translated live while you watch**.
- Choose from **20 languages** (English, Persian, Arabic, Spanish, French, German, Italian, Portuguese, Russian, Ukrainian, Polish, Dutch, Turkish, Hindi, Urdu, Indonesian, Vietnamese, Chinese, Japanese, Korean).
- Three engines: **Instant** (Google first, then Gemini replaces each line with a more fluent version), **Gemini** (context-aware, with an automatic glossary for every video) and **Google Translate** (free, no key).
- **Bilingual mode** shows the original above the translation; a **language-learning mode** explains any word you click.
- **No subtitles at all?** Gemini can write them from the video’s speech.

### AI voice-over
Translated lines are read aloud in a natural voice (Microsoft’s neural voices — female and male for every language) while the film’s own sound steps back. You can also **sync a dub from another copy** of the same film — a file or a link — and Nava lines it up with the picture, even when that copy is censored or runs at another speed.

### Picture that adapts to your GPU
![Before and after on the same frame](docs/images/before-after.jpg)

- **AI upscaling** with NVIDIA RTX Video and Intel VSR, and film upscaling on any graphics card (FSRCNNX, RAVU, KrigBilateral).
- **Anime and cartoon** upscaling with Anime4K and ArtCNN.
- **Restore old films**: deblocking, noise reduction, faded-colour restoration, removal of black bars and VHS noise strips, automatic interlace and telecine detection.
- **Compare before/after** on the very same frame, and choose a restore setting per film or series.
- A frame-time budget eases filters off step by step instead of letting playback stutter. HDR, smooth motion and hardware decoding (HEVC, AV1, 4K/8K) are built in.

### Library, music and queue
![Movie and series library](docs/images/library.jpg)

Movies and series with seasons and **missing episodes**, watch state that follows **moved or renamed files**, posters and synopses (optional TMDB key), a music view by artist and album (ID3, FLAC and M4A tags), M3U queues and “continue watching”.

### YouTube, links and live TV
- **YouTube** with your own account, translated subtitles and downloads.
- **Any link** from more than a thousand video sites (via [yt-dlp](https://github.com/yt-dlp/yt-dlp)), HLS and live streams.
- **Live TV** from M3U and Xtream playlists, with a program guide (EPG), reminders and stream health.

### Subtitle toolkit
![Subtitle tools in the player drawer](docs/images/subtitle-tools.jpg)

Search subtitles online (OpenSubtitles, SubDL, SubSource), **sync to the audio automatically**, edit text and timing with two-point sync, check and fix quality, remove hearing-impaired notes, export bilingual subtitles or burn them into a video.

### And more
- **Smart assistant** (Gemini): a spoiler-free recap up to this moment, “look at this scene”, characters, words and phrases.
- **Quick search** for every command, file, setting and channel.
- **Phone remote**: scan a QR code and control playback from your phone on the same network.
- **Ten skins**, Windows 11 Mica, media keys, jump lists, sleep timer, screenshots.
- **English or Persian (فارسی)** interface — switch in Settings.

| Home | Quick search | Skins and language |
|---|---|---|
| ![Home](docs/images/home.jpg) | ![Quick search](docs/images/quick-search.jpg) | ![Skins and language](docs/images/skins-and-language.jpg) |

## Install

Download the latest release from the [Releases page](../../releases/latest):

- **`NavaPlayer-Setup-<version>.exe`** — installer (per-user, no admin rights needed; you may choose “all users”).
- **`NavaPlayer-Portable-<version>.zip`** — extract the whole folder and run `NavaPlayer.exe`.

Requirements: Windows 10 (1809) or Windows 11, 64-bit. The .NET runtime is included. The YouTube page uses Microsoft Edge WebView2, which is part of current Windows.

Optional free keys (Settings): a **Gemini API key** for the best translations and the assistant, and a **TMDB key** for posters and synopses. Without keys, Nava translates with Google Translate.

## Privacy

- No account and no sign-up. Settings, history and the library stay on your PC.
- API keys are stored only on your PC, encrypted with Windows DPAPI.
- Online features talk to their own services: translation sends subtitle text to the engine you choose (Google or Gemini), the voice-over sends the translated lines to Microsoft’s online speech service, and movie recognition, subtitle search, live-TV lists and yt-dlp updates contact their providers (TVmaze, TMDB with your key, OpenSubtitles, iptv-org, GitHub). SponsorBlock is off by default.
- The phone remote is off by default, works only on your local network and only for devices that scanned its QR code.

## Build from source

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download) on Windows (x64).

1. **Native files** — not kept in git; put them in `native\`:
   - `libmpv-2.dll` from an mpv development build, e.g. [shinchiro/mpv-winbuild-cmake](https://github.com/shinchiro/mpv-winbuild-cmake/releases) (`mpv-dev-x86_64-*.7z`).
   - `d3dcompiler_47.dll` — copy it from `C:\Windows\System32`.
2. **Tools** (optional, bundled with releases) — put them in `tools\`:
   - `yt-dlp.exe` from [yt-dlp releases](https://github.com/yt-dlp/yt-dlp/releases); Nava keeps it updated by itself.
   - `qjs.exe` from [QuickJS-NG releases](https://github.com/quickjs-ng/quickjs/releases) (JavaScript runtime that yt-dlp uses for YouTube).
3. Build and run:

```powershell
dotnet build src/NavaPlayer/NavaPlayer.csproj -c Release
```

```powershell
.\src\NavaPlayer\bin\Release\net10.0-windows10.0.19041.0\win-x64\NavaPlayer.exe
```

### Automated checks

The checks open the real app with separate test data (nothing touches your own settings), so they need the native files above and ffmpeg on `PATH` for the sample clips:

```powershell
powershell -ExecutionPolicy Bypass -File tests\make-test-media.ps1
```

```powershell
dotnet run --project tests/NavaPlayer.Checks/NavaPlayer.Checks.csproj -c Release
```

Set `NAVA_LANG=fa` to run them with the Persian interface.

### Release build

```powershell
dotnet publish src/NavaPlayer/NavaPlayer.csproj -c Release -r win-x64 --self-contained true -p:PublishReadyToRun=true -o dist/app-2.0.0
```

Then build the installer with [Inno Setup 6](https://jrsoftware.org/isinfo.php): `ISCC.exe installer\NavaPlayer.iss`.

### Translations of the interface

Every interface string is written in both languages next to each other — `L.T("فارسی", "English")` in C# and `{l:T 'فارسی', 'English'}` in XAML. `tools/i18n/leftover.py` lists strings that still have only one language.

## License

Nava Player is free software under the **GNU General Public License v3.0** — see [LICENSE](LICENSE). It uses [mpv](https://mpv.io) (libmpv, GPL), [FFmpeg](https://ffmpeg.org), [yt-dlp](https://github.com/yt-dlp/yt-dlp), QuickJS-NG, Anime4K, ArtCNN, FSRCNNX, RAVU, KrigBilateral and the Vazirmatn font; their licenses are listed in [installer/THIRD-PARTY-NOTICES.txt](installer/THIRD-PARTY-NOTICES.txt).

YouTube, Gemini and Google Translate are services of Google LLC; NVIDIA RTX Video, Intel VSR and Microsoft neural voices belong to their owners. Nava Player is an independent project and is not affiliated with any of them.
