param([string]$OutputDirectory = (Join-Path $PSScriptRoot 'dist\win-x64'), [switch]$SkipEngine)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$taskRoot = Split-Path $PSScriptRoot -Parent
$taskOutput = [IO.Path]::GetFullPath($OutputDirectory)
New-Item -ItemType Directory -Force -Path $taskOutput | Out-Null
$vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer\vswhere.exe'
$vsPath = & $vswhere -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
if (!$vsPath) { throw 'Install Visual Studio Build Tools with Desktop development with C++.' }
Import-Module (Join-Path $vsPath 'Common7\Tools\Microsoft.VisualStudio.DevShell.dll')
Enter-VsDevShell -VsInstallPath $vsPath -SkipAutomaticLocation -DevCmdArguments '-arch=x64 -host_arch=x64' | Out-Null
if (!$SkipEngine) {
    & dotnet publish (Join-Path $PSScriptRoot 'engine\ComicISO.NativeEngine.csproj') -c Release -r win-x64 -o $taskOutput -p:NuGetAudit=false
    if ($LASTEXITCODE) { throw 'Native engine build failed.' }
}
$engineLib = Join-Path $PSScriptRoot 'engine\bin\Release\net10.0\win-x64\native\comiciso_engine.lib'
& cl.exe /nologo /std:c++17 /EHsc /W4 /WX /MT /LD /I (Join-Path $PSScriptRoot 'include') (Join-Path $PSScriptRoot 'native\comiciso.cpp') "/Fo$taskOutput\comiciso.obj" /link $engineLib "/OUT:$taskOutput\comiciso.dll" "/IMPLIB:$taskOutput\comiciso.lib" /INCREMENTAL:NO
if ($LASTEXITCODE) { throw 'C++ DLL build failed.' }
& cl.exe /nologo /std:c++17 /EHsc /W4 /WX /MT /I (Join-Path $PSScriptRoot 'include') (Join-Path $PSScriptRoot 'examples\render.cpp') "/Fo$taskOutput\render.obj" /link "$taskOutput\comiciso.lib" "/OUT:$taskOutput\render.exe" /INCREMENTAL:NO
if ($LASTEXITCODE) { throw 'C++ example build failed.' }
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'include\comiciso.h') -Destination $taskOutput
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'README.md'), (Join-Path $PSScriptRoot 'LICENSE') -Destination $taskOutput
$notices = Join-Path $taskOutput 'licenses'
New-Item -ItemType Directory -Force -Path $notices | Out-Null
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'licenses\dotnet-LICENSE.txt') -Destination $notices
$assets = Get-Content -Raw (Join-Path $PSScriptRoot 'engine\obj\project.assets.json') | ConvertFrom-Json
$nugetRoot = $assets.packageFolders.PSObject.Properties.Name | Select-Object -First 1
foreach ($lib in $assets.libraries.PSObject.Properties) {
    if ($lib.Name -match '^(SkiaSharp|SkiaSharp.NativeAssets.Win32|Microsoft.NETCore.App.Runtime.win-x64|Microsoft.DotNet.ILCompiler|runtime.win-x64.Microsoft.DotNet.ILCompiler)/') {
        $packagePath = Join-Path $nugetRoot $lib.Value.path
        foreach ($notice in Get-ChildItem -LiteralPath $packagePath -File | Where-Object { $_.Name -match '^(LICENSE|THIRD-PARTY-NOTICES)\.(txt|md)$' }) {
            Copy-Item -LiteralPath $notice.FullName -Destination (Join-Path $notices (($lib.Name -replace '[/\\]', '-') + '-' + $notice.Name))
        }
    }
}
Write-Host "SDK built: $taskOutput"
