# Builds SSTrack.exe with the C# compiler that ships with Windows (.NET Framework 4.x).
# No Visual Studio, .NET SDK, NuGet packages or internet access are required.
param(
    [switch]$Quiet,
    [switch]$Package
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$src = Join-Path $root 'src'
$dist = Join-Path $root 'dist'
$outExe = Join-Path $dist 'SSTrack.exe'

$fw = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
$csc = Join-Path $fw 'csc.exe'
if (-not (Test-Path $csc)) {
    throw "Could not find the .NET Framework C# compiler at $csc"
}

New-Item -ItemType Directory -Force -Path $dist | Out-Null

$refs = @(
    (Join-Path $fw 'WPF\PresentationCore.dll'),
    (Join-Path $fw 'WPF\PresentationFramework.dll'),
    (Join-Path $fw 'WPF\WindowsBase.dll'),
    (Join-Path $fw 'System.Xaml.dll'),
    (Join-Path $fw 'System.Windows.Forms.dll'),
    (Join-Path $fw 'System.Drawing.dll'),
    (Join-Path $fw 'System.Web.Extensions.dll'),
    (Join-Path $fw 'System.Core.dll'),
    (Join-Path $fw 'System.Configuration.dll'),
    (Join-Path $fw 'System.Xml.dll'),
    (Join-Path $fw 'System.dll')
)
foreach ($r in $refs) {
    if (-not (Test-Path $r)) { throw "Missing framework assembly: $r" }
}

$sources = @(Get-ChildItem -Path $src -Filter '*.cs' | Sort-Object Name | ForEach-Object { $_.FullName })
$resources = @(
    "/resource:`"$(Join-Path $src 'Resources\PopupView.xaml')`",SSTrack.Resources.PopupView.xaml",
    "/resource:`"$(Join-Path $src 'Resources\SettingsView.xaml')`",SSTrack.Resources.SettingsView.xaml",
    "/resource:`"$(Join-Path $root 'assets\app.ico')`",SSTrack.Resources.app.ico"
)

$argList = @(
    '/nologo', '/target:winexe', '/platform:x64', '/optimize+', '/debug-', '/warn:4', '/codepage:65001',
    "/out:`"$outExe`"",
    "/win32icon:`"$(Join-Path $root 'assets\app.ico')`"",
    "/win32manifest:`"$(Join-Path $src 'app.manifest')`""
)
foreach ($r in $refs) { $argList += "/r:`"$r`"" }
$argList += $resources
$argList += $sources

if (-not $Quiet) { Write-Host "Compiling SSTrack..." }
$output = & $csc @argList 2>&1
if ($LASTEXITCODE -ne 0) {
    $output | ForEach-Object { Write-Host $_ }
    throw "Build failed (csc exit code $LASTEXITCODE)."
}
$warnings = @($output | Where-Object { $_ -match 'warning' })
if ($warnings.Count -gt 0 -and -not $Quiet) {
    $warnings | ForEach-Object { Write-Host "warning: $_" }
}

Copy-Item -Force (Join-Path $src 'app.config') (Join-Path $dist 'SSTrack.exe.config')

# Refresh the release zip if one is requested via -Package.
# Layout matches the repository (dist\SSTrack.exe next to install.ps1) so unzip + install.ps1 works directly.
if ($Package) {
    $zip = Join-Path $dist 'SSTrack-1.1.0.zip'
    if (Test-Path $zip) { Remove-Item -Force $zip }
    Add-Type -AssemblyName System.IO.Compression
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $archive = [System.IO.Compression.ZipFile]::Open($zip, [System.IO.Compression.ZipArchiveMode]::Create)
    try {
        $entries = @(
            @((Join-Path $dist 'SSTrack.exe'), 'dist/SSTrack.exe'),
            @((Join-Path $dist 'SSTrack.exe.config'), 'dist/SSTrack.exe.config'),
            @((Join-Path $root 'install.ps1'), 'install.ps1'),
            @((Join-Path $root 'uninstall.ps1'), 'uninstall.ps1'),
            @((Join-Path $root 'README.md'), 'README.md')
        )
        foreach ($e in $entries) {
            [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $e[0], $e[1], [System.IO.Compression.CompressionLevel]::Optimal) | Out-Null
        }
    } finally {
        $archive.Dispose()
    }
}

if (-not $Quiet) {
    $item = Get-Item $outExe
    Write-Host ("Built {0} ({1:N0} bytes)" -f $item.FullName, $item.Length)
}
