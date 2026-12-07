using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Velora.Core;

namespace Velora.Services;

public sealed class NativeTrayIcon
{
    public string Key { get; init; } = "";
    public IntPtr OwnerHwnd { get; init; }
    public uint Uid { get; init; }
    public uint CallbackMessage { get; set; }
    public uint Version { get; set; }
    public Guid GuidItem { get; set; }
    public int ProcessId { get; init; }
    public string ExePath { get; init; } = "";
    public string Tooltip { get; set; } = "";
    public bool Hidden { get; set; }
    public ImageSource? Icon { get; set; }
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

/// <summary>
/// Genuine native Windows System Tray Host (same architecture as ManagedShell / YASB / Zebar):
/// creates a hidden top-most Shell_TrayWnd proxy window that captures Shell_NotifyIconW WM_COPYDATA
/// packets (hWnd, uID, uCallbackMessage, uVersion, live hIcon, live szTip), transparently forwards
/// every packet to Explorer's real Shell_TrayWnd so Windows stays 100% intact, and dispatches
/// 0ms native Left/Double/Right clicks directly to the app's hWnd via PostMessage (zero taskbar flash!).
/// </summary>
public static class NativeTrayHostService
{
    private const int WM_COPYDATA = 0x004A;
    private const uint WM_LBUTTONDOWN = 0x0201;
    private const uint WM_LBUTTONUP = 0x0202;
    private const uint WM_LBUTTONDBLCLK = 0x0203;
    private const uint WM_RBUTTONDOWN = 0x0204;
    private const uint WM_RBUTTONUP = 0x0205;
    private const uint WM_CONTEXTMENU = 0x007B;
    private const uint NIN_SELECT = 0x0400;

    private const uint NIM_ADD = 0x00000000;
    private const uint NIM_MODIFY = 0x00000001;
    private const uint NIM_DELETE = 0x00000002;
    private const uint NIM_SETVERSION = 0x00000004;

    private const uint NIF_MESSAGE = 0x00000001;
    private const uint NIF_ICON = 0x00000002;
    private const uint NIF_TIP = 0x00000004;
    private const uint NIF_STATE = 0x00000008;
    private const uint NIF_GUID = 0x00000020;
    private const uint NIS_HIDDEN = 0x00000001;

    private const uint SHELLTRAYDATA_SIGNATURE = 0x34753423;
    private const uint MSGFLT_ALLOW = 1;
    private const uint WS_POPUP = 0x80000000;
    private const uint WS_CHILD = 0x40000000;
    private const uint WS_EX_TOOLWINDOW = 0x00000080;
    private const uint WS_EX_TOPMOST = 0x00000008;
    private const uint WS_EX_NOACTIVATE = 0x08000000;
    private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
    private const uint SMTO_ABORTIFHUNG = 0x0002;
    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_NOMOVE = 0x0002;
    private const uint SWP_NOACTIVATE = 0x0010;
    private static readonly IntPtr HWND_TOPMOST = new(-1);
    private static readonly IntPtr HWND_BROADCAST = new(0xFFFF);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint flags);

    private delegate IntPtr WndProcDelegate(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WNDCLASSEX
    {
        public uint cbSize;
        public uint style;
        public IntPtr lpfnWndProc;
        public int cbClsExtra;
        public int cbWndExtra;
        public IntPtr hInstance;
        public IntPtr hIcon;
        public IntPtr hCursor;
        public IntPtr hbrBackground;
        public string? lpszMenuName;
        public string lpszClassName;
        public IntPtr hIconSm;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct COPYDATASTRUCT
    {
        public IntPtr dwData;
        public int cbData;
        public IntPtr lpData;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSG
    {
        public IntPtr hwnd;
        public uint message;
        public IntPtr wParam;
        public IntPtr lParam;
        public uint time;
        public int ptX, ptY;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string? lpModuleName);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern ushort RegisterClassEx(ref WNDCLASSEX lpwcx);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool UnregisterClass(string lpClassName, IntPtr hInstance);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowEx(
        uint dwExStyle, string lpClassName, string lpWindowName, uint dwStyle,
        int x, int y, int nWidth, int nHeight,
        IntPtr hWndParent, IntPtr hMenu, IntPtr hInstance, IntPtr lpParam);

    [DllImport("user32.dll")]
    private static extern bool DestroyWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr DefWindowProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern int GetMessage(out MSG lpMsg, IntPtr hWnd, uint wMsgFilterMin, uint wMsgFilterMax);

    [DllImport("user32.dll")]
    private static extern bool TranslateMessage(ref MSG lpMsg);

    [DllImport("user32.dll")]
    private static extern IntPtr DispatchMessage(ref MSG lpMsg);

    [DllImport("user32.dll")]
    private static extern bool PostThreadMessage(uint idThread, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessage(string lpString);

    [DllImport("user32.dll")]
    private static extern bool SendNotifyMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam, uint fuFlags, uint uTimeout, out IntPtr lpdwResult);

    [DllImport("user32.dll")]
    private static extern bool PostMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool ChangeWindowMessageFilterEx(IntPtr hWnd, uint msg, uint action, IntPtr changeInfo);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hWnd, StringBuilder sb, int nMaxCount);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);

    [DllImport("user32.dll")]
    private static extern bool IsWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(uint dwProcessId);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("kernel32.dll")]
    private static extern IntPtr OpenProcess(uint access, bool inherit, int pid);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern bool QueryFullProcessImageName(IntPtr hProcess, uint flags, StringBuilder exeName, ref uint size);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr hObject);

    private static readonly ConcurrentDictionary<string, NativeTrayIcon> Icons = new(StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> IgnoredProcs = new(StringComparer.OrdinalIgnoreCase)
    {
        "explorer", "svchost", "MoNotificationUx", "ShellExperienceHost", "StartMenuExperienceHost"
    };

    private static Thread? _pumpThread;
    private static uint _pumpThreadId;
    private static IntPtr _proxyTrayHwnd;
    private static IntPtr _proxyNotifyHwnd;
    private static IntPtr _realExplorerTrayHwnd;
    private static WndProcDelegate? _wndProcRef;
    private static WndProcDelegate? _notifyProcRef;
    private static uint _wmTaskbarCreated;
    private static volatile bool _running;

    public static event Action? IconsChanged;

    public static bool IsRunning => _running && _proxyTrayHwnd != IntPtr.Zero;

    public static IntPtr RealExplorerTrayHwnd
    {
        get
        {
            if (_realExplorerTrayHwnd == IntPtr.Zero || !IsWindow(_realExplorerTrayHwnd))
                _realExplorerTrayHwnd = FindRealExplorerTrayWnd();
            return _realExplorerTrayHwnd;
        }
    }

    public static IntPtr FindRealExplorerTrayWnd()
    {
        IntPtr found = IntPtr.Zero;
        int myPid = Environment.ProcessId;
        var sb = new StringBuilder(64);
        EnumWindows((h, _) =>
        {
            sb.Clear();
            GetClassName(h, sb, sb.Capacity);
            if (sb.ToString() == "Shell_TrayWnd")
            {
                GetWindowThreadProcessId(h, out uint pid);
                if (pid != myPid)
                {
                    found = h;
                    return false;
                }
            }
            return true;
        }, IntPtr.Zero);
        return found;
    }

    public static void Start()
    {
        if (_running) return;
        _running = true;
        _realExplorerTrayHwnd = FindRealExplorerTrayWnd();
        _wmTaskbarCreated = RegisterWindowMessage("TaskbarCreated");

        _pumpThread = new Thread(RunMessagePump)
        {
            Name = "VeloraNativeTrayHost",
            IsBackground = true
        };
        _pumpThread.SetApartmentState(ApartmentState.STA);
        _pumpThread.Start();
    }

    public static void Stop()
    {
        if (!_running) return;
        _running = false;
        try
        {
            if (_pumpThreadId != 0)
                PostThreadMessage(_pumpThreadId, 0x0012 /* WM_QUIT */, IntPtr.Zero, IntPtr.Zero);
            _pumpThread?.Join(800);
        }
        catch { }

        Icons.Clear();
        // Let Explorer cleanly reclaim any icons that re-register
        try
        {
            if (_wmTaskbarCreated != 0)
                SendNotifyMessage(HWND_BROADCAST, _wmTaskbarCreated, IntPtr.Zero, IntPtr.Zero);
        }
        catch { }
    }

    public static void RequestAppsToReRegister()
    {
        if (!_running || _wmTaskbarCreated == 0) return;
        try { SendNotifyMessage(HWND_BROADCAST, _wmTaskbarCreated, IntPtr.Zero, IntPtr.Zero); } catch { }
    }

    private static void RunMessagePump()
    {
        _pumpThreadId = GetCurrentThreadId();
        IntPtr hInst = GetModuleHandle(null);
        _wndProcRef = ProxyWndProc;
        _notifyProcRef = NotifyChildWndProc;

        try
        {
            var wc = new WNDCLASSEX
            {
                cbSize = (uint)Marshal.SizeOf<WNDCLASSEX>(),
                lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_wndProcRef),
                hInstance = hInst,
                lpszClassName = "Shell_TrayWnd"
            };
            RegisterClassEx(ref wc);

            var wcNotify = new WNDCLASSEX
            {
                cbSize = (uint)Marshal.SizeOf<WNDCLASSEX>(),
                lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_notifyProcRef),
                hInstance = hInst,
                lpszClassName = "TrayNotifyWnd"
            };
            RegisterClassEx(ref wcNotify);

            // Hidden top-most window so FindWindowW("Shell_TrayWnd", NULL) hits Velora first and forwards to Explorer
            _proxyTrayHwnd = CreateWindowEx(
                WS_EX_TOOLWINDOW | WS_EX_TOPMOST | WS_EX_NOACTIVATE,
                "Shell_TrayWnd",
                "",
                WS_POPUP,
                0, 0, 1, 1,
                IntPtr.Zero, IntPtr.Zero, hInst, IntPtr.Zero);

            if (_proxyTrayHwnd != IntPtr.Zero)
            {
                _proxyNotifyHwnd = CreateWindowEx(
                    0,
                    "TrayNotifyWnd",
                    "",
                    WS_CHILD,
                    0, 0, 1, 1,
                    _proxyTrayHwnd, IntPtr.Zero, hInst, IntPtr.Zero);

                // Allow WM_COPYDATA across UIPI integrity boundaries & ensure topmost Z-order above Explorer's Shell_TrayWnd
                ChangeWindowMessageFilterEx(_proxyTrayHwnd, WM_COPYDATA, MSGFLT_ALLOW, IntPtr.Zero);
                SetWindowPos(_proxyTrayHwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);

                // Ask all running apps to register their live tray icons!
                _ = Task.Run(async () =>
                {
                    await Task.Delay(300);
                    SetWindowPos(_proxyTrayHwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
                    RequestAppsToReRegister();
                });

                while (GetMessage(out var msg, IntPtr.Zero, 0, 0) > 0)
                {
                    TranslateMessage(ref msg);
                    DispatchMessage(ref msg);
                }
            }
        }
        catch { }
        finally
        {
            if (_proxyNotifyHwnd != IntPtr.Zero) { DestroyWindow(_proxyNotifyHwnd); _proxyNotifyHwnd = IntPtr.Zero; }
            if (_proxyTrayHwnd != IntPtr.Zero) { DestroyWindow(_proxyTrayHwnd); _proxyTrayHwnd = IntPtr.Zero; }
            try { UnregisterClass("TrayNotifyWnd", hInst); } catch { }
            try { UnregisterClass("Shell_TrayWnd", hInst); } catch { }
        }
    }

    private static IntPtr NotifyChildWndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
        => DefWindowProc(hWnd, msg, wParam, lParam);

    private static IntPtr ProxyWndProc(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        if (msg == WM_COPYDATA && lParam != IntPtr.Zero)
        {
            try
            {
                var cds = Marshal.PtrToStructure<COPYDATASTRUCT>(lParam);
                if (cds.dwData == (IntPtr)1 && cds.lpData != IntPtr.Zero && cds.cbData >= 32)
                {
                    ProcessShellTrayData(cds.lpData, cds.cbData);
                }

                // Transparently forward to Explorer's REAL Shell_TrayWnd so Windows stays 100% in sync!
                IntPtr realTray = RealExplorerTrayHwnd;
                if (realTray != IntPtr.Zero && realTray != hWnd)
                {
                    SendMessageTimeout(realTray, WM_COPYDATA, wParam, lParam, SMTO_ABORTIFHUNG, 300, out IntPtr res);
                    return res;
                }
                return (IntPtr)1;
            }
            catch
            {
                return (IntPtr)1;
            }
        }

        // Forward any other tray-specific messages cleanly
        if (msg >= 0x0400)
        {
            IntPtr realTray = RealExplorerTrayHwnd;
            if (realTray != IntPtr.Zero && realTray != hWnd)
            {
                SendMessageTimeout(realTray, msg, wParam, lParam, SMTO_ABORTIFHUNG, 200, out IntPtr res);
                return res;
            }
        }

        return DefWindowProc(hWnd, msg, wParam, lParam);
    }

    private static void ProcessShellTrayData(IntPtr lpData, int cbData)
    {
        uint sig = (uint)Marshal.ReadInt32(lpData, 0);
        if (sig != SHELLTRAYDATA_SIGNATURE) return;

        uint dwMessage = (uint)Marshal.ReadInt32(lpData, 4);
        IntPtr nidPtr = lpData + 8;
        int nidAvail = cbData - 8;
        if (nidAvail < 24) return;

        uint cbSize = (uint)Marshal.ReadInt32(nidPtr, 0x00);
        uint hWnd32 = (uint)Marshal.ReadInt32(nidPtr, 0x04);
        uint uID = (uint)Marshal.ReadInt32(nidPtr, 0x08);
        uint uFlags = (uint)Marshal.ReadInt32(nidPtr, 0x0C);
        uint uCallbackMessage = (uint)Marshal.ReadInt32(nidPtr, 0x10);
        uint hIcon32 = (uint)Marshal.ReadInt32(nidPtr, 0x14);

        IntPtr ownerHwnd = new((int)hWnd32);
        if (ownerHwnd == IntPtr.Zero) return;

        // Read optional GuidItem (offset 0x3A8, 16 bytes) if packet is large enough
        Guid guidItem = Guid.Empty;
        if ((uFlags & NIF_GUID) != 0 && nidAvail >= 0x3B8)
        {
            byte[] gBytes = new byte[16];
            Marshal.Copy(nidPtr + 0x3A8, gBytes, 0, 16);
            guidItem = new Guid(gBytes);
        }

        string key = guidItem != Guid.Empty ? $"G:{guidItem:N}" : $"H:{ownerHwnd.ToInt64():X}:{uID}";

        if (dwMessage == NIM_DELETE)
        {
            if (Icons.TryRemove(key, out _))
                NotifyIconsChangedDebounced();
            return;
        }

        GetWindowThreadProcessId(ownerHwnd, out uint pid);
        if (pid == 0) return;

        string exePath = QueryProcessExe((int)pid);
        string stem = string.IsNullOrEmpty(exePath) ? "" : Path.GetFileNameWithoutExtension(exePath);
        if (IgnoredProcs.Contains(stem)) return;

        var entry = Icons.GetOrAdd(key, _ => new NativeTrayIcon
        {
            Key = key,
            OwnerHwnd = ownerHwnd,
            Uid = uID,
            GuidItem = guidItem,
            ProcessId = (int)pid,
            ExePath = exePath
        });

        if (dwMessage == NIM_SETVERSION && nidAvail >= 0x324)
        {
            entry.Version = (uint)Marshal.ReadInt32(nidPtr, 0x320);
            entry.UpdatedAt = DateTime.UtcNow;
            return;
        }

        if ((uFlags & NIF_MESSAGE) != 0 && uCallbackMessage != 0)
            entry.CallbackMessage = uCallbackMessage;

        if ((uFlags & NIF_TIP) != 0 && nidAvail >= 0x18 + 2)
        {
            int maxChars = Math.Min(128, (nidAvail - 0x18) / 2);
            string tip = ReadNullTerminatedUnicode(nidPtr + 0x18, maxChars);
            if (!string.IsNullOrWhiteSpace(tip))
                entry.Tooltip = tip;
        }

        if ((uFlags & NIF_STATE) != 0 && nidAvail >= 0x120)
        {
            uint dwState = (uint)Marshal.ReadInt32(nidPtr, 0x118);
            uint dwMask = (uint)Marshal.ReadInt32(nidPtr, 0x11C);
            if ((dwMask & NIS_HIDDEN) != 0)
                entry.Hidden = (dwState & NIS_HIDDEN) != 0;
        }

        if ((uFlags & NIF_ICON) != 0 && hIcon32 != 0)
        {
            var bmp = CloneHIcon(new IntPtr((int)hIcon32));
            if (bmp != null) entry.Icon = bmp;
        }

        if (string.IsNullOrWhiteSpace(entry.Tooltip) && !string.IsNullOrEmpty(stem))
            entry.Tooltip = stem;

        entry.UpdatedAt = DateTime.UtcNow;
        NotifyIconsChangedDebounced();
    }

    private static int _notifyPending;
    private static void NotifyIconsChangedDebounced()
    {
        if (Interlocked.Exchange(ref _notifyPending, 1) != 0) return;
        _ = Task.Run(async () =>
        {
            await Task.Delay(180);
            Interlocked.Exchange(ref _notifyPending, 0);
            IconsChanged?.Invoke();
        });
    }

    public static List<NativeTrayIcon> GetLiveIcons()
    {
        // Prune dead windows automatically
        var live = new List<NativeTrayIcon>();
        foreach (var kv in Icons)
        {
            if (!IsWindow(kv.Value.OwnerHwnd))
            {
                Icons.TryRemove(kv.Key, out _);
                continue;
            }
            if (!kv.Value.Hidden)
                live.Add(kv.Value);
        }
        return live;
    }

    public static NativeTrayIcon? FindByKeyOrProcess(string? nativeKey, int pid, string exePath)
    {
        if (!string.IsNullOrEmpty(nativeKey) && Icons.TryGetValue(nativeKey, out var direct) && IsWindow(direct.OwnerHwnd))
            return direct;

        foreach (var kv in Icons.Values)
        {
            if (!IsWindow(kv.OwnerHwnd)) continue;
            if (kv.ProcessId == pid && kv.CallbackMessage != 0) return kv;
        }

        if (!string.IsNullOrEmpty(exePath))
        {
            foreach (var kv in Icons.Values)
            {
                if (!IsWindow(kv.OwnerHwnd)) continue;
                if (string.Equals(kv.ExePath, exePath, StringComparison.OrdinalIgnoreCase) && kv.CallbackMessage != 0)
                    return kv;
            }
        }
        return null;
    }

    /// <summary>
    /// Dispatches a 100% genuine, 0ms native Windows tray click directly to the application's hidden owner HWND!
    /// Opens the app's native context menu directly under the mouse cursor on Velora's bar with ZERO taskbar flash!
    /// </summary>
    public static bool SendNativeClick(NativeTrayIcon icon, bool rightClick, int screenX, int screenY, bool doubleClick = false)
    {
        if (icon.OwnerHwnd == IntPtr.Zero || icon.CallbackMessage == 0 || !IsWindow(icon.OwnerHwnd))
            return false;

        try
        {
            GetWindowThreadProcessId(icon.OwnerHwnd, out uint pid);
            AllowSetForegroundWindow(pid);
            SetForegroundWindow(icon.OwnerHwnd);

            if (icon.Version >= 4)
            {
                IntPtr wParam = MakeDwordParam(screenX, screenY);
                if (rightClick)
                {
                    PostMessage(icon.OwnerHwnd, icon.CallbackMessage, wParam, MakeDwordParam((int)WM_RBUTTONDOWN, (int)icon.Uid));
                    PostMessage(icon.OwnerHwnd, icon.CallbackMessage, wParam, MakeDwordParam((int)WM_RBUTTONUP, (int)icon.Uid));
                    PostMessage(icon.OwnerHwnd, icon.CallbackMessage, wParam, MakeDwordParam((int)WM_CONTEXTMENU, (int)icon.Uid));
                }
                else if (doubleClick)
                {
                    PostMessage(icon.OwnerHwnd, icon.CallbackMessage, wParam, MakeDwordParam((int)WM_LBUTTONDBLCLK, (int)icon.Uid));
                }
                else
                {
                    PostMessage(icon.OwnerHwnd, icon.CallbackMessage, wParam, MakeDwordParam((int)WM_LBUTTONDOWN, (int)icon.Uid));
                    PostMessage(icon.OwnerHwnd, icon.CallbackMessage, wParam, MakeDwordParam((int)WM_LBUTTONUP, (int)icon.Uid));
                    PostMessage(icon.OwnerHwnd, icon.CallbackMessage, wParam, MakeDwordParam((int)NIN_SELECT, (int)icon.Uid));
                }
            }
            else
            {
                IntPtr wParam = new((int)icon.Uid);
                if (rightClick)
                {
                    PostMessage(icon.OwnerHwnd, icon.CallbackMessage, wParam, (IntPtr)WM_RBUTTONDOWN);
                    PostMessage(icon.OwnerHwnd, icon.CallbackMessage, wParam, (IntPtr)WM_RBUTTONUP);
                    PostMessage(icon.OwnerHwnd, icon.CallbackMessage, wParam, (IntPtr)WM_CONTEXTMENU);
                }
                else if (doubleClick)
                {
                    PostMessage(icon.OwnerHwnd, icon.CallbackMessage, wParam, (IntPtr)WM_LBUTTONDBLCLK);
                }
                else
                {
                    PostMessage(icon.OwnerHwnd, icon.CallbackMessage, wParam, (IntPtr)WM_LBUTTONDOWN);
                    PostMessage(icon.OwnerHwnd, icon.CallbackMessage, wParam, (IntPtr)WM_LBUTTONUP);
                }
            }
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static IntPtr MakeDwordParam(int low, int high)
        => new(((high & 0xFFFF) << 16) | (low & 0xFFFF));

    private static ImageSource? CloneHIcon(IntPtr hIcon)
    {
        try
        {
            var bmp = Imaging.CreateBitmapSourceFromHIcon(hIcon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            bmp.Freeze();
            return bmp;
        }
        catch { return null; }
    }

    private static string ReadNullTerminatedUnicode(IntPtr ptr, int maxChars)
    {
        if (maxChars <= 0) return "";
        char[] buf = new char[maxChars];
        Marshal.Copy(ptr, buf, 0, maxChars);
        int len = Array.IndexOf(buf, '\0');
        return new string(buf, 0, len >= 0 ? len : maxChars).Trim();
    }

    private static string QueryProcessExe(int pid)
    {
        IntPtr h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (h == IntPtr.Zero) return "";
        try
        {
            var sb = new StringBuilder(512);
            uint sz = (uint)sb.Capacity;
            return QueryFullProcessImageName(h, 0, sb, ref sz) && sz > 0 ? sb.ToString(0, (int)sz) : "";
        }
        catch { return ""; }
        finally { CloseHandle(h); }
    }
}
