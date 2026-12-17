using System;
using System.Drawing;
using System.IO;
using System.Text;
using System.Windows.Forms;

// Test-only paste target. Usage: TargetApp.exe <logfile> <text|image>
//   text  -> a multiline TextBox (native WM_PASTE)
//   image -> a custom control that handles Ctrl+V / WM_PASTE and records the pasted image
internal static class TargetApp
{
    [STAThread]
    private static void Main(string[] args)
    {
        string logPath = args.Length > 0 ? args[0] : Path.Combine(Path.GetTempPath(), "sstrack-target.log");
        string mode = args.Length > 1 ? args[1].ToLowerInvariant() : "text";
        File.WriteAllText(logPath, "READY " + mode);
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.Run(new TargetForm(logPath, mode));
    }
}

internal sealed class TargetForm : Form
{
    private readonly string _logPath;
    private readonly string _mode;
    private readonly TextBox _textBox;
    private readonly ImagePanel _imagePanel;
    private readonly DropPanel _dropPanel;
    private readonly Label _title;

    public TargetForm(string logPath, string mode)
    {
        _logPath = logPath;
        _mode = mode;
        Text = "SSTrack E2E Target (" + mode + ")";
        StartPosition = FormStartPosition.Manual;
        Location = new Point(120, 110);
        ClientSize = new Size(620, 360);
        TopMost = true; // test-only: guarantees the target is clickable above other windows
        BackColor = Color.FromArgb(24, 27, 35);
        Font = new Font("Segoe UI", 10f);
        KeyPreview = false;

        _title = new Label();
        _title.Text = mode == "text" ? "Paste target 鈥?text" : "Paste target 鈥?image (click here first)";
        _title.ForeColor = Color.FromArgb(225, 231, 243);
        _title.AutoSize = true;
        _title.Location = new Point(16, 12);
        Controls.Add(_title);

        if (mode == "drop")
        {
            _dropPanel = new DropPanel(logPath);
            Controls.Add(_dropPanel);
            _dropPanel.BringToFront();
            AllowDrop = true;
            Shown += delegate
            {
                Activate();
                _dropPanel.Focus();
            };
            return;
        }

        if (mode == "text")
        {
            _textBox = new TextBox();
            _textBox.Multiline = true;
            _textBox.ScrollBars = ScrollBars.Vertical;
            _textBox.Location = new Point(16, 44);
            _textBox.Size = new Size(588, 300);
            _textBox.Font = new Font("Segoe UI", 12f);
            _textBox.BackColor = Color.White;
            _textBox.ForeColor = Color.Black;
            _textBox.TextChanged += delegate
            {
                File.WriteAllText(_logPath, "TEXT:" + _textBox.Text.Replace("\r", "\\r").Replace("\n", "\\n"));
            };
            Controls.Add(_textBox);
        }
        else
        {
            _imagePanel = new ImagePanel(logPath);
            _imagePanel.Location = new Point(16, 44);
            _imagePanel.Size = new Size(588, 300);
            Controls.Add(_imagePanel);
        }

        Shown += delegate
        {
            Activate();
            if (_textBox != null) _textBox.Focus();
            else _imagePanel.Focus();
        };
    }
}

// Accepts drag & drop from SSTrack and records what was dropped (file paths, text, image data).
internal sealed class DropPanel : Panel
{
    private readonly string _logPath;

    public DropPanel(string logPath)
    {
        _logPath = logPath;
        AllowDrop = true;
        Dock = DockStyle.Fill;
        BackColor = Color.FromArgb(28, 34, 48);
        TabStop = true;
        SetStyle(ControlStyles.Selectable | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        DragEnter += OnDragEnter;
        DragOver += OnDragOver;
        DragDrop += OnDrop;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        using (Pen pen = new Pen(Color.FromArgb(95, 112, 150), 2f))
        {
            pen.DashStyle = System.Drawing.Drawing2D.DashStyle.Dash;
            e.Graphics.DrawRectangle(pen, 12, 12, Width - 25, Height - 25);
        }
        using (SolidBrush b = new SolidBrush(Color.FromArgb(205, 214, 235)))
        using (StringFormat sf = new StringFormat())
        {
            sf.Alignment = StringAlignment.Center;
            sf.LineAlignment = StringAlignment.Center;
            e.Graphics.DrawString("Drop target\r\nDrag a screenshot or text row here", Font, b, new RectangleF(0, 0, Width, Height), sf);
        }
    }

    private static bool HasPayload(IDataObject data)
    {
        return data != null && (data.GetDataPresent(DataFormats.FileDrop) ||
               data.GetDataPresent(DataFormats.UnicodeText) || data.GetDataPresent(DataFormats.Bitmap) ||
               data.GetDataPresent("PNG"));
    }

    private void OnDragEnter(object sender, DragEventArgs e)
    {
        e.Effect = HasPayload(e.Data) ? DragDropEffects.Copy : DragDropEffects.None;
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        e.Effect = HasPayload(e.Data) ? DragDropEffects.Copy : DragDropEffects.None;
    }

    private void OnDrop(object sender, DragEventArgs e)
    {
        try
        {
            StringBuilder sb = new StringBuilder("DROP");
            if (e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                string[] files = e.Data.GetData(DataFormats.FileDrop) as string[];
                if (files != null && files.Length > 0)
                {
                    bool exists = File.Exists(files[0]);
                    long len = exists ? new FileInfo(files[0]).Length : 0;
                    bool png = false;
                    if (exists)
                    {
                        byte[] head = new byte[8];
                        using (FileStream fs = File.OpenRead(files[0])) { fs.Read(head, 0, 8); }
                        png = head[0] == 0x89 && head[1] == 0x50 && head[2] == 0x4E && head[3] == 0x47;
                    }
                    sb.Append("|FileDrop=" + files.Length + ":" + Path.GetFileName(files[0]) + ":exists=" + exists + ":len=" + len + ":png=" + png);
                }
                else
                {
                    sb.Append("|FileDrop=empty");
                }
            }
            if (e.Data.GetDataPresent(DataFormats.UnicodeText))
            {
                sb.Append("|UnicodeText=" + Convert.ToString(e.Data.GetData(DataFormats.UnicodeText)));
            }
            if (e.Data.GetDataPresent(DataFormats.Bitmap))
            {
                object bmp = null;
                try { bmp = e.Data.GetData(DataFormats.Bitmap); } catch (Exception) { }
                Image img = bmp as Image;
                sb.Append(img != null ? "|Bitmap=" + img.Width + "x" + img.Height : "|Bitmap=" + (bmp == null ? "null" : bmp.GetType().Name));
                if (img != null) img.Dispose();
            }
            sb.Append("|PNG=" + e.Data.GetDataPresent("PNG"));
            e.Effect = DragDropEffects.Copy;
            File.AppendAllText(_logPath, sb.ToString() + "\r\n");
        }
        catch (Exception ex)
        {
            File.AppendAllText(_logPath, "DROP-ERROR:" + ex.GetType().Name + ":" + ex.Message + "\r\n");
            e.Effect = DragDropEffects.None;
        }
    }
}

internal sealed class ImagePanel : Control
{
    private readonly string _logPath;
    private Image _pasted;

    public ImagePanel(string logPath)
    {
        _logPath = logPath;
        SetStyle(ControlStyles.Selectable | ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                 ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        BackColor = Color.FromArgb(34, 39, 52);
        TabStop = true;
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (_pasted != null)
        {
            e.Graphics.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
            e.Graphics.DrawImage(_pasted, new Rectangle(10, 10, Width - 20, Height - 20));
        }
        else
        {
            using (SolidBrush b = new SolidBrush(Color.FromArgb(150, 160, 182)))
            using (StringFormat sf = new StringFormat())
            {
                sf.Alignment = StringAlignment.Center;
                sf.LineAlignment = StringAlignment.Center;
                e.Graphics.DrawString("Image paste target\r\n(press Ctrl+V here)", Font, b, new RectangleF(0, 0, Width, Height), sf);
            }
        }
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x0302) // WM_PASTE
        {
            PasteFromClipboard();
            return;
        }
        if (m.Msg == 0x0100) // WM_KEYDOWN
        {
            int vk = m.WParam.ToInt32();
            if (vk == 0x56 && (Control.ModifierKeys & Keys.Control) == Keys.Control)
            {
                PasteFromClipboard();
                return;
            }
        }
        base.WndProc(ref m);
    }

    private void PasteFromClipboard()
    {
        try
        {
            if (!Clipboard.ContainsImage())
            {
                File.WriteAllText(_logPath, "NOIMAGE text=" + Clipboard.GetText().Replace("\r", "\\r").Replace("\n", "\\n"));
                return;
            }
            using (Image img = Clipboard.GetImage())
            using (Bitmap bmp = new Bitmap(img))
            {
                _pasted = new Bitmap(bmp);
                Invalidate();
                int x1 = Math.Min(10, bmp.Width - 1), y1 = Math.Min(10, bmp.Height - 1);
                int x2 = Math.Min(bmp.Width - 20, bmp.Width - 1), y2 = Math.Min(bmp.Height - 20, bmp.Height - 1);
                Color c1 = bmp.GetPixel(x1, y1);
                Color c2 = bmp.GetPixel(x2, y2);
                string result = "IMAGE:" + bmp.Width + "x" + bmp.Height
                    + ":p1=" + c1.R + "," + c1.G + "," + c1.B + ",A" + c1.A
                    + ":p2=" + c2.R + "," + c2.G + "," + c2.B + ",A" + c2.A;
                File.WriteAllText(_logPath, result);
            }
        }
        catch (Exception ex)
        {
            File.WriteAllText(_logPath, "ERROR:" + ex.GetType().Name + ":" + ex.Message);
        }
    }
}
