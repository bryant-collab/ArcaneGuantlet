<#
.SYNOPSIS
    Exports Arcane Gauntlet for Windows x64 via Godot 4.7 (.NET) and compiles
    the Inno Setup 7 Windows installer.

.EXAMPLE
    .\installer\build_windows_release.ps1 -Version 0.1.2
#>
param(
    [string]$Version = "0.1.2",
    [string]$GodotExe = "D:\Godot_v4.7.2-stable_mono_win64\Godot_v4.7.2-stable_mono_win64_console.exe",
    [string]$IsccExe = "C:\Program Files\Inno Setup 7\ISCC.exe",
    [switch]$SkipExport
)

$ErrorActionPreference = "Stop"
$RepoRoot = Resolve-Path (Join-Path $PSScriptRoot "..")
$BuildDir = Join-Path $RepoRoot "build\windows"
$DistDir = Join-Path $RepoRoot "dist"
$ExePath = Join-Path $BuildDir "ArcaneGauntlet.exe"
$IssPath = Join-Path $PSScriptRoot "ArcaneGauntlet.iss"

if (-not $SkipExport) {
    if (-not (Test-Path $GodotExe)) {
        throw "Godot console executable not found at: $GodotExe"
    }

    Write-Host "==> Exporting Windows x64 release build ($Version)..." -ForegroundColor Cyan
    if (Test-Path $BuildDir) {
        Remove-Item -Recurse -Force $BuildDir
    }
    New-Item -ItemType Directory -Force -Path $BuildDir | Out-Null

    & $GodotExe --headless --path $RepoRoot --export-release "Windows Desktop" $ExePath
    if ($LASTEXITCODE -ne 0 -or -not (Test-Path $ExePath)) {
        throw "Godot Windows export failed (exit code: $LASTEXITCODE)."
    }
}

if (-not (Test-Path $IsccExe)) {
    throw "Inno Setup Compiler (ISCC.exe) not found at: $IsccExe"
}

Write-Host "==> Compiling Inno Setup installer (v$Version)..." -ForegroundColor Cyan
New-Item -ItemType Directory -Force -Path $DistDir | Out-Null
& $IsccExe "/DMyAppVersion=$Version" $IssPath
if ($LASTEXITCODE -ne 0) {
    throw "Inno Setup compilation failed (exit code: $LASTEXITCODE)."
}

$InstallerPath = Join-Path $DistDir "ArcaneGauntlet-Setup-$Version-win64.exe"
Write-Host "==> Done! Installer created at: $InstallerPath" -ForegroundColor Green
