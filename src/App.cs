using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace SSTrack
{
    /// <summary>Application controller: clipboard capture, hotkey, tray, popup and persistence wiring.</summary>
    public sealed class SSTrackApp : Application
    {
        // 2x the displayed 372x210 screenshot tile, so thumbnails stay sharp up to 200% display scaling.
        private const int ThumbMaxWidth = 744;
        private const int ThumbMaxHeight = 420;

        private readonly AppStartupOptions _options;
        private readonly uint _ownPid;
        private HwndSource _messageSource;
        private IntPtr _hwnd;
        private DispatcherTimer _clipboardTimer;
        private DispatcherTimer _pasteTimerA;
        private DispatcherTimer _pasteTimerB;
        private IntPtr _pendingPasteTarget;
        private long _ignoreClipboardSequence;
        private bool _clipboardListenerRegistered;
        private int _captureRetries;

        private IntPtr _lastExternalHwnd = IntPtr.Zero;
        private NativeMethods.WinEventDelegate _foregroundDelegate;
        private IntPtr _foregroundHook = IntPtr.Zero;

        private PopupWindow _popup;
        private SettingsWindow _settingsWindow;
        private TrayController _tray;
        private bool _hotkeyRegistered;
        private bool _hotkeyFailureReported;
        private bool _cleanedUp;

        public HistoryStore Store { get; private set; }
        public ImageSource AppIconSource { get; private set; }
        public bool IsPaused { get; private set; }
        public bool IsExiting { get; private set; }
        public bool HotkeyRegistered { get { return _hotkeyRegistered; } }

        public event Action HistoryChanged;
        public event Action PauseChanged;

        public SSTrackApp(AppStartupOptions options, string dataDir)
        {
            _options = options;
            _ownPid = NativeMethods.GetCurrentProcessId();
            ShutdownMode = ShutdownMode.OnExplicitShutdown;

            Store = new HistoryStore(dataDir);
            Store.Load();
        }

        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            try
            {
                Initialize();
            }
            catch (Exception ex)
            {
                IsExiting = true;
                MessageBox.Show("SSTrack couldn't start.\n\n" + ex.Message, "SSTrack", MessageBoxButton.OK, MessageBoxImage.Error);
                Cleanup();
                Shutdown(1);
            }
        }

        private void Initialize()
        {
            AppIconSource = LoadAppIconSource();
            UpgradeThumbnailsIfNeeded();

            _clipboardTimer = new DispatcherTimer(DispatcherPriority.Background);
            _clipboardTimer.Interval = TimeSpan.FromMilliseconds(140);
            _clipboardTimer.Tick += OnClipboardTimerTick;

            _pasteTimerA = new DispatcherTimer(DispatcherPriority.Send);
            _pasteTimerA.Interval = TimeSpan.FromMilliseconds(55);
            _pasteTimerA.Tick += OnPasteTimerA;
            _pasteTimerB = new DispatcherTimer(DispatcherPriority.Send);
            _pasteTimerB.Interval = TimeSpan.FromMilliseconds(45);
            _pasteTimerB.Tick += OnPasteTimerB;

            CreateMessageWindow();
            CreateForegroundTracker();

            _popup = new PopupWindow(this);
            _settingsWindow = new SettingsWindow(this);
            _tray = new TrayController(this);

            if (!_options.NoHotkey) EnsureHotkey();
            if (!_clipboardListenerRegistered)
            {
                ShowBalloon("SSTrack", "Clipboard monitoring couldn't be started. Try restarting SSTrack.");
            }
            else if (!_options.NoHotkey && !_hotkeyRegistered)
            {
                ReportHotkeyFailureOnce();
            }

            bool firstRun = !Store.Settings.OnboardingCompleted;
            if (_options.ShowSettings || (firstRun && !_options.AutoStart && !_options.Quiet))
            {
                ShowSettings(firstRun);
            }

            if (_options.ShowPopup && !_options.AutoStart && !_options.Quiet)
            {
                Dispatcher.BeginInvoke(new Action(delegate { ShowPopupFromExternal(); }), DispatcherPriority.ApplicationIdle);
            }

            if (_options.DebugTrayMenu)
            {
                Dispatcher.BeginInvoke(new Action(delegate { if (_tray != null) _tray.ShowMenuForDebug(1120, 360); }), DispatcherPriority.ApplicationIdle);
            }
        }

        /// <summary>
        /// Older versions stored 320x200 thumbnails. With the larger 372x210 picture tile those look soft, so any
        /// thumbnail smaller than the new target (min(full image size, 744x420)) is regenerated once from the full PNG.
        /// </summary>
        private void UpgradeThumbnailsIfNeeded()
        {
            int upgraded = 0;
            foreach (ClipItem item in Store.Items)
            {
                if (!item.IsImage || item.Width <= 0 || item.Height <= 0) continue;
                if (string.IsNullOrEmpty(item.ThumbFile)) continue;
                string fullPath = Store.ImagePath(item);
                string thumbPath = Store.ResolvePath(item.ThumbFile);
                if (string.IsNullOrEmpty(fullPath) || string.IsNullOrEmpty(thumbPath)) continue;
                if (!File.Exists(fullPath) || !File.Exists(thumbPath)) continue;
                try
                {
                    int desiredW = Math.Min(item.Width, ThumbMaxWidth);
                    int desiredH = Math.Min(item.Height, ThumbMaxHeight);
                    int currentW, currentH;
                    using (FileStream fs = File.OpenRead(thumbPath))
                    {
                        BitmapDecoder decoder = BitmapDecoder.Create(fs, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad);
                        if (decoder.Frames.Count == 0) continue;
                        currentW = decoder.Frames[0].PixelWidth;
                        currentH = decoder.Frames[0].PixelHeight;
                    }
                    if (currentW >= desiredW && currentH >= desiredH) continue;

                    byte[] fullBytes = File.ReadAllBytes(fullPath);
                    BitmapImage full = ImageHelper.LoadFromBytes(fullBytes, 0);
                    byte[] newThumb = ImageHelper.MakeThumbnailPng(full, fullBytes, ThumbMaxWidth, ThumbMaxHeight);
                    File.WriteAllBytes(thumbPath, newThumb);
                    upgraded++;
                }
                catch (Exception)
                {
                    // A missing or corrupt thumbnail is not fatal: the popup falls back to the full image file.
                }
            }
            if (upgraded > 0) Diag.Log("Upgraded thumbnails to higher resolution: " + upgraded);
        }

        private static ImageSource LoadAppIconSource()
        {
            try
            {
                Assembly asm = Assembly.GetExecutingAssembly();
                using (Stream stream = asm.GetManifestResourceStream("SSTrack.Resources.app.ico"))
                {
                    if (stream != null)
                    {
                        using (System.Drawing.Icon icon = new System.Drawing.Icon(stream))
                        {
                            BitmapSource src = Imaging.CreateBitmapSourceFromHIcon(icon.Handle, Int32Rect.Empty,
                                BitmapSizeOptions.FromWidthAndHeight(64, 64));
                            src.Freeze();
                            return src;
                        }
                    }
                }
            }
            catch (Exception) { }
            return null;
        }

        // ------------------------------------------------------------------
        // Native message window, hotkey, clipboard listener, foreground tracking
        // ------------------------------------------------------------------

        private void CreateMessageWindow()
        {
            HwndSourceParameters p = new HwndSourceParameters("SSTrackMessageWindow");
            p.WindowStyle = unchecked((int)0x80000000); // WS_POPUP, never shown
            p.Width = 0;
            p.Height = 0;
            p.PositionX = -32000;
            p.PositionY = -32000;
            _messageSource = new HwndSource(p);
            _hwnd = _messageSource.Handle;
            _messageSource.AddHook(WndProc);
            _clipboardListenerRegistered = NativeMethods.AddClipboardFormatListener(_hwnd);
        }

        public bool EnsureHotkey()
        {
            if (_hotkeyRegistered) return true;
            if (_hwnd == IntPtr.Zero) return false;
            _hotkeyRegistered = NativeMethods.RegisterHotKey(_hwnd, NativeMethods.HOTKEY_ID,
                NativeMethods.MOD_CONTROL | NativeMethods.MOD_ALT | NativeMethods.MOD_NOREPEAT, NativeMethods.VK_V);
            if (_hotkeyRegistered)
            {
                _hotkeyFailureReported = false;
                Diag.Log("Hotkey Ctrl+Alt+V registered");
            }
            else
            {
                Diag.Log("Hotkey registration FAILED, win32 error=" + System.Runtime.InteropServices.Marshal.GetLastWin32Error());
            }
            return _hotkeyRegistered;
        }

        private void ReportHotkeyFailureOnce()
        {
            if (_hotkeyFailureReported) return;
            _hotkeyFailureReported = true;
            Dispatcher.BeginInvoke(new Action(delegate
            {
                ShowBalloon("SSTrack shortcut unavailable", "Ctrl+Alt+V is already in use by another app. Click the SSTrack tray icon to open your history.");
            }), DispatcherPriority.ApplicationIdle);
        }

        private void CreateForegroundTracker()
        {
            IntPtr fg = NativeMethods.GetForegroundWindow();
            if (NativeMethods.IsExternalAppWindow(fg, _ownPid)) _lastExternalHwnd = fg;
            _foregroundDelegate = OnForegroundChanged;
            _foregroundHook = NativeMethods.SetWinEventHook(NativeMethods.EVENT_SYSTEM_FOREGROUND,
                NativeMethods.EVENT_SYSTEM_FOREGROUND, IntPtr.Zero, _foregroundDelegate, 0, 0,
                NativeMethods.WINEVENT_OUTOFCONTEXT | NativeMethods.WINEVENT_SKIPOWNPROCESS);
        }

        private void OnForegroundChanged(IntPtr hook, uint eventType, IntPtr hwnd, int idObject, int idChild,
            uint eventThread, uint eventTime)
        {
            if (idObject != 0) return;
            if (NativeMethods.IsExternalAppWindow(hwnd, _ownPid)) _lastExternalHwnd = hwnd;
        }

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == NativeMethods.WM_HOTKEY && wParam.ToInt64() == NativeMethods.HOTKEY_ID)
            {
                handled = true;
                Diag.Log("WM_HOTKEY received");
                OnHotkeyPressed();
            }
            else if (msg == NativeMethods.WM_CLIPBOARDUPDATE)
            {
                handled = true;
                OnClipboardUpdate();
            }
            return IntPtr.Zero;
        }

        private void OnHotkeyPressed()
        {
            if (IsExiting) return;
            if (_popup != null && _popup.IsOpen)
            {
                _popup.HidePopup();
                return;
            }
            IntPtr target = ResolvePopupTarget();
            if (_popup != null) _popup.OpenFor(target, false);
        }

        private IntPtr ResolvePopupTarget()
        {
            IntPtr fg = NativeMethods.GetForegroundWindow();
            if (NativeMethods.IsExternalAppWindow(fg, _ownPid))
            {
                _lastExternalHwnd = fg;
                return fg;
            }
            if (_lastExternalHwnd != IntPtr.Zero && NativeMethods.IsWindow(_lastExternalHwnd)) return _lastExternalHwnd;
            return IntPtr.Zero;
        }

        // ------------------------------------------------------------------
        // Calls coming from the tray, second-instance signalling, etc.
        // ------------------------------------------------------------------

        public void ShowPopupFromTray()
        {
            if (IsExiting || _popup == null) return;
            if (_popup.IsOpen) { _popup.HidePopup(); return; }
            IntPtr target = ResolvePopupTarget();
            _popup.OpenFor(target, true);
        }

        public void ShowPopupFromExternal()
        {
            if (IsExiting || _popup == null) return;
            if (_popup.IsOpen)
            {
                IntPtr existing = new WindowInteropHelper(_popup).Handle;
                NativeMethods.ForceForegroundWindow(existing);
                _popup.Activate();
                return;
            }
            IntPtr target = ResolvePopupTarget();
            _popup.OpenFor(target, false);
        }

        public void ShowSettings(bool onboarding)
        {
            if (IsExiting || _settingsWindow == null) return;
            if (_popup != null && _popup.IsOpen) _popup.HidePopup();
            _settingsWindow.ShowSettings(onboarding);
        }

        public void OnSettingsClosed(bool wasOnboarding)
        {
            if (!Store.Settings.OnboardingCompleted)
            {
                try { Store.SetOnboardingCompleted(true); }
                catch (Exception) { }
            }
            if (wasOnboarding)
            {
                ShowBalloon("SSTrack is ready", "Press Ctrl+Alt+V anywhere to open your clipboard history.");
            }
        }

        public void PostShowPopup()
        {
            if (IsExiting) return;
            try
            {
                Dispatcher.BeginInvoke(new Action(delegate { if (!IsExiting) ShowPopupFromExternal(); }));
            }
            catch (Exception) { }
        }

        public void PostShowSettings()
        {
            if (IsExiting) return;
            try
            {
                Dispatcher.BeginInvoke(new Action(delegate { if (!IsExiting) ShowSettings(false); }));
            }
            catch (Exception) { }
        }

        public void PostQuit()
        {
            if (IsExiting) return;
            try
            {
                Dispatcher.BeginInvoke(new Action(delegate { RequestExit(); }));
            }
            catch (Exception) { }
        }

        // ------------------------------------------------------------------
        // Clipboard capture
        // ------------------------------------------------------------------

        private void OnClipboardUpdate()
        {
            if (IsPaused || IsExiting) return;
            // Debounce: apps like Word or Excel write several formats in quick succession.
            _clipboardTimer.Stop();
            _clipboardTimer.Start();
        }

        private void OnClipboardTimerTick(object sender, EventArgs e)
        {
            _clipboardTimer.Stop();
            if (IsPaused || IsExiting) return;

            long seq = NativeMethods.GetClipboardSequenceNumber();
            if (seq == 0) return;
            if (seq == _ignoreClipboardSequence)
            {
                Diag.Log("Clipboard tick seq=" + seq + " (own write, ignored)");
                return;
            }
            // If our self-write event was coalesced away and we are now seeing a later external copy,
            // capture it normally. Sequence numbers make the distinction reliable.

            if (ClipboardHelper.IsExcludedBySource())
            {
                Diag.Log("Clipboard seq=" + seq + " excluded by source app");
                return;
            }

            ClipboardHelper.Snapshot snap = ClipboardHelper.Read();
            Diag.Log("Clipboard tick seq=" + seq + " snapshot=" + (snap == null ? "null" : (snap.Text != null ? "text(" + snap.Text.Length + ")" : (snap.Image != null ? "image" : "empty"))));
            if (snap == null)
            {
                if (_captureRetries < 4)
                {
                    _captureRetries++;
                    _clipboardTimer.Start();
                }
                else
                {
                    _captureRetries = 0;
                }
                return;
            }
            _captureRetries = 0;
            if (!snap.HasContent) return;

            bool changed = false;
            if (snap.Text != null)
            {
                ClipItem item = Store.AddText(snap.Text);
                changed = item != null;
            }
            else if (snap.Image != null)
            {
                try
                {
                    byte[] png = ImageHelper.EncodePng(snap.Image);
                    byte[] thumb = ImageHelper.MakeThumbnailPng(snap.Image, png, ThumbMaxWidth, ThumbMaxHeight);
                    Store.AddImage(png, thumb, snap.Image.PixelWidth, snap.Image.PixelHeight);
                    changed = true;
                }
                catch (Exception ex)
                {
                    ShowBalloon("SSTrack couldn't save that image", ex.Message);
                }
            }

            if (changed) NotifyHistoryChanged();
        }

        // ------------------------------------------------------------------
        // Pasting / history operations
        // ------------------------------------------------------------------

        /// <summary>
        /// Writes the chosen item to the system clipboard, promotes it to the top and (unless copyOnly)
        /// hides the popup, restores focus to the app that was active before and sends Ctrl+V.
        /// </summary>
        public void HandlePasteRequested(ClipItem item, IntPtr targetHwnd, bool copyOnly)
        {
            if (item == null) return;
            ClipItem live = Store.Find(item.Id);
            if (live == null) return;
            Diag.Log("Paste requested kind=" + live.Kind + " copyOnly=" + copyOnly + " target=0x" + targetHwnd.ToInt64().ToString("X"));

            ClipboardHelper.WriteResult result;
            if (live.IsImage)
            {
                string imagePath = Store.ImagePath(live);
                byte[] png;
                try
                {
                    if (string.IsNullOrEmpty(imagePath) || !File.Exists(imagePath)) throw new FileNotFoundException("The saved image file is missing.");
                    png = File.ReadAllBytes(imagePath);
                }
                catch (Exception ex)
                {
                    ShowBalloon("SSTrack", "That screenshot can't be read anymore: " + ex.Message);
                    return;
                }
                result = ClipboardHelper.WriteImage(png);
            }
            else
            {
                result = ClipboardHelper.WriteText(live.Text ?? string.Empty);
            }

            if (!result.Ok)
            {
                ShowBalloon("Clipboard is busy", "SSTrack couldn't update the clipboard. Another app may be holding it open — please try again.");
                return;
            }

            // Record the sequence number of our own write so the clipboard listener does not re-add it.
            _ignoreClipboardSequence = NativeMethods.GetClipboardSequenceNumber();
            Diag.Log("Clipboard written, ignore seq=" + _ignoreClipboardSequence);

            try { Store.Promote(live.Id); }
            catch (Exception) { /* promotion is a convenience; the clipboard already has the item */ }
            NotifyHistoryChanged();

            if (_popup != null && _popup.IsOpen) _popup.HidePopup();

            if (copyOnly) return;

            // After the popup hides, work out where Ctrl+V should go.
            if (targetHwnd == IntPtr.Zero || !NativeMethods.IsExternalAppWindow(targetHwnd, _ownPid))
            {
                IntPtr fg = NativeMethods.GetForegroundWindow();
                if (NativeMethods.IsExternalAppWindow(fg, _ownPid)) targetHwnd = fg;
            }
            if (targetHwnd == IntPtr.Zero || !NativeMethods.IsExternalAppWindow(targetHwnd, _ownPid))
            {
                ShowBalloon("Copied to clipboard", "Press Ctrl+V to paste it into the app you want.");
                return;
            }

            _pendingPasteTarget = targetHwnd;
            _pasteTimerA.Stop();
            _pasteTimerB.Stop();
            _pasteTimerA.Start();
            Diag.Log("Paste timers armed for target=0x" + targetHwnd.ToInt64().ToString("X"));
        }

        private void OnPasteTimerA(object sender, EventArgs e)
        {
            _pasteTimerA.Stop();
            IntPtr target = _pendingPasteTarget;
            if (target == IntPtr.Zero || !NativeMethods.IsExternalAppWindow(target, _ownPid))
            {
                Diag.Log("Paste timer A: target no longer valid");
                return;
            }
            bool ok = NativeMethods.ForceForegroundWindow(target);
            Diag.Log("Paste timer A: restored foreground=" + ok + " fg=0x" + NativeMethods.GetForegroundWindow().ToInt64().ToString("X"));
            _pasteTimerB.Start();
        }

        private void OnPasteTimerB(object sender, EventArgs e)
        {
            _pasteTimerB.Stop();
            IntPtr target = _pendingPasteTarget;
            _pendingPasteTarget = IntPtr.Zero;
            if (target == IntPtr.Zero || !NativeMethods.IsWindow(target)) return;
            IntPtr fg = NativeMethods.GetForegroundWindow();
            if (fg == target || NativeMethods.GetWindowPid(fg) == NativeMethods.GetWindowPid(target))
            {
                bool sent = NativeMethods.SendCtrlV();
                Diag.Log("Paste timer B: SendCtrlV=" + sent + " fg=0x" + fg.ToInt64().ToString("X"));
            }
            else
            {
                Diag.Log("Paste timer B: skipped, foreground changed to 0x" + fg.ToInt64().ToString("X"));
            }
        }

        public void RemoveItem(string id)
        {
            if (Store.Remove(id)) NotifyHistoryChanged();
        }

        /// <summary>Moves an item to the top after it has been dragged and dropped somewhere.</summary>
        public void PromoteItem(string id)
        {
            if (Store.Promote(id))
            {
                Diag.Log("Item promoted after drag-drop id=" + id);
                NotifyHistoryChanged();
            }
        }

        /// <summary>Pins or unpins an item. Pinned items move to the separate Pinned tab.</summary>
        public void SetPinned(string id, bool pinned)
        {
            if (Store.SetPinned(id, pinned))
            {
                Diag.Log("Pin toggled id=" + id + " pinned=" + pinned);
                NotifyHistoryChanged();
            }
        }

        public void ClearHistory()
        {
            Store.Clear();
            NotifyHistoryChanged();
        }

        public void ChangeMaxItems(int max)
        {
            Store.SetMaxItems(max);
            NotifyHistoryChanged();
        }

        public void TogglePause()
        {
            SetPaused(!IsPaused);
        }

        public void SetPaused(bool paused)
        {
            if (IsPaused == paused) return;
            IsPaused = paused;
            if (paused)
            {
                _clipboardTimer.Stop();
            }
            else
            {
                // Don't capture whatever was already on the clipboard when tracking resumes.
                _ignoreClipboardSequence = NativeMethods.GetClipboardSequenceNumber();
            }
            Diag.Log("Paused=" + IsPaused);
            Action handler = PauseChanged;
            if (handler != null) handler();
        }

        public void ToggleStartWithWindows()
        {
            bool want = !StartupManager.IsEnabled();
            if (!StartupManager.SetEnabled(want))
            {
                ShowBalloon("SSTrack", "Windows wouldn't let SSTrack change its startup setting.");
            }
            if (_settingsWindow != null) _settingsWindow.RefreshFromApp();
        }

        public void OpenDataFolder()
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = "explorer.exe";
                psi.Arguments = "\"" + Store.DataDir + "\"";
                psi.UseShellExecute = true;
                Process.Start(psi);
            }
            catch (Exception ex)
            {
                ShowBalloon("SSTrack", "Couldn't open the data folder: " + ex.Message);
            }
        }

        private void NotifyHistoryChanged()
        {
            Action handler = HistoryChanged;
            if (handler != null) handler();
        }

        public void ShowBalloon(string title, string message)
        {
            if (_tray != null) _tray.ShowBalloon(title, message);
        }

        // ------------------------------------------------------------------
        // Shutdown
        // ------------------------------------------------------------------

        public void RequestExit()
        {
            if (IsExiting) return;
            IsExiting = true;
            Cleanup();
            Shutdown();
        }

        protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
        {
            IsExiting = true;
            Cleanup();
            base.OnSessionEnding(e);
        }

        protected override void OnExit(ExitEventArgs e)
        {
            Cleanup();
            base.OnExit(e);
        }

        private void Cleanup()
        {
            if (_cleanedUp) return;
            _cleanedUp = true;
            IsExiting = true;
            try
            {
                if (_clipboardTimer != null) _clipboardTimer.Stop();
                if (_pasteTimerA != null) _pasteTimerA.Stop();
                if (_pasteTimerB != null) _pasteTimerB.Stop();
                if (_hwnd != IntPtr.Zero)
                {
                    if (_hotkeyRegistered) NativeMethods.UnregisterHotKey(_hwnd, NativeMethods.HOTKEY_ID);
                    _hotkeyRegistered = false;
                    if (_clipboardListenerRegistered) NativeMethods.RemoveClipboardFormatListener(_hwnd);
                    _clipboardListenerRegistered = false;
                }
                if (_foregroundHook != IntPtr.Zero)
                {
                    NativeMethods.UnhookWinEvent(_foregroundHook);
                    _foregroundHook = IntPtr.Zero;
                }
                if (_popup != null) _popup.CloseForShutdown();
                if (_settingsWindow != null) _settingsWindow.CloseForShutdown();
                if (_messageSource != null)
                {
                    _messageSource.RemoveHook(WndProc);
                    _messageSource.Dispose();
                    _messageSource = null;
                    _hwnd = IntPtr.Zero;
                }
                if (_tray != null)
                {
                    _tray.Dispose();
                    _tray = null;
                }
            }
            catch (Exception) { /* never block shutdown */ }
        }
    }
}
