[CmdletBinding()]
param(
    [string]$Dotnet,
    [string]$Tools = (Join-Path $PSScriptRoot '.tools'),
    [string]$MediaTools,
    [string]$RestoreConfig,
    [string]$Output = (Join-Path $PSScriptRoot 'artifacts\Viewcut')
)

$ErrorActionPreference = 'Stop'
$Tools = (Resolve-Path -LiteralPath $Tools).Path
if (!$Dotnet) {
    $localSdk = Join-Path $Tools 'dotnet\dotnet.exe'
    $Dotnet = if (Test-Path -LiteralPath $localSdk) { $localSdk } else { 'dotnet' }
}

$app = Join-Path $PSScriptRoot 'Viewcut.csproj'
$Output = [IO.Path]::GetFullPath($Output)
if (!$MediaTools) { $MediaTools = Join-Path $Tools 'ffmpeg' }
$probe = Join-Path $Tools 'ffmpeg-lite\bin\ffprobe.exe'
if (!(Test-Path -LiteralPath $probe)) { $probe = Join-Path $MediaTools 'ffprobe.exe' }
$dependencies = @((Join-Path $Tools 'mpv\libmpv-2.dll'),
    (Join-Path $MediaTools 'ffmpeg.exe'), $probe)
foreach ($dependency in $dependencies) {
    if (!(Test-Path -LiteralPath $dependency)) {
        throw "Missing $dependency. See media/README.md for the required media tools."
    }
}

$encoders = & $dependencies[1] -hide_banner -encoders 2>&1 | Out-String
foreach ($encoder in 'libx264','libvpx-vp9','aac','libopus','libmp3lame','ac3') {
    if ($encoders -notmatch "\b$encoder\b") { throw "Missing FFmpeg encoder: $encoder" }
}
$restore = @($app, '-r', 'win-x64', '-p:SelfContained=true')
if ($RestoreConfig) { $restore += @('--configfile', $RestoreConfig) }
& $Dotnet restore @restore
if ($LASTEXITCODE -ne 0) { throw 'dotnet restore failed.' }
& $Dotnet publish $app -c Release -r win-x64 --self-contained true --no-restore -o $output `
    '-p:SatelliteResourceLanguages=zh-Hans%3Bzh-Hant%3Ben' -p:DebugType=None -p:DebugSymbols=false
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed.' }

foreach ($dependency in $dependencies) {
    Copy-Item -LiteralPath $dependency -Destination $output -Force
}
$ffmpegLicense = Join-Path $MediaTools 'FFmpeg-LICENSE.txt'
if (!(Test-Path -LiteralPath $ffmpegLicense)) { $ffmpegLicense = Join-Path $MediaTools 'LICENSE' }
if (Test-Path -LiteralPath $ffmpegLicense) {
    Copy-Item -LiteralPath $ffmpegLicense -Destination (Join-Path $output 'FFmpeg-LICENSE.txt') -Force
}
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'media\THIRD-PARTY-NOTICES.txt') -Destination (Join-Path $output 'Viewcut-THIRD-PARTY-NOTICES.txt') -Force
New-Item -ItemType Directory -Path (Join-Path $output 'licenses') -Force | Out-Null
Copy-Item -Path (Join-Path $PSScriptRoot 'media\licenses\*.txt') -Destination (Join-Path $output 'licenses') -Force
if (Test-Path -LiteralPath (Join-Path $PSScriptRoot 'LICENSE')) {
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'LICENSE') -Destination (Join-Path $output 'Viewcut-LICENSE.txt') -Force
}
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'COPYRIGHT') -Destination (Join-Path $output 'Viewcut-COPYRIGHT.txt') -Force
Write-Host (Join-Path $output 'Viewcut.exe')
