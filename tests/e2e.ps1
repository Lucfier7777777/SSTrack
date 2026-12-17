# End-to-end test for SSTrack. Drives the real app, global hotkey, clipboard, popup and paste target.
# Requires an interactive desktop. Backs up and restores the clipboard around the run.
param(
    [string]$Root = (Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)),
    [string]$OldTestDataDir = ''
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Windows.Forms
Add-Type -AssemblyName System.Drawing
Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes

Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class E2ENative {
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string cls, string title);
    [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
    public static IntPtr FindByTitle(string title) { return FindWindow(null, title); }
}
'@

$distExe = Join-Path $Root 'dist\SSTrack.exe'
$inputExe = Join-Path $Root 'tests\WinInput.exe'
$targetExe = Join-Path $Root 'tests\TargetApp.exe'
$markedExe = Join-Path $Root 'tests\ClipMarked.exe'
$artifacts = Join-Path $Root 'tests\artifacts'
$e2eDir = Join-Path $env:TEMP 'sstrack-e2e-data'
$seedPng = Join-Path $env:TEMP 'sstrack-e2e-seed.png'
$textLog = Join-Path $env:TEMP 'sstrack-e2e-text.log'
$imageLog = Join-Path $env:TEMP 'sstrack-e2e-image.log'
$dropLog = Join-Path $env:TEMP 'sstrack-e2e-drop.log'
$backupDir = Join-Path $env:TEMP 'sstrack-clipboard-backup'
$script:passed = 0
$script:appProc = $null
$script:targetProc = $null
$script:backup = $null
$script:currentTargetTitle = $null

if (Test-Path $artifacts) { Remove-Item -Recurse -Force $artifacts }
New-Item -ItemType Directory -Force -Path $artifacts | Out-Null
New-Item -ItemType Directory -Force -Path $backupDir | Out-Null

function Assert-True([bool]$condition, [string]$name) {
    if ($condition) { $script:passed++; Write-Host ("  ok   " + $name) }
    else { throw ("ASSERT FAILED: " + $name) }
}

function Assert-Contains([string]$haystack, [string]$needle, [string]$name) {
    Assert-True ($haystack -like ("*" + $needle + "*")) ($name + " (wanted '$needle')")
}

function Send-Keys([string]$k) { & $inputExe keys $k | Out-Null }
function Send-Type([string]$t) { & $inputExe type $t | Out-Null }
function Get-Fg() { return (& $inputExe fg) }

function Get-History() {
    $path = Join-Path $e2eDir 'history.json'
    if (-not (Test-Path $path)) { return @() }
    $h = Get-Content $path -Raw -Encoding UTF8 | ConvertFrom-Json
    return @($h.Items)
}
function History-Labels() {
    return @((Get-History) | ForEach-Object { if ($_.Kind -eq 'image') { '[img]' } else { $_.Text } })
}
function History-Order() { return ((History-Labels) -join ' | ') }

function Get-Debug() {
    $p = Join-Path $e2eDir 'debug.log'
    if (Test-Path $p) { return (Get-Content $p -Raw -Encoding UTF8) }
    return ''
}

function Copy-Text([string]$text) {
    [System.Windows.Forms.Clipboard]::SetText($text)
    Start-Sleep -Milliseconds 420
}

function Shot([string]$name) {
    $path = Join-Path $artifacts ($name + '.png')
    & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $Root 'tests\shot.ps1') -Path $path | Out-Null
    return $path
}

function Focus-Target([string]$title) {
    $ws = New-Object -ComObject WScript.Shell
    for ($i = 0; $i -lt 12; $i++) {
        if ((Get-Fg) -match [regex]::Escape($title)) { return }
        # A mouse click on a visible (topmost) window activates it even when the shell forbids SetForegroundWindow.
        $h = [E2ENative]::FindByTitle($title)
        if ($h -ne [IntPtr]::Zero) {
            $rect = New-Object E2ENative+RECT
            if ([E2ENative]::GetWindowRect($h, [ref]$rect)) {
                $cx = [int](($rect.Left + $rect.Right) / 2); $cy = [int](($rect.Top + $rect.Bottom) / 2)
                & $inputExe move $cx $cy | Out-Null
                Start-Sleep -Milliseconds 60
                & $inputExe click | Out-Null
            }
        } else {
            $ws.AppActivate($title) | Out-Null
        }
        Start-Sleep -Milliseconds 260
    }
    if (-not ((Get-Fg) -match [regex]::Escape($title))) { throw "Could not focus target window: $title" }
}

function Start-Target([string]$mode, [string]$logPath) {
    if (Test-Path $logPath) { Remove-Item -Force $logPath }
    $script:targetProc = Start-Process -FilePath $targetExe -ArgumentList @("`"$logPath`"", $mode) -PassThru
    Start-Sleep -Milliseconds 900
    $script:currentTargetTitle = "SSTrack E2E Target (" + $mode + ")"
    Focus-Target $script:currentTargetTitle
}

function Stop-Target() {
    if ($script:targetProc -and -not $script:targetProc.HasExited) {
        Stop-Process -Id $script:targetProc.Id -Force -ErrorAction SilentlyContinue
        Start-Sleep -Milliseconds 250
    }
    $script:targetProc = $null
    $script:currentTargetTitle = $null
}

function Open-Popup() {
    # Make sure the hotkey is pressed while the paste target (not some other window) is in the foreground.
    if ($script:currentTargetTitle) { Focus-Target $script:currentTargetTitle }
    $before = ((Get-Debug) -split "`n" | Where-Object { $_ -match 'Popup opened' }).Count
    Send-Keys 'ctrl+alt+v'
    $deadline = (Get-Date).AddMilliseconds(1800)
    while ((Get-Date) -lt $deadline) {
        $count = ((Get-Debug) -split "`n" | Where-Object { $_ -match 'Popup opened' }).Count
        if ($count -gt $before) { Start-Sleep -Milliseconds 220; return }
        Start-Sleep -Milliseconds 50
    }
    throw "Popup did not open (debug log did not record it)."
}

function Read-Log([string]$path) {
    if (-not (Test-Path $path)) { return '' }
    return (Get-Content $path -Raw -Encoding UTF8)
}

function Get-PopupListItems() {
    $hPopup = [E2ENative]::FindByTitle('SSTrack History')
    if ($hPopup -eq [IntPtr]::Zero) { throw 'Popup window not found for UIA.' }
    $win = [System.Windows.Automation.AutomationElement]::FromHandle($hPopup)
    $listCond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::NameProperty, 'Clipboard history')
    $listEl = $win.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $listCond)
    if (-not $listEl) { throw 'History list not found via UIA.' }
    $itemCond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::ListItem)
    return @($listEl.FindAll([System.Windows.Automation.TreeScope]::Children, $itemCond))
}

function Get-CenterFromRect($rect) {
    return @([int]($rect.X + $rect.Width / 2), [int]($rect.Y + $rect.Height / 2))
}

function Get-WindowCenterPhysical([string]$title) {
    $cond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::NameProperty, $title)
    $el = [System.Windows.Automation.AutomationElement]::RootElement.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $cond)
    if (-not $el) { throw "Window not found via UIA: $title" }
    return Get-CenterFromRect ($el.Current.BoundingRectangle)
}

function Test-HiddenOnlyAfterDragFinish([string]$kind, [string]$effect) {
    # True when the most recent drag of this kind logged "Drag finished effect=<effect>" before any "Popup hidden".
    $lines = @((Get-Debug) -split "`r?`n")
    $start = -1
    $needleStart = 'Drag started kind=' + $kind
    for ($i = 0; $i -lt $lines.Count; $i++) { if ($lines[$i].Contains($needleStart)) { $start = $i } }
    if ($start -lt 0) { return $false }
    $finish = -1; $hidden = -1
    $needleFinish = 'Drag finished effect=' + $effect
    for ($i = $start + 1; $i -lt $lines.Count; $i++) {
        if ($finish -lt 0 -and $lines[$i].Contains($needleFinish)) { $finish = $i }
        if ($hidden -lt 0 -and $lines[$i].Contains('Popup hidden')) { $hidden = $i }
    }
    return ($finish -ge 0 -and $hidden -gt $finish)
}

function Invoke-ToggleInWindow([string]$windowTitle, [string]$elementName) {
    $h = [E2ENative]::FindByTitle($windowTitle)
    if ($h -eq [IntPtr]::Zero) { throw "Window not found for UIA: $windowTitle" }
    $win = [System.Windows.Automation.AutomationElement]::FromHandle($h)
    $cond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::NameProperty, $elementName)
    $el = $win.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $cond)
    if (-not $el) { throw "UIA element not found: $elementName" }
    $pat = $el.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern)
    $pat.Invoke()
}

function Wait-TextLog([string]$expected, [int]$timeoutMs = 2000) {
    $deadline = (Get-Date).AddMilliseconds($timeoutMs)
    while ((Get-Date) -lt $deadline) {
        $v = Read-Log $textLog
        if ($v -eq $expected) { return $true }
        Start-Sleep -Milliseconds 60
    }
    return ((Read-Log $textLog) -eq $expected)
}

function Invoke-Tests {
# ---------------------------------------------------------------------------
# Setup: stop old test instance, back up clipboard, prepare assets
# ---------------------------------------------------------------------------
Write-Host '== Setup =='
if ($OldTestDataDir) {
    & $distExe "--data-dir=$OldTestDataDir" --quit | Out-Null
    Start-Sleep -Milliseconds 1000
}
if (Test-Path $e2eDir) { Remove-Item -Recurse -Force $e2eDir }
if (Test-Path $seedPng) { Remove-Item -Force $seedPng }

# Back up whatever the user currently has on the clipboard, so we can restore it at the end.
try {
    if ([System.Windows.Forms.Clipboard]::ContainsImage()) {
        $img = [System.Windows.Forms.Clipboard]::GetImage()
        if ($img) { $img.Save((Join-Path $backupDir 'clip.png'), [System.Drawing.Imaging.ImageFormat]::Png); $script:backup = 'image'; $img.Dispose() }
    }
    if (-not $script:backup -and [System.Windows.Forms.Clipboard]::ContainsText()) {
        $t = [System.Windows.Forms.Clipboard]::GetText()
        [System.IO.File]::WriteAllText((Join-Path $backupDir 'clip.txt'), $t, [System.Text.Encoding]::UTF8)
        $script:backup = 'text'
    }
} catch { $script:backup = $null }
Write-Host ("  clipboard backup: " + $(if ($script:backup) { $script:backup } else { 'none' }))

# Seed image: 320x180 with exact quadrants.
$bmp = New-Object System.Drawing.Bitmap 320, 180
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.Clear([System.Drawing.Color]::FromArgb(255, 0, 0))
$g.FillRectangle([System.Drawing.Brushes]::Lime, 160, 0, 160, 90)
$g.FillRectangle([System.Drawing.Brushes]::Blue, 0, 90, 160, 90)
$g.FillRectangle([System.Drawing.Brushes]::Yellow, 160, 90, 160, 90)
$g.Dispose()

$script:appProc = Start-Process -FilePath $distExe -ArgumentList @("`"--data-dir=$e2eDir`"", '--quiet', '--debug') -PassThru
$registered = $false
for ($i = 0; $i -lt 40; $i++) {
    Start-Sleep -Milliseconds 100
    if ((Get-Debug) -match 'Hotkey Ctrl\+Alt\+V registered') { $registered = $true; break }
}
Assert-True $registered 'app starts and registers Ctrl+Alt+V'

# ---------------------------------------------------------------------------
# Clipboard capture (text + image + de-duplication)
# ---------------------------------------------------------------------------
Write-Host '== Clipboard capture =='
Start-Target 'text' $textLog
Copy-Text 'alpha first entry'
Copy-Text 'beta second entry'
Copy-Text 'gamma third entry'
[System.Windows.Forms.Clipboard]::SetImage($bmp)
Start-Sleep -Milliseconds 600

$order = History-Order
Assert-True ($order -eq '[img] | gamma third entry | beta second entry | alpha first entry') ("captured order: " + $order)
$items = Get-History
Assert-True (@($items | Where-Object { $_.Kind -eq 'image' }).Count -eq 1) 'one image captured'
Assert-True (@($items | Where-Object { $_.Kind -eq 'text' }).Count -eq 3) 'three texts captured'
$imgItem = $items | Where-Object { $_.Kind -eq 'image' } | Select-Object -First 1
$fullImg = Join-Path $e2eDir ($imgItem.ImageFile -replace '/', '\')
$thumbImg = Join-Path $e2eDir ($imgItem.ThumbFile -replace '/', '\')
Assert-True (Test-Path $fullImg) 'full screenshot PNG saved'
Assert-True (Test-Path $thumbImg) 'thumbnail PNG saved'
Assert-True ($imgItem.Width -eq 320 -and $imgItem.Height -eq 180) 'image dimensions recorded'
$checkBmp = New-Object System.Drawing.Bitmap $fullImg
$c1 = $checkBmp.GetPixel(10, 10); $c2 = $checkBmp.GetPixel(300, 160)
Assert-True ($c1.R -eq 255 -and $c1.G -eq 0 -and $c1.B -eq 0) 'saved image pixel (10,10) is red'
Assert-True ($c2.R -eq 255 -and $c2.G -eq 255 -and $c2.B -eq 0) 'saved image pixel (300,160) is yellow'
$checkBmp.Dispose()

Copy-Text 'alpha first entry'
Assert-True ((History-Order) -eq 'alpha first entry | [img] | gamma third entry | beta second entry') 'duplicate text promoted, not duplicated'
Assert-True ((Get-History).Count -eq 4) 'history still has 4 items after duplicate'
$dbg = Get-Debug
Assert-Contains $dbg 'snapshot=image' 'debug log shows image capture'
Assert-Contains $dbg 'snapshot=text' 'debug log shows text capture'

# Privacy: clipboard content marked by a password manager must never be stored.
& $markedExe 'pm-secret-exclude' 'exclude'; Start-Sleep -Milliseconds 450
& $markedExe 'pm-secret-caninclude' 'caninclude0'; Start-Sleep -Milliseconds 450
Assert-True ((History-Order) -eq 'alpha first entry | [img] | gamma third entry | beta second entry') 'privacy-marked clipboard content not captured'
Assert-True ((Get-History).Count -eq 4) 'history count unchanged after excluded copies'
Assert-True (((Get-Debug) -split "`n" | Where-Object { $_ -match 'excluded by source app' }).Count -ge 2) 'debug log records both privacy exclusions'

# ---------------------------------------------------------------------------
# Popup: open, arrow keys, Enter, paste into target
# ---------------------------------------------------------------------------
Write-Host '== Popup, arrow keys and text paste =='
Open-Popup
Shot '01-popup-open' | Out-Null
$fg = Get-Fg
Assert-Contains $fg 'SSTrack History' 'Ctrl+Alt+V opens popup in foreground'
Assert-Contains (Get-Debug) 'Popup opened rows=4' 'popup reports 4 rows'
Send-Keys 'down'; Start-Sleep -Milliseconds 120
Send-Keys 'down'; Start-Sleep -Milliseconds 120
Send-Keys 'up'; Start-Sleep -Milliseconds 120
Send-Keys 'down'; Start-Sleep -Milliseconds 160
Send-Keys 'enter'
Assert-True (Wait-TextLog 'TEXT:gamma third entry') 'Enter pastes the chosen older text into the target app'
Start-Sleep -Milliseconds 300
Assert-Contains (Get-Fg) 'Target (text)' 'focus returns to target after paste'
Assert-True ((History-Order) -eq 'gamma third entry | alpha first entry | [img] | beta second entry') 'pasted item promoted to top'
Assert-Contains (Get-Debug) 'SendCtrlV=True' 'synthetic Ctrl+V sent'
Assert-True (-not ([E2ENative]::IsWindowVisible([E2ENative]::FindByTitle('SSTrack History')))) 'popup hidden after paste'
Assert-True ((@(Get-History | Where-Object { $_.Kind -eq 'text' }).Count) -eq 3) 'self-write did not create a duplicate item'

# Esc closes without pasting.
$before = (Read-Log $textLog)
Open-Popup
Send-Keys 'esc'; Start-Sleep -Milliseconds 300
Assert-True ((Read-Log $textLog) -eq $before) 'Esc closes popup without pasting'
Assert-Contains (Get-Fg) 'Target (text)' 'focus stays in target after Esc'

# Plain Ctrl+V still works natively and does not open SSTrack.
Copy-Text 'plain'
Send-Keys 'ctrl+v'
Assert-True (Wait-TextLog 'TEXT:gamma third entryplain') 'normal Ctrl+V pastes natively'
$dbg = Get-Debug
$openCount = ((($dbg -split "`n") | Where-Object { $_ -match 'Popup opened' }).Count)
Assert-True ($openCount -eq 2) 'normal Ctrl+V does not open the popup'

# ---------------------------------------------------------------------------
# Pause / resume tracking (driven through UI Automation on the status chip)
# ---------------------------------------------------------------------------
Write-Host '== Pause and resume tracking =='
Open-Popup
Invoke-ToggleInWindow 'SSTrack History' 'Pause or resume clipboard tracking'
Start-Sleep -Milliseconds 300
Assert-Contains (Get-Debug) 'Paused=True' 'status chip pauses tracking'
$logBeforePause = Read-Log $textLog
Copy-Text 'while paused'
Assert-True ((Get-History).Count -eq 5) 'copies made while paused are not captured'
Assert-True ((History-Order) -notmatch 'while paused') 'paused text absent from history'
Invoke-ToggleInWindow 'SSTrack History' 'Pause or resume clipboard tracking'
Start-Sleep -Milliseconds 300
Assert-Contains (Get-Debug) 'Paused=False' 'status chip resumes tracking'
Copy-Text 'plain'
Assert-True ((Get-History).Count -eq 5) 'copy after resume is captured (duplicate promoted)'
Assert-True ((History-Order) -eq 'plain | gamma third entry | alpha first entry | [img] | beta second entry') 'history order intact after pause/resume'
Send-Keys 'esc'; Start-Sleep -Milliseconds 300
Assert-Contains (Get-Fg) 'Target (text)' 'popup closed after pause/resume test'

# ---------------------------------------------------------------------------
# Mouse wheel selection
# ---------------------------------------------------------------------------
Write-Host '== Mouse wheel selection =='
# Order now: plain(0), gamma(1), alpha(2), [img](3), beta(4)
Open-Popup
$hPopup = [E2ENative]::FindByTitle('SSTrack History')
Assert-True ($hPopup -ne [IntPtr]::Zero) 'popup window found'
# Put the physical cursor at the popup centre using UIA bounds + a DPI-aware move, so this works wherever the panel lands.
$popupElWheel = [System.Windows.Automation.AutomationElement]::FromHandle($hPopup)
$popupBounds = $popupElWheel.Current.BoundingRectangle
$psCenter = Get-CenterFromRect $popupBounds
& $inputExe movephys $psCenter[0] $psCenter[1] | Out-Null
Start-Sleep -Milliseconds 120
# Wheel up at the top wraps to the last item (beta), wheel down twice -> plain -> gamma.
& $inputExe wheel 120 | Out-Null; Start-Sleep -Milliseconds 180
& $inputExe wheel -120 | Out-Null; Start-Sleep -Milliseconds 180
& $inputExe wheel -120 | Out-Null; Start-Sleep -Milliseconds 180
Send-Keys 'enter'
Assert-True (Wait-TextLog 'TEXT:gamma third entryplaingamma third entry') 'mouse wheel selects an item and Enter pastes it'
Start-Sleep -Milliseconds 250
Assert-True ((History-Order) -eq 'gamma third entry | plain | alpha first entry | [img] | beta second entry') 'wheel-pasted item promoted to top'
$dbg = Get-Debug
Assert-Contains $dbg 'Mouse wheel notch dir=-1' 'wheel up moves to newer item'
Assert-Contains $dbg 'Mouse wheel notch dir=1' 'wheel down moves to older item'

# ---------------------------------------------------------------------------
# Search, no matches, and Delete removal
# ---------------------------------------------------------------------------
Write-Host '== Search and remove =='
Open-Popup
Send-Type 'beta'
Start-Sleep -Milliseconds 300
Shot '02-popup-search-beta' | Out-Null
Send-Keys 'enter'
Assert-True (Wait-TextLog 'TEXT:gamma third entryplaingamma third entrybeta second entry') 'search filters history and Enter pastes the match'
Start-Sleep -Milliseconds 250

Open-Popup
Send-Type 'zzzz'
Start-Sleep -Milliseconds 300
Shot '03-popup-no-matches' | Out-Null
$logBefore = Read-Log $textLog
Send-Keys 'enter'; Start-Sleep -Milliseconds 200
Assert-True ((Read-Log $textLog) -eq $logBefore) 'Enter with no matches does nothing'
Send-Keys 'esc'; Start-Sleep -Milliseconds 250

Open-Popup
Send-Type 'alpha'
Start-Sleep -Milliseconds 250
Send-Keys 'ctrl+delete'
Start-Sleep -Milliseconds 350
Assert-True ((History-Order) -notmatch 'alpha first entry') 'Ctrl+Delete removes the selected item'
Assert-True ((Get-History).Count -eq 4) 'history has 4 items after removal'
Send-Keys 'esc'; Start-Sleep -Milliseconds 250
Assert-Contains (Get-Fg) 'Target (text)' 'popup closed after removal test'

# ---------------------------------------------------------------------------
# Image paste
# ---------------------------------------------------------------------------
Write-Host '== Image paste =='
Stop-Target
Start-Target 'image' $imageLog
# History order: beta, gamma, plain, [img]
Open-Popup
Send-Keys 'ctrl+3'
Start-Sleep -Milliseconds 300
Shot '04-popup-screenshots-filter' | Out-Null
Send-Keys 'enter'
Start-Sleep -Milliseconds 700
$ilog = Read-Log $imageLog
Assert-True ($ilog -eq 'IMAGE:320x180:p1=255,0,0,A255:p2=255,255,0,A255') ("image pasted into target: " + $ilog)
Assert-Contains (Get-Fg) 'Target (image)' 'focus returns to image target'
Assert-True (-not ([E2ENative]::IsWindowVisible([E2ENative]::FindByTitle('SSTrack History')))) 'popup hidden after image paste'
Assert-True ((History-Order) -eq '[img] | beta second entry | gamma third entry | plain') 'pasted screenshot promoted to top'
Shot '05-target-after-image-paste' | Out-Null

# ---------------------------------------------------------------------------
# Second-instance forwarding + settings window shortcut
# ---------------------------------------------------------------------------
Write-Host '== Single instance and settings =='
$p2 = Start-Process -FilePath $distExe -ArgumentList @("`"--data-dir=$e2eDir`"", '--popup') -PassThru
Start-Sleep -Milliseconds 900
Assert-True $p2.HasExited 'second instance exits after forwarding --popup'
$hPopup = [E2ENative]::FindByTitle('SSTrack History')
Assert-True (($hPopup -ne [IntPtr]::Zero) -and [E2ENative]::IsWindowVisible($hPopup)) 'running app opens popup for second instance'
Assert-Contains (Get-Fg) 'SSTrack History' 'popup is foreground for forwarded request'
Send-Keys 'esc'; Start-Sleep -Milliseconds 300

$p3 = Start-Process -FilePath $distExe -ArgumentList @("`"--data-dir=$e2eDir`"", '--settings') -PassThru
Start-Sleep -Milliseconds 1000
Assert-True $p3.HasExited 'second instance exits after forwarding --settings'
Shot '06-settings-window' | Out-Null
Assert-Contains (Get-Fg) 'SSTrack Settings' 'settings window opens in foreground'
Send-Keys 'esc'; Start-Sleep -Milliseconds 350
Assert-Contains (Get-Fg) 'Target (image)' 'Esc closes settings and returns to target'
Assert-True (-not ([E2ENative]::IsWindowVisible([E2ENative]::FindByTitle('SSTrack Settings')))) 'settings window hidden after Esc'

# ---------------------------------------------------------------------------
# Drag & drop: drag a text row and a screenshot tile out of the panel onto a drop target
# ---------------------------------------------------------------------------
Write-Host '== Drag and drop =='
# History order at this point: [img], beta, gamma, plain (4 items). Switch to the drop target app.
Stop-Target
Start-Target 'drop' $dropLog
Open-Popup
$rowsUia = @(Get-PopupListItems)
Assert-True ($rowsUia.Count -eq 4) 'popup exposes four draggable rows via UIA'
$dropCenter = Get-WindowCenterPhysical 'SSTrack E2E Target (drop)'

# 1) Cancel a drag inside the panel: the panel must STAY open, nothing dropped, nothing reordered.
$srcText = Get-CenterFromRect ($rowsUia[1].Current.BoundingRectangle)
$popupEl = [System.Windows.Automation.AutomationElement]::FromHandle([E2ENative]::FindByTitle('SSTrack History'))
$popupRect = $popupEl.Current.BoundingRectangle
$cancelEnd = @([int]($popupRect.X + $popupRect.Width - 35), [int]($srcText[1]))
& $inputExe dragphys $srcText[0] $srcText[1] $cancelEnd[0] $cancelEnd[1] 16 150 | Out-Null
Start-Sleep -Milliseconds 600
$dbgCancel = Get-Debug
Assert-True ($dbgCancel -match 'Drag finished effect=None') 'cancelled text drag reports no drop effect'
Assert-Contains $dbgCancel 'Drag cancelled; panel kept open' 'cancelled drag keeps the panel open'
Assert-True (-not ((Read-Log $dropLog) -match 'DROP\|')) 'cancelled drag drops nothing on the target'
Assert-True ([E2ENative]::IsWindowVisible([E2ENative]::FindByTitle('SSTrack History'))) 'popup is still visible after cancelling the drag'
Assert-Contains (Get-Fg) 'SSTrack History' 'popup is still foreground and usable after cancelling the drag'
Assert-True ((History-Order) -eq '[img] | beta second entry | gamma third entry | plain') 'history order unchanged after cancelled drag'
$cancelLines = @((Get-Debug) -split "`r?`n")
$lastNone = -1
for ($i = 0; $i -lt $cancelLines.Count; $i++) { if ($cancelLines[$i].Contains('Drag finished effect=None')) { $lastNone = $i } }
$hiddenAfterCancel = 0
if ($lastNone -ge 0) { for ($i = $lastNone + 1; $i -lt $cancelLines.Count; $i++) { if ($cancelLines[$i].Contains('Popup hidden')) { $hiddenAfterCancel++ } } }
Assert-True ($hiddenAfterCancel -eq 0) 'popup was never hidden during or after the cancelled drag'
$rowsAfterCancel = @(Get-PopupListItems)
Assert-True ($rowsAfterCancel.Count -eq 4) 'all rows are still listed after cancelling the drag'

# 2) Now drag the same beta text row onto the drop target. The panel must stay open during the drag and close after the drop.
$srcText = Get-CenterFromRect ($rowsAfterCancel[1].Current.BoundingRectangle)
& $inputExe dragphys $srcText[0] $srcText[1] $dropCenter[0] $dropCenter[1] 28 220 | Out-Null
Start-Sleep -Milliseconds 650
$dropContent = Read-Log $dropLog
Assert-Contains $dropContent 'DROP|UnicodeText=beta second entry' 'dragging a text row drops its text on the target'
Assert-Contains (Get-Debug) 'Drag started kind=text' 'drag started for the text row'
Assert-True (Test-HiddenOnlyAfterDragFinish 'text' 'Copy') 'panel stays open during the text drag and only hides after the successful drop'
Assert-True (-not ([E2ENative]::IsWindowVisible([E2ENative]::FindByTitle('SSTrack History')))) 'popup hidden after text drag succeeds'
Assert-True ((History-Order) -eq 'beta second entry | [img] | gamma third entry | plain') 'text item promoted to top after a successful drop'

# 3) Drag the screenshot tile (now row index 1) onto the drop target.
Open-Popup
$rowsUia = @(Get-PopupListItems)
Assert-True ($rowsUia[1].Current.Name -like 'Screenshot 320 by 180*') 'second row is the screenshot tile after promotion'
$imgRect = $rowsUia[1].Current.BoundingRectangle
Assert-True ([Math]::Abs($imgRect.Width - 465) -le 3 -and [Math]::Abs($imgRect.Height - 262.5) -le 3) ("screenshot tile is 1.5x the 248x140 picture-only tile (372x210 DIPs = 465x262.5 physical at 125%): " + $imgRect.Width + "x" + $imgRect.Height)
$srcImg = Get-CenterFromRect ($imgRect)
$dropCenter = Get-WindowCenterPhysical 'SSTrack E2E Target (drop)'
& $inputExe dragphys $srcImg[0] $srcImg[1] $dropCenter[0] $dropCenter[1] 28 240 | Out-Null
Start-Sleep -Milliseconds 750
$dropContent = Read-Log $dropLog
Assert-Contains $dropContent '|FileDrop=1:' 'dragging a screenshot tile drops a file path on the target'
Assert-Contains $dropContent ':exists=True:' 'dropped screenshot file exists at drop time'
Assert-Contains $dropContent ':png=True' 'dropped screenshot file is a PNG'
Assert-Contains $dropContent '.png' 'dropped file has a .png name'
Assert-True (Test-HiddenOnlyAfterDragFinish 'image' 'Copy') 'panel stays open during the screenshot drag and only hides after the successful drop'
Assert-True (-not ([E2ENative]::IsWindowVisible([E2ENative]::FindByTitle('SSTrack History')))) 'popup hidden after screenshot drag succeeds'
Assert-True ((History-Order) -eq '[img] | beta second entry | gamma third entry | plain') 'screenshot promoted to top after a successful drop'
Copy-Item -Force $dropLog (Join-Path $artifacts 'drop-log.txt') -ErrorAction SilentlyContinue

# ---------------------------------------------------------------------------
# Pinning: pin button / Ctrl+P, separate Pinned tab, unpin, empty Pinned state
# ---------------------------------------------------------------------------
Write-Host '== Pinning and the Pinned tab =='
Open-Popup
$rowsUia = @(Get-PopupListItems)
Assert-True ($rowsUia.Count -eq 4) 'all four items are unpinned before the Pin test'
Assert-True ($rowsUia[0].Current.Name -like 'Screenshot 320 by 180*') 'first All row is the screenshot before pinning'
Assert-True ($rowsUia[1].Current.Name -like 'beta second entry*') 'second All row is the beta text before pinning'

# Pin the beta text with its row pin button (mouse/UIA path, not Ctrl+P).
$pinCond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::NameProperty, 'Pin (Ctrl+P)')
$pinBtn = $rowsUia[1].FindFirst([System.Windows.Automation.TreeScope]::Descendants, $pinCond)
Assert-True ($pinBtn -ne $null) 'text row exposes a Pin (Ctrl+P) button'
$pinBtn.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
Start-Sleep -Milliseconds 450
$dbgPin = Get-Debug
Assert-Contains $dbgPin 'Pin button clicked' 'pin button click is routed to the pin handler'
Assert-Contains $dbgPin 'Pin toggled' 'pin toggle is logged'
Assert-Contains $dbgPin 'pinned=True' 'item pin state becomes true'
Assert-True ([E2ENative]::IsWindowVisible([E2ENative]::FindByTitle('SSTrack History'))) 'popup stays open after pinning with the button'
Assert-Contains (Get-Fg) 'SSTrack History' 'pin button click does not paste (popup stays foreground)'
$betaItem = Get-History | Where-Object { $_.Text -eq 'beta second entry' } | Select-Object -First 1
Assert-True ($betaItem.Pinned -eq $true -and [long]$betaItem.PinnedAtMs -gt 0) 'pinned text stored with Pinned=true and a timestamp'
$rowsUia = @(Get-PopupListItems)
Assert-True ($rowsUia.Count -eq 3) 'pinned text leaves the All tab'
Assert-True (-not ($rowsUia | Where-Object { $_.Current.Name -like 'beta second entry*' })) 'beta is no longer listed in All'
Assert-True ($rowsUia[0].Current.Name -like 'Screenshot 320 by 180*') 'screenshot is now the top All row'

# The screenshot is selected at the top; Ctrl+P pins it too.
Send-Keys 'ctrl+p'
Start-Sleep -Milliseconds 450
$imgItem = Get-History | Where-Object { $_.Kind -eq 'image' } | Select-Object -First 1
Assert-True ($imgItem.Pinned -eq $true -and [long]$imgItem.PinnedAtMs -gt 0) 'Ctrl+P pins the selected screenshot'
$rowsUia = @(Get-PopupListItems)
Assert-True ($rowsUia.Count -eq 2) 'pinned screenshot also leaves the All tab'
Shot '09-all-after-pinning' | Out-Null

# Screenshots tab excludes pinned screenshots.
Send-Keys 'ctrl+3'; Start-Sleep -Milliseconds 300
$rowsUia = @(Get-PopupListItems)
Assert-True ($rowsUia.Count -eq 0) 'Screenshots tab excludes the pinned screenshot'
# Pinned tab lists both pinned kinds, most recently pinned first.
Send-Keys 'ctrl+4'; Start-Sleep -Milliseconds 350
$rowsUia = @(Get-PopupListItems)
Assert-True ($rowsUia.Count -eq 2) 'Pinned tab lists pinned screenshot and pinned text together'
Assert-True ($rowsUia[0].Current.Name -like 'Screenshot 320 by 180*') 'most recently pinned item (screenshot) is first in Pinned'
Assert-True ($rowsUia[1].Current.Name -like 'beta second entry*') 'older pinned text follows in Pinned'
Shot '10-pinned-tab' | Out-Null

# Unpin the text from inside the Pinned tab with Ctrl+P.
Send-Keys 'down'; Start-Sleep -Milliseconds 150
Send-Keys 'ctrl+p'; Start-Sleep -Milliseconds 450
$betaItem = Get-History | Where-Object { $_.Text -eq 'beta second entry' } | Select-Object -First 1
Assert-True ($betaItem.Pinned -eq $false -and [long]$betaItem.PinnedAtMs -eq 0) 'Ctrl+P inside Pinned unpins the selected text and clears its timestamp'
$rowsUia = @(Get-PopupListItems)
Assert-True ($rowsUia.Count -eq 1 -and $rowsUia[0].Current.Name -like 'Screenshot 320 by 180*') 'Pinned tab keeps only the still-pinned screenshot'

# Unpin the screenshot using the overlay pin button inside its tile.
$unpinCond = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::NameProperty, 'Unpin (Ctrl+P)')
$unpinBtn = $rowsUia[0].FindFirst([System.Windows.Automation.TreeScope]::Descendants, $unpinCond)
Assert-True ($unpinBtn -ne $null) 'pinned screenshot tile exposes an Unpin (Ctrl+P) overlay button'
$unpinBtn.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
Start-Sleep -Milliseconds 450
$imgItem = Get-History | Where-Object { $_.Kind -eq 'image' } | Select-Object -First 1
Assert-True ($imgItem.Pinned -eq $false) 'overlay pin button unpins the screenshot'
$rowsUia = @(Get-PopupListItems)
Assert-True ($rowsUia.Count -eq 0) 'Pinned tab is empty after unpinning everything'
Assert-True ([E2ENative]::IsWindowVisible([E2ENative]::FindByTitle('SSTrack History'))) 'popup stays open on the empty Pinned tab'

# "Show all" in the empty Pinned state returns to All with every clip unpinned.
Invoke-ToggleInWindow 'SSTrack History' 'Show all'
Start-Sleep -Milliseconds 350
$rowsUia = @(Get-PopupListItems)
Assert-True ($rowsUia.Count -eq 4) 'Show all returns to All with all four unpinned rows'
Assert-True (@(Get-History | Where-Object { $_.Pinned }).Count -eq 0) 'no items remain pinned before the Clear test'
Send-Keys 'esc'; Start-Sleep -Milliseconds 300
Assert-Contains (Get-Fg) 'Target (drop)' 'popup closed after the Pin tests'

# ---------------------------------------------------------------------------
# Clear button in the panel: confirm bar, Esc cancels, confirm clears everything
# ---------------------------------------------------------------------------
Write-Host '== Clear button and confirmation =='
# History order at this point: [img], beta, gamma, plain (4 items)
Assert-True ((Get-History).Count -eq 4) 'history has 4 items before the Clear test'
Open-Popup
Invoke-ToggleInWindow 'SSTrack History' 'Clear clipboard history'
Start-Sleep -Milliseconds 350
Assert-Contains (Get-Debug) 'Clear confirmation shown count=4' 'Clear button asks for confirmation first'
Assert-True ((Get-History).Count -eq 4) 'showing the confirmation does not clear anything yet'
Shot '07-clear-confirm' | Out-Null
Send-Keys 'esc'; Start-Sleep -Milliseconds 350
Assert-Contains (Get-Debug) 'Clear cancelled' 'Esc cancels the clear confirmation'
Assert-True ([E2ENative]::IsWindowVisible([E2ENative]::FindByTitle('SSTrack History'))) 'Esc during confirmation leaves the popup open'
Assert-Contains (Get-Fg) 'SSTrack History' 'popup remains foreground after cancelling clear'
Assert-True ((Get-History).Count -eq 4) 'history is intact after cancelling clear'

Invoke-ToggleInWindow 'SSTrack History' 'Clear clipboard history'
Start-Sleep -Milliseconds 250
Invoke-ToggleInWindow 'SSTrack History' 'Confirm clear clipboard history'
Start-Sleep -Milliseconds 600
Assert-Contains (Get-Debug) 'Clear all confirmed' 'confirm button clears the clipboard history'
Assert-True ((Get-History).Count -eq 0) 'history is empty after Clear'
Assert-True ([E2ENative]::IsWindowVisible([E2ENative]::FindByTitle('SSTrack History'))) 'popup stays open on the empty state after Clear'
Assert-Contains (Get-Fg) 'SSTrack History' 'popup stays foreground after Clear'
Shot '08-after-clear' | Out-Null
$hClear = [E2ENative]::FindByTitle('SSTrack History')
$winClear = [System.Windows.Automation.AutomationElement]::FromHandle($hClear)
$condClear = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::NameProperty, 'Clear clipboard history')
$clearEl = $winClear.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $condClear)
Assert-True ($clearEl -ne $null -and -not $clearEl.Current.IsEnabled) 'Clear button is disabled when history is empty'
Send-Keys 'esc'; Start-Sleep -Milliseconds 350
Assert-True (-not ([E2ENative]::IsWindowVisible([E2ENative]::FindByTitle('SSTrack History')))) 'Esc closes the empty popup after Clear'
Assert-Contains (Get-Fg) 'Target (drop)' 'focus returns to target after the Clear test'

Write-Host ''
Write-Host ("E2E assertions passed: " + $script:passed)
} # end Invoke-Tests

# ---------------------------------------------------------------------------
# Run + guaranteed cleanup
# ---------------------------------------------------------------------------
$script:testFailed = $false
try {
    Invoke-Tests
} catch {
    $script:testFailed = $true
    Write-Host ("E2E FAILED: " + $_.Exception.Message)
    Write-Host ("  at line " + $_.InvocationInfo.ScriptLineNumber + ": " + $_.InvocationInfo.Line.Trim())
}

try { Stop-Target } catch { }
try {
    if ($script:appProc -and -not $script:appProc.HasExited) {
        & $distExe "--data-dir=$e2eDir" --quit | Out-Null
        Start-Sleep -Milliseconds 900
        if (-not $script:appProc.HasExited) { Stop-Process -Id $script:appProc.Id -Force -ErrorAction SilentlyContinue }
    }
} catch { }
# Make sure no SSTrack from this test remains.
Get-Process SSTrack -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $distExe } | Stop-Process -Force -ErrorAction SilentlyContinue
try {
    if ($script:backup -eq 'image') {
        $orig = New-Object System.Drawing.Bitmap (Join-Path $backupDir 'clip.png')
        [System.Windows.Forms.Clipboard]::SetImage($orig)
        $orig.Dispose()
    } elseif ($script:backup -eq 'text') {
        $origText = [System.IO.File]::ReadAllText((Join-Path $backupDir 'clip.txt'), [System.Text.Encoding]::UTF8)
        [System.Windows.Forms.Clipboard]::SetText($origText)
    }
} catch { }
try {
    Copy-Item -Force (Join-Path $e2eDir 'debug.log') (Join-Path $artifacts 'debug.log') -ErrorAction SilentlyContinue
    Copy-Item -Force (Join-Path $e2eDir 'history.json') (Join-Path $artifacts 'history.json') -ErrorAction SilentlyContinue
} catch { }

if ($script:testFailed) { exit 1 }
Write-Host ("E2E PASSED (" + $script:passed + " assertions). Artifacts: " + $artifacts)
exit 0
