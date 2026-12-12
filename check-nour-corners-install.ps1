# Checks the Nour Corners install, as Windows sees it.
$exe = Join-Path $env:LOCALAPPDATA "Programs\Nour Corners\Nour Corners.exe"
$programs = Join-Path $env:APPDATA "Microsoft\Windows\Start Menu\Programs"
$shell = New-Object -ComObject WScript.Shell
function Show-Check([string]$what, [bool]$ok, [string]$detail) {
    $mark = if ($ok) { "OK  " } else { "MISS" }
    Write-Host ("  [{0}] {1,-22} {2}" -f $mark, $what, $detail) -ForegroundColor $(if ($ok) { "Green" } else { "Yellow" })
}
Write-Host ""
Write-Host "Checking Nour Corners" -ForegroundColor Cyan
Show-Check "Program" (Test-Path $exe) $exe
foreach ($pair in @(@("Start menu", "Nour Corners.lnk", ""), @("Starts with Windows", "Startup\Nour Corners.lnk", "--background"))) {
    $path = Join-Path $programs $pair[1]
    if (Test-Path $path) {
        $link = $shell.CreateShortcut($path)
        Show-Check $pair[0] (($link.TargetPath -eq $exe) -and ($link.Arguments -eq $pair[2])) ("-> " + $link.TargetPath + " " + $link.Arguments)
    } else { Show-Check $pair[0] $false "no shortcut" }
}
$entry = Get-ItemProperty "HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\NourCorners" -ErrorAction SilentlyContinue
Show-Check "Installed apps entry" ($null -ne $entry) $(if ($entry) { $entry.DisplayName + " " + $entry.DisplayVersion + ", by " + $entry.Publisher } else { "" })
Show-Check "Uninstaller" (Test-Path (Join-Path $env:LOCALAPPDATA "Programs\Nour Corners\uninstall.ps1")) ""
$running = @(Get-Process -Name "Nour Corners" -ErrorAction SilentlyContinue)
Show-Check "Running" (($running.Count -eq 1) -and ($running[0].Path -eq $exe)) (($running | ForEach-Object { "PID " + $_.Id + " " + $_.Path }) -join "; ")
Show-Check "Old copy gone" (-not (Test-Path "C:\MY DOCUMENTS\Nour Corners.exe")) "C:\MY DOCUMENTS"
$settings = Join-Path $env:LOCALAPPDATA "NourCorners\settings.txt"
Show-Check "Settings kept" ((Get-Content $settings -ErrorAction SilentlyContinue) -contains "TopCentre=search") $settings
