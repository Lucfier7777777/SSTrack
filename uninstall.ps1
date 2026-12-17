# Uninstalls SSTrack for the current user.
# Saved history in D:\SSTrack\Data is kept unless you pass -RemoveData.
[CmdletBinding()]
param(
    [switch]$RemoveData
)
$ErrorActionPreference = 'Stop'

$hasD = Test-Path -LiteralPath 'D:\'
if ($hasD) {
    $baseDir = 'D:\SSTrack'
    $installDir = Join-Path $baseDir 'App'
    $dataDir = Join-Path $baseDir 'Data'
} else {
    $baseDir = $null
    $installDir = Join-Path $env:LOCALAPPDATA 'Programs\SSTrack'
    $dataDir = Join-Path $env:LOCALAPPDATA 'SSTrack'
}
$targetExe = Join-Path $installDir 'SSTrack.exe'
$legacyInstallDir = Join-Path $env:LOCALAPPDATA 'Programs\SSTrack'
$legacyExe = Join-Path $legacyInstallDir 'SSTrack.exe'
$legacyDataDir = Join-Path $env:LOCALAPPDATA 'SSTrack'

Write-Host 'Uninstalling SSTrack...'

$quitVia = @($targetExe, $legacyExe) | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
if ($quitVia) {
    try { & $quitVia --quit | Out-Null } catch { }
    Start-Sleep -Milliseconds 1200
}
foreach ($p in @(Get-Process -Name SSTrack -ErrorAction SilentlyContinue)) {
    try { if (-not $p.WaitForExit(1200)) { Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue } } catch { }
}
Start-Sleep -Milliseconds 300

$shortcuts = @(
    (Join-Path ([Environment]::GetFolderPath('Programs')) 'SSTrack.lnk'),
    (Join-Path ([Environment]::GetFolderPath('Desktop')) 'SSTrack.lnk')
)
foreach ($s in $shortcuts) {
    if (Test-Path -LiteralPath $s) {
        Remove-Item -LiteralPath $s -Force
        Write-Host "  Removed shortcut: $s"
    }
}

Remove-ItemProperty -Path 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name 'SSTrack' -ErrorAction SilentlyContinue
Write-Host '  Removed startup entry'

foreach ($dir in @($installDir, $legacyInstallDir) | Select-Object -Unique) {
    if (Test-Path -LiteralPath $dir) {
        Remove-Item -LiteralPath $dir -Recurse -Force
        Write-Host "  Removed program files: $dir"
    }
}

if ($RemoveData) {
    foreach ($dir in @($dataDir, $legacyDataDir) | Select-Object -Unique) {
        if (Test-Path -LiteralPath $dir) {
            Remove-Item -LiteralPath $dir -Recurse -Force
            Write-Host "  Removed clipboard history: $dir"
        }
    }
} else {
    foreach ($dir in @($dataDir, $legacyDataDir) | Select-Object -Unique) {
        if (Test-Path -LiteralPath $dir) {
            Write-Host "  Clipboard history kept at: $dir (run uninstall.ps1 -RemoveData to delete it)"
        }
    }
}

# Tidy up the now-empty D:\SSTrack container.
if ($baseDir -and (Test-Path -LiteralPath $baseDir)) {
    $left = @(Get-ChildItem -LiteralPath $baseDir -Force -ErrorAction SilentlyContinue)
    if ($left.Count -eq 0) { Remove-Item -LiteralPath $baseDir -Force -ErrorAction SilentlyContinue }
}

Write-Host 'SSTrack has been uninstalled.'
