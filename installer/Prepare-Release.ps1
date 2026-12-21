[CmdletBinding()]
param([string]$Version)
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
if (!$Version) {
    $Version = ([xml](Get-Content -Raw (Join-Path $repo 'Viewcut.csproj'))).Project.PropertyGroup.Version
}
$release = Join-Path $repo "artifacts\Release-$Version"
New-Item -ItemType Directory -Path $release -Force | Out-Null
git -C $repo archive --format=zip --prefix="Viewcut-$Version/" -o (Join-Path $release "Viewcut-Source.zip") HEAD
if ($LASTEXITCODE) { throw "Cannot archive release source" }
$sources = @{
    'Viewcut-Setup-x64.exe' = "artifacts\Setup\Viewcut-$Version-Setup-x64.exe"
    'Viewcut-Web-Windows.exe' = 'artifacts\WebLauncher\win-x64\Viewcut.Web.exe'
}
foreach ($item in $sources.GetEnumerator()) {
    $source = Join-Path $repo $item.Value
    if (!(Test-Path -LiteralPath $source)) { throw "Missing $source" }
    Copy-Item -LiteralPath $source -Destination (Join-Path $release $item.Key) -Force
}
if (!(Test-Path -LiteralPath (Join-Path $repo 'web\ffmpeg-core.wasm'))) { throw 'Run node web/prepare-media.mjs before packaging.' }
$static = Get-ChildItem -LiteralPath (Join-Path $repo 'web') -File |
    Where-Object { $_.Extension -in '.html', '.js', '.css', '.svg', '.txt', '.wasm' }
Compress-Archive -LiteralPath ($static.FullName + @((Join-Path $repo 'LICENSE'), (Join-Path $repo 'COPYRIGHT'))) -DestinationPath (Join-Path $release 'Viewcut-Web-Static.zip') -Force
Copy-Item -LiteralPath (Join-Path $repo 'LICENSE') -Destination (Join-Path $release 'LICENSE.txt') -Force
Copy-Item -LiteralPath (Join-Path $repo 'COPYRIGHT') -Destination (Join-Path $release 'COPYRIGHT.txt') -Force
Copy-Item -LiteralPath (Join-Path $repo 'launcher\README.md') -Destination (Join-Path $release 'Web-README.txt') -Force
$hashes = Get-ChildItem -LiteralPath $release -File | Where-Object Name -ne 'SHA256SUMS.txt' | ForEach-Object {
    $hash = Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256
    "$($hash.Hash.ToLowerInvariant())  $($_.Name)"
}
[IO.File]::WriteAllLines((Join-Path $release 'SHA256SUMS.txt'), $hashes, [Text.UTF8Encoding]::new($false))
Get-ChildItem -LiteralPath $release -File | Select-Object Name, Length
