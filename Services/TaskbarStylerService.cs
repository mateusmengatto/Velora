using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Velora.Core;
using WpfColor = System.Windows.Media.Color;

namespace Velora.Services;

public sealed record RunningWindowInfo(
    IntPtr Hwnd,
    string Title,
    string ExePath,
    string ProcessName,
    bool IsForeground,
    bool IsMinimized,
    ImageSource? Icon);

/// <summary>
/// Customizes the native Windows taskbar (Transparent, Acrylic Glass, Rounded Floating Pill via SetWindowRgn, or Hidden)
/// and enumerates real running taskbar windows with icons for Velora's Floating Taskbar Widget.
/// </summary>
public static class TaskbarStylerService
{
    private const int WCA_ACCENT_POLICY = 19;
    private const int ACCENT_DISABLED = 0;
    private const int ACCENT_ENABLE_TRANSPARENTGRADIENT = 2;
    private const int ACCENT_ENABLE_ACRYLICBLURBEHIND = 4;

    private const int SW_HIDE = 0;
    private const int SW_SHOW = 5;
    private const int SW_MINIMIZE = 6;
    private const int SW_RESTORE = 9;

    private const int GWL_STYLE = -16;
    private const int GWL_EXSTYLE = -20;
    private const uint WS_VISIBLE = 0x10000000;
    private const uint WS_EX_TOOLWINDOW = 0x00000080;
    private const uint WS_EX_APPWINDOW = 0x00040000;
    private const int DWMWA_CLOAKED = 14;

    private const uint WM_GETICON = 0x007F;
    private const uint WM_CLOSE = 0x0010;
    private const int ICON_BIG = 1;
    private const int ICON_SMALL2 = 2;
    private const int GCLP_HICON = -14;

    private const byte VK_LWIN = 0x5B;
    private const byte VK_D = 0x44;
    private const uint KEYEVENTF_KEYUP = 0x0002;

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct AccentPolicy
    {
        public int AccentState;
        public int AccentFlags;
        public uint GradientColor;
        public int AnimationId;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowCompositionAttributeData
    {
        public int Attribute;
        public IntPtr Data;
        public int SizeOfData;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string? lpClassName, string? lpWindowName);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

    [DllImport("user32.dll")]
    private static extern int GetWindowTextLength(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern IntPtr GetWindow(IntPtr hWnd, uint uCmd);

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll")]
    private static extern int SetWindowCompositionAttribute(IntPtr hwnd, ref WindowCompositionAttributeData data);

    [DllImport("user32.dll")]
    private static extern int SetWindowRgn(IntPtr hWnd, IntPtr hRgn, bool bRedraw);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr childAfter, string? cls, string? title);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateRoundRectRgn(int nLeftRect, int nTopRect, int nRightRect, int nBottomRect, int nWidthEllipse, int nHeightEllipse);

    [DllImport("gdi32.dll")]
    private static extern int CombineRgn(IntPtr hrgnDest, IntPtr hrgnSrc1, IntPtr hrgnSrc2, int fnCombineMode);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr hObject);

    private const int RGN_OR = 2;

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr hwnd, int dwAttribute, out int pvAttribute, int cbAttribute);

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam, uint fuFlags, uint uTimeout, out IntPtr lpdwResult);

    [DllImport("user32.dll")]
    private static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", EntryPoint = "GetClassLongPtrW")]
    private static extern IntPtr GetClassLongPtr(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll")]
    private static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);

    private const uint WS_EX_LAYERED = 0x00080000;
    private const uint LWA_ALPHA = 0x00000002;

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll")]
    private static extern bool SetLayeredWindowAttributes(IntPtr hwnd, uint crKey, byte bAlpha, uint dwFlags);

    public static volatile bool PauseNativeHide;

    private static bool _nativeModified;
    private static bool _nativeHidden;
    private static string _lastAppliedSig = "";
    private static readonly Dictionary<IntPtr, ImageSource?> HwndIconCache = new();

    private static List<IntPtr> GetTaskbarHandles()
    {
        var list = new List<IntPtr>();
        int myPid = Environment.ProcessId;
        var sb = new StringBuilder(64);
        EnumWindows((h, _) =>
        {
            sb.Clear();
            GetClassName(h, sb, sb.Capacity);
            string cls = sb.ToString();
            if (cls is "Shell_TrayWnd" or "Shell_SecondaryTrayWnd")
            {
                GetWindowThreadProcessId(h, out uint pid);
                if (pid != myPid) list.Add(h);
            }
            return true;
        }, IntPtr.Zero);
        return list;
    }

    public static void ApplyNativeTaskbar(AppConfig cfg, ThemePalette theme, bool force = false)
    {
        try
        {
            bool wantHide = cfg.TaskbarHideNative &&
                (cfg.TaskbarWidgetEnabled || (cfg.FrameModeEnabled && cfg.FrameIncludeTaskbar));
            string style = (cfg.NativeTaskbarStyle ?? "default").ToLowerInvariant();
            double pillPct = Math.Clamp(cfg.NativeTaskbarPillPercent, 0.35, 0.98);

            var handles = GetTaskbarHandles();
            if (handles.Count == 0) return;

            if (wantHide)
            {
                if (PauseNativeHide) return;
                foreach (var h in handles) ShowWindow(h, SW_HIDE);
                _nativeHidden = true;
                _nativeModified = true;
                _lastAppliedSig = "hidden";
                return;
            }

            if (_nativeHidden)
            {
                foreach (var h in handles) ShowWindow(h, SW_SHOW);
                _nativeHidden = false;
            }

            if (style == "default")
            {
                if (_nativeModified) RestoreNativeTaskbar();
                return;
            }

            string sig = $"{style}|{theme.BgHex}|{pillPct:0.00}";
            bool regionDirty = force || sig != _lastAppliedSig;
            _lastAppliedSig = sig;
            _nativeModified = true;

            foreach (var h in handles)
            {
                if (style == "transparent")
                {
                    if (regionDirty) SetWindowRgn(h, IntPtr.Zero, true);
                    SetAccent(h, ACCENT_ENABLE_TRANSPARENTGRADIENT, WpfColor.FromArgb(1, 0, 0, 0));
                }
                else if (style == "acrylic")
                {
                    if (regionDirty) SetWindowRgn(h, IntPtr.Zero, true);
                    SetAccent(h, ACCENT_ENABLE_ACRYLICBLURBEHIND, ThemePalette.WithAlpha(theme.Bg, 165));
                }
                else if (style == "pill")
                {
                    if (regionDirty && GetWindowRect(h, out var r))
                    {
                        int w = r.Right - r.Left;
                        int hh = r.Bottom - r.Top;
                        if (w > 200 && hh > 20)
                        {
                            int pillW = (int)(w * pillPct);
                            int mx = Math.Max(6, (w - pillW) / 2);
                            int my = Math.Max(2, hh / 12);
                            int rad = Math.Min(26, hh - my * 2);

                            // Main centered island
                            IntPtr mainRgn = CreateRoundRectRgn(mx, my, w - mx, hh - my, rad, rad);

                            // Right-side System Tray island so tray icons, clock, Wi-Fi & volume are NEVER clipped!
                            int trayW = 340;
                            IntPtr trayWnd = FindWindowEx(h, IntPtr.Zero, "TrayNotifyWnd", null);
                            if (trayWnd != IntPtr.Zero && GetWindowRect(trayWnd, out var tr) && (tr.Right - tr.Left) > 80)
                            {
                                trayW = (tr.Right - tr.Left) + 28;
                            }
                            int trayLeft = Math.Max(6, w - trayW - 6);
                            IntPtr trayRgn = CreateRoundRectRgn(trayLeft, my, w - 6, hh - my, rad, rad);

                            IntPtr combined = CreateRoundRectRgn(0, 0, 1, 1, 1, 1);
                            CombineRgn(combined, mainRgn, trayRgn, RGN_OR);
                            DeleteObject(mainRgn);
                            DeleteObject(trayRgn);
                            SetWindowRgn(h, combined, true);
                        }
                    }
                    SetAccent(h, ACCENT_ENABLE_ACRYLICBLURBEHIND, ThemePalette.WithAlpha(theme.Surface, 185));
                }
            }
        }
        catch { }
    }

    public static void RestoreNativeTaskbar()
    {
        try
        {
            PauseNativeHide = false;
            foreach (var h in GetTaskbarHandles())
            {
                EnsureOpaque(h);
                ShowWindow(h, SW_SHOW);
                SetWindowRgn(h, IntPtr.Zero, true);
                SetAccent(h, ACCENT_DISABLED, WpfColor.FromArgb(0, 0, 0, 0));
            }
            _nativeHidden = false;
            _nativeModified = false;
            _lastAppliedSig = "";
        }
        catch { }
    }

    public static void EnsureOpaque(IntPtr hwnd)
    {
        try
        {
            int ex = GetWindowLong(hwnd, GWL_EXSTYLE);
            if ((ex & (int)WS_EX_LAYERED) != 0)
            {
                SetLayeredWindowAttributes(hwnd, 0, 255, LWA_ALPHA);
                SetWindowLong(hwnd, GWL_EXSTYLE, ex & ~(int)WS_EX_LAYERED);
            }
        }
        catch { }
    }

    private static void SetAccent(IntPtr hwnd, int state, WpfColor color)
    {
        uint abgr = ((uint)color.A << 24) | ((uint)color.B << 16) | ((uint)color.G << 8) | color.R;
        var accent = new AccentPolicy { AccentState = state, AccentFlags = 2, GradientColor = abgr };
        int sz = Marshal.SizeOf(accent);
        IntPtr ptr = Marshal.AllocHGlobal(sz);
        try
        {
            Marshal.StructureToPtr(accent, ptr, false);
            var data = new WindowCompositionAttributeData { Attribute = WCA_ACCENT_POLICY, Data = ptr, SizeOfData = sz };
            SetWindowCompositionAttribute(hwnd, ref data);
        }
        finally { Marshal.FreeHGlobal(ptr); }
    }

    public static List<RunningWindowInfo> EnumerateTaskbarWindows()
    {
        var result = new List<RunningWindowInfo>();
        IntPtr fg = GetForegroundWindow();
        int myPid = Environment.ProcessId;
        var liveHwnds = new HashSet<IntPtr>();

        EnumWindows((hwnd, _) =>
        {
            if (!IsWindowVisible(hwnd)) return true;
            int len = GetWindowTextLength(hwnd);
            if (len <= 0) return true;

            int ex = GetWindowLong(hwnd, GWL_EXSTYLE);
            if ((ex & WS_EX_TOOLWINDOW) != 0) return true;
            if (GetWindow(hwnd, 4 /* GW_OWNER */) != IntPtr.Zero && (ex & WS_EX_APPWINDOW) == 0) return true;

            // Skip cloaked UWP / virtual desktop hidden windows
            if (DwmGetWindowAttribute(hwnd, DWMWA_CLOAKED, out int cloaked, sizeof(int)) == 0 && cloaked != 0)
                return true;

            GetWindowThreadProcessId(hwnd, out uint pid);
            if (pid == myPid) return true; // skip Velora's own widgets & hub

            var clsSb = new StringBuilder(64);
            GetClassName(hwnd, clsSb, clsSb.Capacity);
            string cls = clsSb.ToString();
            if (cls is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" or "Windows.UI.Core.CoreWindow")
                return true;

            var sb = new StringBuilder(len + 1);
            GetWindowText(hwnd, sb, sb.Capacity);
            string title = sb.ToString().Trim();
            if (string.IsNullOrEmpty(title)) return true;

            string exePath = "";
            string procName = "";
            try
            {
                using var proc = Process.GetProcessById((int)pid);
                procName = proc.ProcessName;
                exePath = proc.MainModule?.FileName ?? "";
            }
            catch { }

            liveHwnds.Add(hwnd);
            var icon = GetWindowIcon(hwnd, exePath);
            result.Add(new RunningWindowInfo(hwnd, title, exePath, procName, hwnd == fg, IsIconic(hwnd), icon));
            return true;
        }, IntPtr.Zero);

        // Prune closed windows from icon cache
        foreach (var k in HwndIconCache.Keys.Where(k => !liveHwnds.Contains(k)).ToList())
            HwndIconCache.Remove(k);

        return result;
    }

    private static ImageSource? GetWindowIcon(IntPtr hwnd, string exePath)
    {
        if (HwndIconCache.TryGetValue(hwnd, out var cached)) return cached;
        ImageSource? src = null;
        try
        {
            if (!string.IsNullOrWhiteSpace(exePath))
                src = ShellIconService.GetIcon(exePath);

            if (src == null)
            {
                IntPtr hIcon = IntPtr.Zero;
                SendMessageTimeout(hwnd, WM_GETICON, (IntPtr)ICON_BIG, IntPtr.Zero, 2, 120, out hIcon);
                if (hIcon == IntPtr.Zero) SendMessageTimeout(hwnd, WM_GETICON, (IntPtr)ICON_SMALL2, IntPtr.Zero, 2, 120, out hIcon);
                if (hIcon == IntPtr.Zero) hIcon = GetClassLongPtr(hwnd, GCLP_HICON);
                if (hIcon != IntPtr.Zero)
                {
                    var bmp = Imaging.CreateBitmapSourceFromHIcon(hIcon, System.Windows.Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                    bmp.Freeze();
                    src = bmp;
                }
            }
        }
        catch { }

        HwndIconCache[hwnd] = src;
        return src;
    }

    public static void FocusOrMinimize(IntPtr hwnd, bool isForeground, bool isMinimized)
    {
        try
        {
            if (isMinimized)
            {
                ShowWindow(hwnd, SW_RESTORE);
                SetForegroundWindow(hwnd);
            }
            else if (isForeground)
            {
                ShowWindow(hwnd, SW_MINIMIZE);
            }
            else
            {
                SetForegroundWindow(hwnd);
            }
        }
        catch { }
    }

    public static void CloseWindow(IntPtr hwnd)
    {
        try { PostMessage(hwnd, WM_CLOSE, IntPtr.Zero, IntPtr.Zero); } catch { }
    }

    public static void MinimizeWindow(IntPtr hwnd)
    {
        try { ShowWindow(hwnd, SW_MINIMIZE); } catch { }
    }

    public static void ToggleStartMenu()
    {
        try
        {
            keybd_event(VK_LWIN, 0, 0, UIntPtr.Zero);
            keybd_event(VK_LWIN, 0, KEYEVENTF_KEYUP, UIntPtr.Zero);
        }
        catch { }
    }

    public static void ToggleShowDesktop()
    {
        try
        {
            keybd_event(VK_LWIN, 0, 0, UIntPtr.Zero);
            keybd_event(VK_D, 0, 0, UIntPtr.Zero);
            keybd_event(VK_D, 0, KEYEVENTF_KEYUP, UIntPtr.Zero);
            keybd_event(VK_LWIN, 0, KEYEVENTF_KEYUP, UIntPtr.Zero);
        }
        catch { }
    }
}
