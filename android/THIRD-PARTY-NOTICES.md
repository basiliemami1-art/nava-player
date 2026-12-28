# Third-party parts of Nava for Android

Nava for Android as a whole is free software under the [GNU GPL v3](../LICENSE). It is built from, or carries, the parts below. Each keeps
its own licence. The licence texts of the shaders and the font are inside the app as well (`assets/shaders`, `assets/licenses`).

| Part | What it does | Licence |
| --- | --- | --- |
| [mpv](https://mpv.io) (libmpv), through [libmpv-android](https://github.com/jarnedemeulemeester/libmpv-android) 1.1.0 | playback | LGPL 2.1 or later, or GPL 2 or later, depending on its build; the Android wrapper is MIT |
| [FFmpeg](https://ffmpeg.org) and [libass](https://github.com/libass/libass), inside libmpv | formats and subtitle drawing | LGPL/GPL; ISC |
| [Anime4K](https://github.com/bloc97/Anime4K) | shaders for cartoon and anime | MIT, © bloc97 |
| [ArtCNN](https://github.com/Artoriuz/ArtCNN), [CfL Prediction](https://github.com/Artoriuz/glsl-chroma-from-luma-prediction) | detail and colour shaders | MIT, © João Chrisóstomo |
| [FidelityFX Super Resolution 1.0](https://github.com/GPUOpen-Effects/FidelityFX-FSR) | the model for Nava's own scaling and sharpening shaders | MIT, © Advanced Micro Devices, Inc. |
| [Jetpack Compose, Media3, Navigation 3, DataStore](https://developer.android.com/jetpack) | interface, media session, storage | Apache 2.0 |
| [Kotlin, coroutines, serialization](https://kotlinlang.org) | language and libraries | Apache 2.0 |
| [Coil](https://coil-kt.github.io/coil/), [OkHttp](https://square.github.io/okhttp/), [Haze](https://github.com/chrisbanes/haze) | pictures, network, glass blur | Apache 2.0 |
| [Vazirmatn](https://github.com/rastikerdar/vazirmatn) | the typeface | SIL Open Font License 1.1 |
| [Fluent UI System Icons](https://github.com/microsoft/fluentui-system-icons) | the icons | MIT, © Microsoft |

The source of Nava is in this folder; the sources of the parts are behind the links. The Windows app lists its own parts in
[installer/THIRD-PARTY-NOTICES.txt](../installer/THIRD-PARTY-NOTICES.txt).

Nava uses online services only after you switch them on or ask for something: Google Translate and Gemini (Google), Microsoft's voices,
OpenSubtitles, TVmaze, IMDb, TMDB and the channel lists of [iptv-org](https://github.com/iptv-org/iptv). Nava is an independent project
and belongs to none of them. This product uses the TMDB API but is not endorsed or certified by TMDB.
