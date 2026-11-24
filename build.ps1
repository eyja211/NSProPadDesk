param([switch]$Test)
$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath $PSScriptRoot
$framework = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$csc = Join-Path $framework 'csc.exe'
$speechDll = Join-Path $framework 'WPF\System.Speech.dll'
if (-not (Test-Path -LiteralPath $speechDll)) {
    Add-Type -AssemblyName System.Speech
    $speechDll = [System.Speech.Recognition.SpeechRecognitionEngine].Assembly.Location
}
$release = Join-Path $PSScriptRoot '便携版'
$null = New-Item -ItemType Directory -Path $release -Force
$program = Join-Path $release '手柄桌面.exe'
$sources = @(Get-ChildItem -LiteralPath src -Filter '*.cs' | ForEach-Object FullName)
$common = @(
    '/nologo','/platform:x64','/optimize+','/codepage:65001','/warn:4','/warnaserror+',
    '/r:System.Windows.Forms.dll','/r:System.Drawing.dll',"/r:$speechDll",
    '/resource:src/assets/mascot_idle_256.png,PadDesk.mascot_idle.png',
    '/resource:src/assets/mascot_listen_256.png,PadDesk.mascot_listen.png'
)
if ((Get-FileHash -LiteralPath 'vendor/SDL3.dll').Hash -ne '66844F10251CC1C10619ED5D8E4E3224F564900EE6D69BA87D63DE782ADDAE40') { throw 'SDL3.dll checksum mismatch' }
& $csc @common /target:winexe "/out:$program" /win32manifest:src/app.manifest /win32icon:src/app.ico @sources
if ($LASTEXITCODE) { throw 'Application build failed' }
Copy-Item -LiteralPath 'src/app.config' -Destination "$program.config" -Force
Copy-Item -LiteralPath 'vendor/SDL3.dll' -Destination $release -Force
Copy-Item -LiteralPath 'vendor/LICENSE.txt' -Destination (Join-Path $release 'SDL-LICENSE.txt') -Force
Copy-Item -LiteralPath '按键图.html' -Destination $release -Force
if ($Test) {
    $testDir = Join-Path $PSScriptRoot 'build-tests'
    $null = New-Item -ItemType Directory -Path $testDir -Force
    $runner = Join-Path $testDir 'Tests.exe'
    $tests = @(Get-ChildItem -LiteralPath tests -Filter '*.cs' | ForEach-Object FullName)
    & $csc @common /target:exe "/out:$runner" /main:PadDesk.Tests /win32manifest:src/app.manifest @sources @tests
    if ($LASTEXITCODE) { throw 'Test build failed' }
    Copy-Item -LiteralPath 'vendor/SDL3.dll' -Destination $testDir -Force
    & $runner
    if ($LASTEXITCODE) { throw 'Tests failed' }
}
Write-Host $program
