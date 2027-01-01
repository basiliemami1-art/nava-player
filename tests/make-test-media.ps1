# Builds the short synthetic clips the automated checks play (needs ffmpeg on PATH).
#   powershell -ExecutionPolicy Bypass -File tests\make-test-media.ps1 [-Out test-media]
param([string]$Out = (Join-Path $PSScriptRoot "..\test-media"))

$ErrorActionPreference = "Stop"
if (-not (Get-Command ffmpeg -ErrorAction SilentlyContinue)) { throw "ffmpeg was not found on PATH." }
New-Item -ItemType Directory -Force $Out | Out-Null
$Out = (Resolve-Path $Out).Path

function Make([string]$name, [string[]]$ffArgs) {
    $target = Join-Path $Out $name
    if (Test-Path $target) { Write-Host "keep  $name"; return }
    Write-Host "make  $name"
    & ffmpeg -hide_banner -loglevel error -y @ffArgs $target
    if ($LASTEXITCODE -ne 0) { throw "ffmpeg failed for $name" }
}

# 36 s of H.264 + AAC at 854x480, 30 fps
Make "h264_aac.mp4" @("-f", "lavfi", "-i", "testsrc2=size=854x480:rate=30:duration=36",
    "-f", "lavfi", "-i", "sine=frequency=440:sample_rate=48000:duration=36",
    "-c:v", "libx264", "-preset", "medium", "-crf", "20", "-pix_fmt", "yuv420p", "-c:a", "aac", "-b:a", "128k", "-shortest")

# 5 s of 10-bit AV1 at 640x360, 24 fps (SVT-AV1 when this ffmpeg has it, else libaom: "essentials" builds)
$av1 = if ((& ffmpeg -hide_banner -encoders 2>$null) -match "libsvtav1") { @("-c:v", "libsvtav1", "-preset", "8", "-crf", "35") }
       else { @("-c:v", "libaom-av1", "-cpu-used", "8", "-row-mt", "1", "-crf", "35", "-b:v", "0") }
Make "av1_10bit.mp4" (@("-f", "lavfi", "-i", "testsrc2=size=640x360:rate=24:duration=5") + $av1 + @("-pix_fmt", "yuv420p10le"))

# 5 s of 10-bit HEVC + AC-3 at 640x360, 30 fps
Make "hevc10_ac3.mkv" @("-f", "lavfi", "-i", "testsrc2=size=640x360:rate=30:duration=5",
    "-f", "lavfi", "-i", "sine=frequency=660:sample_rate=48000:duration=5",
    "-c:v", "libx265", "-preset", "fast", "-crf", "28", "-pix_fmt", "yuv420p10le", "-x265-params", "log-level=error",
    "-c:a", "ac3", "-b:a", "192k", "-shortest")

# 16 s of film (23.976 fps) telecined 3:2 to NTSC 29.97 fps at 352x240
Make "telecine-ntsc.mp4" @("-f", "lavfi", "-i", "testsrc2=size=352x240:rate=24000/1001:duration=16",
    "-vf", "telecine=first_field=top:pattern=23", "-r", "30000/1001",
    "-c:v", "libx264", "-preset", "medium", "-crf", "18", "-pix_fmt", "yuv420p")

# 40 s of a TV channel: MPEG-TS with a key frame every second
Make "live.ts" @("-f", "lavfi", "-i", "testsrc2=size=640x360:rate=25:duration=40",
    "-f", "lavfi", "-i", "sine=frequency=440:sample_rate=48000:duration=40",
    "-c:v", "libx264", "-preset", "medium", "-g", "25", "-b:v", "1200k", "-pix_fmt", "yuv420p", "-c:a", "aac", "-b:a", "128k", "-f", "mpegts")

# 48 s of a speaker (a voice of Windows), a sentence every 6 seconds from the second one on: a film, and the same as a TV channel
# (not "Thank you for watching": the recognizer leaves that sentence out, as one that is often imagined in silence)
$sentences = "Good evening, and welcome to the news.", "Heavy rain has closed three bridges in the north.", "Engineers say the main road will open on Friday.",
    "The prime minister visited the area this morning.", "In sport, the national team won after a late goal.", "A small library has received ten thousand books.",
    "The weather will be warm and dry tomorrow.", "Good night, and see you again tomorrow."
$voice = Join-Path $Out "voice"
if (-not (Test-Path (Join-Path $Out "speech.ts"))) {
    Add-Type -AssemblyName System.Speech
    New-Item -ItemType Directory -Force $voice | Out-Null
    $inputs = @(); $delays = ""; $names = ""
    for ($i = 0; $i -lt $sentences.Count; $i++) {
        $file = Join-Path $voice "$i.wav"
        $say = New-Object System.Speech.Synthesis.SpeechSynthesizer
        $say.SelectVoiceByHints([System.Speech.Synthesis.VoiceGender]::NotSet, [System.Speech.Synthesis.VoiceAge]::NotSet, 0, [Globalization.CultureInfo]::GetCultureInfo("en-US"))
        $say.SetOutputToWaveFile($file); $say.Speak($sentences[$i]); $say.Dispose()
        $inputs += "-i", $file
        # the voice itself leaves a moment of silence before the first word: cut, so that every sentence starts on time
        $delays += "[$($i + 1):a]silenceremove=start_periods=1:start_threshold=-50dB,adelay=$(2000 + 6000 * $i):all=1[v$i];"; $names += "[v$i]"
    }
    Make "speech.mkv" (@("-f", "lavfi", "-i", "testsrc2=size=640x360:rate=25:duration=48") + $inputs + @("-filter_complex",
        "$delays${names}amix=inputs=$($sentences.Count):normalize=0,aresample=48000,apad=whole_dur=48[a]", "-map", "0:v", "-map", "[a]", "-t", "48",
        "-c:v", "libx264", "-preset", "medium", "-g", "75", "-b:v", "1200k", "-pix_fmt", "yuv420p", "-c:a", "aac", "-b:a", "128k"))
    Make "speech.ts" @("-i", (Join-Path $Out "speech.mkv"), "-c", "copy", "-f", "mpegts")
    Remove-Item -Recurse -Force $voice
}

# The same speech as a channel whose own caption track (CEA-608, hidden in the picture) is empty for the first 26 seconds,
# as on many real channels, and then has words.
if (-not (Test-Path (Join-Path $Out "speech-captions.ts"))) {
    Add-Type -TypeDefinition @"
using System; using System.Collections.Generic; using System.IO;
public static class TestCaptions {
    static byte Odd(int c) { int n = 0; for (int i = 0; i < 7; i++) n += c >> i & 1; return (byte)(n % 2 == 0 ? c | 128 : c); }
    static void Put(byte[][] frames, ref int at, int a, int b) { frames[at++] = new byte[] { Odd(a), Odd(b) }; }
    static void Code(byte[][] frames, ref int at, int b) { Put(frames, ref at, 0x14, b); Put(frames, ref at, 0x14, b); }
    public static void Add(string h264, string result, int rate, double first, double every, string[] lines) {
        var d = File.ReadAllBytes(h264); var frames = new byte[rate * 600][];
        for (int i = 0; i < lines.Length; i++) { // loaded out of sight, then shown at once and wiped later
            var t = lines[i].Length % 2 == 0 ? lines[i] : lines[i] + " "; int at = (int)((first + every * i) * rate) - t.Length / 2 - 6;
            Code(frames, ref at, 0x20); Code(frames, ref at, 0x2E); Code(frames, ref at, 0x70);
            for (int c = 0; c < t.Length; c += 2) Put(frames, ref at, t[c], t[c + 1]);
            Code(frames, ref at, 0x2F);
            at = (int)((first + every * i + every * 0.8) * rate) - 24; if (i == lines.Length - 1) Code(frames, ref at, 0x2C);
        }
        using (var o = File.Create(result)) {
            int from = 0, frame = 0;
            for (int i = 0; i + 4 < d.Length; i++) {
                if (d[i] != 0 || d[i + 1] != 0 || d[i + 2] != 1) continue;
                int type = d[i + 3] & 31, start = i > 0 && d[i - 1] == 0 ? i - 1 : i;
                if ((type == 1 || type == 5) && (d[i + 4] & 128) != 0) { // a picture begins: its caption bytes go in front of it
                    o.Write(d, from, start - from); from = start;
                    var two = frame < frames.Length && frames[frame] != null ? frames[frame] : new byte[] { 0x80, 0x80 }; frame++;
                    var sei = new byte[] { 0, 0, 0, 1, 6, 4, 14, 0xB5, 0, 0x31, 0x47, 0x41, 0x39, 0x34, 3, 0x41, 0xFF, 0xFC, two[0], two[1], 0xFF, 0x80 };
                    o.Write(sei, 0, sei.Length);
                }
                i += 3;
            }
            o.Write(d, from, d.Length - from);
        }
    }
}
"@
    $plain = Join-Path $Out "captions-plain.h264"; $with = Join-Path $Out "captions-with.h264"
    Make "captions-plain.h264" @("-i", (Join-Path $Out "speech.mkv"), "-an", "-c:v", "libx264", "-preset", "fast", "-bf", "0", "-g", "50", "-x264-params", "aud=0:slices=1", "-b:v", "1200k", "-f", "h264")
    [TestCaptions]::Add($plain, $with, 25, 26, 3, @("The captions begin here.", "They were missing before.", "These are the real words.", "They stay until the end.", "Nothing is shown twice."))
    Make "captions-timed.mp4" @("-framerate", "25", "-i", $with, "-c", "copy")   # a bare picture stream has no times, and sound and picture would not be mixed evenly
    $timed = Join-Path $Out "captions-timed.mp4"
    Make "speech-captions.ts" @("-i", $timed, "-i", (Join-Path $Out "speech.mkv"), "-map", "0:v", "-map", "1:a", "-c", "copy", "-f", "mpegts")
    Remove-Item $plain, $with, $timed
}

Write-Host "Test clips are in $Out"
