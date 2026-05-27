<#
.SYNOPSIS
  Build TextLift in Release configuration and pack a distributable zip.

.DESCRIPTION
  Locates MSBuild, restores NuGet packages, builds Release, then assembles
  a clean folder containing only the files users actually need to run the
  app, and zips it as TextLift-<version>.zip in the repo root.

.PARAMETER Configuration
  Build configuration. Defaults to Release.

.PARAMETER Platform
  AnyCPU | x64 | x86. Defaults to AnyCPU (output runs on both architectures
  because Tesseract picks the right native DLLs at runtime).

.PARAMETER Version
  Override the version stamp on the zip filename. Defaults to the
  AssemblyVersion read from Properties/AssemblyInfo.cs.

.EXAMPLE
  .\scripts\build-release.ps1
  Builds AnyCPU/Release and emits TextLift-1.0.0.0.zip in the repo root.

.EXAMPLE
  .\scripts\build-release.ps1 -Platform x64 -Version 1.1.0
  Builds x64/Release and emits TextLift-1.1.0.zip.
#>

[CmdletBinding()]
param(
    [string]$Configuration = 'Release',
    [ValidateSet('AnyCPU','x64','x86')]
    [string]$Platform = 'AnyCPU',
    [string]$Version
)

$ErrorActionPreference = 'Stop'
$repoRoot = Resolve-Path (Join-Path $PSScriptRoot '..')
Set-Location $repoRoot

function Find-MSBuild {
    $candidates = @(
        "${env:ProgramFiles}\Microsoft Visual Studio\2022\*\MSBuild\Current\Bin\MSBuild.exe",
        "${env:ProgramFiles(x86)}\Microsoft Visual Studio\2022\*\MSBuild\Current\Bin\MSBuild.exe",
        "${env:ProgramFiles}\Microsoft Visual Studio\2019\*\MSBuild\Current\Bin\MSBuild.exe",
        "${env:ProgramFiles(x86)}\Microsoft Visual Studio\2019\*\MSBuild\Current\Bin\MSBuild.exe"
    )
    foreach ($pattern in $candidates) {
        $found = Get-ChildItem $pattern -ErrorAction SilentlyContinue | Select-Object -First 1
        if ($found) { return $found.FullName }
    }
    throw "MSBuild not found. Install Visual Studio 2019 or 2022 with the .NET desktop workload."
}

$msbuild = Find-MSBuild
Write-Host "Using MSBuild: $msbuild" -ForegroundColor DarkGray

# --- Restore + build ---
Write-Host "`nRestoring packages..." -ForegroundColor Cyan
& $msbuild 'TextLift.csproj' /t:Restore /v:minimal /nologo
if ($LASTEXITCODE -ne 0) { throw "Restore failed." }

Write-Host "`nBuilding $Configuration|$Platform..." -ForegroundColor Cyan
& $msbuild 'TextLift.csproj' "/p:Configuration=$Configuration" "/p:Platform=$Platform" /v:minimal /nologo
if ($LASTEXITCODE -ne 0) { throw "Build failed." }

# --- Locate output ---
$outRel = if ($Platform -eq 'AnyCPU') { "bin\$Configuration" } else { "bin\$Platform\$Configuration" }
$outDir = Join-Path $repoRoot $outRel
if (-not (Test-Path $outDir)) { throw "Build output not found at $outDir" }

# --- Determine version ---
if (-not $Version) {
    $asmInfo = Get-Content (Join-Path $repoRoot 'Properties\AssemblyInfo.cs') -Raw
    if ($asmInfo -match 'AssemblyVersion\("([\d\.]+)"\)') {
        $Version = $Matches[1]
    } else {
        $Version = '0.0.0'
    }
}
Write-Host "`nVersion: $Version" -ForegroundColor DarkGray

# --- Assemble release folder ---
$stage = Join-Path $repoRoot "release-staging\TextLift-$Version"
if (Test-Path $stage) { Remove-Item -Recurse -Force $stage }
New-Item -ItemType Directory -Path $stage | Out-Null

$mustCopy = @(
    'TextLift.exe',
    'TextLift.exe.config',
    'Tesseract.dll',
    'Newtonsoft.Json.dll'
)
foreach ($f in $mustCopy) {
    $src = Join-Path $outDir $f
    if (-not (Test-Path $src)) { throw "Missing required output: $src" }
    Copy-Item $src $stage
}

# Native DLLs (architecture subfolders)
foreach ($arch in 'x64','x86') {
    $archDir = Join-Path $outDir $arch
    if (Test-Path $archDir) {
        $destArch = Join-Path $stage $arch
        New-Item -ItemType Directory -Path $destArch | Out-Null
        Copy-Item (Join-Path $archDir '*.dll') $destArch
    }
}

# Drop a README pointer
$readme = @"
TextLift $Version
================
Run TextLift.exe — Settings opens automatically on first launch.
Pick OCR languages and click Download to fetch the language data.

Default hotkey: Ctrl + Shift + G

https://github.com/EakZer01/TextLift
"@
Set-Content -Path (Join-Path $stage 'README.txt') -Value $readme -Encoding utf8

# --- Zip ---
$zipPath = Join-Path $repoRoot "TextLift-$Version.zip"
if (Test-Path $zipPath) { Remove-Item -Force $zipPath }
Compress-Archive -Path "$stage\*" -DestinationPath $zipPath -CompressionLevel Optimal
Remove-Item -Recurse -Force (Join-Path $repoRoot 'release-staging')

$sizeMB = [math]::Round((Get-Item $zipPath).Length / 1MB, 2)
Write-Host "`nPackaged: $zipPath ($sizeMB MB)" -ForegroundColor Green
