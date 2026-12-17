# How we captured the comparison

Both sides come from the Windows build of Nava Player 2.2.0. Each pair uses a single input, the same player size and the same crop. The left side is standard playback, which already includes scaling. The right side adds [Nava’s live upscaler](../src/NavaPlayer/Playback/PlayerViewModel.LiveUpscale.cs).

| Playback setting | Left | Right |
| --- | --- | --- |
| Picture quality | High | High |
| Live upscaling | Off | Full (FSRCNNX + KrigBilateral) |
| Base scaler | ewa_lanczossharp | ewa_lanczossharp |
| Debanding | Gentle | Gentle |
| Film restoration | Off | Off |
| Detail filter | Off | Off |

## Video

[Bridalveil Falls from Valley View, Yosemite](https://commons.wikimedia.org/wiki/File:Bridalveil_Falls_from_Valley_View_Yosemite_CA_2023-07-13_18-05-30_1.webm) by G. Edward Johnson, July 13, 2023. Licensed under [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/). The same license applies to the comparison clip, preview and waterfall still.

We used the Wikimedia Commons 854 × 480 VP9 transcode. In separate passes we captured the rendered window at 2310 × 1266 using Nava’s test controls and mpv’s screenshot function. Capture ran at 0.35× speed with frame dropping disabled. We matched 204 consecutive frames by source timestamp from 4.011 to 10.784 seconds and exported them at 30000/1001 fps, without sound. The [MP4](https://basiliemami1-art.github.io/nava-player/media/comparison/yosemite.mp4) is encoded in H.264 from quality-97 JPEG captures. The animated preview runs at 10 fps. The separate still uses PNG captures at 4.011 seconds.

## Photograph

[Earthrise](https://commons.wikimedia.org/wiki/File:Earth-moon.jpg), Bill Anders / NASA, Apollo 8, public domain in the US. We resized the photograph to 600 × 480 and encoded it as a static H.264 clip at 5 fps with lossless encoding. Both PNG captures were taken at 2.000 seconds. This tests the video path, not a standalone photo editor.

## Reading the results

Each half shows a 480 × 460 detail from the rendered window, enlarged equally to 960 × 920 for viewing. Both use the same Lanczos resize, labels and export settings. No side received extra sharpening or artificial blur during editing. The video crops start at (1330, 416) and the Earthrise crops at (1028, 270). The comparison illustrates perceived sharpness on these samples. Sharper contours can also accentuate compression artifacts. This is not a measurement of real-time performance or recovery of lost detail.
