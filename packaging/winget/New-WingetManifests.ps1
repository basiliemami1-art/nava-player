<#
  Writes the three winget manifests (schema 1.28.0) for one release of Nava Player:
    manifests/n/Nava/NavaPlayer/<version>/Nava.NavaPlayer{,.installer,.locale.en-US}.yaml
  The first version has to be submitted to microsoft/winget-pkgs by hand (see docs/RELEASING.md);
  after that, .github/workflows/winget.yml submits each new release automatically.

  pwsh packaging/winget/New-WingetManifests.ps1 -Version 2.2.0 -InstallerSha256 <hash> [-Out dist/winget]
#>
param(
    [Parameter(Mandatory)][string]$Version,
    [Parameter(Mandatory)][ValidatePattern('^[0-9A-Fa-f]{64}$')][string]$InstallerSha256,
    [string]$Out = "dist/winget",
    [string]$ReleaseDate = (Get-Date -Format "yyyy-MM-dd")
)
$ErrorActionPreference = "Stop"
$Version = $Version.TrimStart("v")
$id = "Nava.NavaPlayer"
$repo = "https://github.com/basiliemami1-art/nava-player"
$schema = "1.28.0"
$productCode = "{6C9D2B1E-4A7F-4B53-9E2A-5D1F8C3B7A10}_is1"   # Inno Setup: AppId + "_is1"
$url = "$repo/releases/download/v$Version/NavaPlayer-Setup-$Version.exe"
$sha = $InstallerSha256.ToUpperInvariant()
$extensions = "3gp ac3 aac ape asf avi divx dts flac flv m2ts m3u m3u8 m4a m4v mka mkv mov mp3 mp4 mpeg mpg mts ogg ogv opus rmvb ts vob wav webm wma wmv".Split(" ")

$dir = Join-Path $Out "manifests/n/Nava/NavaPlayer/$Version"
New-Item -ItemType Directory -Force $dir | Out-Null
function Write-Manifest([string]$name, [string]$text) {
    # winget-pkgs expects UTF-8 without BOM and LF line ends
    [IO.File]::WriteAllText((Join-Path $dir $name), ($text -replace "`r`n", "`n"), [Text.UTF8Encoding]::new($false))
}

Write-Manifest "$id.yaml" @"
# yaml-language-server: `$schema=https://aka.ms/winget-manifest.version.$schema.schema.json

PackageIdentifier: $id
PackageVersion: $Version
DefaultLocale: en-US
ManifestType: version
ManifestVersion: $schema

"@

$ext = ($extensions | ForEach-Object { "- $_" }) -join "`n"
Write-Manifest "$id.installer.yaml" @"
# yaml-language-server: `$schema=https://aka.ms/winget-manifest.installer.$schema.schema.json

PackageIdentifier: $id
PackageVersion: $Version
MinimumOSVersion: 10.0.17763.0
InstallerType: inno
InstallModes:
- interactive
- silent
- silentWithProgress
UpgradeBehavior: install
FileExtensions:
$ext
ProductCode: '$productCode'
ReleaseDate: $ReleaseDate
AppsAndFeaturesEntries:
- DisplayName: Nava Player
  Publisher: Nava
  ProductCode: '$productCode'
Installers:
- Architecture: x64
  Scope: user
  InstallerUrl: $url
  InstallerSha256: $sha
  InstallerSwitches:
    Custom: /CURRENTUSER
- Architecture: x64
  Scope: machine
  InstallerUrl: $url
  InstallerSha256: $sha
  InstallerSwitches:
    Custom: /ALLUSERS
  ElevationRequirement: elevatesSelf
ManifestType: installer
ManifestVersion: $schema

"@

Write-Manifest "$id.locale.en-US.yaml" @"
# yaml-language-server: `$schema=https://aka.ms/winget-manifest.defaultLocale.$schema.schema.json

PackageIdentifier: $id
PackageVersion: $Version
PackageLocale: en-US
Publisher: Nava
PublisherUrl: https://github.com/basiliemami1-art
PublisherSupportUrl: $repo/issues
PrivacyUrl: https://basiliemami1-art.github.io/nava-player/privacy/
PackageName: Nava Player
PackageUrl: $repo
License: GPL-3.0
LicenseUrl: $repo/blob/main/LICENSE
ShortDescription: Media player with YouTube, live TV and smart subtitles in your language.
Description: |-
  Nava Player plays local files, online links, YouTube and IPTV with mpv's picture quality,
  and can find, translate and show subtitles in 20 languages. English and Persian interface.
Moniker: nava
Tags:
- media-player
- video-player
- mpv
- subtitles
- youtube
- iptv
- persian
ReleaseNotesUrl: $repo/releases/tag/v$Version
ManifestType: defaultLocale
ManifestVersion: $schema

"@

Write-Host "winget manifests for $Version -> $dir"
