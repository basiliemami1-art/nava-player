<#
  Builds a release from source, the same way on a PC and in GitHub Actions.

    -Stage publish   dotnet publish (self-contained, ReadyToRun, no PDBs, deterministic paths) into dist\app-<version>
    -Stage package   Inno Setup installer + portable ZIP + SHA256SUMS.txt from dist\app-<version>
    -Stage all       both (default)

  The two stages are separate so the program files can be code-signed in between (see release.yml).
  Needs: .NET 10 SDK, native\ and tools\ filled (fetch-deps.ps1 -Tools), ISCC on PATH or in $env:ISCC.
#>
param(
    [Parameter(Mandatory)][string]$Version,
    [ValidateSet("publish", "package", "all")][string]$Stage = "all",
    [string]$Root = (Resolve-Path (Join-Path $PSScriptRoot "..\..")).Path
)
$ErrorActionPreference = "Stop"
$Version = $Version.TrimStart("v")
if ($Version -notmatch '^\d+\.\d+\.\d+$') { throw "Version must look like 2.2.0, not '$Version'." }

# the tag, the program and the installer must agree
$csproj = Join-Path $Root "src\NavaPlayer\NavaPlayer.csproj"
$iss = Join-Path $Root "installer\NavaPlayer.iss"
$projectVersion = ([xml](Get-Content $csproj -Raw)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
$issVersion = [regex]::Match((Get-Content $iss -Raw), '#define AppVersion "([^"]+)"').Groups[1].Value
if ($projectVersion -ne $Version -or $issVersion -ne $Version) {
    throw "Version mismatch: requested $Version, NavaPlayer.csproj has $projectVersion, NavaPlayer.iss has $issVersion."
}
foreach ($required in "native\libmpv-2.dll", "native\d3dcompiler_47.dll", "native\tinyasr_native.dll", "tools\yt-dlp.exe", "tools\qjs.exe") {
    if (-not (Test-Path (Join-Path $Root $required))) { throw "Missing $required (run .github/scripts/fetch-deps.ps1 -Tools)." }
}

$dist = Join-Path $Root "dist"
$app = Join-Path $dist "app-$Version"

if ($Stage -in "publish", "all") {
    if (Test-Path $app) { Remove-Item $app -Recurse -Force }
    dotnet publish $csproj -c Release -r win-x64 --self-contained true `
        -p:PublishReadyToRun=true -p:DebugType=none -p:DebugSymbols=false -p:ContinuousIntegrationBuild=true `
        -o $app
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed" }
    $pdbs = Get-ChildItem $app -Recurse -Filter *.pdb
    if ($pdbs) { throw "Debug symbols in the release: $($pdbs.Name -join ', ')" }
    Write-Host "published $((Get-ChildItem $app -Recurse -File).Count) files to $app"
}

if ($Stage -in "package", "all") {
    if (-not (Test-Path (Join-Path $app "NavaPlayer.exe"))) { throw "Nothing published in $app" }
    $iscc = if ($env:ISCC) { $env:ISCC } else { (Get-Command ISCC.exe -ErrorAction SilentlyContinue).Source }
    if (-not $iscc) { $iscc = Join-Path $env:LOCALAPPDATA "Programs\Inno Setup 6\ISCC.exe" }
    if (-not (Test-Path $iscc)) { throw "Inno Setup compiler not found (run fetch-deps.ps1 -Inno or set `$env:ISCC)." }
    & $iscc /Q $iss
    if ($LASTEXITCODE -ne 0) { throw "ISCC failed" }
    $setup = Join-Path $dist "NavaPlayer-Setup-$Version.exe"

    # portable: one "Nava Player" folder with the program and the third-party notices
    $zip = Join-Path $dist "NavaPlayer-Portable-$Version.zip"
    $zipRoot = Join-Path ([IO.Path]::GetTempPath()) ("nava-zip-" + [guid]::NewGuid().ToString("N"))
    $folder = Join-Path $zipRoot "Nava Player"
    try {
        New-Item -ItemType Directory -Force $folder | Out-Null
        Copy-Item (Join-Path $app "*") $folder -Recurse
        Copy-Item (Join-Path $Root "installer\THIRD-PARTY-NOTICES.txt") $folder
        if (Test-Path $zip) { Remove-Item $zip -Force }
        Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem
        $archive = [IO.Compression.ZipFile]::Open($zip, [IO.Compression.ZipArchiveMode]::Create)
        try {
            foreach ($item in Get-ChildItem -LiteralPath $zipRoot -File -Recurse | Sort-Object FullName) {
                $entryName = $item.FullName.Substring($zipRoot.Length + 1).Replace('\', '/')
                [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $item.FullName, $entryName, [IO.Compression.CompressionLevel]::Optimal)
            }
        }
        finally { $archive.Dispose() }
    }
    finally { Remove-Item $zipRoot -Recurse -Force -ErrorAction SilentlyContinue }

    $sums = Join-Path $dist "SHA256SUMS-$Version.txt"
    $lines = foreach ($file in $setup, $zip) { "{0}  {1}" -f (Get-FileHash $file -Algorithm SHA256).Hash.ToLowerInvariant(), (Split-Path $file -Leaf) }
    # LF line ends, so that `sha256sum -c` also works on Linux and macOS
    [IO.File]::WriteAllText($sums, (($lines -join "`n") + "`n"))
    Get-Content $sums
}
