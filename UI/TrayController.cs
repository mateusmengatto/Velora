using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Velora.UI;

public sealed class TrayController : IDisposable
{
    private readonly NotifyIcon _icon;
    private readonly Icon _hIcon;

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr hIcon);

    public event Action? OpenHubRequested;
    public event Action? ToggleWidgetsRequested;
    public event Action? MuteToggleRequested;
    public event Action? RestoreSystemRequested;
    public event Action? ExitRequested;

    public TrayController()
    {
        _hIcon = CreateVeloraIcon();
        var menu = new ContextMenuStrip();
        menu.Items.Add("Abrir Velora Hub", null, (_, _) => OpenHubRequested?.Invoke());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Alternar Todos os Widgets", null, (_, _) => ToggleWidgetsRequested?.Invoke());
        menu.Items.Add("Silenciar / Ativar Áudio", null, (_, _) => MuteToggleRequested?.Invoke());
        menu.Items.Add("Restaurar Cursor & Ícones", null, (_, _) => RestoreSystemRequested?.Invoke());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Sair do Velora", null, (_, _) => ExitRequested?.Invoke());

        _icon = new NotifyIcon
        {
            Icon = _hIcon,
            Text = "Velora — Desktop Suite",
            ContextMenuStrip = menu,
            Visible = true
        };
        _icon.DoubleClick += (_, _) => OpenHubRequested?.Invoke();
    }

    public void ShowToast(string title, string text)
    {
        try { _icon.ShowBalloonTip(2200, title, text, ToolTipIcon.None); }
        catch { }
    }

    private static Icon CreateVeloraIcon()
    {
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var bg = new LinearGradientBrush(new Rectangle(0, 0, 32, 32), Color.FromArgb(168, 120, 255), Color.FromArgb(56, 224, 200), 45f);
            using var path = RoundedRect(new Rectangle(1, 1, 30, 30), 9);
            g.FillPath(bg, path);

            using var pen = new Pen(Color.White, 3.2f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round };
            g.DrawLines(pen, new[] { new PointF(9, 10), new PointF(16, 23), new PointF(23, 10) });
        }
        IntPtr h = bmp.GetHicon();
        var ico = (Icon)Icon.FromHandle(h).Clone();
        DestroyIcon(h);
        return ico;
    }

    private static GraphicsPath RoundedRect(Rectangle r, int rad)
    {
        int d = rad * 2;
        var p = new GraphicsPath();
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
        _hIcon.Dispose();
    }
}
