# Installs SSTrack for the current user (no administrator rights needed).
#   - copies the app to D:\SSTrack\App (or %LOCALAPPDATA%\Programs\SSTrack if D: is unavailable)
#   - keeps history, screenshots and settings in D:\SSTrack\Data (or %LOCALAPPDATA%\SSTrack as fallback)
#   - migrates existing data from the old %LOCALAPPDATA% locations
#   - creates Desktop and Start Menu shortcuts
#   - registers SSTrack to start quietly when you sign in
#   - launches the app
[CmdletBinding()]
param(
    [switch]$NoLaunch,
    [switch]$NoAutoStart,
    [switch]$NoDesktopShortcut
)
$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$dist = Join-Path $root 'dist'
$sourceExe = Join-Path $dist 'SSTrack.exe'
$sourceConfig = Join-Path $dist 'SSTrack.exe.config'
if (-not (Test-Path $sourceExe)) {
    throw "SSTrack.exe was not found in $dist. Run build.ps1 first."
}

$preferredBase = 'D:\SSTrack'
$hasD = Test-Path -LiteralPath 'D:\'
if ($hasD) {
    $baseDir = $preferredBase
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

Write-Host 'Installing SSTrack...'
if (-not $hasD) { Write-Host '  D: drive not found - using the per-user folder on C: instead.' }

# Stop any running copy so the exe can be replaced.
$running = @(Get-Process -Name SSTrack -ErrorAction SilentlyContinue)
if ($running.Count -gt 0) {
    $quitVia = @($targetExe, $legacyExe, $sourceExe) | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
    if ($quitVia) { try { & $quitVia --quit | Out-Null } catch { } }
    Start-Sleep -Milliseconds 1300
    foreach ($p in @(Get-Process -Name SSTrack -ErrorAction SilentlyContinue)) {
        try { if (-not $p.WaitForExit(1200)) { Stop-Process -Id $p.Id -Force -ErrorAction SilentlyContinue } } catch { }
    }
    Start-Sleep -Milliseconds 300
}

# ---------------------------------------------------------------- program files
New-Item -ItemType Directory -Force -Path $installDir | Out-Null
Copy-Item -LiteralPath $sourceExe -Destination $targetExe -Force
if (Test-Path -LiteralPath $sourceConfig) {
    Copy-Item -LiteralPath $sourceConfig -Destination (Join-Path $installDir 'SSTrack.exe.config') -Force
}
Write-Host "  Installed to        : $installDir"

# Remove an older copy from %LOCALAPPDATA%\Programs\SSTrack once the new copy is safely in place.
if ($installDir -ne $legacyInstallDir -and (Test-Path -LiteralPath $legacyInstallDir)) {
    try {
        Remove-Item -LiteralPath $legacyInstallDir -Recurse -Force -ErrorAction Stop
        Write-Host "  Removed old copy    : $legacyInstallDir"
    } catch {
        Write-Warning "Could not remove the old program folder at $legacyInstallDir : $($_.Exception.Message)"
    }
}

# ---------------------------------------------------------------- data migration
if ($dataDir -ne $legacyDataDir -and (Test-Path -LiteralPath $legacyDataDir)) {
    New-Item -ItemType Directory -Force -Path $dataDir | Out-Null
    $migratedAny = $false
    foreach ($name in @('images', 'thumbs', 'history.json', 'settings.json')) {
        $src = Join-Path $legacyDataDir $name
        $dst = Join-Path $dataDir $name
        if ((Test-Path -LiteralPath $src) -and -not (Test-Path -LiteralPath $dst)) {
            try {
                Move-Item -LiteralPath $src -Destination $dst -Force -ErrorAction Stop
                $migratedAny = $true
            } catch {
                Write-Warning "Could not move $src to $dst : $($_.Exception.Message)"
            }
        }
    }
    if ($migratedAny) { Write-Host "  Migrated saved data : $legacyDataDir -> $dataDir" }
    $left = @(Get-ChildItem -LiteralPath $legacyDataDir -Force -ErrorAction SilentlyContinue)
    if ($left.Count -eq 0) {
        Remove-Item -LiteralPath $legacyDataDir -Force -ErrorAction SilentlyContinue
    } elseif ($migratedAny) {
        Write-Host "  Note: leftover files remain in $legacyDataDir and were not moved."
    }
}
New-Item -ItemType Directory -Force -Path $dataDir | Out-Null
Write-Host "  History folder      : $dataDir"

# ---------------------------------------------------------------- shortcuts
function New-SstrackShortcut([string]$linkPath) {
    $shell = New-Object -ComObject WScript.Shell
    $shortcut = $shell.CreateShortcut($linkPath)
    $shortcut.TargetPath = $targetExe
    $shortcut.WorkingDirectory = $installDir
    $shortcut.IconLocation = "$targetExe,0"
    $shortcut.Description = 'SSTrack - clipboard history for text and screenshots'
    $shortcut.Save()
}

$startMenuShortcut = Join-Path ([Environment]::GetFolderPath('Programs')) 'SSTrack.lnk'
New-SstrackShortcut $startMenuShortcut
Write-Host "  Start Menu shortcut : $startMenuShortcut"

if (-not $NoDesktopShortcut) {
    $desktopShortcut = Join-Path ([Environment]::GetFolderPath('Desktop')) 'SSTrack.lnk'
    New-SstrackShortcut $desktopShortcut
    Write-Host "  Desktop shortcut    : $desktopShortcut"
}

# ---------------------------------------------------------------- auto-start
$runKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
if ($NoAutoStart) {
    Remove-ItemProperty -Path $runKey -Name 'SSTrack' -ErrorAction SilentlyContinue
    Write-Host '  Start with Windows  : disabled'
} else {
    if (-not (Test-Path $runKey)) { New-Item -Path $runKey -Force | Out-Null }
    Set-ItemProperty -Path $runKey -Name 'SSTrack' -Value ('"' + $targetExe + '" --autostart')
    Write-Host '  Start with Windows  : enabled'
}

Write-Host ''
Write-Host 'SSTrack is installed. Press Ctrl+Alt+V anywhere to open your clipboard history.'

if (-not $NoLaunch) {
    Start-Process -FilePath $targetExe -WorkingDirectory $installDir
}
