# Installs Nour Corners for this Windows user, the way Nour Files is installed:
#   its own folder   %LOCALAPPDATA%\Programs\Nour Corners
#   Start menu       "Nour Corners"
#   Windows start    a Startup shortcut that starts it quietly (--background) when you sign in
#   Installed apps   listed in Settings > Apps > Installed apps, with an Uninstall button
# Your settings (%LOCALAPPDATA%\NourCorners) are kept as they are.
#   powershell -ExecutionPolicy Bypass -File .\install-nour-corners.ps1
param([string]$Source = (Join-Path $PSScriptRoot "NourCorners-new.exe"))   # what build-nour-corners.ps1 makes
$ErrorActionPreference = "Stop"

$dir       = Join-Path $env:LOCALAPPDATA "Programs\Nour Corners"
$exe       = Join-Path $dir "Nour Corners.exe"
$uninstall = Join-Path $dir "uninstall.ps1"
$programs  = Join-Path $env:APPDATA "Microsoft\Windows\Start Menu\Programs"
$startMenu = Join-Path $programs "Nour Corners.lnk"
$startup   = Join-Path $programs "Startup\Nour Corners.lnk"
$key       = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\NourCorners"
$old       = "C:\MY DOCUMENTS\Nour Corners.exe"

Write-Host ""
Write-Host "Installing Nour Corners" -ForegroundColor Cyan
if (-not (Test-Path $Source)) { throw "Can't find the program to install: $Source" }

# 1. close the running copy, so its file can be replaced
foreach ($p in @(Get-Process -Name "Nour Corners" -ErrorAction SilentlyContinue)) {
    Write-Host "  Closing the running copy (PID $($p.Id))"
    Stop-Process -Id $p.Id -Force
    $p.WaitForExit(5000) | Out-Null
}

# 2. its own folder
New-Item -ItemType Directory -Force -Path $dir | Out-Null
Copy-Item $Source $exe -Force
Write-Host "  Program:      $exe"

# 3. the uninstaller (Settings > Apps > Installed apps > Nour Corners > Uninstall runs it)
@'
# Removes Nour Corners: closes it, removes its shortcuts, its Installed apps entry and its folder.
# Your settings in %LOCALAPPDATA%\NourCorners are kept.
$ErrorActionPreference = "SilentlyContinue"
Set-Location $env:TEMP
Get-Process -Name "Nour Corners" | Stop-Process -Force
Start-Sleep -Milliseconds 800
$programs = Join-Path $env:APPDATA "Microsoft\Windows\Start Menu\Programs"
Remove-Item (Join-Path $programs "Nour Corners.lnk") -Force
Remove-Item (Join-Path $programs "Startup\Nour Corners.lnk") -Force
Remove-Item "HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\NourCorners" -Recurse -Force
Remove-Item (Join-Path $env:LOCALAPPDATA "Programs\Nour Corners") -Recurse -Force
'@ | Set-Content -Path $uninstall -Encoding UTF8

# 4. Start menu, and starting with Windows
$shell = New-Object -ComObject WScript.Shell
function New-NourShortcut([string]$path, [string]$arguments) {
    $link = $shell.CreateShortcut($path)
    $link.TargetPath = $exe
    $link.Arguments = $arguments
    $link.WorkingDirectory = $dir
    $link.IconLocation = "$exe,0"
    $link.Description = "Hot corners for Windows"
    $link.Save()
}
New-NourShortcut $startMenu ""
New-NourShortcut $startup "--background"
Write-Host "  Start menu:   Nour Corners"
Write-Host "  Starts with Windows (quietly, in the taskbar corner)"

# 5. listed in Installed apps
New-Item -Path $key -Force | Out-Null
$size = [int][Math]::Ceiling((Get-Item $exe).Length / 1KB)
$values = @{
    DisplayName          = "Nour Corners"
    DisplayVersion       = (Get-Date -Format "yyyy.M.d")
    Publisher            = "Nour"
    DisplayIcon          = "$exe,0"
    InstallLocation      = $dir
    InstallDate          = (Get-Date -Format "yyyyMMdd")
    UninstallString      = "powershell.exe -NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File `"$uninstall`""
    QuietUninstallString = "powershell.exe -NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File `"$uninstall`""
}
foreach ($name in $values.Keys) { Set-ItemProperty -Path $key -Name $name -Value $values[$name] }
foreach ($name in "NoModify", "NoRepair") { New-ItemProperty -Path $key -Name $name -Value 1 -PropertyType DWord -Force | Out-Null }
New-ItemProperty -Path $key -Name "EstimatedSize" -Value $size -PropertyType DWord -Force | Out-Null
Write-Host "  Listed in Settings > Apps > Installed apps"

# 6. the old copy in C:\MY DOCUMENTS: kept next to this script, so there is only one Nour Corners to find
if (Test-Path $old) {
    $kept = Join-Path $PSScriptRoot "NourCorners-was-in-MY-DOCUMENTS.exe"
    Move-Item $old $kept -Force
    Write-Host "  Moved the old copy out of C:\MY DOCUMENTS to $kept"
}

# 7. start it, as Windows will at sign-in
Start-Process -FilePath $exe -ArgumentList "--background" -WorkingDirectory $dir
Start-Sleep -Seconds 2
$running = Get-Process -Name "Nour Corners" -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $exe }
if ($running) { Write-Host "  Running now from its new folder (PID $($running.Id))" -ForegroundColor Green }
else { Write-Host "  It didn't start: open Nour Corners from the Start menu" -ForegroundColor Yellow }
Write-Host "Done." -ForegroundColor Cyan
