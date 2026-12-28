# How the pictures were made

Every Windows screen on the website, in the film and in the README is a capture of Nava Player 2.5.0 running on Windows 11, taken with its test controls. The phone screens are captures of Nava for Android 1.2.0 on Android's emulator (1080 × 2400), in both languages; only the frame around them is drawn. Library, history and TV channels are filled with made-up entries. The films, posters and channel pictures in them are our own renders, so nothing on screen belongs to someone else.

## Before and after

Both sides show the same paused frame of the same file, drawn by the app at 3580 × 2038 and scaled down equally for the page. Nothing was sharpened or blurred afterwards. The graphics card is an NVIDIA GeForce RTX 4070 Laptop.

| | Old, noisy 360p | Sharp 480p |
| --- | --- | --- |
| Source | Our harbor scene, scaled to 640 × 360 with added noise, faded color and strong MPEG-4 compression | Our city scene, scaled to 854 × 480 and compressed with H.264 |
| Off | Film restoration, noise reduction, deblocking and live upscaling off. The player's normal scaler stays on. | The same |
| On | Film restoration: ArtCNN neural network to 1280 × 720, noise reduction, sharpening and color | Film restoration: NVIDIA RTX Video to 1281 × 720, then ArtCNN to 2562 × 1440, sharpening and color |

## Before and after on Android

One frame of our city film, scaled to 640 × 360 and compressed with H.264 like a small web copy, played by Nava 1.2.0 on the emulator with the computer's graphics card. Off: enhancement off. On: *More detail*. Both are the app's own output at the same size. A phone with a weaker graphics chip may choose a lighter step.

These are samples, not a measurement. What you gain depends on the video and on your graphics card. Sharper outlines can also make compression marks easier to see.
