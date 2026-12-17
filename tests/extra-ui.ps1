# Extra visual checks that do not need the clipboard or a paste target:
#   - empty history state
#   - a long history (19 items) with the scrollbar, PageDown/End scrolling
# Each app launch opens the popup by itself (--popup), takes screenshots, then presses Esc.
param(
    [string]$Root = (Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path))
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes

$distExe = Join-Path $Root 'dist\SSTrack.exe'
$inputExe = Join-Path $Root 'tests\WinInput.exe'
$shotPs1 = Join-Path $Root 'tests\shot.ps1'
$artifacts = Join-Path $Root 'tests\artifacts'
New-Item -ItemType Directory -Force -Path $artifacts | Out-Null
$emptyDir = Join-Path $env:TEMP 'sstrack-extra-empty'
$longDir = Join-Path $env:TEMP 'sstrack-extra-long'
$script:appProc = $null

function Get-Debug([string]$dir) {
    $p = Join-Path $dir 'debug.log'
    if (Test-Path $p) { return (Get-Content $p -Raw -Encoding UTF8) } else { return '' }
}
function Wait-Debug([string]$dir, [string]$needle, [int]$timeoutMs = 5000) {
    $deadline = (Get-Date).AddMilliseconds($timeoutMs)
    while ((Get-Date) -lt $deadline) {
        if ((Get-Debug $dir) -like ("*" + $needle + "*")) { return $true }
        Start-Sleep -Milliseconds 80
    }
    return $false
}
function Shot([string]$name) {
    $path = Join-Path $artifacts ($name + '.png')
    & powershell -NoProfile -ExecutionPolicy Bypass -File $shotPs1 -Path $path | Out-Null
}
function Stop-App([string]$dir) {
    if ($script:appProc -and -not $script:appProc.HasExited) {
        & $distExe "--data-dir=$dir" --quit | Out-Null
        if (-not $script:appProc.WaitForExit(4000)) { Stop-Process -Id $script:appProc.Id -Force -ErrorAction SilentlyContinue }
        Start-Sleep -Milliseconds 300
    }
    $script:appProc = $null
}
function Write-Settings([string]$dir) {
    [System.IO.File]::WriteAllText((Join-Path $dir 'settings.json'), '{"MaxItems":200,"OnboardingCompleted":true}', (New-Object System.Text.UTF8Encoding($false)))
}

$failed = $false
try {
    if (Get-Process SSTrack -ErrorAction SilentlyContinue) { throw 'An SSTrack instance is already running. Quit it before running extra-ui.ps1.' }

    # ---------------------------------------------------------------- empty history
    Write-Host '== Empty history panel =='
    if (Test-Path $emptyDir) { Remove-Item -Recurse -Force $emptyDir }
    New-Item -ItemType Directory -Force -Path (Join-Path $emptyDir 'images'), (Join-Path $emptyDir 'thumbs') | Out-Null
    Write-Settings $emptyDir
    $script:appProc = Start-Process -FilePath $distExe -ArgumentList @("`"--data-dir=$emptyDir`"", '--popup', '--debug') -PassThru
    if (-not (Wait-Debug $emptyDir 'Popup opened rows=0')) { throw 'Empty popup did not open.' }
    Start-Sleep -Milliseconds 450
    Shot '10-empty-history'
    & $inputExe keys esc | Out-Null
    Start-Sleep -Milliseconds 350
    Stop-App $emptyDir
    Write-Host '  saved 10-empty-history.png'

    # ---------------------------------------------------------------- long history
    Write-Host '== Long history (19 items) =='
    if (Test-Path $longDir) { Remove-Item -Recurse -Force $longDir }
    New-Item -ItemType Directory -Force -Path (Join-Path $longDir 'images'), (Join-Path $longDir 'thumbs') | Out-Null
    Write-Settings $longDir
    $now = [long](([DateTime]::UtcNow - [DateTime]'1970-01-01T00:00:00Z').TotalMilliseconds)
    $texts = @(
        "Design review notes`n- Keep normal Ctrl+V untouched`n- Ctrl+Alt+V opens history`n- Arrow keys and mouse wheel both work",
        "https://learn.microsoft.com/windows/win32/api/winuser/nf-winuser-sendinput",
        "Meeting moved to Thursday 10:30 in Room 4B. Bring the Q4 numbers and the updated roadmap.",
        "git status && git diff --stat",
        "Thanks! I'll take a look this afternoon and get back to you with feedback.",
        "Quarterly checklist`n[x] Backup history file`n[x] Verify thumbnails`n[ ] Rotate old screenshots`n[ ] Update onboarding copy",
        "Invoice #20418`nAmount due: 1,240.00 USD`nDue date: 2026-12-30",
        "The quick brown fox jumps over the lazy dog. Pack my box with five dozen liquor jugs.",
        "Server: 10.0.4.18`nUser: deploy`nPort: 2222",
        "Reminder: renew the domain before January 12 and double-check the DNS records afterwards.",
        "SELECT id, kind, copied_at FROM clips ORDER BY copied_at DESC LIMIT 20;",
        "Coffee order for the team: two flat whites, one cortado, one green tea, and a glass of water.",
        "Release notes draft`nSSTrack 1.0`n- Clipboard history for text and screenshots`n- Tray controls`n- Search and filters",
        "Call the dentist to reschedule the appointment to next week.",
        "Photos from the weekend trip are uploaded to the shared album - pick your favourites before Friday.",
        "def parse_args(argv):`n    return [a for a in argv if a.startswith('--')]"
    )
    $items = New-Object System.Collections.ArrayList
    $offset = 0
    $imgCounter = 0
    for ($i = 0; $i -lt 19; $i++) {
        $ts = $now - ($offset * 42000)
        if ($i -eq 2 -or $i -eq 7 -or $i -eq 12) {
            $imgCounter++
            $name = "img_$imgCounter.png"
            $bmp = New-Object System.Drawing.Bitmap 640, 360
            $g = [System.Drawing.Graphics]::FromImage($bmp)
            if ($imgCounter -eq 1) {
                $g.Clear([System.Drawing.Color]::FromArgb(32, 48, 92)); $g.FillEllipse([System.Drawing.Brushes]::Orange, 60, 60, 220, 220); $g.FillRectangle([System.Drawing.Brushes]::White, 330, 110, 250, 26); $g.FillRectangle([System.Drawing.Brushes]::White, 330, 160, 180, 20)
            } elseif ($imgCounter -eq 2) {
                $g.Clear([System.Drawing.Color]::FromArgb(20, 88, 72)); $g.FillRectangle([System.Drawing.Brushes]::Gold, 40, 40, 260, 280); $g.FillRectangle([System.Drawing.Brushes]::White, 340, 70, 250, 180)
            } else {
                $g.Clear([System.Drawing.Color]::FromArgb(96, 42, 68)); $g.FillPolygon([System.Drawing.Brushes]::DeepSkyBlue, @([System.Drawing.Point]::new(0, 360), [System.Drawing.Point]::new(320, 80), [System.Drawing.Point]::new(640, 360))); $g.FillEllipse([System.Drawing.Brushes]::White, 450, 50, 90, 90)
            }
            $g.Dispose()
            $full = Join-Path $longDir ("images\" + $name)
            $thumb = Join-Path $longDir ("thumbs\" + $name)
            $bmp.Save($full, [System.Drawing.Imaging.ImageFormat]::Png)
            $tb = New-Object System.Drawing.Bitmap 320, 180
            $tg = [System.Drawing.Graphics]::FromImage($tb); $tg.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic; $tg.DrawImage($bmp, 0, 0, 320, 180); $tg.Dispose()
            $tb.Save($thumb, [System.Drawing.Imaging.ImageFormat]::Png); $tb.Dispose(); $bmp.Dispose()
            $size = (Get-Item $full).Length
            $null = $items.Add([ordered]@{ Id = ("seed_img_$imgCounter"); Kind = 'image'; Text = $null; ImageFile = "images/$name"; ThumbFile = "thumbs/$name"; Hash = ("a" * 63 + "$imgCounter"); Width = 640; Height = 360; SizeBytes = $size; CopiedAtMs = $ts; LastUsedAtMs = $ts })
        } else {
            $t = $texts[$offset % $texts.Count]
            $null = $items.Add([ordered]@{ Id = ("seed_txt_$offset"); Kind = 'text'; Text = $t; ImageFile = $null; ThumbFile = $null; Hash = ("b" * 63 + "$($offset % 10)"); Width = 0; Height = 0; SizeBytes = 0; CopiedAtMs = $ts; LastUsedAtMs = $ts })
        }
        $offset++
    }
    $json = ConvertTo-Json -InputObject @{ Version = 1; Items = @($items) } -Depth 5 -Compress
    [System.IO.File]::WriteAllText((Join-Path $longDir 'history.json'), $json, (New-Object System.Text.UTF8Encoding($false)))

    $script:appProc = Start-Process -FilePath $distExe -ArgumentList @("`"--data-dir=$longDir`"", '--popup', '--debug') -PassThru
    if (-not (Wait-Debug $longDir 'Popup opened rows=19')) { throw 'Long-history popup did not open with 19 rows.' }
    Start-Sleep -Milliseconds 500
    Shot '11-long-history-top'
    & $inputExe keys pagedown | Out-Null; Start-Sleep -Milliseconds 250
    & $inputExe keys pagedown | Out-Null; Start-Sleep -Milliseconds 350
    Shot '12-long-history-scrolled'
    & $inputExe keys end | Out-Null; Start-Sleep -Milliseconds 350
    Shot '13-long-history-end'
    if ((Get-Debug $longDir) -notmatch 'Selected index=18 of 19') { throw 'End key did not select the last row.' }
    & $inputExe keys esc | Out-Null
    Start-Sleep -Milliseconds 350
    Stop-App $longDir
    Write-Host '  saved 11-long-history-top.png, 12-long-history-scrolled.png, 13-long-history-end.png'
    Write-Host 'Extra UI checks passed.'
}
catch {
    $script:failed = $true
    Write-Host ("EXTRA UI FAILED: " + $_.Exception.Message)
    Write-Host ("  at line " + $_.InvocationInfo.ScriptLineNumber)
}
finally {
    if ($script:appProc) { try { Stop-App $emptyDir } catch { } }
    Get-Process SSTrack -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
}
if ($failed) { exit 1 }
exit 0
