# Building Nava Player


You need the [.NET 10 SDK](https://dotnet.microsoft.com/download) on Windows (x64).

The quickest way to get every third-party file (each one checked against a pinned SHA-256) is:

```powershell
.github/scripts/fetch-deps.ps1 -Tools -Ffmpeg
```

Or by hand:

1. **Native files** — not kept in git; put them in `native\`:
   - `libmpv-2.dll` from an mpv development build, e.g. [shinchiro/mpv-winbuild-cmake](https://github.com/shinchiro/mpv-winbuild-cmake/releases) (`mpv-dev-x86_64-*.7z`).
   - `d3dcompiler_47.dll` — copy it from `C:\Windows\System32`.
   - `tinyasr_native.dll` (optional) writes down speech for *Subtitles from the sound*. With [Rust](https://rustup.rs) 1.85 or newer, run `cargo build --release --locked` in `tools\speech` and copy it from `tools\speech\target\release`. Without it Nava works, but cannot listen on your PC.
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

### Unit tests

Fast tests of the parts that need no player window (subtitle parsing, file-name recognition, log privacy, the problem report), in a throwaway data folder:

```powershell
dotnet test tests/NavaPlayer.Tests/NavaPlayer.Tests.csproj -c Release
```

The build treats warnings as errors, so a new warning fails CI.

### Automated checks

The checks open the real app with separate test data (nothing touches your own settings), so they need the native files above and ffmpeg on `PATH` for the sample clips:

```powershell
powershell -ExecutionPolicy Bypass -File tests\make-test-media.ps1
```

```powershell
dotnet run --project tests/NavaPlayer.Checks/NavaPlayer.Checks.csproj -c Release
```

Set `NAVA_LANG=fa` to run them with the Persian interface (and `NAVA_TEST_AO=null` on a PC without a sound card, `NAVA_TEST_NO_GPU=1` without a graphics card). GitHub Actions runs them in both languages on every push (`.github/workflows/checks.yml`).

The check of subtitles from the sound needs a language pack and is skipped without one. Put `en-fa.tzf`, `tinylid.bin` and `silero_vad.onnx` (unpacked, from [TelegramMessenger/TinyASR](https://huggingface.co/TelegramMessenger/TinyASR)) in a folder and name it in `NAVA_TEST_SPEECH_DIR`. `NAVA_TOOLS_ONLY` runs only some parts: any of `songs clips film servers recording speech captions`, or `none` for everything else.

### Release build

Releases are built by GitHub Actions from a version tag; see [docs/RELEASING.md](docs/RELEASING.md). The same build runs locally:

```powershell
.github/scripts/fetch-deps.ps1 -Tools -Inno
```

```powershell
.github/scripts/build-release.ps1 -Version 2.5.1
```

### Translations of the interface

Every interface string is written in both languages next to each other — `L.T("فارسی", "English")` in C# and `{l:T 'فارسی', 'English'}` in XAML. `tools/i18n/leftover.py` lists strings that still have only one language.
