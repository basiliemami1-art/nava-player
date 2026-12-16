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

Write-Host "Test clips are in $Out"
