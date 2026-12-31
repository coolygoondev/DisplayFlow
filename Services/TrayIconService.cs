using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using DisplayFlow.Models;

namespace DisplayFlow.Services;

public class TrayIconService : IDisposable
{
    private readonly NotifyIcon _notifyIcon;
    private readonly ContextMenuStrip _menu;
    private readonly Icon _icon;
    private bool _disposed;

    public event Action? OpenRequested;
    public event Action? ExitRequested;
    public event Action<string>? ProfileSelected;

    public TrayIconService()
    {
        _icon = CreateTrayIcon();
        _menu = new ContextMenuStrip
        {
            ShowImageMargin = true,
            RenderMode = ToolStripRenderMode.Professional,
            Renderer = new DarkMenuRenderer()
        };

        _notifyIcon = new NotifyIcon
        {
            Icon = _icon,
            Text = "DisplayFlow",
            Visible = true,
            ContextMenuStrip = _menu
        };

        _notifyIcon.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left)
                OpenRequested?.Invoke();
        };
        _notifyIcon.DoubleClick += (_, _) => OpenRequested?.Invoke();
    }

    public void UpdateMenu(IEnumerable<DisplayProfile> profiles, string? activeProfileId)
    {
        _menu.Items.Clear();

        foreach (var profile in profiles)
        {
            var isActive = string.Equals(profile.Id, activeProfileId, StringComparison.OrdinalIgnoreCase);
            var itemText = profile.Hotkey.IsEmpty
                ? profile.Name
                : $"{profile.Name}    ({profile.Hotkey.ToDisplayString()})";

            var item = new ToolStripMenuItem(itemText)
            {
                Checked = isActive,
                ForeColor = Color.FromArgb(244, 244, 245)
            };

            string id = profile.Id;
            item.Click += (_, _) => ProfileSelected?.Invoke(id);
            _menu.Items.Add(item);
        }

        _menu.Items.Add(new ToolStripSeparator());

        var openItem = new ToolStripMenuItem("DisplayFlow öffnen")
        {
            Font = new Font("Segoe UI", 9f, FontStyle.Bold),
            ForeColor = Color.FromArgb(244, 244, 245)
        };
        openItem.Click += (_, _) => OpenRequested?.Invoke();
        _menu.Items.Add(openItem);

        var exitItem = new ToolStripMenuItem("Beenden")
        {
            ForeColor = Color.FromArgb(212, 212, 216)
        };
        exitItem.Click += (_, _) => ExitRequested?.Invoke();
        _menu.Items.Add(exitItem);
    }

    public void ShowBalloon(string title, string text, ToolTipIcon icon = ToolTipIcon.Info)
    {
        if (!_disposed)
            _notifyIcon.ShowBalloonTip(2000, title, text, icon);
    }

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern bool DestroyIcon(IntPtr handle);

    private static Icon CreateTrayIcon()
    {
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);

            // Dark rounded badge
            using (var bgPath = CreateRoundedRect(new RectangleF(1, 1, 30, 30), 7))
            using (var bgBrush = new SolidBrush(Color.FromArgb(28, 28, 32)))
            using (var borderPen = new Pen(Color.FromArgb(63, 63, 74), 1.5f))
            {
                g.FillPath(bgBrush, bgPath);
                g.DrawPath(borderPen, bgPath);
            }

            // Two crisp monitor silhouettes
            using (var monBrush = new SolidBrush(Color.FromArgb(244, 244, 245)))
            using (var accentBrush = new SolidBrush(Color.FromArgb(220, 38, 38)))
            {
                // Left primary monitor
                g.FillRectangle(accentBrush, 5, 10, 12, 10);
                g.FillRectangle(monBrush, 6.5f, 11.5f, 9, 7);
                g.FillRectangle(monBrush, 9, 21, 4, 2);

                // Right secondary monitor
                g.FillRectangle(monBrush, 19, 12, 8, 8);
                g.FillRectangle(monBrush, 21.5f, 21, 3, 2);
            }
        }

        IntPtr hIcon = bmp.GetHicon();
        try
        {
            using var tmp = Icon.FromHandle(hIcon);
            return (Icon)tmp.Clone();
        }
        finally
        {
            DestroyIcon(hIcon);
        }
    }

    private static GraphicsPath CreateRoundedRect(RectangleF bounds, float radius)
    {
        float d = radius * 2;
        var path = new GraphicsPath();
        path.AddArc(bounds.X, bounds.Y, d, d, 180, 90);
        path.AddArc(bounds.Right - d, bounds.Y, d, d, 270, 90);
        path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
        path.AddArc(bounds.X, bounds.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _menu.Dispose();
        _icon.Dispose();
    }

    private sealed class DarkMenuRenderer : ToolStripProfessionalRenderer
    {
        public DarkMenuRenderer() : base(new DarkColorTable()) { }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = e.Item.Selected ? Color.White : Color.FromArgb(244, 244, 245);
            base.OnRenderItemText(e);
        }

        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            var r = e.ImageRectangle;
            using var brush = new SolidBrush(Color.FromArgb(220, 38, 38));
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            e.Graphics.FillEllipse(brush, r.X + 4, r.Y + 4, Math.Max(6, r.Width - 8), Math.Max(6, r.Height - 8));
        }

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            int y = e.Item.Height / 2;
            using var pen = new Pen(Color.FromArgb(46, 46, 54));
            e.Graphics.DrawLine(pen, 8, y, e.Item.Width - 8, y);
        }
    }

    private sealed class DarkColorTable : ProfessionalColorTable
    {
        private static readonly Color Bg = Color.FromArgb(28, 28, 32);
        private static readonly Color Hover = Color.FromArgb(46, 46, 54);
        private static readonly Color Border = Color.FromArgb(52, 52, 62);

        public override Color ToolStripDropDownBackground => Bg;
        public override Color ImageMarginGradientBegin => Bg;
        public override Color ImageMarginGradientMiddle => Bg;
        public override Color ImageMarginGradientEnd => Bg;
        public override Color MenuBorder => Border;
        public override Color MenuItemBorder => Hover;
        public override Color MenuItemSelected => Hover;
        public override Color MenuItemSelectedGradientBegin => Hover;
        public override Color MenuItemSelectedGradientEnd => Hover;
        public override Color SeparatorDark => Border;
        public override Color SeparatorLight => Border;
    }
}
