# Builds Nour Corners from NourCorners.cs with the .NET Framework compiler that comes with Windows.
#   .\build-nour-corners.ps1                 -> NourCorners-new.exe, then runs its self-test
#   .\build-nour-corners.ps1 -Out other.exe  -> another file name
# The Inter font (from Nour PDF, SIL Open Font License) is built into the program.
param([string]$Out = "NourCorners-new.exe")
$ErrorActionPreference = "Stop"
Set-Location -LiteralPath $PSScriptRoot
$csc = Join-Path $env:WINDIR "Microsoft.NET\Framework64\v4.0.30319\csc.exe"
& $csc /nologo /target:winexe /platform:anycpu /optimize+ /win32icon:NourCorners.ico `
    /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Core.dll /r:Microsoft.CSharp.dll `
    "/resource:NourCorners-fonts\Inter-Regular.ttf,Inter-Regular.ttf" `
    "/resource:NourCorners-fonts\Inter-Bold.ttf,Inter-Bold.ttf" `
    "/resource:NourCorners-fonts\Inter-OFL.txt,Inter-OFL.txt" `
    "/out:$Out" NourCorners.cs FingerInput.cs
if ($LASTEXITCODE -ne 0) { throw "csc failed ($LASTEXITCODE)" }
$test = Start-Process -FilePath (Join-Path $PSScriptRoot $Out) -ArgumentList "--self-test" -PassThru -Wait
$report = Get-Content (Join-Path $env:TEMP "nour-corners-selftest.txt") -Raw
"Built $Out ($((Get-Item $Out).Length) bytes). Self-test: exit $($test.ExitCode), $report"

