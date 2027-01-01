<p align="center"><strong>English</strong> · <a href="docs/lang/fa.md">فارسی</a> · <a href="docs/lang/ar.md">العربية</a> · <a href="docs/lang/es.md">Español</a> · <a href="docs/lang/fr.md">Français</a> · <a href="docs/lang/de.md">Deutsch</a> · <a href="docs/lang/zh.md">简体中文</a> · <a href="docs/lang/ja.md">日本語</a></p>

<p align="center">
<picture>
  <source media="(prefers-reduced-motion: reduce)" srcset="docs/images/aurora.jpg">
  <source type="image/avif" srcset="docs/images/header.avif">
  <img src="docs/images/aurora.jpg" alt="Watch any film in your language: Nava's mark sends rings of light, with a subtitle that changes language" width="100%">
</picture>
</p>

<h1 align="center">Nava Player | Free media player for Windows and Android with live subtitle translation</h1>

<p align="center"><strong>A free, open-source media player that translates subtitles while you watch and keeps the original line beside the translation. It also cleans up old films and plays your live TV lists.</strong><br>No ads, no account, no usage statistics.</p>

<table align="center">
<tr>
<td align="center" valign="top" width="50%">
<strong>Windows</strong><br><br>
<a href="https://github.com/basiliemami1-art/nava-player/releases/download/v2.6.0/NavaPlayer-Setup-2.6.0.exe"><img width="242" src="docs/images/setup.svg" alt="Download Nava for Windows, installer (.exe)"></a><br>
<a href="https://github.com/basiliemami1-art/nava-player/releases/latest"><img src="https://img.shields.io/github/v/release/basiliemami1-art/nava-player?filter=v*&amp;label=newest&amp;color=2F5BD0" alt="Newest Windows version"></a> <a href="https://github.com/basiliemami1-art/nava-player/releases"><img src="https://img.shields.io/endpoint?url=https%3A%2F%2Fbasiliemami1-art.github.io%2Fnava-player%2Fbadges%2Fwindows.json" alt="Downloads of the Windows app"></a><br>
<sub>Version <!--windows-->2.6.0<!--/--> · Windows 10 (1809+) or 11, x64<br><a href="https://github.com/basiliemami1-art/nava-player/releases/download/v2.6.0/NavaPlayer-Portable-2.6.0.zip">Portable ZIP</a> · <a href="#install-on-windows">How to install</a></sub>
</td>
<td align="center" valign="top" width="50%">
<strong>Android</strong><br><br>
<a href="https://github.com/basiliemami1-art/nava-player/releases/download/android-v1.2.1/Nava-Android-1.2.1-arm64-v8a.apk"><img width="242" src="docs/images/android.svg" alt="Download Nava for Android, ARM64 (.apk)"></a><br>
<a href="https://github.com/basiliemami1-art/nava-player/releases?q=android"><img src="https://img.shields.io/github/v/release/basiliemami1-art/nava-player?filter=android-v*&amp;label=newest&amp;color=2F5BD0" alt="Newest Android version"></a> <a href="https://github.com/basiliemami1-art/nava-player/releases?q=android"><img src="https://img.shields.io/endpoint?url=https%3A%2F%2Fbasiliemami1-art.github.io%2Fnava-player%2Fbadges%2Fandroid.json" alt="Downloads of the Android app"></a><br>
<sub>Version <!--android-->1.2.1<!--/--> · Android 8 or newer, ARM64<br><a href="https://github.com/basiliemami1-art/nava-player/releases/download/android-v1.2.1/Nava-Android-1.2.1-armeabi-v7a.apk">ARMv7</a> · <a href="https://github.com/basiliemami1-art/nava-player/releases/download/android-v1.2.1/Nava-Android-1.2.1-x86_64.apk">x86_64</a> · <a href="#install-on-android">Which file, and how to install</a></sub>
</td>
</tr>
</table>

<p align="center">
<a href="https://github.com/basiliemami1-art/nava-player/releases"><img src="https://img.shields.io/endpoint?url=https%3A%2F%2Fbasiliemami1-art.github.io%2Fnava-player%2Fbadges%2Fall.json" alt="Downloads of the Windows and Android apps together"></a>
<a href="https://github.com/basiliemami1-art/nava-player/actions/workflows/build.yml"><img src="https://img.shields.io/github/actions/workflow/status/basiliemami1-art/nava-player/build.yml?branch=main&amp;label=Windows%20build" alt="Windows build status"></a>
<a href="https://github.com/basiliemami1-art/nava-player/actions/workflows/android.yml"><img src="https://img.shields.io/github/actions/workflow/status/basiliemami1-art/nava-player/android.yml?branch=main&amp;label=Android%20build" alt="Android build status"></a>
<a href="#code-signing-policy"><img src="https://img.shields.io/badge/Windows%20files-unsigned-895000" alt="The Windows files are unsigned"></a>
<a href="LICENSE"><img src="https://img.shields.io/badge/license-GPL--3.0-2F5BD0" alt="GPL version 3"></a>
</p>

<p align="center"><a href="https://basiliemami1-art.github.io/nava-player/?utm_source=github&amp;utm_medium=readme"><strong>Website</strong></a> · <a href="docs/lang/fa.md">راهنمای فارسی</a> · <a href="#highlights">Features</a> · <a href="#nava-for-android">Android</a> · <a href="#how-it-compares">Comparison</a> · <a href="#guides">Guides</a> · <a href="#faq">FAQ</a> · <a href="#privacy">Privacy</a> · <a href="#roadmap">Roadmap</a> · <a href="#report-a-problem">Report a problem</a></p>

<table>
<tr>
<td width="33%" align="center"><a href="docs/images/home.jpg"><img src="docs/images/home.jpg" alt="Home in Nava for Windows, lit by the last film" width="100%"></a><br><strong>Home</strong></td>
<td width="33%" align="center"><a href="docs/images/smart-subtitles.jpg"><img src="docs/images/smart-subtitles.jpg" alt="A film with two subtitle languages in Nava for Windows" width="100%"></a><br><strong>Two languages at once</strong></td>
<td width="33%" align="center"><a href="docs/images/library.jpg"><img src="docs/images/library.jpg" alt="Library with posters in Nava for Windows" width="100%"></a><br><strong>Library</strong></td>
</tr>
</table>

## What's new

**Windows [2.6.0](https://github.com/basiliemami1-art/nava-player/releases/tag/v2.6.0)**: subtitles written from the sound on your own PC, for films, clips and live TV; Gemini Helium as the main translator; small window, bookmarks, clips, lyrics and your own media server.

**Android [1.2.1](https://github.com/basiliemami1-art/nava-player/releases/tag/android-v1.2.1)**: Gemini Helium as the main translator, with Gemini 3.8 Flash behind it.

[Changelog](CHANGELOG.md)

## Nava in 77 seconds

https://github.com/user-attachments/assets/ab4d8bf1-c2db-4f1a-b236-c7750a6263fc

<p align="center"><sub>Every screen is the real Windows app, version 2.5.0. The films in it are our own renders and the score is original.<br><a href="https://basiliemami1-art.github.io/nava-player/#tour">Watch in full quality, with chapters</a> · <a href="https://basiliemami1-art.github.io/nava-player/fa/#tour">نسخهٔ فارسی</a></sub></p>

<a id="-highlights"></a>

## Highlights

| | Windows | Android |
| --- | --- | --- |
| [Live translation into 20 languages](#smart-subtitles) | ✓ | ✓ |
| Original and translation together, tap a word for its meaning | ✓ | ✓ |
| Translation read aloud over the film | ✓ | ✓ [depends on the phone](docs/ANDROID.md#good-to-know) |
| [Picture enhancement while playing](#picture-enhancement) | RTX Video, Intel VSR, ArtCNN, Anime4K and more | ArtCNN, Anime4K and Nava's own filters |
| [Live TV](#live-tv-iptv) with guide and fixed quality | M3U and Xtream | M3U |
| Library for films, series and music | ✓ | ✓ |
| Subtitles written from speech, on your own PC | ✓ | |
| YouTube with translated subtitles | ✓ | |
| [Assistant](#voice-and-assistant): recap so far, questions about a scene | ✓ | |
| Bookmarks, clips, lyrics and your own media server (WebDAV, Jellyfin) | ✓ | |
| Control from a phone in the same network | ✓ | |
| Floating window, gestures, sound in the background | | ✓ |
| English and Persian interface, right to left where it should be | ✓ | ✓ |

[All features of the Windows app](docs/FEATURES.md) · [All details of the Android app](docs/ANDROID.md)

<a id="features"></a>

### Smart subtitles

<picture><source type="image/avif" srcset="site/img/chapters/en-captions.avif"><img src="docs/tour/captions.jpg" alt="A Spanish line and its translation over a moonlit harbor" width="100%"></picture>

Load a subtitle file, use an embedded track or search online. With translation enabled, choose **Instant**, **Gemini** or **Google Translate**. No captions? Press <kbd>Shift</kbd>+<kbd>C</kbd>: Nava writes them from the sound on your own PC, also for live TV. With your own key, Groq Whisper or Gemini can do it for films.

<details><summary>20 target languages and subtitle tools</summary>

English, Persian, Arabic, Spanish, French, German, Italian, Portuguese, Russian, Ukrainian, Polish, Dutch, Turkish, Hindi, Urdu, Indonesian, Vietnamese, Chinese, Japanese and Korean.

Sync to speech, correct two timing points, fix text, export both languages or burn captions into a copy. The **interface** is available in English and Persian.

<picture><source type="image/avif" srcset="site/img/chapters/en-languages.avif"><img src="docs/tour/languages.jpg" alt="The same line in twenty languages around the mark" width="100%"></picture>

</details>

### Voice and assistant

AI voice-over uses Microsoft neural voices to read translated subtitles while the film volume drops. Already have a dub? Sync it to a different cut. Ask Gemini for a recap up to the playhead, an explanation of a phrase or help identifying something in the current frame. AI answers can be inaccurate.

<details><summary>See voice-over and scene questions</summary>

<picture><source type="image/avif" srcset="site/img/chapters/en-voice.avif"><img src="docs/tour/voice.jpg" alt="Voice-over: sound waves beside the film" width="100%"></picture>

<picture><source type="image/avif" srcset="site/img/chapters/en-assistant.avif"><img src="docs/tour/assistant.jpg" alt="The assistant beside the film, answering up to the current minute" width="100%"></picture>

</details>

### Picture enhancement

<picture>
  <source media="(prefers-reduced-motion: reduce)" srcset="docs/images/before-after.jpg">
  <source type="image/avif" srcset="docs/images/before-after.avif">
  <img src="docs/images/before-after.jpg" alt="A light moves across one frame of an old film: noisy and blocky on the left, clean and sharp on the right" width="100%">
</picture>

The same paused frame of a 360p film, as Nava 2.5.0 draws it: picture tools **off on the left**, **on on the right**. The scene is our own render, made small and worn on purpose. [Move the light yourself](https://basiliemami1-art.github.io/nava-player/#picture) · [How it was captured](docs/CAPTURE.md)

Use video restoration to reduce grain and revive faded colors. Compare video upscaling on the same frame before saving a preset. Availability and speed depend on your hardware and drivers.

<details><summary>Compare scaling options and hardware support</summary>

| Source | Options |
| --- | --- |
| Live action | NVIDIA RTX Video or Intel VSR on supported hardware |
| Anime upscaling | Anime4K and ArtCNN for lines and detail |
| Other scaling | FSRCNNX, RAVU and KrigBilateral |
| Older transfers | Deblocking, black bar removal, interlace and telecine detection |
| High resolution | HEVC and AV1 hardware decoding, HDR and smooth motion where supported |

[Picture settings](docs/images/picture.jpg)

</details>

### Audio and music

Use Night mode to soften peaks, adjust the equalizer and organize music by artist or album. Save the queue as an M3U playlist. [See the audio demo](site/img/chapters/en-audio.avif)

### Library and remote

Browse seasons, find missing episodes and pick up where you left off. Scan the QR code on a trusted local network to control playback from your phone.

<details><summary>Explore the library and phone controls</summary>

<picture><source type="image/avif" srcset="site/img/chapters/en-library.avif"><img src="docs/tour/library.jpg" alt="Home and posters in the light of the film" width="100%"></picture>

<picture><source type="image/avif" srcset="site/img/chapters/en-remote.avif"><img src="docs/tour/remote.jpg" alt="Phone remote beside the player" width="100%"></picture>

</details>

### Screenshots and themes

[Quick search](docs/images/quick-search.jpg) · [Subtitle tools](docs/images/subtitle-tools.jpg) · [All features](docs/FEATURES.md)

<details><summary>View the interface and eleven skins</summary>

![Bilingual subtitles in the Windows app](docs/images/smart-subtitles.jpg)

<picture><source type="image/avif" srcset="site/img/chapters/en-themes.avif"><img src="docs/tour/themes.jpg" alt="The skins side by side" width="100%"></picture>

![Skin and language settings](docs/images/skins-and-language.jpg)

</details>

## Nava for Android

<p align="center"><a href="docs/ANDROID.md"><img src="docs/images/android/hero.jpg" alt="Nava on a phone: the home page, a film with two languages under the picture, and a song" width="100%"></a></p>

Written natively for the phone. Subtitles are translated while the film plays, the original stays under the translation, and the page takes its light from the film.

<p align="center"><img src="docs/images/android/wide.jpg" alt="A night city fills the phone; the Spanish translation stands over the English line" width="100%"></p>

<details><summary>Library, film page, live TV and picture enhancement</summary>

<p align="center"><img src="docs/images/android/pages.jpg" alt="Four pages of Nava: the library, a film, live TV and picture enhancement" width="100%"></p>

</details>

So far it was tested on Android's emulator, as a phone, a foldable and a tablet, but **not yet on real phones**. [Tell us](https://github.com/basiliemami1-art/nava-player/issues/new?template=bug.yml) how it does on yours.

[All details](https://basiliemami1-art.github.io/nava-player/android/?utm_source=github&utm_medium=readme) · [Guide and checksums](docs/ANDROID.md) · [Other files](https://github.com/basiliemami1-art/nava-player/releases/tag/android-v1.2.1)

## How it compares

What the makers' own pages say, read on 28 December 2026. *Not documented* means that we found nothing about it there, not that it is impossible: several of these players can be extended.

| | Nava | VLC 3.0 | PotPlayer | mpv |
| --- | --- | --- | --- | --- |
| Systems | Windows, Android | Windows, macOS, Linux, Android, iOS [¹](https://www.videolan.org/vlc/) | Windows [²](https://potplayer.tv/?lang=en) | Cross-platform [³](https://mpv.io) |
| Source code | Open, GPL-3.0 | Open [¹](https://www.videolan.org/vlc/) | No open licence stated [²](https://potplayer.tv/?lang=en) | Open [³](https://mpv.io) |
| Two subtitles at once | Yes | Not documented | Yes [⁴](https://t1.daumcdn.net/potplayer/PotPlayer/v4/Update2/UpdateEng.html) | Yes [⁵](https://mpv.io/manual/stable/) |
| Translates subtitles while playing | Yes, 20 languages | Not documented | Yes [⁴](https://t1.daumcdn.net/potplayer/PotPlayer/v4/Update2/UpdateEng.html) | Not documented |
| Reads the translation aloud | Yes | Not documented | Not documented | Not documented |
| Subtitles from speech | Windows only, on your PC or through Groq or Gemini | Shown as a demo [⁶](https://www.videolan.org/news.html) | Yes, with Whisper [⁴](https://t1.daumcdn.net/potplayer/PotPlayer/v4/Update2/UpdateEng.html) | Not documented |
| Super resolution by the graphics card | RTX and Intel on Windows; ArtCNN and Anime4K on both | AMD, NVIDIA and Intel [⁶](https://www.videolan.org/news.html) | Yes, and RTX HDR [⁴](https://t1.daumcdn.net/potplayer/PotPlayer/v4/Update2/UpdateEng.html) | With shaders you add [⁵](https://mpv.io/manual/stable/) |
| Live TV with a programme guide | Yes | Guide not documented | Guide not documented | Guide not documented |

**When another player suits you better.** VLC runs on far more systems and has been tried by far more people. PotPlayer offers very many settings and writes subtitles from speech with Whisper. mpv is small and can be scripted; Nava is built on it. Nava is the youngest of them: its Windows files are [unsigned](#code-signing-policy), and the Android app still needs time on real phones.

<a id="install"></a>

## Guides

### Install on Windows

1. Run the [installer](https://github.com/basiliemami1-art/nava-player/releases/download/v2.6.0/NavaPlayer-Setup-2.6.0.exe), which needs no administrator, or unpack the whole [portable ZIP](https://github.com/basiliemami1-art/nava-player/releases/download/v2.6.0/NavaPlayer-Portable-2.6.0.zip) and open `NavaPlayer.exe`. .NET is included. [Check the file first](#code-signing-policy): SmartScreen may warn, because it is unsigned.
2. Choose English or Persian. Leave the online features off if you only watch your own files. YouTube uses Microsoft Edge WebView2.
3. Open a film with <kbd>Ctrl</kbd>+<kbd>O</kbd>, or drop it on the window.

**Updates**: Settings → About → *Check for Nava updates*. Nava compares the file with the SHA-256 published by GitHub. The portable version receives a ZIP.

### Install on Android

1. On the phone, download the [ARM64 file](https://github.com/basiliemami1-art/nava-player/releases/download/android-v1.2.1/Nava-Android-1.2.1-arm64-v8a.apk). It fits nearly every phone and tablet sold since 2017. If Android says “App not installed”, take [ARMv7](https://github.com/basiliemami1-art/nava-player/releases/download/android-v1.2.1/Nava-Android-1.2.1-armeabi-v7a.apk). [x86_64](https://github.com/basiliemami1-art/nava-player/releases/download/android-v1.2.1/Nava-Android-1.2.1-x86_64.apk) is for emulators and some Chromebooks.
2. Tap the finished download, allow your browser to install apps, go back, and tap **Install**.
3. Choose the language, and whether Nava may translate and fetch posters.

**Updates**: download the newer file and open it. Your history, settings and lists stay. [Why Android shows a notice](docs/ANDROID.md#why-android-shows-a-notice)

### Subtitles and translation

| | Windows | Android |
| --- | --- | --- |
| Turn on translation | <kbd>C</kbd> while the film plays | **Subtitles** in the player, then **Translate into …** |
| Choose the language | Settings → Smart subtitles | Settings → Subtitles and translation |
| Meaning of a word | <kbd>W</kbd>, then click the word | Tap the word |
| Better sentences | Your own free Gemini key in Settings | The same |

The film needs subtitles made of text: inside the file, beside it, or found online. Picture subtitles (Blu-ray PGS, DVD) can't be translated. On Windows, <kbd>Shift</kbd>+<kbd>C</kbd> writes subtitles from the speech. [Translate while you watch](https://basiliemami1-art.github.io/nava-player/guides/translate-subtitles-while-watching/?utm_source=github&utm_medium=readme) · [Learn a language with two subtitles](https://basiliemami1-art.github.io/nava-player/guides/dual-subtitles-language-learning/?utm_source=github&utm_medium=readme)

### Live TV (IPTV)

Nava sells no channels and includes no subscription. Bring a list you may use, or open one with channels that their broadcasters made freely available.

- **Windows**: **TV** → **Add account**, then an M3U link, an `.m3u` file, or an Xtream address with name and password. <kbd>G</kbd> opens the programme guide and <kbd>Q</kbd> the quality.
- **Android**: **Live TV** → **⋯** (lists, order and guide) → **Add my own list**, then an M3U address or a file, and an XMLTV address if your list names no guide. **Quality** in the player keeps the highest, automatic or one resolution, for this channel or for all.

If one channel fails, the fault is usually at its source. If all fail, the address or the account may have expired. [Step by step on Windows](https://basiliemami1-art.github.io/nava-player/guides/iptv-m3u-player-windows/?utm_source=github&utm_medium=readme) · [On Android](docs/ANDROID.md#live-tv)

### Clearer picture

- **Windows**: open the picture panel in the player and switch on **Restore this video** for old films, or an upscaler for soft ones. Compare on the same frame before you keep it.
- **Android**: **Picture** in the player, then **Enhance**. *Auto* follows the film, the phone's power, its heat and its battery. Hold the compare button to see the original.

Everything runs on your own graphics chip, without the internet. ArtCNN, Anime4K, RTX Video and Intel VSR are neural networks; the other filters are ordinary image processing. If playback stutters, choose *Auto* or *Off*. [Improve low-resolution video](https://basiliemami1-art.github.io/nava-player/guides/video-upscaling-windows/?utm_source=github&utm_medium=readme)

## Privacy

[Privacy policy](https://basiliemami1-art.github.io/nava-player/privacy/?utm_source=github&utm_medium=readme) for Windows and Android.

Nava has no server of its own and no usage statistics. Local playback works offline. You choose which online services to enable. Settings, history and library data are stored locally. Windows DPAPI protects saved API keys.

| When you use | Data that can leave your PC |
| --- | --- |
| Translation | Subtitle text and, depending on the engine, title, glossary and surrounding lines go to the translation provider. |
| Voice-over | Microsoft receives translated lines for speech synthesis. |
| Speech subtitles on your PC | Nothing of the sound. The language pack is downloaded from Hugging Face once, when you ask for it. Translation, if you want it, receives the text. |
| Speech subtitles online | With a Groq or Gemini key, [audio clips and title context](src/NavaPlayer/Playback/PlayerViewModel.SpeechSubs.cs) of films go to Groq Whisper or Gemini. Gemini can take over if Groq fails and both are configured. Translation can follow. To keep the sound on your PC, choose *This computer* in Settings. |
| Song lyrics | Only after you turn on the search: the artist and title go to LRCLIB. |
| Your own media server | Nava contacts only the address you enter. |
| AI assistant | Gemini receives questions, chat history, media context, position and a transcript excerpt or the full transcript. [Scene requests](src/NavaPlayer/Views/AssistantWindow.xaml.cs) can include a JPEG of the current frame. |
| Library and subtitle lookup | Services such as TVmaze, TMDB and subtitle providers receive search terms or media identifiers. |
| Streaming and updates | Media requests go to the chosen sites and TV providers. Update checks contact GitHub: for Nava when you press the button, and every few days for yt-dlp, the tool that opens online videos (switch it off in Settings). SponsorBlock is optional. |

Keep the phone remote off on shared networks. Anyone with the pairing code may be able to control playback.

## FAQ

<details><summary>Is it really free?</summary>

Yes, under the GNU GPL 3.0, for Windows and Android. There are no ads, purchases or accounts.

</details>

<details><summary>Do I need an API key?</summary>

No. Playing files needs no key, and neither does Google Translate. Keys for Gemini, Groq or TMDB unlock their own features; the providers' limits and prices apply.

</details>

<details><summary>Does Nava upload my video?</summary>

No. Online tools can send subtitles, short pieces of sound or one still picture. [What each feature sends](#privacy)

</details>

<details><summary>Why do Windows and Android warn me?</summary>

The Windows files are not code-signed yet, so [SmartScreen](#code-signing-policy) doesn't know them. Android shows a [notice](docs/ANDROID.md#why-android-shows-a-notice) for every app from outside Google Play. Both files can be checked against the SHA-256 on the release page.

</details>

<details><summary>Is it on Google Play or in the Microsoft Store?</summary>

No. Take Nava only from this repository or from its [website](https://basiliemami1-art.github.io/nava-player/?utm_source=github&utm_medium=readme).

</details>

<details><summary>Can I run both apps with one account?</summary>

There is no account, so history and settings stay on each device.

</details>

## Roadmap

There are no dates here, because most of this depends on others or on testing.

- **Signed Windows files.** Everything is prepared; it waits for [SignPath Foundation](https://signpath.org) to accept the project.
- **Android on real phones.** Different makers, 120 Hz screens, foldables and battery use. [Your report](https://github.com/basiliemami1-art/nava-player/issues/new?template=bug.yml) moves this forward.
- **winget.** The package is waiting for its review at Microsoft.
- **HDR output on Android.** HDR films are shown in the phone's normal range today.

An idea? [Suggest a feature](https://github.com/basiliemami1-art/nava-player/issues/new?template=feature.yml).

## Report a problem

1. Look at the [open issues](https://github.com/basiliemami1-art/nava-player/issues) first.
2. On Windows, **Settings → About → Report a problem** fills in the version and system. On Android, give the phone's model, the Android version and Nava's version (Settings → About Nava).
3. Say what you did, what you expected and what happened, in the [bug form](https://github.com/basiliemami1-art/nava-player/issues/new?template=bug.yml).

**Leave out** private addresses, user names and passwords of TV lists, keys, and names of private files. For a security problem use [the private way](SECURITY.md), not a public issue.

## Code signing policy

Free code signing provided by [SignPath.io](https://about.signpath.io), certificate by [SignPath Foundation](https://signpath.org), starting with the first release after SignPath Foundation accepts the project. Until then the Windows releases are unsigned. The Android packages carry [Nava's own certificate](docs/ANDROID.md#check-your-download).

**Nava Player <!--windows-->2.6.0<!--/--> is unsigned.** **Windows SmartScreen** may flag this unsigned build. Download from this repository and compare the SHA-256 with the release checksum. Only if it matches and you trust the source, choose **More info → Run anyway** if Windows offers it. If verification fails, do not run the file.

[Checksums for <!--windows-->2.6.0<!--/-->](https://github.com/basiliemami1-art/nava-player/releases/download/v2.6.0/SHA256SUMS-2.6.0.txt)

[Release notes and SHA-256 files](https://github.com/basiliemami1-art/nava-player/releases/latest) · [Build attestations](https://github.com/basiliemami1-art/nava-player/attestations)

<details><summary>Verify a download and review signing responsibilities</summary>

In PowerShell, replace the example name with your downloaded file. Compare the result with the matching entry in the release checksum file. With GitHub CLI installed, verify the build attestation too.

```powershell
Get-FileHash .\NavaPlayer-Setup-2.6.0.exe -Algorithm SHA256
gh attestation verify .\NavaPlayer-Setup-2.6.0.exe --repo basiliemami1-art/nava-player
```

A matching checksum checks file integrity. It does not establish the publisher’s identity.

- Signing starts once SignPath Foundation accepts the project; until then releases are unsigned.
- Installers and program files are built from this repository's source by the [Release workflow](.github/workflows/release.yml) on GitHub-hosted runners, and only those builds are eligible for signing.
- Committers and reviewers: [basiliemami1-art](https://github.com/basiliemami1-art). Changes from anyone else, such as pull requests, are reviewed before they are merged.
- Approvers: [basiliemami1-art](https://github.com/basiliemami1-art). Every signing request is approved by hand.
- Team members use multi-factor authentication for GitHub and SignPath.
- Privacy: this program does not send any information to other networked systems unless the user turns on or uses a feature that needs it. What each online feature sends is listed under [Privacy](#privacy).

</details>

## Build from source

[Build and test with .NET 10](BUILDING.md) · [Build the Android app](android/README.md) · [Automated checks](https://github.com/basiliemami1-art/nava-player/actions/workflows/checks.yml) · [Release process](docs/RELEASING.md) · [Contribute](CONTRIBUTING.md)

## License

Nava Player is free software under the **GNU General Public License v3.0** — see [LICENSE](LICENSE). It uses [mpv](https://mpv.io) (libmpv, GPL), [FFmpeg](https://ffmpeg.org), [yt-dlp](https://github.com/yt-dlp/yt-dlp), QuickJS-NG, Anime4K, ArtCNN, FSRCNNX, RAVU, KrigBilateral and the Vazirmatn font; their licenses are listed in [installer/THIRD-PARTY-NOTICES.txt](installer/THIRD-PARTY-NOTICES.txt), and those of the Android app in [android/THIRD-PARTY-NOTICES.md](android/THIRD-PARTY-NOTICES.md).

YouTube, Gemini and Google Translate are services of Google LLC; NVIDIA RTX Video, Intel VSR and Microsoft neural voices belong to their owners. Nava Player is an independent project and is not affiliated with any of them.

---

<table align="center">
<tr>
<td align="center" valign="top" width="50%">
<strong>Windows</strong><br><br>
<a href="https://github.com/basiliemami1-art/nava-player/releases/download/v2.6.0/NavaPlayer-Setup-2.6.0.exe"><img width="242" src="docs/images/setup.svg" alt="Download Nava for Windows, installer (.exe)"></a><br>
<a href="https://github.com/basiliemami1-art/nava-player/releases/latest"><img src="https://img.shields.io/github/v/release/basiliemami1-art/nava-player?filter=v*&amp;label=newest&amp;color=2F5BD0" alt="Newest Windows version"></a> <a href="https://github.com/basiliemami1-art/nava-player/releases"><img src="https://img.shields.io/endpoint?url=https%3A%2F%2Fbasiliemami1-art.github.io%2Fnava-player%2Fbadges%2Fwindows.json" alt="Downloads of the Windows app"></a><br>
<sub>Version <!--windows-->2.6.0<!--/--> · Windows 10 (1809+) or 11, x64<br><a href="https://github.com/basiliemami1-art/nava-player/releases/download/v2.6.0/NavaPlayer-Portable-2.6.0.zip">Portable ZIP</a> · <a href="#install-on-windows">How to install</a></sub>
</td>
<td align="center" valign="top" width="50%">
<strong>Android</strong><br><br>
<a href="https://github.com/basiliemami1-art/nava-player/releases/download/android-v1.2.1/Nava-Android-1.2.1-arm64-v8a.apk"><img width="242" src="docs/images/android.svg" alt="Download Nava for Android, ARM64 (.apk)"></a><br>
<a href="https://github.com/basiliemami1-art/nava-player/releases?q=android"><img src="https://img.shields.io/github/v/release/basiliemami1-art/nava-player?filter=android-v*&amp;label=newest&amp;color=2F5BD0" alt="Newest Android version"></a> <a href="https://github.com/basiliemami1-art/nava-player/releases?q=android"><img src="https://img.shields.io/endpoint?url=https%3A%2F%2Fbasiliemami1-art.github.io%2Fnava-player%2Fbadges%2Fandroid.json" alt="Downloads of the Android app"></a><br>
<sub>Version <!--android-->1.2.1<!--/--> · Android 8 or newer, ARM64<br><a href="https://github.com/basiliemami1-art/nava-player/releases/download/android-v1.2.1/Nava-Android-1.2.1-armeabi-v7a.apk">ARMv7</a> · <a href="https://github.com/basiliemami1-art/nava-player/releases/download/android-v1.2.1/Nava-Android-1.2.1-x86_64.apk">x86_64</a> · <a href="#install-on-android">Which file, and how to install</a></sub>
</td>
</tr>
</table>

<p align="center"><a href="https://github.com/basiliemami1-art/nava-player/issues/new/choose">Report a problem</a> · <a href="https://github.com/basiliemami1-art/nava-player/releases">All releases</a> · <a href="#highlights">Back to the features</a></p>
