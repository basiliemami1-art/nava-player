<#
  Downloads the pinned third-party files the build and the automated checks need, and refuses any file
  whose SHA-256 differs from the pin below.

    native\libmpv-2.dll      playback engine (shinchiro build, SourceForge mirror keeps every weekly build)
    native\d3dcompiler_47.dll  copied from this PC's System32
    native\tinyasr_native.dll  speech recognition, built here from tools\speech (needs Rust)
    tools\yt-dlp.exe, tools\qjs.exe   bundled with releases (-Tools)
    ffmpeg (on PATH)          only to make the sample clips for the checks (-Ffmpeg)
    Inno Setup 6 compiler     for the installer (-Inno); its path goes to $env:ISCC

  To move a pin: change version, URL and SHA-256 together (GitHub shows each release file's SHA-256).
  pwsh .github/scripts/fetch-deps.ps1 [-Tools] [-Ffmpeg] [-Inno] [-Cache <dir>]
#>
param(
    [switch]$Tools,
    [switch]$Ffmpeg,
    [switch]$Inno,
    [string]$Cache = (Join-Path ([IO.Path]::GetTempPath()) "nava-deps"),
    [string]$Root = (Resolve-Path (Join-Path $PSScriptRoot "..\..")).Path
)
$ErrorActionPreference = "Stop"
$ProgressPreference = "SilentlyContinue"   # Invoke-WebRequest is many times slower with the progress bar
# Works in Windows PowerShell 5.1 as well as PowerShell 7 (the CI runners)
if ($PSVersionTable.PSVersion.Major -lt 6) { [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12 }

$Pins = @{
    mpv    = @{ Url = "https://downloads.sourceforge.net/project/mpv-player-windows/libmpv/mpv-dev-x86_64-20261108-git-55d3feb45c.7z"
                Sha256 = "7c147cb7ceaba717414e782ef4398de728f679db6e86daaa8aeb175670cb7994"; File = "mpv-dev-x86_64-20261108-git-55d3feb45c.7z" }
    ytdlp  = @{ Url = "https://github.com/yt-dlp/yt-dlp/releases/download/2026.12.12/yt-dlp.exe"
                Sha256 = "4ecf269cf8d492df9a1e5c8b52658a2b531bb18cb7739045229707fa3d8c76b6"; File = "yt-dlp-2026.12.12.exe" }
    qjs    = @{ Url = "https://github.com/quickjs-ng/quickjs/releases/download/v0.18.0/qjs-windows-x86_64.exe"
                Sha256 = "ff03398d74ea6e6bd3a8e58058f7003225abcac229d7d57775b7aaae812a49c7"; File = "qjs-0.18.0.exe" }
    ffmpeg = @{ Url = "https://github.com/GyanD/codexffmpeg/releases/download/9.1/ffmpeg-9.1-essentials_build.zip"
                Sha256 = "b9bbbb3acece000cbeec994f856649354e52c773807841e78908374b24d658fd"; File = "ffmpeg-9.1-essentials_build.zip" }
    inno   = @{ Url = "https://github.com/jrsoftware/issrc/releases/download/is-6_7_4/innosetup-6.7.4.exe"
                Sha256 = "a549929319f9120716677c685535ca4671e4b937b5fdc87e2585f32d8eb30e8c"; File = "innosetup-6.7.4.exe" }
}

New-Item -ItemType Directory -Force $Cache | Out-Null

function Get-Pinned([string]$name) {
    $pin = $Pins[$name]
    $path = Join-Path $Cache $pin.File
    if ((Test-Path $path) -and (Get-FileHash $path -Algorithm SHA256).Hash -eq $pin.Sha256) {
        Write-Host "cached  $($pin.File)"
        return $path
    }
    Write-Host "fetch   $($pin.Url)"
    $partial = "$path.partial"
    for ($attempt = 1; ; $attempt++) {
        try { Invoke-WebRequest -Uri $pin.Url -OutFile $partial -UserAgent "nava-ci" -MaximumRedirection 10 -UseBasicParsing; break }
        catch { if ($attempt -ge 3) { throw }; Write-Host "  retry ($($_.Exception.Message))"; Start-Sleep -Seconds (5 * $attempt) }
    }
    $actual = (Get-FileHash $partial -Algorithm SHA256).Hash
    if ($actual -ne $pin.Sha256) {
        Remove-Item $partial -Force
        throw "SHA-256 mismatch for $($pin.File): expected $($pin.Sha256), got $actual"
    }
    Move-Item $partial $path -Force
    return $path
}

function Expand-7z([string]$archive, [string]$dest) {
    $onPath = Get-Command 7z -ErrorAction SilentlyContinue
    $sevenZip = @("$env:ProgramFiles\7-Zip\7z.exe", $(if ($onPath) { $onPath.Source })) | Where-Object { $_ -and (Test-Path $_) } | Select-Object -First 1
    if ($sevenZip) { & $sevenZip x -y "-o$dest" $archive | Out-Null }
    else { & "$env:SystemRoot\System32\tar.exe" -xf $archive -C $dest }   # bsdtar reads 7z too
    if ($LASTEXITCODE -ne 0) { throw "could not unpack $archive" }
}

# ---- native playback engine
$native = Join-Path $Root "native"
New-Item -ItemType Directory -Force $native | Out-Null
$unpack = Join-Path $Cache "mpv"
if (-not (Test-Path (Join-Path $unpack "libmpv-2.dll"))) {
    New-Item -ItemType Directory -Force $unpack | Out-Null
    Expand-7z (Get-Pinned "mpv") $unpack
}
Copy-Item (Join-Path $unpack "libmpv-2.dll") $native -Force
Copy-Item "$env:SystemRoot\System32\d3dcompiler_47.dll" $native -Force
Write-Host "native  libmpv-2.dll, d3dcompiler_47.dll -> $native"

# ---- speech recognition for "Subtitles from the sound" (its source is in the repository)
$cargo = Get-Command cargo -ErrorAction SilentlyContinue
if ($cargo) {
    $speech = Join-Path $Root "tools\speech"
    $target = Join-Path $Cache "speech-target"
    Push-Location $speech   # .cargo\config.toml there links the C runtime in
    try {
        & $cargo.Source build --release --locked --target-dir $target
        if ($LASTEXITCODE -ne 0) { throw "building tools\speech failed" }
    } finally { Pop-Location }
    Copy-Item (Join-Path $target "release\tinyasr_native.dll") $native -Force
    Write-Host "native  tinyasr_native.dll -> $native"
} else { Write-Warning "Rust (cargo) is not installed: without native\tinyasr_native.dll Nava cannot make subtitles from the sound on the PC itself." }

# ---- tools bundled with releases
if ($Tools) {
    $toolDir = Join-Path $Root "tools"
    New-Item -ItemType Directory -Force $toolDir | Out-Null
    Copy-Item (Get-Pinned "ytdlp") (Join-Path $toolDir "yt-dlp.exe") -Force
    Copy-Item (Get-Pinned "qjs") (Join-Path $toolDir "qjs.exe") -Force
    Write-Host "tools   yt-dlp.exe, qjs.exe -> $toolDir"
}

# ---- ffmpeg for the sample clips
if ($Ffmpeg) {
    $ffDir = Join-Path $Cache "ffmpeg"
    $exe = Get-ChildItem $ffDir -Recurse -Filter ffmpeg.exe -ErrorAction SilentlyContinue | Select-Object -First 1
    if (-not $exe) {
        Expand-Archive (Get-Pinned "ffmpeg") $ffDir -Force
        $exe = Get-ChildItem $ffDir -Recurse -Filter ffmpeg.exe | Select-Object -First 1
    }
    $bin = $exe.DirectoryName
    $env:PATH = "$bin;$env:PATH"
    if ($env:GITHUB_PATH) { Add-Content -Path $env:GITHUB_PATH -Value $bin }
    Write-Host "ffmpeg  $bin"
}

# ---- Inno Setup compiler (installed per user into the cache, nothing system-wide)
if ($Inno) {
    $innoDir = Join-Path $Cache "inno-6.7.4"
    $iscc = Join-Path $innoDir "ISCC.exe"
    if (-not (Test-Path $iscc)) {
        $setup = Get-Pinned "inno"
        $p = Start-Process $setup -ArgumentList "/VERYSILENT", "/SUPPRESSMSGBOXES", "/NORESTART", "/SP-", "/CURRENTUSER", "/NOICONS", "/DIR=`"$innoDir`"" -Wait -PassThru
        if ($p.ExitCode -ne 0 -or -not (Test-Path $iscc)) { throw "Inno Setup install failed ($($p.ExitCode))" }
    }
    $env:ISCC = $iscc
    if ($env:GITHUB_ENV) { Add-Content -Path $env:GITHUB_ENV -Value "ISCC=$iscc" }
    Write-Host "inno    $iscc"
}
