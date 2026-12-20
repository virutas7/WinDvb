<#
.SYNOPSIS
  WinDvb Windows Installer — installs WinDvb to %LOCALAPPDATA%\WinDvb and creates a Desktop shortcut.
#>
$ErrorActionPreference = 'Stop'
$installDir = Join-Path $env:LOCALAPPDATA 'WinDvb'
New-Item -ItemType Directory -Force -Path $installDir | Out-Null

# Locate or build JAR
$localJar = Join-Path $PSScriptRoot 'build\libs\WinDvb-1.0.0-all.jar'
if (-not (Test-Path $localJar)) {
    Write-Host "[WinDvb] Building WinDvb-1.0.0-all.jar..."
    Push-Location $PSScriptRoot
    & .\gradlew.bat fatJar --no-daemon
    Pop-Location
}
Copy-Item $localJar (Join-Path $installDir 'WinDvb-1.0.0-all.jar') -Force
Copy-Item (Join-Path $PSScriptRoot 'WinDvb.bat') (Join-Path $installDir 'WinDvb.bat') -Force

# Create Desktop shortcut
$ws = New-Object -ComObject WScript.Shell
$lnk = $ws.CreateShortcut((Join-Path ([Environment]::GetFolderPath('Desktop')) 'WinDvb Player.lnk'))
$lnk.TargetPath = Join-Path $installDir 'WinDvb.bat'
$lnk.WorkingDirectory = $installDir
$lnk.Description = 'WinDvb - Windows WinUSB DVB-T/T2/C TV Player'
$lnk.Save()

Write-Host ""
Write-Host "WinDvb installed to: $installDir" -ForegroundColor Green
Write-Host "Desktop shortcut created: WinDvb Player" -ForegroundColor Green
Write-Host "Remember: bind your USB DVB dongle to WinUSB using Zadig (https://zadig.akeo.ie)." -ForegroundColor Cyan
