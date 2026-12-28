<#
  Assembles the GitHub Pages site: site/ plus the pictures it shares with the README (docs/images, docs/tour).
  build-pages.mjs then writes the pages in both languages, the guides and the sitemap (needs Node).
  With -Live the versions, sizes, dates and checksums come from GitHub's newest releases, not from site/releases.json.
  Used by .github/workflows/pages.yml and for a local preview:
    .github/scripts/build-site.ps1 -Out _site
    node .github/scripts/serve-site.mjs _site
#>
param([string]$Out = "_site", [switch]$Live)
$ErrorActionPreference = 'Stop'
$root = Resolve-Path (Join-Path $PSScriptRoot '..\..')
$dest = if ([IO.Path]::IsPathRooted($Out)) { $Out } else { Join-Path $root $Out }
# files are overwritten in place; start from an empty folder to drop files that were removed from site/
New-Item -ItemType Directory -Force $dest | Out-Null
Copy-Item (Join-Path $root 'site\*') $dest -Recurse -Force
foreach ($pair in @(@('docs\images', 'media\images'), @('docs\tour', 'media\tour'))) {
  $to = Join-Path $dest $pair[1]
  New-Item -ItemType Directory -Force $to | Out-Null
  Copy-Item (Join-Path $root "$($pair[0])\*") $to -Recurse -Force
}
if ($Live) {
  node (Join-Path $PSScriptRoot 'releases.mjs') live (Join-Path $dest 'releases.json')
  if ($LASTEXITCODE) { throw 'releases.mjs failed' }
}
node (Join-Path $PSScriptRoot 'build-pages.mjs') $dest
if ($LASTEXITCODE) { throw 'build-pages.mjs failed' }
node (Join-Path $PSScriptRoot 'check-site.mjs') $dest
if ($LASTEXITCODE) { throw 'check-site.mjs failed' }
$files = (Get-ChildItem $dest -Recurse -File).Count
Write-Host "site: $files files in $dest"
