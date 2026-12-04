using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace Velora.Services;

/// <summary>
/// Registers a WPF window as a real Windows Desktop AppBar via SHAppBarMessage,
/// reserving screen space on Top, Bottom, Left, or Right so maximized windows NEVER cover it.
/// </summary>
public static class AppBarService
{
    private const uint ABM_NEW = 0x00000000;
    private const uint ABM_REMOVE = 0x00000001;
    private const uint ABM_QUERYPOS = 0x00000002;
    private const uint ABM_SETPOS = 0x00000003;
    private const int ABN_POSCHANGED = 0x0000001;

    public const uint ABE_LEFT = 0;
    public const uint ABE_TOP = 1;
    public const uint ABE_RIGHT = 2;
    public const uint ABE_BOTTOM = 3;

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct APPBARDATA
    {
        public int cbSize;
        public IntPtr hWnd;
        public uint uCallbackMessage;
        public uint uEdge;
        public RECT rc;
        public IntPtr lParam;
    }

    [DllImport("shell32.dll")]
    private static extern UIntPtr SHAppBarMessage(uint dwMessage, ref APPBARDATA pData);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessage(string lpString);

    private static readonly uint CallbackMsg = RegisterWindowMessage("Velora_AppBar_Callback_v1");
    private static readonly HashSet<IntPtr> Registered = new();
    private static readonly Dictionary<IntPtr, HwndSourceHook> Hooks = new();
    private static readonly Dictionary<IntPtr, (Window Win, string Edge, double ThicknessDip)> ActiveBars = new();
    private static bool _updating;

    public static bool IsRegistered(Window window)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        return hwnd != IntPtr.Zero && Registered.Contains(hwnd);
    }

    public static void ApplyEdge(Window window, string edge, double thicknessDip)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero) return;

        string e = (edge ?? "floating").ToLowerInvariant();
        if (e is not ("top" or "bottom" or "left" or "right"))
        {
            Unregister(window);
            return;
        }

        if (!Registered.Contains(hwnd))
        {
            var abdNew = new APPBARDATA
            {
                cbSize = Marshal.SizeOf<APPBARDATA>(),
                hWnd = hwnd,
                uCallbackMessage = CallbackMsg
            };
            SHAppBarMessage(ABM_NEW, ref abdNew);
            Registered.Add(hwnd);

            var src = HwndSource.FromHwnd(hwnd);
            if (src != null && !Hooks.ContainsKey(hwnd))
            {
                HwndSourceHook hook = (IntPtr h, int msg, IntPtr wParam, IntPtr lParam, ref bool handled) =>
                {
                    if ((uint)msg == CallbackMsg && wParam.ToInt32() == ABN_POSCHANGED && !_updating)
                    {
                        if (ActiveBars.TryGetValue(h, out var info))
                            info.Win.Dispatcher.BeginInvoke(() => RepositionInternal(h, info.Win, info.Edge, info.ThicknessDip));
                    }
                    return IntPtr.Zero;
                };
                src.AddHook(hook);
                Hooks[hwnd] = hook;
            }
        }

        ActiveBars[hwnd] = (window, e, thicknessDip);
        RepositionInternal(hwnd, window, e, thicknessDip);
    }

    private static void RepositionInternal(IntPtr hwnd, Window window, string edge, double thicknessDip)
    {
        if (_updating || !Registered.Contains(hwnd)) return;
        _updating = true;
        try
        {
            var dpi = VisualTreeHelper.GetDpi(window);
            double sx = dpi.DpiScaleX > 0 ? dpi.DpiScaleX : 1.0;
            double sy = dpi.DpiScaleY > 0 ? dpi.DpiScaleY : 1.0;

            int screenW = (int)Math.Round(SystemParameters.PrimaryScreenWidth * sx);
            int screenH = (int)Math.Round(SystemParameters.PrimaryScreenHeight * sy);
            int thickX = Math.Max(48, (int)Math.Round(thicknessDip * sx));
            int thickY = Math.Max(42, (int)Math.Round(thicknessDip * sy));

            uint uEdge = edge switch
            {
                "left" => ABE_LEFT,
                "right" => ABE_RIGHT,
                "bottom" => ABE_BOTTOM,
                _ => ABE_TOP
            };

            var abd = new APPBARDATA
            {
                cbSize = Marshal.SizeOf<APPBARDATA>(),
                hWnd = hwnd,
                uEdge = uEdge,
                rc = uEdge switch
                {
                    ABE_LEFT => new RECT { Left = 0, Top = 0, Right = thickX, Bottom = screenH },
                    ABE_RIGHT => new RECT { Left = screenW - thickX, Top = 0, Right = screenW, Bottom = screenH },
                    ABE_BOTTOM => new RECT { Left = 0, Top = screenH - thickY, Right = screenW, Bottom = screenH },
                    _ => new RECT { Left = 0, Top = 0, Right = screenW, Bottom = thickY }
                }
            };

            // Query Windows for available strip (respects other appbars if any)
            SHAppBarMessage(ABM_QUERYPOS, ref abd);

            // Re-apply requested thickness on the docked edge
            switch (uEdge)
            {
                case ABE_LEFT:   abd.rc.Right = abd.rc.Left + thickX; break;
                case ABE_RIGHT:  abd.rc.Left = abd.rc.Right - thickX; break;
                case ABE_TOP:    abd.rc.Bottom = abd.rc.Top + thickY; break;
                case ABE_BOTTOM: abd.rc.Top = abd.rc.Bottom - thickY; break;
            }

            // Officially reserve work area!
            SHAppBarMessage(ABM_SETPOS, ref abd);

            // Place WPF window directly into the reserved strip
            window.SizeToContent = SizeToContent.Manual;
            window.Left = abd.rc.Left / sx;
            window.Top = abd.rc.Top / sy;
            window.Width = Math.Max(48, (abd.rc.Right - abd.rc.Left) / sx);
            window.Height = Math.Max(42, (abd.rc.Bottom - abd.rc.Top) / sy);
        }
        catch { }
        finally
        {
            _updating = false;
        }
    }

    public static void Unregister(Window window)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero) return;
        UnregisterHwnd(hwnd);
    }

    public static void UnregisterAll()
    {
        foreach (var hwnd in Registered.ToList())
            UnregisterHwnd(hwnd);
    }

    private static void UnregisterHwnd(IntPtr hwnd)
    {
        if (!Registered.Remove(hwnd)) return;
        ActiveBars.Remove(hwnd);
        try
        {
            if (Hooks.Remove(hwnd, out var hook))
            {
                var src = HwndSource.FromHwnd(hwnd);
                src?.RemoveHook(hook);
            }
        }
        catch { }

        try
        {
            var abd = new APPBARDATA { cbSize = Marshal.SizeOf<APPBARDATA>(), hWnd = hwnd };
            SHAppBarMessage(ABM_REMOVE, ref abd);
        }
        catch { }
    }
}
