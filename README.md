<p align="center">
  <img src="assets/app-preview.png" width="120" alt="SSTrack app icon — Bracket S with Signal Coral clip node">
</p>

<h1 align="center">SSTrack</h1>

A small, fast Windows clipboard history for **copied text and screenshots**. It lives in the system tray, remembers what you copy, and opens a searchable history panel with **Ctrl + Alt + V** so you can paste anything you copied earlier.

- **Normal Ctrl + V is untouched.** It keeps pasting the latest item natively, with zero added delay and no interception.
- **Ctrl + Alt + V opens SSTrack** anywhere in Windows. Pick an older text or screenshot with the **arrow keys** or the **mouse wheel**, press **Enter** (or click it), and SSTrack puts it on the clipboard and pastes it into the app you were using.
- **Drag & drop out of the panel.** Press and drag any text row or screenshot tile and drop it wherever you want—an editor, chat app, browser upload box, Explorer, document, etc. No need to paste first. The panel stays open while you drag and only closes after a successful drop, so cancelling a drag leaves everything where it was.
- **Pin anything.** Click the pin icon on a text row or screenshot tile, or press **Ctrl + P**, to keep a clip. Pinned text and screenshots move to their own **Pinned** tab, never expire, and don’t count toward the history size limit.
- **Clear button in the panel.** One click opens an inline “Clear all N items?” bar; confirm to wipe the history, or press `Esc` to go back. Screenshots appear as large picture-only tiles with no label or padding, so the panel stays narrow.
- **Everything stays on this PC.** No account, no network calls, no telemetry, no admin rights.

---

## Why Ctrl + Alt + V instead of holding Ctrl + V?

Holding Ctrl while tapping V is also how people paste repeatedly. Detecting a "hold" would mean either delaying every normal paste or popping up the history while someone is just pasting twice in a row. **Ctrl + Alt + V** is instant, deliberate, and never gets in the way of normal Ctrl + V. If you prefer a different shortcut later, the hotkey is a single constant in `src/NativeMethods.cs` and `src/App.cs`.

---

## Quick start

**From a fresh clone:** build first — no SDK or dependencies are needed, just Windows' built-in C# compiler:

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1 -Package
```

That creates `dist\SSTrack.exe` and `dist\SSTrack-1.2.0.zip`. Then continue below. If you downloaded a release zip instead, extract it first; it already contains `dist\SSTrack.exe`. Latest release: [github.com/Lucfier7777777/SSTrack/releases/latest](https://github.com/Lucfier7777777/SSTrack/releases/latest).

1. Run the installer (no administrator rights needed):

   ```powershell
   powershell -ExecutionPolicy Bypass -File .\install.ps1
   ```

   Or, if you prefer not to install anything, just run `dist\SSTrack.exe` directly (portable mode; settings and history still go to `D:\SSTrack\Data`).

2. The first launch shows a short welcome/settings window. Click **Start using SSTrack**.
3. Copy some text (`Ctrl + C`) or take a screenshot (`Win + Shift + S`, or `PrtScn` if you have it set to copy). Anything that reaches the clipboard as text or an image is captured automatically.
4. Press **Ctrl + Alt + V** in any app, choose an item, and press **Enter**. It is pasted right where your cursor was.

Installation copies the app to `D:\SSTrack\App`, keeps saved data in `D:\SSTrack\Data`, adds Desktop and Start Menu shortcuts, registers SSTrack to start quietly when you sign in, and launches it. Existing data from an older `%LOCALAPPDATA%\SSTrack` install is moved to `D:\SSTrack\Data` automatically. Use `install.ps1 -NoAutoStart` or `install.ps1 -NoDesktopShortcut` if you don't want those.

> **Drive note:** SSTrack prefers the D: drive for both the app and its saved files. If D: does not exist or is not writable when you install/run it, the installer and app fall back to `%LOCALAPPDATA%\Programs\SSTrack` and `%LOCALAPPDATA%\SSTrack` on C:.

> **Requirements:** 64-bit Windows 10 or Windows 11. SSTrack uses the .NET Framework 4.8 that ships with Windows; there is nothing else to download or install.

---

## Using the history panel

Press **Ctrl + Alt + V** (or left-click the SSTrack tray icon) to open the panel. It appears near your text cursor, or near the mouse pointer when no cursor position is available.

| Action | What it does |
| --- | --- |
| `↑` / `↓` | Move the highlight (wraps around at the ends) |
| Mouse wheel | Move the highlight — wheel up goes towards newer items, wheel down towards older items |
| `PgUp` / `PgDn`, `Home` / `End` | Jump through the list |
| `Enter` or left-click a row | Paste the highlighted item into the app you were in |
| Press and drag a text row or screenshot tile | Drag & drop that clip anywhere that accepts Windows drops. The panel stays open during the drag; it closes and promotes the item to the top only after a valid drop. Cancel the drag (`Esc` or release over a place that doesn’t accept it) and the panel stays open, unchanged. |
| `Esc` | Close the panel without pasting |
| Start typing | Search the text of your clips in the current tab. Multiple words are combined with AND; for screenshots, `screenshot`, `ss`, `image`, `png` and dimensions are searchable |
| `Ctrl + 1` / `2` / `3` / `4` | Tabs: All / Text / Screenshots / **Pinned** |
| Pin icon on a row or screenshot tile, or `Ctrl + P` | Pin or unpin the highlighted clip. Pinned clips leave All / Text / Screenshots and appear together in the **Pinned** tab (most recently pinned first). Pinned rows show a solid Signal Coral pushpin. |
| `Ctrl + Delete`, or `Del` with an empty search box | Remove the highlighted item from history (works for pinned items too) |
| `Ctrl + C` | Copy the highlighted item to the clipboard without sending Ctrl+V |
| **Clear** button (trash icon, top-right) | Clear all clipboard history after an inline confirmation. `Esc` cancels the confirmation, `Enter` (or **Clear all**) confirms it. The button is dimmed while history is empty. |

Notes:

- The panel is narrow (460 DIPs wide) and scales with Windows display scaling.
- **Screenshots are shown as large picture-only tiles: 372×210 (1.5× the previous 248×140 size), with zero padding around the picture.** The tile is exactly the size of the picture; the selection/hover outline is drawn over the image edges instead of adding a card around it. There is no “Screenshot” label, timestamp or metadata beside it. Hover a tile to see its dimensions, size and age; the text is also available to screen readers. Thumbnails are stored at up to 744×420 so the tile stays sharp on high-DPI displays, and older smaller thumbnails are regenerated automatically.
- Text clips use slim rows with a small document icon, the copied text and its character/line count.
- **Pinned tab:** pinned screenshots and pinned text share one separate place, just as screenshots and text have their own tabs. All, Text and Screenshots show only unpinned clips, so pinning an item moves it out of those lists; the pin icon sits at the right of text rows and inside the top-right corner of screenshot tiles. Pinned items never auto-expire and are not counted against the history size limit. Paste, copy and drag work the same from the Pinned tab; using a pinned item does not change its order in Pinned. Unpinning returns it to the unpinned lists.
- **Dragging:** a text row drops as plain Unicode text. A screenshot tile drops as a real `.png` file (so Explorer, chat apps, browsers and Office treat it as an image file) and also offers PNG + bitmap image data for apps that accept image drops directly. Only a copy is offered—the saved file on D: is never moved or deleted by a drop. **The panel stays open for the whole drag and only closes after a valid drop.** If you press `Esc` during the drag, release over the panel itself, or drop somewhere that doesn’t accept the data, the panel remains open and usable and the history order is unchanged.
- The panel is also a **tray menu**: right-click the tray icon for *Open history, Pause tracking, Start with Windows, Settings, Clear history, Open data folder,* and *Exit*.
- Click the green **Tracking** chip (or use the tray menu / Settings) to pause recording temporarily. While paused, copies are ignored. Pausing resets when SSTrack restarts.
- Clicking outside the panel (or switching apps) closes it. If the clear confirmation is showing, clicking a row or using the mouse wheel is ignored until you choose **Cancel** or **Clear all**; `Esc` returns to the list instead of closing the panel.

### How pasting works

When you pick an item, SSTrack:

1. Writes that text or image back to the Windows clipboard.
2. Moves it to the top of the history (so it is also what a normal `Ctrl + V` will paste next).
3. Hides the panel, returns focus to the app you were using, and sends one synthetic `Ctrl + V`.

SSTrack recognizes its own clipboard writes by clipboard sequence number, so putting an old item back on the clipboard does not create a duplicate entry.

---

## What is captured

| Copied content | Captured? | Details |
| --- | --- | --- |
| Plain / Unicode text | Yes | Up to 2,000,000 characters per clip |
| Screenshots (`Win + Shift + S`, `PrtScn` to clipboard, Snipping Tool) | Yes | Full-resolution PNG saved and a small thumbnail generated. The panel shows only the picture thumbnail; hover it for dimensions, size and age. |
| Images copied from browsers / image viewers ("Copy image") | Yes | Captured as images |
| Files or folders copied in Explorer | No | Only text and images are tracked |
| Rich HTML, Word/Excel formatting, spreadsheets | Text part only | Plain-text portion is stored; formatting is not preserved |
| Content marked private by a password manager | No | SSTrack honours both `ExcludeClipboardContentFromMonitorProcessing` and `CanIncludeInClipboardHistory = 0` |

Other behaviour:

- **Copying the same thing again** (ignoring line-ending style and surrounding whitespace for text) moves the existing entry to the top instead of creating a duplicate.
- **History size** defaults to 200 unpinned items. You can choose 50, 100, 200, 500, or 1000 in Settings. When the limit is reached, the oldest **unpinned** item and its image files are deleted automatically; pinned items are kept regardless of the limit and do not count toward it. If unpinning would go over the limit, the oldest other unpinned item is trimmed so the item you just unpinned stays visible. **Clear all** removes everything, pinned items included.
- Screenshots are images on the clipboard; **SSTrack does not include its own region-selection capture tool**. Use `Win + Shift + S` (or any screenshot tool that copies to the clipboard) and SSTrack records it automatically.

---

## Settings

Open **Settings** from the tray menu (or the welcome window on first launch). From there you can:

- Turn **Start with Windows** on or off (stored in `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`, per user).
- Choose the **history size** (50 / 100 / 200 / 500 / 1000 unpinned items; pinned items are extra and never auto-expire). The storage summary also shows how many items are pinned.
- **Pause clipboard tracking**.
- See where your data lives, **open the data folder**, or **clear history** (with a confirmation prompt).

If another app already owns the global `Ctrl + Alt + V` shortcut, SSTrack tells you with a notification and a banner in Settings. Everything else (tray icon, Settings, history) still works, and SSTrack tries to register the shortcut again the next time Settings is opened.

---

## Data and privacy

All data is stored locally on the D: drive in `D:\SSTrack\Data`:

```
D:\SSTrack\
├── App\
│   ├── SSTrack.exe
│   └── SSTrack.exe.config
└── Data\
    ├── history.json       item metadata and text clips
    ├── settings.json      history size + onboarding flag
    ├── images\*.png       full-resolution screenshots / images
    └── thumbs\*.png       small previews used by the history panel
```

If D: is unavailable or not writable, SSTrack falls back to `%LOCALAPPDATA%\SSTrack` on C: for data (and the installer uses `%LOCALAPPDATA%\Programs\SSTrack`). The Settings window always shows the folder currently in use, and the **Open folder** button opens it.

- No network code is included in the app.
- Nothing is uploaded or synced.
- Password-manager clips that use the standard Windows opt-out formats are skipped before SSTrack reads the clipboard.
- The history is stored unencrypted on your disk, like the Windows clipboard itself. Anyone with access to your Windows profile can read those files. Use **Clear history** before signing out of a shared PC if you have sensitive clips.
- `debug.log` is written only when you start SSTrack with `--debug` (or set the environment variable `SSTRACK_DEBUG=1`); it is not created during normal use.
- Portable/test runs can use a separate data folder with `--data-dir=<folder>` (or the `SSTRACK_DATA_DIR` environment variable), which is handy for trying things without touching your real history on D:.

### Uninstall

```powershell
powershell -ExecutionPolicy Bypass -File .\uninstall.ps1
```

This stops SSTrack, removes the program files in `D:\SSTrack\App`, the shortcuts, and the startup entry, and **keeps** your history in `D:\SSTrack\Data` by default. Add `-RemoveData` to delete the saved history as well (and the empty `D:\SSTrack` folder if nothing else is left there). Legacy files in `%LOCALAPPDATA%` are cleaned up too.

---

## Brand and logo

The SSTrack mark is the **Bracket S**: a rounded track shaped like an S with a single **Signal Coral clip node** at its centre. The S stands for SSTrack and for the double-S shorthand of screenshots; the two rounded brackets form the history track, and the coral square is the clip at the centre — the one you pull back. It is flat by design: no gradient, no gloss, one accent.

![SSTrack brand sheet: app icon, Bracket S construction, palette and size ladder](assets/brand-sheet.png)

| File | Purpose |
| --- | --- |
| `assets/app-icon.svg` | Primary app icon: Warm Paper Bracket S + Signal Coral node on a flat Midnight Ink tile |
| `assets/logo-mark.svg` | Free-standing mark for light backgrounds (ink + coral) |
| `assets/logo-mark-light.svg` | Free-standing mark for dark backgrounds (paper + coral) |
| `assets/app.ico`, `assets/app-preview.png` | Windows icon (16–256 px) and preview generated from the SVG |
| `assets/brand-sheet.png` | One-page identity sheet: construction, palette, wordmark and size ladder |

- **Palette:** Midnight Ink `#101B2D` · Warm Paper `#F4F0E6` · Signal Coral `#FF6A3D` (the only accent)
- **Wordmark:** Bahnschrift SemiBold; interface text stays Segoe UI Variable
- **Source of truth:** edit the SVGs, then run `python tools/make_icon.py` to regenerate the preview and `.ico` (it uses a locally installed Chrome, Edge or Brave in headless mode; set `CHROME_PATH` if needed)

---

## Known limitations

- **Elevated apps:** Windows blocks synthetic input from a normal-privilege process to apps running as administrator (Task Manager, an elevated terminal, etc.). SSTrack still copies the chosen item to the clipboard for those apps; just press `Ctrl + V` once more. Alternatively, run SSTrack as administrator if you need automatic pasting there.
- **Apps with custom paste handling:** a few games, remote-desktop clients, or terminals use a different paste shortcut (for example `Ctrl + Shift + V`). The item is on the clipboard, so use that app's own paste shortcut.
- **Drag & drop depends on the target app:** text rows offer standard Unicode text, and screenshots offer a `.png` file drop plus PNG/bitmap data. Apps that accept Windows drops (Explorer, browsers, chat apps, Office, Paint, most editors) work directly. Terminals, elevated apps, or apps that only accept a single custom format may ignore a drop—use click/`Enter` paste for those.
- **Global hotkey conflicts:** only one app can own `Ctrl + Alt + V`. SSTrack reports the conflict and remains usable from the tray.
- **Clipboard formats:** SSTrack does not capture copied files, custom app formats, or rich formatting. If a clipboard write has both text and an image (for example Excel cells or rich text), the text is captured.
- **Clipboard lock:** if another app holds the clipboard open for a long time, a copy can occasionally be missed. SSTrack retries for about a third of a second before giving up.
- **Pausing is not persistent:** restarting SSTrack resumes tracking.
- **Single user session:** single-instance behavior and the tray shortcut are per Windows session/user.
- **Mixed display scaling (multi-monitor):** SSTrack is a system-DPI-aware app. It is crisp on the display scaling that Windows uses at sign-in; on a second monitor with a different scaling factor Windows may scale the UI and positioning slightly. Single-monitor and same-scaling multi-monitor setups are unaffected.

---

## Build from source

SSTrack is a native WPF app written in C# 5 (`.NET Framework 4.x`) and built with the C# compiler that ships with Windows. There is no Visual Studio project, no .NET SDK, no Node.js, no NuGet and no third-party dependency.

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

This produces:

```
dist\SSTrack.exe          (~196 KB, single self-contained managed exe)
dist\SSTrack.exe.config
```

`build.ps1 -Package` also creates `dist\SSTrack-1.2.0.zip` containing the app, installer scripts, and this README.

### Source layout

| File | Purpose |
| --- | --- |
| `src/Program.cs` | Entry point, CLI options, single-instance mutex/events, debug log helper |
| `src/App.cs` | App controller: hotkey, clipboard listener, capture pipeline, paste orchestration, tray/window wiring |
| `src/HistoryStore.cs` | Pure data layer: `history.json`, PNG files, de-duplication, trimming, orphan cleanup, formatting |
| `src/Models.cs` | `ClipItem`, `ClipRow` view-model, `AppSettings` |
| `src/ClipboardHelper.cs` | Retrying WPF clipboard read/write and password-manager opt-out checks |
| `src/ImageHelper.cs` | PNG encoding/decoding and thumbnails |
| `src/NativeMethods.cs` | P/Invoke: hotkey, clipboard, foreground/caret, DPI, SendInput |
| `src/PopupWindow.cs` + `src/Resources/PopupView.xaml` | Floating history panel (search, filters, picture-only tiles, Clear confirmation, drag & drop, scroll, keyboard/wheel handling) |
| `src/SettingsWindow.cs` + `src/Resources/SettingsView.xaml` | Onboarding and Settings window |
| `src/TrayController.cs` | Tray icon and dark native context menu |
| `src/StartupManager.cs` | Per-user "Start with Windows" registry entry |
| `src/ViewLoader.cs` | Runtime loader for the embedded loose XAML views |
| `assets/app-icon.svg`, `assets/logo-mark*.svg`, `assets/brand-sheet.png`, `assets/app.ico`, `tools/make_icon.py` | Bracket S mark, app icon, identity sheet and reproducible icon generator |
| `build.ps1`, `install.ps1`, `uninstall.ps1` | Build and per-user install/uninstall scripts |
| `tests/` | Unit tests, interactive E2E test, test target app, input helper |

The XAML views are embedded as resources and loaded at runtime; everything else is compiled into the single exe. The icon is embedded both as the Win32 icon and as a resource for the tray.

### Tests

Run the fast, non-interactive unit tests (history store, hashing, de-duplication, trimming, persistence, corrupt-file recovery, formatting):

```powershell
powershell -ExecutionPolicy Bypass -File .\tests\run-tests.ps1 -SkipBuild
```

Run everything, including the interactive end-to-end test:

```powershell
powershell -ExecutionPolicy Bypass -File .\tests\run-tests.ps1 -E2E
```

The E2E test drives the real app, global hotkey, clipboard, popup, and paste into a test target window for text **and** images. It briefly uses the keyboard, mouse, and clipboard, so run it when you are not using the PC. The clipboard is backed up and restored at the end. Screenshots and logs from the last run are written to `tests\artifacts\`.

What the E2E test covers (121 assertions in the last run):

- app startup, hotkey registration, and capture of text, screenshots, and thumbnail files
- text/image de-duplication and privacy-excluded clipboard content (both Windows opt-out formats)
- opening the panel with `Ctrl + Alt + V`, arrow-key wrap/traversal, `Enter`, `Esc`
- normal `Ctrl + V` remaining native and not opening SSTrack
- pause/resume through the status chip while copies are ignored
- mouse-wheel selection and wrapping
- search filtering, no-match state, `Ctrl + Delete` removal
- pasting an older text clip, then focus returning to the target app and the clip being promoted
- pasting a screenshot into a second target and checking pixels
- second-instance forwarding for `--popup` and `--settings`, and the Settings window shortcut
- **drag & drop**: dragging a text row drops its Unicode text on a real drop target; dragging a screenshot tile drops an existing `.png` file (verified PNG signature, size, plus bitmap/PNG formats); a cancelled drag keeps the panel visible, foreground, and with the history order unchanged; a successful drag leaves the panel open during the drag and hides/promotes only after the drop succeeds
- the screenshot tile measures **465×262.5 physical pixels at 125% scaling = 372×210 DIPs** (1.5× the previous 248×140 tile) with no padding around the picture
- **pinning**: the pin button on a text row pins it without pasting or dragging; `Ctrl+P` pins the selected screenshot; both leave All and Screenshots and appear together in the Pinned tab (newest pin first); `Ctrl+P` unpins the text; the overlay Unpin button on the screenshot tile unpins the image; the empty Pinned state offers **Show all**, which restores all four unpinned rows
- the panel **Clear** button: inline confirmation appears without clearing yet, `Esc` cancels and keeps the panel open, **Clear all** empties the history and shows the empty state, and the button is disabled when there is nothing to clear

The unit suite currently has 175 assertions (including pin persistence, Pinned-tab ordering, trimming that exempts pinned items, and unpin protection). A separate visual-check script (`tests\extra-ui.ps1`) launches the app by itself with an empty history and with a seeded 19-item history to verify the empty state, scrollbar, PageDown/End scrolling, and long-list layouts; it only sends `PageDown`, `End`, and `Esc`. The tray menu can be inspected with the test-only `--debug-tray-menu` switch.

---

## Command-line options (for scripting/testing)

| Option | Effect |
| --- | --- |
| `--autostart` | Start quietly in the tray (used by the Windows startup entry) |
| `--popup` / `--show` | Open the history panel (also works as a second-instance signal) |
| `--settings` | Open Settings (also works as a second-instance signal) |
| `--quit` | Ask a running instance for this data folder to exit |
| `--quiet` | Don't show onboarding/welcome or auto-open the panel |
| `--data-dir=<folder>` | Use a different history folder (also gives that instance its own mutex/hotkey scope) |
| `--instance=<name>` | Override the single-instance key (testing) |
| `--no-hotkey` | Don't register the global shortcut (testing) |
| `--debug` | Write `debug.log` into the data folder |
