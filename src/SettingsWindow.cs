using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace SSTrack
{
    /// <summary>Preferences window; doubles as the first-run welcome screen.</summary>
    public sealed class SettingsWindow : Window
    {
        private readonly SSTrackApp _app;
        private readonly FrameworkElement _root;
        private readonly TextBlock _heading;
        private readonly TextBlock _subHeading;
        private readonly TextBlock _noticeText;
        private readonly Border _notice;
        private readonly ToggleButton _startWithWindows;
        private readonly ToggleButton _keep50;
        private readonly ToggleButton _keep100;
        private readonly ToggleButton _keep200;
        private readonly ToggleButton _keep500;
        private readonly ToggleButton _keep1000;
        private readonly ToggleButton _pauseTracking;
        private readonly TextBlock _pathText;
        private readonly TextBlock _statsText;
        private readonly Button _openFolder;
        private readonly Button _clearHistory;
        private readonly Button _done;
        private readonly Button _close;
        private readonly Grid _headerBar;

        private bool _onboarding;
        private bool _allowClose;
        private string _noticeOverride;

        public SettingsWindow(SSTrackApp app)
        {
            _app = app;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = System.Windows.Media.Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize;
            SizeToContent = SizeToContent.WidthAndHeight;
            WindowStartupLocation = WindowStartupLocation.Manual;
            ShowInTaskbar = true;
            Topmost = false;
            ShowActivated = true;
            UseLayoutRounding = true;
            SnapsToDevicePixels = true;
            FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
            if (app.AppIconSource != null) Icon = app.AppIconSource;

            _root = ViewLoader.Load("SSTrack.Resources.SettingsView.xaml");
            Content = _root;

            _heading = ViewLoader.Find<TextBlock>(_root, "HeadingText");
            _subHeading = ViewLoader.Find<TextBlock>(_root, "SubHeadingText");
            _noticeText = ViewLoader.Find<TextBlock>(_root, "HotkeyWarningText");
            _notice = ViewLoader.Find<Border>(_root, "HotkeyWarning");
            _startWithWindows = ViewLoader.Find<ToggleButton>(_root, "StartWithWindowsToggle");
            _keep50 = ViewLoader.Find<ToggleButton>(_root, "Keep50");
            _keep100 = ViewLoader.Find<ToggleButton>(_root, "Keep100");
            _keep200 = ViewLoader.Find<ToggleButton>(_root, "Keep200");
            _keep500 = ViewLoader.Find<ToggleButton>(_root, "Keep500");
            _keep1000 = ViewLoader.Find<ToggleButton>(_root, "Keep1000");
            _pauseTracking = ViewLoader.Find<ToggleButton>(_root, "PauseTrackingToggle");
            _pathText = ViewLoader.Find<TextBlock>(_root, "PathText");
            _statsText = ViewLoader.Find<TextBlock>(_root, "StatsText");
            _openFolder = ViewLoader.Find<Button>(_root, "OpenFolderButton");
            _clearHistory = ViewLoader.Find<Button>(_root, "ClearHistoryButton");
            _done = ViewLoader.Find<Button>(_root, "DoneButton");
            _close = ViewLoader.Find<Button>(_root, "CloseButton");
            _headerBar = ViewLoader.Find<Grid>(_root, "HeaderBar");

            _close.Click += delegate { CloseSettings(); };
            _done.Click += delegate { CloseSettings(); };
            _headerBar.MouseLeftButtonDown += OnHeaderMouseDown;
            _startWithWindows.Click += OnStartWithWindowsClick;
            _keep50.Click += OnKeepClick;
            _keep100.Click += OnKeepClick;
            _keep200.Click += OnKeepClick;
            _keep500.Click += OnKeepClick;
            _keep1000.Click += OnKeepClick;
            _pauseTracking.Click += OnPauseClick;
            _openFolder.Click += delegate { _app.OpenDataFolder(); };
            _clearHistory.Click += OnClearHistoryClick;

            PreviewKeyDown += OnPreviewKeyDown;
            Deactivated += delegate
            {
                if (_noticeOverride == null) return;
                _noticeOverride = null;
                RefreshNotice();
            };
            Closing += delegate(object s, System.ComponentModel.CancelEventArgs e)
            {
                if (!_allowClose && !_app.IsExiting)
                {
                    e.Cancel = true;
                    CloseSettings();
                }
            };

            _app.HistoryChanged += OnHistoryChanged;
            _app.PauseChanged += OnPauseChanged;
        }

        public bool IsOpen { get { return IsVisible; } }

        public void ShowSettings(bool onboarding)
        {
            _onboarding = onboarding;
            _noticeOverride = null;
            _app.EnsureHotkey();
            Title = onboarding ? "Welcome to SSTrack" : "SSTrack Settings";
            _heading.Text = onboarding ? "Welcome to SSTrack" : "Settings";
            _subHeading.Text = onboarding ? "Your clipboard history for text and screenshots." : "Preferences and storage";
            _done.Content = onboarding ? "Start using SSTrack" : "Done";
            RefreshAll();

            if (IsVisible)
            {
                Activate();
                return;
            }

            Opacity = 0;
            Show();
            UpdateLayout();
            PositionCentered();
            Activate();
            IntPtr handle = new WindowInteropHelper(this).Handle;
            NativeMethods.ForceForegroundWindow(handle);
            Activate();
            DoubleAnimation fade = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(150));
            CubicEase ease = new CubicEase();
            ease.EasingMode = EasingMode.EaseOut;
            fade.EasingFunction = ease;
            BeginAnimation(OpacityProperty, fade);
            Dispatcher.BeginInvoke(new Action(delegate
            {
                if (!IsVisible) return;
                _done.Focus();
                Keyboard.Focus(_done);
            }), DispatcherPriority.Input);
        }

        public void CloseSettings()
        {
            if (!IsVisible) return;
            BeginAnimation(OpacityProperty, null);
            Opacity = 1;
            Hide();
            Diag.Log("Settings closed, onboarding=" + _onboarding);
            _app.OnSettingsClosed(_onboarding);
        }

        public void CloseForShutdown()
        {
            _allowClose = true;
            _app.HistoryChanged -= OnHistoryChanged;
            _app.PauseChanged -= OnPauseChanged;
            Close();
        }

        private void PositionCentered()
        {
            double scale = NativeMethods.GetSystemDpiScale();
            NativeMethods.POINT cursor;
            if (!NativeMethods.GetCursorPos(out cursor)) cursor = new NativeMethods.POINT(0, 0);
            NativeMethods.RECT work;
            if (!NativeMethods.TryGetWorkArea(out work, cursor))
            {
                work.Left = 0; work.Top = 0;
                work.Right = (int)(SystemParameters.PrimaryScreenWidth * scale);
                work.Bottom = (int)(SystemParameters.PrimaryScreenHeight * scale);
            }
            double w = ActualWidth > 0 ? ActualWidth : Width;
            double h = ActualHeight > 0 ? ActualHeight : 560;
            double workLeft = work.Left / scale, workTop = work.Top / scale;
            double workW = (work.Right - work.Left) / scale, workH = (work.Bottom - work.Top) / scale;
            double left = workLeft + Math.Max(0, (workW - w) / 2);
            double top = workTop + Math.Max(0, (workH - h) / 2 - 8);
            Left = left;
            Top = top;
        }

        private void OnHeaderMouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ButtonState != MouseButtonState.Pressed) return;
            DependencyObject d = e.OriginalSource as DependencyObject;
            while (d != null && d != _headerBar)
            {
                if (d is ButtonBase) return;
                d = VisualTreeHelper.GetParent(d);
            }
            try { DragMove(); }
            catch (InvalidOperationException) { }
        }

        private void OnPreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                e.Handled = true;
                CloseSettings();
            }
        }

        /// <summary>Called by the app when preferences change outside this window (e.g. tray toggles).</summary>
        public void RefreshFromApp()
        {
            if (IsVisible) RefreshAll();
        }

        private void RefreshAll()
        {
            _pathText.Text = _app.Store.DataDir;
            _pathText.ToolTip = _app.Store.DataDir;
            _startWithWindows.IsChecked = StartupManager.IsEnabled();
            _pauseTracking.IsChecked = _app.IsPaused;
            RefreshKeepButtons();
            RefreshStats();
            RefreshNotice();
        }

        private void RefreshKeepButtons()
        {
            int max = _app.Store.Settings.MaxItems;
            _keep50.IsChecked = max == 50;
            _keep100.IsChecked = max == 100;
            _keep200.IsChecked = max == 200;
            _keep500.IsChecked = max == 500;
            _keep1000.IsChecked = max == 1000;
        }

        private void RefreshStats()
        {
            HistoryStore store = _app.Store;
            int total = 0, images = 0, texts = 0, pinned = 0;
            foreach (ClipItem it in store.Items)
            {
                total++;
                if (it.IsImage) images++; else texts++;
                if (it.Pinned) pinned++;
            }
            string summary = total == 0
                ? "No saved items yet"
                : total + (total == 1 ? " item" : " items") + "  ·  " + texts + " text, " + images + (images == 1 ? " screenshot" : " screenshots");
            if (pinned > 0) summary += "  ·  " + pinned + " pinned";
            if (images > 0) summary += "  ·  " + HistoryStore.FormatBytes(store.TotalImageBytes()) + " of images on disk";
            _statsText.Text = summary;
            _clearHistory.IsEnabled = total > 0;
            _clearHistory.Opacity = total > 0 ? 1.0 : 0.45;
        }

        private void RefreshNotice()
        {
            if (!string.IsNullOrEmpty(_noticeOverride))
            {
                _noticeText.Text = _noticeOverride;
                _notice.Visibility = Visibility.Visible;
                return;
            }
            if (!_app.HotkeyRegistered)
            {
                _noticeText.Text = "Ctrl+Alt+V is already in use by another app, so the global shortcut is off. You can still open SSTrack by clicking its tray icon.";
                _notice.Visibility = Visibility.Visible;
                return;
            }
            _notice.Visibility = Visibility.Collapsed;
        }

        private void OnStartWithWindowsClick(object sender, RoutedEventArgs e)
        {
            bool want = _startWithWindows.IsChecked == true;
            bool ok = StartupManager.SetEnabled(want);
            Diag.Log("Start with Windows -> " + want + " ok=" + ok);
            if (!ok)
            {
                _startWithWindows.IsChecked = StartupManager.IsEnabled();
                _noticeOverride = "Windows would not let SSTrack update its startup entry. Try running the installer again, or add SSTrack manually under Settings > Apps > Startup.";
            }
            else
            {
                _noticeOverride = null;
            }
            RefreshNotice();
        }

        private void OnKeepClick(object sender, RoutedEventArgs e)
        {
            ToggleButton button = sender as ToggleButton;
            if (button == null) return;
            int value;
            if (!int.TryParse(Convert.ToString(button.Tag), out value)) return;
            // Clicking the already-selected value should not turn it off.
            if (_app.Store.Settings.MaxItems == value)
            {
                RefreshKeepButtons();
                return;
            }
            Diag.Log("History size -> " + value);
            _app.ChangeMaxItems(value);
            RefreshKeepButtons();
            RefreshStats();
        }

        private void OnPauseClick(object sender, RoutedEventArgs e)
        {
            _app.SetPaused(_pauseTracking.IsChecked == true);
        }

        private void OnPauseChanged()
        {
            _pauseTracking.IsChecked = _app.IsPaused;
        }

        private void OnHistoryChanged()
        {
            if (IsVisible) RefreshStats();
        }

        private void OnClearHistoryClick(object sender, RoutedEventArgs e)
        {
            int count = _app.Store.Count;
            if (count == 0) return;
            MessageBoxResult answer = MessageBox.Show(this,
                "Remove all " + count + (count == 1 ? " item" : " items") + " from your clipboard history?\n\nThis cannot be undone.",
                "Clear SSTrack history",
                MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
            if (answer != MessageBoxResult.Yes) return;
            _app.ClearHistory();
            RefreshStats();
        }
    }
}
