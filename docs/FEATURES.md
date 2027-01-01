# Nava Player for Windows — Feature guide

[Download and setup](../README.md#install) · [Privacy](../README.md#privacy)



![Smart subtitles: Spanish translated live into English](images/smart-subtitles.jpg)

### Real-time subtitle translation and bilingual subtitles
- Any subtitle — a file next to the video, an embedded track, an online link or YouTube — is **translated live while you watch**.
- Choose from **20 languages** (English, Persian, Arabic, Spanish, French, German, Italian, Portuguese, Russian, Ukrainian, Polish, Dutch, Turkish, Hindi, Urdu, Indonesian, Vietnamese, Chinese, Japanese, Korean).
- Translation options include **Instant** (Google first, then Gemini replaces each line with a more fluent version), **Gemini** (context-aware, with an automatic glossary for every video; Gemini Helium first, Gemini 3.8 Flash when its free allowance is used up) and **Google Translate** (free, no key).
- **Dual subtitles** show the original above the translation. In language learning mode, click a word to see its meaning.
- **Subtitles from the sound** for films, clips and live channels that have none (`Shift+C`). Nava listens on your PC with a language pack of about 36 MB, writes down what is said and translates it. A live channel steps back a few seconds once, so that each line is there when it is spoken. With a Groq or Gemini key, films can be transcribed online instead. [Review what these services receive](../README.md#privacy).

### AI voice-over
Translated lines are read aloud in a natural voice (Microsoft’s neural voices — voice availability varies by language) while the film’s own sound steps back. You can also **sync a dub from another copy** of the same film — a file or a link — and Nava lines it up with the picture, even when that copy is censored or runs at another speed.

### Video upscaling and restoration
![One frame of an old film, picture tools off on the left and on on the right](images/before-after.jpg)

[How it was captured](CAPTURE.md)

- **AI upscaling** with NVIDIA RTX Video and Intel VSR, and film upscaling on compatible GPUs (FSRCNNX, RAVU, KrigBilateral).
- **Anime upscaling** with Anime4K and ArtCNN helps preserve lines in cartoons and anime.
- **Restore old films**: deblocking, noise reduction, faded-colour restoration, removal of black bars and VHS noise strips, automatic interlace and telecine detection.
- **Compare before/after** on the very same frame, and choose a restore setting per film or series.
- A frame-time budget eases filters off step by step instead of letting playback stutter. HDR, smooth motion and hardware decoding (HEVC, AV1, 4K/8K) are built in.

### Library, music and queue
![Movie and series library](images/library.jpg)

- **Small window** above other programs, **bookmarks** with notes, and **saving a part** of a film or song as a file of its own.
- **Lyrics** that follow the song, from a file next to it or, only after you allow it, from LRCLIB; with a translation if you want one.
- **Your own media server**: folders on WebDAV and films on Jellyfin.

Movies and series with seasons and **missing episodes**, watch state that follows **moved or renamed files**, posters and synopses (optional TMDB key), a music view by artist and album (ID3, FLAC and M4A tags), M3U queues and “continue watching”.

### YouTube subtitle translation and live TV (IPTV)
- **YouTube** with your own account, translated subtitles and downloads.
- **Web links** from supported sites (via [yt-dlp](https://github.com/yt-dlp/yt-dlp)), HLS and live streams.
- **Live TV** from M3U and Xtream playlists, with a program guide (EPG), reminders and stream health. **Recording** goes on after a lost connection and stops before the disk is full.

### Subtitle toolkit
![Subtitle tools in the player drawer](images/subtitle-tools.jpg)

Search subtitles online (OpenSubtitles, SubDL, SubSource), **sync to the audio automatically**, edit text and timing with two-point sync, check and fix quality, remove hearing-impaired notes, export bilingual subtitles or burn them into a video.

### Assistant, controls and accessibility
- **Smart assistant** (Gemini): a recap designed to avoid spoilers up to this moment, “look at this scene”, characters, words and phrases.
- **Quick search** for every command, file, setting and channel.
- **Phone remote**: scan a QR code and control playback from your phone on the same network.
- **Eleven skins** (one follows your Windows colors), Windows 11 Mica, media keys, jump lists, sleep timer, screenshots.
- **English or Persian (فارسی)** interface — switch in Settings.
- **Updates from the app**: Settings → About → *Check for Nava updates*. The download is checked against the SHA-256 that GitHub publishes for the release before it is installed.
- **Screen-reader friendly**: every button, icon-only ones included, has a name for Narrator and NVDA.
