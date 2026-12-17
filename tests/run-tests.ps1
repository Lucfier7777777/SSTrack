# Builds SSTrack and its test helpers, runs the unit tests, and (with -E2E) the interactive end-to-end test.
# The E2E test drives the real keyboard and mouse, and temporarily uses the clipboard, so run it when you are not
# using the PC. It backs up and restores the clipboard when it finishes.
[CmdletBinding()]
param(
    [switch]$E2E,
    [switch]$SkipBuild
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)
$tests = Join-Path $root 'tests'
$fw = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$csc = Join-Path $fw 'csc.exe'

if (-not $SkipBuild) {
    & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $root 'build.ps1')
    if ($LASTEXITCODE -ne 0) { throw 'SSTrack build failed.' }
}

Write-Host 'Compiling test helpers...'
& $csc /nologo /codepage:65001 /platform:x64 /target:exe "/out:$tests\HistoryStoreTests.exe" "/r:$fw\System.Web.Extensions.dll" "/r:$fw\System.Core.dll" `
    "$tests\HistoryStoreTests.cs" "$root\src\Models.cs" "$root\src\HistoryStore.cs"
if ($LASTEXITCODE -ne 0) { throw 'HistoryStoreTests build failed.' }

& $csc /nologo /codepage:65001 /platform:x64 /target:exe "/out:$tests\WinInput.exe" "$tests\WinInput.cs"
if ($LASTEXITCODE -ne 0) { throw 'WinInput build failed.' }

& $csc /nologo /codepage:65001 /platform:x64 /target:winexe "/out:$tests\TargetApp.exe" "/r:$fw\System.Windows.Forms.dll" "/r:$fw\System.Drawing.dll" "$tests\TargetApp.cs"
if ($LASTEXITCODE -ne 0) { throw 'TargetApp build failed.' }

& $csc /nologo /codepage:65001 /platform:x64 /target:exe "/out:$tests\ClipMarked.exe" "$tests\ClipMarked.cs"
if ($LASTEXITCODE -ne 0) { throw 'ClipMarked build failed.' }

Write-Host ''
Write-Host '== Unit tests: history store =='
& "$tests\HistoryStoreTests.exe"
if ($LASTEXITCODE -ne 0) { throw 'Unit tests failed.' }

if ($E2E) {
    Write-Host ''
    Write-Host '== End-to-end test (uses keyboard + mouse for ~15 seconds) =='
    & powershell -NoProfile -ExecutionPolicy Bypass -File "$tests\e2e.ps1" -Root $root
    if ($LASTEXITCODE -ne 0) { throw 'End-to-end test failed.' }
}

Write-Host ''
Write-Host 'All requested tests passed.'
