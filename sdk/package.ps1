param([string]$Version = '1.0.0', [string]$OutputDirectory = (Join-Path $PSScriptRoot 'dist'))
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$root = Split-Path $PSScriptRoot -Parent
$binaries = Join-Path $PSScriptRoot 'dist\win-x64'
$output = [IO.Path]::GetFullPath($OutputDirectory)
$package = Join-Path $output "ComicISO-SDK-$Version-win-x64"
if (Test-Path -LiteralPath $package) { throw "Package directory already exists: $package. Choose a new output directory." }
New-Item -ItemType Directory -Force -Path $package | Out-Null
foreach ($file in @('comiciso.dll','comiciso_engine.dll','libSkiaSharp.dll','comiciso.lib','comiciso.h','render.exe','README.md','LICENSE')) {
    Copy-Item -LiteralPath (Join-Path $binaries $file) -Destination $package
}
Copy-Item -LiteralPath (Join-Path $binaries 'licenses') -Destination $package -Recurse
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'examples') -Destination $package -Recurse
$source = Join-Path $package 'source'
New-Item -ItemType Directory -Path $source | Out-Null
foreach ($folder in @('sdk','src\ComicISO.Format','src\ComicISO.Rendering','docs')) {
    $from = Join-Path $root $folder
    foreach ($file in Get-ChildItem -LiteralPath $from -File -Recurse | Where-Object { $_.FullName.Substring($from.Length) -notmatch '[\\/](bin|obj|dist|__pycache__)[\\/]' }) {
        $relative = $file.FullName.Substring($root.Length + 1)
        $target = Join-Path $source $relative
        New-Item -ItemType Directory -Force -Path (Split-Path $target -Parent) | Out-Null
        Copy-Item -LiteralPath $file.FullName -Destination $target
    }
}
$zip = Join-Path $output "ComicISO-SDK-$Version-win-x64.zip"
if (Test-Path -LiteralPath $zip) { throw "ZIP already exists: $zip" }
Compress-Archive -LiteralPath $package -DestinationPath $zip -CompressionLevel Optimal
$hash = Get-FileHash -LiteralPath $zip -Algorithm SHA256
"$($hash.Hash.ToLowerInvariant())  $([IO.Path]::GetFileName($zip))" | Set-Content -LiteralPath "$zip.sha256" -Encoding ascii
Write-Host "Package: $zip"
