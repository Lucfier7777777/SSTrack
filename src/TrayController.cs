using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Reflection;
using System.Windows.Forms;
using SD = System.Drawing;
using WF = System.Windows.Forms;

namespace SSTrack
{
    /// <summary>System tray icon with a dark, native context menu.</summary>
    internal sealed class TrayController : IDisposable
    {
        private readonly SSTrackApp _app;
        private readonly WF.NotifyIcon _notify;
        private readonly WF.ContextMenuStrip _menu;
        private readonly WF.ToolStripMenuItem _openItem;
        private readonly WF.ToolStripMenuItem _pauseItem;
        private readonly WF.ToolStripMenuItem _startupItem;
        private readonly WF.ToolStripMenuItem _settingsItem;
        private readonly WF.ToolStripMenuItem _clearItem;
        private readonly WF.ToolStripMenuItem _folderItem;
        private readonly WF.ToolStripMenuItem _exitItem;
        private SD.Icon _icon;
        private bool _disposed;

        public TrayController(SSTrackApp app)
        {
            _app = app;
            _icon = LoadTrayIcon();

            _menu = new WF.ContextMenuStrip();
            _menu.Renderer = new DarkMenuRenderer();
            _menu.ShowImageMargin = false;
            _menu.ShowCheckMargin = true;
            _menu.BackColor = Color.FromArgb(27, 31, 40);
            _menu.ForeColor = Color.FromArgb(214, 221, 236);
            _menu.Font = new Font("Segoe UI", 9.5f, FontStyle.Regular, GraphicsUnit.Point);
            _menu.Padding = new Padding(4, 5, 4, 5);

            _openItem = MakeItem("Open history", delegate { _app.ShowPopupFromTray(); });
            _openItem.Font = new Font(_menu.Font, FontStyle.Bold);
            _openItem.ShortcutKeyDisplayString = "Ctrl+Alt+V";

            _pauseItem = MakeItem("Pause tracking", delegate { _app.TogglePause(); });
            _startupItem = MakeItem("Start with Windows", delegate { _app.ToggleStartWithWindows(); });
            _settingsItem = MakeItem("Settings…", delegate { _app.ShowSettings(false); });

            _clearItem = MakeItem("Clear history…", delegate { ConfirmClearHistory(); });
            _folderItem = MakeItem("Open data folder", delegate { _app.OpenDataFolder(); });
            _exitItem = MakeItem("Exit SSTrack", delegate { _app.RequestExit(); });

            _menu.Items.Add(_openItem);
            _menu.Items.Add(new WF.ToolStripSeparator());
            _menu.Items.Add(_pauseItem);
            _menu.Items.Add(_startupItem);
            _menu.Items.Add(_settingsItem);
            _menu.Items.Add(new WF.ToolStripSeparator());
            _menu.Items.Add(_clearItem);
            _menu.Items.Add(_folderItem);
            _menu.Items.Add(new WF.ToolStripSeparator());
            _menu.Items.Add(_exitItem);

            _menu.Opening += delegate
            {
                int count = _app.Store.Count;
                _openItem.Text = count > 0 ? "Open history (" + count + ")" : "Open history";
                _pauseItem.Checked = _app.IsPaused;
                _pauseItem.Text = _app.IsPaused ? "Resume tracking" : "Pause tracking";
                _startupItem.Checked = StartupManager.IsEnabled();
                _clearItem.Enabled = count > 0;
                _clearItem.Text = count > 0 ? "Clear history…" : "Clear history";
            };

            _notify = new WF.NotifyIcon();
            _notify.Icon = _icon;
            _notify.Text = "SSTrack — clipboard history (Ctrl+Alt+V)";
            _notify.ContextMenuStrip = _menu;
            _notify.Visible = true;
            _notify.MouseClick += delegate(object sender, WF.MouseEventArgs e)
            {
                if (e.Button == WF.MouseButtons.Left) _app.ShowPopupFromTray();
            };
        }

        private WF.ToolStripMenuItem MakeItem(string text, EventHandler onClick)
        {
            WF.ToolStripMenuItem item = new WF.ToolStripMenuItem(text);
            item.ForeColor = Color.FromArgb(214, 221, 236);
            item.Padding = new Padding(3, 2, 3, 2);
            item.Click += onClick;
            return item;
        }

        private void ConfirmClearHistory()
        {
            int count = _app.Store.Count;
            if (count == 0) return;
            WF.DialogResult answer = WF.MessageBox.Show(
                "Remove all " + count + (count == 1 ? " item" : " items") + " from your clipboard history?\n\nThis cannot be undone.",
                "Clear SSTrack history",
                WF.MessageBoxButtons.YesNo, WF.MessageBoxIcon.Warning, WF.MessageBoxDefaultButton.Button2);
            if (answer == WF.DialogResult.Yes) _app.ClearHistory();
        }

        /// <summary>Test hook: shows the tray menu at a screen position so its rendering can be inspected.</summary>
        public void ShowMenuForDebug(int x, int y)
        {
            _menu.Show(new Point(x, y));
            Cursor.Position = new Point(x + 130, y + 112); // hover "Settings…" so the highlight style is visible
        }

        public void ShowBalloon(string title, string message)
        {
            try
            {
                _notify.ShowBalloonTip(3500, title, message, WF.ToolTipIcon.Info);
            }
            catch (Exception) { /* notifications can be disabled by the user */ }
        }

        public static SD.Icon LoadTrayIcon()
        {
            try
            {
                Assembly asm = Assembly.GetExecutingAssembly();
                using (Stream stream = asm.GetManifestResourceStream("SSTrack.Resources.app.ico"))
                {
                    if (stream != null) return new SD.Icon(stream, WF.SystemInformation.SmallIconSize);
                }
            }
            catch (Exception) { }
            try { return SD.Icon.ExtractAssociatedIcon(StartupManager.ExecutablePath) ?? SD.SystemIcons.Application; }
            catch (Exception) { return SD.SystemIcons.Application; }
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            try
            {
                _notify.Visible = false;
                _notify.Dispose();
                _menu.Dispose();
                if (_icon != null) _icon.Dispose();
            }
            catch (Exception) { }
        }

        // ------------------------------------------------------------------
        // Dark menu rendering
        // ------------------------------------------------------------------

        private sealed class DarkColorTable : WF.ProfessionalColorTable
        {
            private static readonly Color Bg = Color.FromArgb(27, 31, 40);
            private static readonly Color Border = Color.FromArgb(52, 61, 80);
            private static readonly Color Sep = Color.FromArgb(44, 52, 68);
            public override Color ToolStripDropDownBackground { get { return Bg; } }
            public override Color ImageMarginGradientBegin { get { return Bg; } }
            public override Color ImageMarginGradientMiddle { get { return Bg; } }
            public override Color ImageMarginGradientEnd { get { return Bg; } }
            public override Color MenuBorder { get { return Border; } }
            public override Color MenuItemBorder { get { return Color.FromArgb(43, 52, 71); } }
            public override Color MenuItemSelected { get { return Color.FromArgb(43, 52, 71); } }
            public override Color MenuItemSelectedGradientBegin { get { return Color.FromArgb(43, 52, 71); } }
            public override Color MenuItemSelectedGradientEnd { get { return Color.FromArgb(43, 52, 71); } }
            public override Color MenuItemPressedGradientBegin { get { return Color.FromArgb(35, 42, 58); } }
            public override Color MenuItemPressedGradientEnd { get { return Color.FromArgb(35, 42, 58); } }
            public override Color SeparatorDark { get { return Sep; } }
            public override Color SeparatorLight { get { return Sep; } }
            public override Color CheckBackground { get { return Color.FromArgb(43, 54, 87); } }
            public override Color CheckSelectedBackground { get { return Color.FromArgb(56, 70, 112); } }
            public override Color CheckPressedBackground { get { return Color.FromArgb(56, 70, 112); } }
        }

        private sealed class DarkMenuRenderer : WF.ToolStripProfessionalRenderer
        {
            public DarkMenuRenderer() : base(new DarkColorTable())
            {
                RoundedEdges = false;
            }

            protected override void OnRenderMenuItemBackground(WF.ToolStripItemRenderEventArgs e)
            {
                WF.ToolStripMenuItem mi = e.Item as WF.ToolStripMenuItem;
                if (mi == null) { base.OnRenderMenuItemBackground(e); return; }
                if (mi.Selected && mi.Enabled)
                {
                    e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                    Rectangle r = new Rectangle(3, 1, e.Item.Width - 6, e.Item.Height - 2);
                    using (GraphicsPath path = RoundRect(r, 6))
                    using (SolidBrush brush = new SolidBrush(Color.FromArgb(45, 55, 77)))
                    {
                        e.Graphics.FillPath(brush, path);
                    }
                }
            }

            protected override void OnRenderItemCheck(WF.ToolStripItemImageRenderEventArgs e)
            {
                // Draw our own rounded accent check instead of the default light-theme checkbox bitmap.
                Graphics g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                Rectangle r = e.ImageRectangle;
                int size = 16;
                int x = r.X + (r.Width - size) / 2;
                int y = r.Y + (r.Height - size) / 2;
                if (r.Width <= 0 || r.Height <= 0) { x = 8; y = (e.Item.Height - size) / 2; }
                Rectangle box = new Rectangle(x, y, size, size);
                using (GraphicsPath path = RoundRect(box, 4))
                using (SolidBrush brush = new SolidBrush(Color.FromArgb(93, 122, 240)))
                {
                    g.FillPath(brush, path);
                }
                using (Pen pen = new Pen(Color.White, 1.8f))
                {
                    pen.StartCap = LineCap.Round;
                    pen.EndCap = LineCap.Round;
                    pen.LineJoin = LineJoin.Round;
                    g.DrawLines(pen, new Point[]
                    {
                        new Point(x + 4, y + 8), new Point(x + 7, y + 11), new Point(x + 12, y + 5)
                    });
                }
            }

            protected override void OnRenderItemText(WF.ToolStripItemTextRenderEventArgs e)
            {
                if (!e.Item.Enabled) e.TextColor = Color.FromArgb(101, 111, 132);
                else if (e.Item.Selected) e.TextColor = Color.FromArgb(245, 248, 254);
                else e.TextColor = Color.FromArgb(211, 219, 235);
                base.OnRenderItemText(e);
            }

            protected override void OnRenderSeparator(WF.ToolStripSeparatorRenderEventArgs e)
            {
                using (Pen pen = new Pen(Color.FromArgb(44, 52, 68)))
                {
                    int y = e.Item.Height / 2;
                    e.Graphics.DrawLine(pen, 10, y, e.Item.Width - 10, y);
                }
            }

            protected override void OnRenderToolStripBorder(WF.ToolStripRenderEventArgs e)
            {
                Rectangle r = new Rectangle(0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
                using (Pen pen = new Pen(Color.FromArgb(52, 61, 80)))
                {
                    e.Graphics.DrawRectangle(pen, r);
                }
            }

            private static GraphicsPath RoundRect(Rectangle r, int radius)
            {
                int d = radius * 2;
                GraphicsPath path = new GraphicsPath();
                path.AddArc(r.X, r.Y, d, d, 180, 90);
                path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
                path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
                path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
                path.CloseFigure();
                return path;
            }
        }
    }
}
