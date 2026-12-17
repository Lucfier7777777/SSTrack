using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace SSTrack
{
    /// <summary>The floating clipboard history palette (opened with Ctrl+Alt+V or a tray click).</summary>
    public sealed class PopupWindow : Window
    {
        private readonly SSTrackApp _app;
        private readonly FrameworkElement _root;
        private readonly ObservableCollection<ClipRow> _rows = new ObservableCollection<ClipRow>();

        private readonly TextBox _searchBox;
        private readonly TextBlock _searchPlaceholder;
        private readonly Button _clearSearchButton;
        private readonly Border _searchBorder;
        private readonly Button _filterAll;
        private readonly Button _filterText;
        private readonly Button _filterImage;
        private readonly Button _filterPinned;
        private readonly TextBlock _countAll;
        private readonly TextBlock _countText;
        private readonly TextBlock _countImage;
        private readonly TextBlock _countPinned;
        private readonly Button _statusButton;
        private readonly TextBlock _statusText;
        private readonly System.Windows.Shapes.Ellipse _statusDot;
        private readonly ListBox _list;
        private readonly Grid _listHost;
        private readonly StackPanel _emptyState;
        private readonly TextBlock _emptyGlyph;
        private readonly TextBlock _emptyTitle;
        private readonly TextBlock _emptyBody;
        private readonly Button _emptyAction;
        private readonly Border _removeKeycap;
        private readonly TextBlock _removeHint;
        private readonly TextBlock _footerRight;
        private readonly Button _clearHistoryButton;
        private readonly Border _footerBar;
        private readonly Border _confirmBar;
        private readonly TextBlock _confirmText;
        private readonly Button _cancelClearButton;
        private readonly Button _confirmClearButton;
        private readonly TranslateTransform _slide;

        private const double TextRowHeight = 52;
        private const double TextRowGap = 5;
        private const double ImageTileHeight = 210; // 372x210 picture tile (1.5x the 248x140 size), no padding around the picture
        private const double ImageRowGap = 5;
        private const double MaxListHeight = 316;

        private bool _building;
        private string _query = string.Empty;
        private string _filter = "all";
        private IntPtr _targetHwnd = IntPtr.Zero;
        private double _wheelAccum;
        private bool _allowClose;
        private bool _confirmingClear;
        private string _emptyActionMode = "all";

        private Point _dragStartPoint;
        private ClipRow _dragRow;
        private ListBoxItem _dragContainer;
        private bool _dragArmed;
        private bool _suppressNextClick;

        public PopupWindow(SSTrackApp app)
        {
            _app = app;
            Title = "SSTrack History";
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = System.Windows.Media.Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            Topmost = true;
            WindowStartupLocation = WindowStartupLocation.Manual;
            SizeToContent = SizeToContent.Height;
            Width = 504;
            MinHeight = 0;
            ShowActivated = true;
            UseLayoutRounding = true;
            SnapsToDevicePixels = true;
            FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
            if (app.AppIconSource != null) Icon = app.AppIconSource;

            _root = ViewLoader.Load("SSTrack.Resources.PopupView.xaml");
            Content = _root;

            _searchBox = ViewLoader.Find<TextBox>(_root, "SearchBox");
            _searchPlaceholder = ViewLoader.Find<TextBlock>(_root, "SearchPlaceholder");
            _clearSearchButton = ViewLoader.Find<Button>(_root, "ClearSearchButton");
            _searchBorder = ViewLoader.Find<Border>(_root, "SearchBorder");
            _filterAll = ViewLoader.Find<Button>(_root, "FilterAll");
            _filterText = ViewLoader.Find<Button>(_root, "FilterText");
            _filterImage = ViewLoader.Find<Button>(_root, "FilterImage");
            _filterPinned = ViewLoader.Find<Button>(_root, "FilterPinned");
            _countAll = ViewLoader.Find<TextBlock>(_root, "CountAll");
            _countText = ViewLoader.Find<TextBlock>(_root, "CountText");
            _countImage = ViewLoader.Find<TextBlock>(_root, "CountImage");
            _countPinned = ViewLoader.Find<TextBlock>(_root, "CountPinned");
            _statusButton = ViewLoader.Find<Button>(_root, "StatusButton");
            _statusText = ViewLoader.Find<TextBlock>(_root, "StatusText");
            _statusDot = ViewLoader.Find<System.Windows.Shapes.Ellipse>(_root, "StatusDot");
            _list = ViewLoader.Find<ListBox>(_root, "HistoryList");
            _listHost = ViewLoader.Find<Grid>(_root, "ListHost");
            _emptyState = ViewLoader.Find<StackPanel>(_root, "EmptyState");
            _emptyGlyph = ViewLoader.Find<TextBlock>(_root, "EmptyGlyph");
            _emptyTitle = ViewLoader.Find<TextBlock>(_root, "EmptyTitle");
            _emptyBody = ViewLoader.Find<TextBlock>(_root, "EmptyBody");
            _emptyAction = ViewLoader.Find<Button>(_root, "EmptyActionButton");
            _removeKeycap = ViewLoader.Find<Border>(_root, "RemoveKeycap");
            _removeHint = ViewLoader.Find<TextBlock>(_root, "RemoveHint");
            _footerRight = ViewLoader.Find<TextBlock>(_root, "FooterRight");
            _clearHistoryButton = ViewLoader.Find<Button>(_root, "ClearHistoryButton");
            _footerBar = ViewLoader.Find<Border>(_root, "FooterBar");
            _confirmBar = ViewLoader.Find<Border>(_root, "ConfirmBar");
            _confirmText = ViewLoader.Find<TextBlock>(_root, "ConfirmText");
            _cancelClearButton = ViewLoader.Find<Button>(_root, "CancelClearButton");
            _confirmClearButton = ViewLoader.Find<Button>(_root, "ConfirmClearButton");

            _slide = new TranslateTransform(0, 0);
            _root.RenderTransform = _slide;
            _list.ItemsSource = _rows;

            _searchBox.TextChanged += OnSearchChanged;
            _clearSearchButton.Click += delegate { ClearSearch(); };
            _filterAll.Click += delegate { SetFilter("all"); };
            _filterText.Click += delegate { SetFilter("text"); };
            _filterImage.Click += delegate { SetFilter("image"); };
            _filterPinned.Click += delegate { SetFilter("pinned"); };
            _statusButton.Click += delegate { _app.TogglePause(); };
            _emptyAction.Click += delegate { RunEmptyAction(); };
            _clearHistoryButton.Click += delegate { BeginClearConfirm(); };
            _cancelClearButton.Click += delegate { CancelClearConfirm(); };
            _confirmClearButton.Click += delegate { ConfirmClear(); };
            _list.PreviewMouseLeftButtonDown += OnListPreviewMouseDown;
            _list.PreviewMouseMove += OnListPreviewMouseMove;
            _list.PreviewMouseLeftButtonUp += OnListClick;
            _list.AddHandler(Button.ClickEvent, new RoutedEventHandler(OnPinButtonClick));

            Deactivated += delegate
            {
                if (!_allowClose) HidePopup();
            };
            Closing += delegate(object s, System.ComponentModel.CancelEventArgs e)
            {
                if (!_allowClose && !_app.IsExiting)
                {
                    e.Cancel = true;
                    HidePopup();
                }
            };

            _app.HistoryChanged += OnStoreChanged;
            _app.PauseChanged += OnPauseChanged;
        }

        public bool IsOpen { get { return IsVisible; } }

        // ------------------------------------------------------------------
        // Open / close
        // ------------------------------------------------------------------

        public void OpenFor(IntPtr targetHwnd, bool fromTray)
        {
            _targetHwnd = targetHwnd;
            _fromTray = fromTray;
            ResetView();
            ResetClearConfirm();
            UpdateStatus();
            RebuildRows(true);
            Opacity = 0;
            _slide.Y = 8;
            if (!IsVisible) Show();
            UpdateLayout();
            PositionWindow(fromTray);
            Activate();
            IntPtr handle = new WindowInteropHelper(this).Handle;
            NativeMethods.ForceForegroundWindow(handle);
            Topmost = true;
            Activate();
            FocusSearch();
            AnimateIn();
            Diag.Log("Popup opened rows=" + _rows.Count + " target=0x" + targetHwnd.ToInt64().ToString("X") + " tray=" + fromTray
                + " pos=" + Left.ToString("0.0") + "," + Top.ToString("0.0") + " size=" + ActualWidth.ToString("0.0") + "x" + ActualHeight.ToString("0.0"));
        }

        private bool _fromTray;

        public void HidePopup()
        {
            if (!IsVisible) return;
            ResetClearConfirm();
            BeginAnimation(OpacityProperty, null);
            Opacity = 1;
            Hide();
            Diag.Log("Popup hidden");
        }

        public void CloseForShutdown()
        {
            _allowClose = true;
            _app.HistoryChanged -= OnStoreChanged;
            _app.PauseChanged -= OnPauseChanged;
            Close();
        }

        private void AnimateIn()
        {
            CubicEase ease = new CubicEase();
            ease.EasingMode = EasingMode.EaseOut;
            DoubleAnimation fade = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(130));
            fade.EasingFunction = ease;
            BeginAnimation(OpacityProperty, fade);
            DoubleAnimation slide = new DoubleAnimation(8, 0, TimeSpan.FromMilliseconds(160));
            slide.EasingFunction = ease;
            _slide.BeginAnimation(TranslateTransform.YProperty, slide);
        }

        private void FocusSearch()
        {
            Dispatcher.BeginInvoke(new Action(delegate
            {
                if (!IsVisible) return;
                _searchBox.Focus();
                Keyboard.Focus(_searchBox);
                _searchBox.CaretIndex = _searchBox.Text.Length;
            }), DispatcherPriority.Input);
        }

        // ------------------------------------------------------------------
        // Positioning
        // ------------------------------------------------------------------

        private void PositionWindow(bool fromTray)
        {
            double scale = NativeMethods.GetSystemDpiScale();
            NativeMethods.POINT cursor;
            if (!NativeMethods.GetCursorPos(out cursor)) cursor = new NativeMethods.POINT(0, 0);

            double winW = ActualWidth > 0 ? ActualWidth : Width;
            double winH = ActualHeight > 0 ? ActualHeight : 560;
            double popupW = winW * scale;
            double popupH = winH * scale;

            if (fromTray)
            {
                NativeMethods.RECT workTray;
                if (NativeMethods.TryGetWorkArea(out workTray, cursor))
                {
                    double leftTray = (workTray.Right - popupW - 14 * scale) / scale;
                    double topTray = (workTray.Bottom - popupH - 12 * scale) / scale;
                    Left = leftTray; Top = topTray;
                    return;
                }
            }

            // Preferred anchor: the caret in the target app, otherwise the mouse cursor.
            NativeMethods.RECT caret = new NativeMethods.RECT();
            bool hasCaret = _targetHwnd != IntPtr.Zero && NativeMethods.TryGetCaretScreenRect(_targetHwnd, out caret);
            int anchorX, anchorTop, anchorBottom;
            if (hasCaret)
            {
                anchorX = caret.Left;
                anchorTop = caret.Top;
                anchorBottom = caret.Bottom + 12;
            }
            else
            {
                anchorX = cursor.X + 8;
                anchorTop = cursor.Y - (int)(10 * scale);
                anchorBottom = cursor.Y + (int)(22 * scale);
            }

            NativeMethods.POINT reference = new NativeMethods.POINT(anchorX, anchorBottom);
            NativeMethods.RECT work;
            if (!NativeMethods.TryGetWorkArea(out work, reference))
            {
                work.Left = 0; work.Top = 0;
                work.Right = (int)(SystemParameters.PrimaryScreenWidth * scale);
                work.Bottom = (int)(SystemParameters.PrimaryScreenHeight * scale);
            }

            double margin = 8 * scale;
            double x = anchorX;
            double y = anchorBottom;
            if (x + popupW > work.Right - margin) x = work.Right - popupW - margin;
            if (x < work.Left + margin) x = work.Left + margin;
            if (y + popupH > work.Bottom - margin)
            {
                // Flip above the caret/cursor when there is not enough room below.
                y = anchorTop - popupH - (int)(6 * scale);
            }
            double maxTop = work.Bottom - popupH - margin;
            double minTop = work.Top + margin;
            if (y > maxTop) y = maxTop;
            if (y < minTop) y = minTop;

            Left = x / scale;
            Top = y / scale;
        }

        // ------------------------------------------------------------------
        // View state
        // ------------------------------------------------------------------

        private void ResetView()
        {
            _building = true;
            _searchBox.Text = string.Empty;
            _query = string.Empty;
            _filter = "all";
            _wheelAccum = 0;
            _building = false;
            UpdateSearchChrome();
            UpdateFilterButtons();
        }

        private void ResetSearchAndFilter()
        {
            ResetView();
            RebuildRows(true);
            FocusSearch();
        }

        private void ClearSearch()
        {
            _building = true;
            _searchBox.Text = string.Empty;
            _query = string.Empty;
            _building = false;
            UpdateSearchChrome();
            RebuildRows(true);
            FocusSearch();
        }

        private void SetFilter(string filter)
        {
            if (_filter == filter) { FocusSearch(); return; }
            _filter = filter;
            UpdateFilterButtons();
            RebuildRows(true);
            FocusSearch();
        }

        private void UpdateFilterButtons()
        {
            _filterAll.Tag = _filter == "all" ? "True" : "False";
            _filterText.Tag = _filter == "text" ? "True" : "False";
            _filterImage.Tag = _filter == "image" ? "True" : "False";
            _filterPinned.Tag = _filter == "pinned" ? "True" : "False";
        }

        private void UpdateSearchChrome()
        {
            bool empty = string.IsNullOrEmpty(_query);
            _searchPlaceholder.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
            _clearSearchButton.Visibility = empty ? Visibility.Collapsed : Visibility.Visible;
        }

        private void UpdateStatus()
        {
            if (_app.IsPaused)
            {
                _statusText.Text = "Paused";
                _statusDot.Fill = ViewLoader.Brush("#F5C35B");
                _statusButton.Foreground = ViewLoader.Brush("#F2C879");
            }
            else
            {
                _statusText.Text = "Tracking";
                _statusDot.Fill = ViewLoader.Brush("#4ADE80");
                _statusButton.Foreground = ViewLoader.Brush("#A7B0C5");
            }
        }

        private void OnPauseChanged()
        {
            UpdateStatus();
        }

        private void OnStoreChanged()
        {
            if (!IsVisible) return;
            string selectedId = null;
            ClipRow selected = _list.SelectedItem as ClipRow;
            if (selected != null) selectedId = selected.Item.Id;
            RebuildRows(string.IsNullOrEmpty(selectedId));
            if (!string.IsNullOrEmpty(selectedId)) SelectById(selectedId);
        }

        private void SelectById(string id)
        {
            for (int i = 0; i < _rows.Count; i++)
            {
                if (string.Equals(_rows[i].Item.Id, id, StringComparison.Ordinal))
                {
                    SelectIndex(i);
                    return;
                }
            }
            if (_rows.Count > 0) SelectIndex(0);
        }

        private void OnSearchChanged(object sender, TextChangedEventArgs e)
        {
            if (_building) return;
            _query = _searchBox.Text ?? string.Empty;
            UpdateSearchChrome();
            RebuildRows(true);
        }

        // ------------------------------------------------------------------
        // Building rows
        // ------------------------------------------------------------------

        private void RebuildRows(bool selectFirst)
        {
            HistoryStore store = _app.Store;
            string selectedId = null;
            if (!selectFirst)
            {
                ClipRow sel = _list.SelectedItem as ClipRow;
                if (sel != null) selectedId = sel.Item.Id;
            }

            int unpinnedTotal = 0, textCount = 0, imageCount = 0;
            int pinnedCount = 0;
            foreach (ClipItem it in store.Items)
            {
                if (it.Pinned) { pinnedCount++; continue; }
                unpinnedTotal++;
                if (it.IsImage) imageCount++; else textCount++;
            }
            _countAll.Text = unpinnedTotal.ToString();
            _countText.Text = textCount.ToString();
            _countImage.Text = imageCount.ToString();
            _countPinned.Text = pinnedCount.ToString();

            int grandTotal = unpinnedTotal + pinnedCount;
            _clearHistoryButton.IsEnabled = grandTotal > 0 && !_confirmingClear;
            if (_confirmingClear)
            {
                if (grandTotal == 0) ResetClearConfirm();
                else _confirmText.Text = ClearConfirmMessage(grandTotal);
            }

            string[] tokens = (_query ?? string.Empty).Trim().ToLowerInvariant().Split(new char[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            DateTime now = DateTime.Now;
            List<ClipItem> candidates = new List<ClipItem>();
            foreach (ClipItem it in store.Items)
            {
                // All / Text / Screenshots show unpinned items only; pinned clips live in the Pinned tab.
                if (_filter == "pinned")
                {
                    if (!it.Pinned) continue;
                }
                else
                {
                    if (it.Pinned) continue;
                    if (_filter == "text" && it.IsImage) continue;
                    if (_filter == "image" && !it.IsImage) continue;
                }
                if (tokens.Length > 0 && !Matches(it, tokens)) continue;
                candidates.Add(it);
            }
            if (_filter == "pinned")
            {
                // Most recently pinned first; stable when a pinned item is pasted or dragged.
                candidates = new List<ClipItem>(candidates.OrderByDescending(it => it.PinnedAtMs).ThenByDescending(it => it.CopiedAtMs));
            }

            _rows.Clear();
            double rowsHeight = 0;
            foreach (ClipItem it in candidates)
            {
                ClipRow row = store.BuildRow(it, now);
                _rows.Add(row);
                // Screenshot tiles are 372x210 with zero padding; text rows are 52 high. Both have a 5px gap.
                rowsHeight += row.IsImage ? ImageTileHeight + ImageRowGap : TextRowHeight + TextRowGap;
            }

            bool hasRows = _rows.Count > 0;
            _list.Visibility = hasRows ? Visibility.Visible : Visibility.Collapsed;
            _emptyState.Visibility = hasRows ? Visibility.Collapsed : Visibility.Visible;

            // Fixed viewport height -> virtualization stays active and the popup grows/shrinks with content.
            if (hasRows)
            {
                double listH = Math.Max(80, Math.Min(MaxListHeight, rowsHeight + 8));
                _listHost.Height = listH;
            }
            else
            {
                _listHost.Height = 204;
                UpdateEmptyState(unpinnedTotal, pinnedCount, textCount, imageCount);
            }

            if (hasRows)
            {
                int target = 0;
                if (!string.IsNullOrEmpty(selectedId))
                {
                    for (int i = 0; i < _rows.Count; i++)
                    {
                        if (string.Equals(_rows[i].Item.Id, selectedId, StringComparison.Ordinal)) { target = i; break; }
                    }
                }
                SelectIndex(target);
            }

            int poolCount;
            if (_filter == "pinned") poolCount = pinnedCount;
            else if (_filter == "text") poolCount = textCount;
            else if (_filter == "image") poolCount = imageCount;
            else poolCount = unpinnedTotal;

            bool searching = tokens.Length > 0;
            _removeKeycap.Visibility = searching ? Visibility.Collapsed : Visibility.Visible;
            _removeHint.Visibility = searching ? Visibility.Collapsed : Visibility.Visible;
            if (hasRows)
            {
                _footerRight.Text = searching
                    ? (_rows.Count == poolCount ? poolCount + " items" : _rows.Count + " of " + poolCount + " items")
                    : "Type to search";
            }
            else
            {
                _footerRight.Text = "Type to search";
            }
        }

        private static bool Matches(ClipItem item, string[] tokens)
        {
            if (item.IsImage)
            {
                string haystack = "screenshot image screenshot ss png " + item.Width + "x" + item.Height + " " + item.Width + "×" + item.Height;
                for (int t = 0; t < tokens.Length; t++)
                {
                    if (haystack.IndexOf(tokens[t], StringComparison.OrdinalIgnoreCase) < 0) return false;
                }
                return true;
            }
            string text = item.Text ?? string.Empty;
            for (int t = 0; t < tokens.Length; t++)
            {
                if (text.IndexOf(tokens[t], StringComparison.OrdinalIgnoreCase) < 0) return false;
            }
            return true;
        }

        private void UpdateEmptyState(int unpinnedTotal, int pinnedCount, int textCount, int imageCount)
        {
            _emptyAction.Visibility = Visibility.Collapsed;
            _emptyActionMode = "all";
            int grandTotal = unpinnedTotal + pinnedCount;
            if (grandTotal == 0)
            {
                _emptyGlyph.Text = "\uE8C8";
                _emptyTitle.Text = "Nothing copied yet";
                _emptyBody.Text = "Copy text or take a screenshot with Win+Shift+S.\nIt will show up here, ready to paste.";
                return;
            }

            bool hasQuery = !string.IsNullOrWhiteSpace(_query);
            if (hasQuery)
            {
                _emptyGlyph.Text = "\uE721";
                string q = _query.Trim();
                if (q.Length > 26) q = q.Substring(0, 26) + "…";
                _emptyTitle.Text = "No matches for \u201C" + q + "\u201D";
                _emptyBody.Text = "Try a different search, or switch the filter above.";
                _emptyAction.Content = "Clear search";
                _emptyAction.Visibility = Visibility.Visible;
                _emptyActionMode = "clear";
                return;
            }

            if (_filter == "pinned")
            {
                _emptyGlyph.Text = "\uE718";
                _emptyTitle.Text = "Nothing pinned yet";
                _emptyBody.Text = "Select any text or screenshot and press Ctrl+P (or click its pin icon)\nto keep it here. Pinned items never expire.";
                _emptyAction.Content = "Show all";
                _emptyAction.Visibility = Visibility.Visible;
                _emptyActionMode = "all";
                return;
            }

            if (_filter == "all")
            {
                _emptyGlyph.Text = "\uE718";
                _emptyTitle.Text = "Everything is pinned";
                _emptyBody.Text = "Your clips are waiting in the Pinned tab. Unpin one or copy something new.";
                _emptyAction.Content = "Open Pinned";
                _emptyAction.Visibility = Visibility.Visible;
                _emptyActionMode = "pinned";
                return;
            }

            if (_filter == "text")
            {
                _emptyGlyph.Text = "\uE8A5";
                if (textCount == 0 && pinnedCount > 0)
                {
                    _emptyTitle.Text = "No unpinned text";
                    _emptyBody.Text = "Your text clips are in the Pinned tab. Unpin one or copy something new.";
                    _emptyAction.Content = "Open Pinned";
                    _emptyAction.Visibility = Visibility.Visible;
                    _emptyActionMode = "pinned";
                }
                else
                {
                    _emptyTitle.Text = "No copied text yet";
                    _emptyBody.Text = "Select some text and press Ctrl+C. It will appear here.";
                    _emptyAction.Content = "Show all";
                    _emptyAction.Visibility = Visibility.Visible;
                    _emptyActionMode = "all";
                }
                return;
            }

            // Screenshots tab
            if (imageCount == 0 && pinnedCount > 0)
            {
                _emptyTitle.Text = "No unpinned screenshots";
                _emptyBody.Text = "Your screenshots are in the Pinned tab, or press Win+Shift+S to capture a new one.";
                _emptyAction.Content = "Open Pinned";
                _emptyAction.Visibility = Visibility.Visible;
                _emptyActionMode = "pinned";
            }
            else
            {
                _emptyTitle.Text = "No screenshots yet";
                _emptyBody.Text = "Press Win+Shift+S to capture a screenshot.\nIt will appear here automatically.";
                _emptyAction.Content = "Show all";
                _emptyAction.Visibility = Visibility.Visible;
                _emptyActionMode = "all";
            }
        }

        private void RunEmptyAction()
        {
            if (_emptyActionMode == "clear")
            {
                ClearSearch();
                return;
            }
            if (_emptyActionMode == "pinned")
            {
                ResetView();
                _filter = "pinned";
                UpdateFilterButtons();
                RebuildRows(true);
                FocusSearch();
                return;
            }
            ResetSearchAndFilter();
        }

        // ------------------------------------------------------------------
        // Clear history (with inline confirmation)
        // ------------------------------------------------------------------

        private static string ClearConfirmMessage(int count)
        {
            return "Clear all " + count + (count == 1 ? " item?" : " items?");
        }

        private void ResetClearConfirm()
        {
            _confirmingClear = false;
            _wheelAccum = 0;
            _dragArmed = false;
            _dragRow = null;
            _dragContainer = null;
            if (_confirmBar != null) _confirmBar.Visibility = Visibility.Collapsed;
            if (_footerBar != null) _footerBar.Visibility = Visibility.Visible;
        }

        private void BeginClearConfirm()
        {
            if (_confirmingClear) return;
            int count = _app.Store.Count;
            if (count == 0) return;
            _confirmingClear = true;
            _wheelAccum = 0;
            _confirmText.Text = ClearConfirmMessage(count);
            _confirmBar.Visibility = Visibility.Visible;
            _footerBar.Visibility = Visibility.Collapsed;
            _clearHistoryButton.IsEnabled = false;
            Diag.Log("Clear confirmation shown count=" + count);
        }

        private void CancelClearConfirm()
        {
            if (!_confirmingClear) return;
            ResetClearConfirm();
            _clearHistoryButton.IsEnabled = _app.Store.Count > 0;
            Diag.Log("Clear cancelled");
            FocusSearch();
        }

        private void ConfirmClear()
        {
            if (!_confirmingClear) return;
            ResetClearConfirm();
            Diag.Log("Clear all confirmed");
            _app.ClearHistory();
            ResetView();
            RebuildRows(true);
            FocusSearch();
        }

        // ------------------------------------------------------------------
        // Selection and actions
        // ------------------------------------------------------------------

        private void SelectIndex(int index)
        {
            if (_rows.Count == 0) return;
            if (index < 0) index = 0;
            if (index >= _rows.Count) index = _rows.Count - 1;
            _list.SelectedIndex = index;
            _list.ScrollIntoView(_rows[index]);
            Diag.Log("Selected index=" + index + " of " + _rows.Count);
        }

        private void MoveSelection(int delta)
        {
            int count = _rows.Count;
            if (count == 0) return;
            int current = _list.SelectedIndex;
            if (current < 0) current = 0;
            int next = ((current + delta) % count + count) % count;
            SelectIndex(next);
        }

        private ListBoxItem ContainerFromSource(object source)
        {
            DependencyObject d = source as DependencyObject;
            while (d != null)
            {
                ListBoxItem item = d as ListBoxItem;
                if (item != null) return item;
                if (d is ListBox) break;
                d = VisualTreeHelper.GetParent(d);
            }
            return null;
        }

        private ClipRow RowFromSource(object source)
        {
            ListBoxItem item = ContainerFromSource(source);
            return item == null ? null : item.DataContext as ClipRow;
        }

        // ------------------------------------------------------------------
        // Click = paste, press-and-drag = drag & drop out of the panel
        // ------------------------------------------------------------------

        private void OnListPreviewMouseDown(object sender, MouseButtonEventArgs e)
        {
            _suppressNextClick = false;
            _dragArmed = false;
            _dragRow = null;
            _dragContainer = null;
            if (_confirmingClear || IsInsideButton(e.OriginalSource)) return;
            ClipRow row = RowFromSource(e.OriginalSource);
            if (row == null) return;
            ListBoxItem container = ContainerFromSource(e.OriginalSource);
            if (container == null) return;
            _dragRow = row;
            _dragContainer = container;
            _dragStartPoint = e.GetPosition(_list);
            _dragArmed = true;
        }

        private void OnListPreviewMouseMove(object sender, MouseEventArgs e)
        {
            if (!_dragArmed || _dragRow == null || _dragContainer == null) return;
            if (e.LeftButton != MouseButtonState.Pressed)
            {
                _dragArmed = false;
                return;
            }
            Point pos = e.GetPosition(_list);
            if (Math.Abs(pos.X - _dragStartPoint.X) < SystemParameters.MinimumHorizontalDragDistance &&
                Math.Abs(pos.Y - _dragStartPoint.Y) < SystemParameters.MinimumVerticalDragDistance)
            {
                return;
            }
            ClipRow row = _dragRow;
            ListBoxItem container = _dragContainer;
            _dragArmed = false;
            _dragRow = null;
            _dragContainer = null;
            BeginDrag(container, row);
        }

        private DataObject BuildDragData(ClipItem item)
        {
            DataObject data = new DataObject();
            if (item.IsImage)
            {
                string path = _app.Store.ImagePath(item);
                if (string.IsNullOrEmpty(path) || !File.Exists(path)) throw new FileNotFoundException("The saved screenshot file is missing.");
                byte[] png = File.ReadAllBytes(path);
                // FileDrop works with Explorer, browsers, chat apps, Office, Paint, etc.;
                // PNG + Bitmap cover targets that prefer raw image data.
                data.SetData(DataFormats.FileDrop, new string[] { path });
                data.SetData("PNG", new MemoryStream(png), true);
                BitmapImage bitmap = ImageHelper.LoadFromBytes(png, 0);
                data.SetImage(bitmap);
            }
            else
            {
                string text = item.Text ?? string.Empty;
                data.SetData(DataFormats.UnicodeText, text);
                data.SetData(DataFormats.Text, text);
            }
            return data;
        }

        private void BeginDrag(ListBoxItem container, ClipRow row)
        {
            if (container == null || row == null) return;
            DataObject data;
            try
            {
                data = BuildDragData(row.Item);
            }
            catch (Exception ex)
            {
                Diag.Log("Drag data error: " + ex.Message);
                _app.ShowBalloon("SSTrack", "That item couldn't be prepared for dragging.");
                return;
            }

            _suppressNextClick = true;
            Diag.Log("Drag started kind=" + row.Item.Kind + " id=" + row.Item.Id);

            // Keep the panel open for the whole drag. It only closes after a successful drop,
            // so cancelling a drag (or dropping on a place that doesn't accept it) leaves the
            // history exactly as it was and the user can keep choosing.
            DragDropEffects effect = DragDropEffects.None;
            try
            {
                effect = DragDrop.DoDragDrop(container, data, DragDropEffects.Copy);
            }
            catch (Exception ex)
            {
                Diag.Log("Drag error: " + ex.Message);
            }
            Diag.Log("Drag finished effect=" + effect);

            if (effect != DragDropEffects.None)
            {
                // Dropped successfully: close the panel and move the item to the top of the history.
                if (IsVisible) HidePopup();
                _app.PromoteItem(row.Item.Id);
            }
            else
            {
                // Cancelled or dropped somewhere that doesn't accept it: keep the panel open and usable.
                Diag.Log("Drag cancelled; panel kept open");
                if (IsVisible)
                {
                    Activate();
                    IntPtr handle = new WindowInteropHelper(this).Handle;
                    NativeMethods.ForceForegroundWindow(handle);
                    FocusSearch();
                }
            }
        }

        private void OnListClick(object sender, MouseButtonEventArgs e)
        {
            _dragArmed = false;
            _dragRow = null;
            _dragContainer = null;
            if (_confirmingClear) return;
            if (IsInsideButton(e.OriginalSource)) return;
            if (_suppressNextClick)
            {
                _suppressNextClick = false;
                return;
            }
            ClipRow row = RowFromSource(e.OriginalSource);
            if (row == null) return;
            e.Handled = true;
            Diag.Log("Mouse click on row");
            SelectRow(row);
            _app.HandlePasteRequested(row.Item, _targetHwnd, false);
        }

        private static bool IsInsideButton(object source)
        {
            DependencyObject d = source as DependencyObject;
            while (d != null)
            {
                if (d is Button) return true;
                d = VisualTreeHelper.GetParent(d);
            }
            return false;
        }

        /// <summary>Handles clicks on the pin buttons inside rows without pasting or starting a drag.</summary>
        private void OnPinButtonClick(object sender, RoutedEventArgs e)
        {
            // Routed events registered with AddHandler pass the listener (the ListBox) as sender,
            // so the clicked Button comes from the event source.
            Button button = e.OriginalSource as Button;
            if (button == null) button = e.Source as Button;
            if (button == null) return;
            ClipRow row = button.DataContext as ClipRow;
            if (row == null) return;
            e.Handled = true;
            Diag.Log("Pin button clicked id=" + row.Item.Id);
            _app.SetPinned(row.Item.Id, !row.Item.Pinned);
        }

        private void TogglePinSelected()
        {
            ClipRow row = _list.SelectedItem as ClipRow;
            if (row == null) return;
            _app.SetPinned(row.Item.Id, !row.Item.Pinned);
        }

        private void SelectRow(ClipRow row)
        {
            int idx = _rows.IndexOf(row);
            if (idx >= 0) SelectIndex(idx);
        }

        private void PasteSelected()
        {
            ClipRow row = _list.SelectedItem as ClipRow;
            if (row == null && _rows.Count > 0)
            {
                SelectIndex(0);
                row = _rows[0];
            }
            if (row == null) return;
            _app.HandlePasteRequested(row.Item, _targetHwnd, false);
        }

        private void CopySelectedOnly()
        {
            ClipRow row = _list.SelectedItem as ClipRow;
            if (row == null) return;
            _app.HandlePasteRequested(row.Item, _targetHwnd, true);
        }

        private void RemoveSelected()
        {
            ClipRow row = _list.SelectedItem as ClipRow;
            if (row == null) return;
            int idx = _list.SelectedIndex;
            _app.RemoveItem(row.Item.Id);
            if (_rows.Count > 0)
            {
                if (idx >= _rows.Count) idx = _rows.Count - 1;
                SelectIndex(idx);
            }
        }

        // ------------------------------------------------------------------
        // Input handling
        // ------------------------------------------------------------------

        protected override void OnPreviewMouseWheel(MouseWheelEventArgs e)
        {
            base.OnPreviewMouseWheel(e);
            if (!IsVisible) return;
            e.Handled = true;
            if (_confirmingClear || _rows.Count == 0) return;

            // One physical wheel notch is 120 units. Accumulating also lets smooth touchpads step predictably.
            _wheelAccum += e.Delta;
            while (Math.Abs(_wheelAccum) >= 120)
            {
                int dir = _wheelAccum > 0 ? -1 : 1;   // wheel up = newer (towards top)
                _wheelAccum -= (_wheelAccum > 0 ? 120 : -120);
                Diag.Log("Mouse wheel notch dir=" + dir);
                MoveSelection(dir);
            }
        }

        protected override void OnPreviewKeyDown(KeyEventArgs e)
        {
            base.OnPreviewKeyDown(e);
            if (e.Handled) return;

            Key key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (_confirmingClear)
            {
                // While the inline confirmation is showing: Esc cancels it, Enter confirms it, other keys are ignored.
                if (key == Key.Escape) CancelClearConfirm();
                else if (key == Key.Enter) ConfirmClear();
                e.Handled = true;
                return;
            }
            ModifierKeys mods = Keyboard.Modifiers;
            bool ctrl = (mods & ModifierKeys.Control) == ModifierKeys.Control;

            if (ctrl)
            {
                if (key == Key.D1 || key == Key.NumPad1) { SetFilter("all"); e.Handled = true; return; }
                if (key == Key.D2 || key == Key.NumPad2) { SetFilter("text"); e.Handled = true; return; }
                if (key == Key.D3 || key == Key.NumPad3) { SetFilter("image"); e.Handled = true; return; }
                if (key == Key.D4 || key == Key.NumPad4) { SetFilter("pinned"); e.Handled = true; return; }
                if (key == Key.P)
                {
                    TogglePinSelected();
                    e.Handled = true;
                    return;
                }
                if (key == Key.C && _searchBox.SelectionLength == 0 && _rows.Count > 0)
                {
                    CopySelectedOnly();
                    e.Handled = true;
                    return;
                }
            }

            switch (key)
            {
                case Key.Escape:
                    HidePopup();
                    e.Handled = true;
                    break;
                case Key.Up:
                    MoveSelection(-1);
                    e.Handled = true;
                    break;
                case Key.Down:
                    MoveSelection(1);
                    e.Handled = true;
                    break;
                case Key.PageUp:
                    MoveSelection(-5);
                    e.Handled = true;
                    break;
                case Key.PageDown:
                    MoveSelection(5);
                    e.Handled = true;
                    break;
                case Key.Home:
                    if (_rows.Count > 0) SelectIndex(0);
                    e.Handled = true;
                    break;
                case Key.End:
                    if (_rows.Count > 0) SelectIndex(_rows.Count - 1);
                    e.Handled = true;
                    break;
                case Key.Enter:
                    Diag.Log("Enter pressed in popup");
                    PasteSelected();
                    e.Handled = true;
                    break;
                case Key.Delete:
                    // While typing a query, Delete edits the search box; Ctrl+Delete always removes the row.
                    if (ctrl || _searchBox.Text.Length == 0)
                    {
                        RemoveSelected();
                        e.Handled = true;
                    }
                    break;
            }
        }
    }
}
