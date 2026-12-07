using System.Diagnostics;
using System.IO;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using NAudio.CoreAudioApi;

namespace Velora.Services;

public sealed record TrayAppItem(
    string Name,
    string ExePath,
    int ProcessId,
    bool IsPromoted,
    ImageSource? Icon,
    NativeTrayIcon? NativeIcon = null);

public sealed record SystemTrayStatus(
    int VolumePercent,
    bool IsMuted,
    bool HasAudioEndpoint,
    bool NetConnected,
    bool IsWifi,
    string NetName,
    bool HasBattery,
    int BatteryPercent,
    bool IsCharging);

/// <summary>
/// Discovers live Windows 11/10 System Tray apps (via NotifyIconSettings KnownFolder resolution + running processes),
/// provides real Master Volume (NAudio CoreAudio), Network &amp; Battery status, and Windows Quick Settings / Notifications triggers.
/// </summary>
public static class SystemTrayService
{
    private const byte VK_LWIN = 0x5B;
    private const byte VK_A = 0x41;
    private const byte VK_B = 0x42;
    private const byte VK_N = 0x4E;
    private const uint KEYEVENTF_KEYUP = 0x0002;
    private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
    private const int SW_SHOW = 5;
    private const int SW_RESTORE = 9;

    private static readonly HashSet<string> IgnoredProcs = new(StringComparer.OrdinalIgnoreCase)
    {
        "explorer", "svchost", "MoNotificationUx", "SecurityHealthSystray", "ShellExperienceHost", "StartMenuExperienceHost"
    };

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("shell32.dll")]
    private static extern int SHGetKnownFolderPath(ref Guid rfid, uint dwFlags, IntPtr hToken, out IntPtr ppszPath);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint access, bool inherit, int pid);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool QueryFullProcessImageName(IntPtr hProcess, uint flags, StringBuilder exeName, ref uint size);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr hObject);

    [DllImport("user32.dll")]
    private static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc cb, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);

    [DllImport("user32.dll")]
    private static extern int GetWindowTextLength(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int cmd);

    private const uint MOUSEEVENTF_LEFTDOWN = 0x0002;
    private const uint MOUSEEVENTF_LEFTUP = 0x0004;
    private const uint MOUSEEVENTF_RIGHTDOWN = 0x0008;
    private const uint MOUSEEVENTF_RIGHTUP = 0x0010;
    private const byte VK_RETURN = 0x0D;
    private const uint INPUT_MOUSE = 0;
    private const int SW_HIDE = 0;
    private const int SW_SHOWNA = 8;
    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_NOACTIVATE = 0x0010;
    private static readonly IntPtr HWND_TOPMOST = new(-1);

    private delegate bool EnumChildProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool EnumChildWindows(IntPtr hWndParent, EnumChildProc lpEnumFunc, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X, Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT
    {
        public uint type;
        public MOUSEINPUT mi;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MOUSEINPUT
    {
        public int dx;
        public int dy;
        public uint mouseData;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string? cls, string? title);

    [DllImport("user32.dll")]
    private static extern bool IsWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll")]
    private static extern bool SetLayeredWindowAttributes(IntPtr hwnd, uint crKey, byte bAlpha, uint dwFlags);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT pt);

    [DllImport("user32.dll")]
    private static extern bool SetCursorPos(int X, int Y);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    private static readonly Dictionary<Guid, string> KnownFolderCache = new();
    private static readonly Dictionary<string, ImageSource?> SnapshotIconCache = new(StringComparer.OrdinalIgnoreCase);
    private static MMDeviceEnumerator? _audioEnum;

    private static ImageSource? DecodeIconSnapshot(string cacheKey, byte[]? bytes)
    {
        if (bytes == null || bytes.Length < 16) return null;
        string key = $"{cacheKey}:{bytes.Length}";
        if (SnapshotIconCache.TryGetValue(key, out var cached)) return cached;

        try
        {
            var bi = new BitmapImage();
            bi.BeginInit();
            bi.CacheOption = BitmapCacheOption.OnLoad;
            bi.StreamSource = new MemoryStream(bytes);
            bi.EndInit();
            bi.Freeze();
            SnapshotIconCache[key] = bi;
            return bi;
        }
        catch
        {
            return null;
        }
    }

    private static string ResolveKnownFolderPath(string rawPath)
    {
        if (string.IsNullOrWhiteSpace(rawPath)) return "";
        string expanded = Environment.ExpandEnvironmentVariables(rawPath.Trim());
        if (expanded.StartsWith('{'))
        {
            int close = expanded.IndexOf('}');
            if (close > 1 && Guid.TryParse(expanded[1..close], out Guid guid))
            {
                if (!KnownFolderCache.TryGetValue(guid, out string? root))
                {
                    root = "";
                    if (SHGetKnownFolderPath(ref guid, 0, IntPtr.Zero, out IntPtr pPath) == 0 && pPath != IntPtr.Zero)
                    {
                        root = Marshal.PtrToStringUni(pPath) ?? "";
                        Marshal.FreeCoTaskMem(pPath);
                    }
                    KnownFolderCache[guid] = root;
                }
                if (!string.IsNullOrEmpty(root))
                {
                    string rest = expanded[(close + 1)..].TrimStart('\\', '/');
                    return Path.Combine(root, rest);
                }
            }
        }
        return expanded;
    }

    private static Dictionary<string, int> SnapshotRunningProcessesByExe()
    {
        var map = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var sb = new StringBuilder(512);
        foreach (var proc in Process.GetProcesses())
        {
            try
            {
                int pid = proc.Id;
                IntPtr h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
                if (h != IntPtr.Zero)
                {
                    try
                    {
                        uint sz = (uint)sb.Capacity;
                        if (QueryFullProcessImageName(h, 0, sb, ref sz) && sz > 0)
                        {
                            string path = sb.ToString(0, (int)sz);
                            map.TryAdd(path, pid);
                        }
                    }
                    finally { CloseHandle(h); }
                }
            }
            catch { }
            finally { proc.Dispose(); }
        }
        return map;
    }

    public static List<TrayAppItem> GetRunningTrayApps()
    {
        var byExe = new Dictionary<string, (TrayAppItem Item, bool HasSnap)>(StringComparer.OrdinalIgnoreCase);
        var promotedExes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        try
        {
            var running = SnapshotRunningProcessesByExe();
            using var rootKey = Registry.CurrentUser.OpenSubKey(@"Control Panel\NotifyIconSettings");
            if (rootKey != null)
            {
                foreach (string subName in rootKey.GetSubKeyNames())
                {
                    try
                    {
                        using var sub = rootKey.OpenSubKey(subName);
                        if (sub == null) continue;
                        string rawExe = sub.GetValue("ExecutablePath") as string ?? "";
                        if (string.IsNullOrWhiteSpace(rawExe)) continue;

                        string exePath = ResolveKnownFolderPath(rawExe);
                        if (string.IsNullOrWhiteSpace(exePath)) continue;

                        if (!running.TryGetValue(exePath, out int pid)) continue;

                        string procStem = Path.GetFileNameWithoutExtension(exePath);
                        if (IgnoredProcs.Contains(procStem)) continue;

                        string tip = (sub.GetValue("InitialTooltip") as string ?? "").Trim();
                        if (string.IsNullOrWhiteSpace(tip)) tip = procStem;
                        int nl = tip.IndexOfAny(new[] { '\r', '\n' });
                        if (nl > 0) tip = tip[..nl].Trim();

                        object? promObj = sub.GetValue("IsPromoted");
                        bool isPromoted = promObj != null && Convert.ToInt32(promObj) == 1;
                        if (isPromoted) promotedExes.Add(exePath);

                        byte[]? snapBytes = sub.GetValue("IconSnapshot") as byte[];
                        ImageSource? icon = DecodeIconSnapshot(subName, snapBytes);
                        bool hasSnap = icon != null;

                        if (icon == null && File.Exists(exePath))
                            icon = ShellIconService.GetIcon(exePath);

                        var candidate = new TrayAppItem(tip, exePath, pid, isPromoted, icon, NativeIcon: null);

                        if (!byExe.TryGetValue(exePath, out var existing))
                        {
                            byExe[exePath] = (candidate, hasSnap);
                        }
                        else
                        {
                            bool better = (!existing.HasSnap && hasSnap)
                                || (existing.HasSnap == hasSnap && !existing.Item.IsPromoted && isPromoted)
                                || (existing.HasSnap == hasSnap && existing.Item.Icon == null && icon != null);
                            if (better)
                                byExe[exePath] = (candidate, hasSnap);
                        }
                    }
                    catch { }
                }
            }
        }
        catch { }

        // Overlay 100% LIVE native icons captured directly by NativeTrayHostService (WM_COPYDATA):
        // Gives instant 0ms native PostMessage clicks + live dynamic HICON + live tooltips!
        var liveList = new List<TrayAppItem>();
        var coveredExes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var nat in NativeTrayHostService.GetLiveIcons())
        {
            string exe = nat.ExePath ?? "";
            string stem = string.IsNullOrWhiteSpace(exe) ? "" : Path.GetFileNameWithoutExtension(exe);
            if (!string.IsNullOrEmpty(stem) && IgnoredProcs.Contains(stem)) continue;

            string tip = !string.IsNullOrWhiteSpace(nat.Tooltip)
                ? nat.Tooltip
                : (!string.IsNullOrEmpty(exe) && byExe.TryGetValue(exe, out var regMatch) ? regMatch.Item.Name : stem);
            if (string.IsNullOrWhiteSpace(tip)) tip = "App";

            ImageSource? ico = nat.Icon;
            if (ico == null && !string.IsNullOrEmpty(exe) && byExe.TryGetValue(exe, out var regM))
                ico = regM.Item.Icon;
            if (ico == null && File.Exists(exe))
                ico = ShellIconService.GetIcon(exe);

            bool promoted = !string.IsNullOrEmpty(exe) && promotedExes.Contains(exe);
            liveList.Add(new TrayAppItem(tip, exe, nat.ProcessId, promoted, ico, NativeIcon: nat));
            if (!string.IsNullOrEmpty(exe)) coveredExes.Add(exe);
        }

        // Keep any remaining running tray apps (e.g., elevated admin apps) via registry snapshot + UIA fallback
        foreach (var kv in byExe)
        {
            if (!coveredExes.Contains(kv.Key))
                liveList.Add(kv.Value.Item);
        }

        return liveList
            .OrderByDescending(x => x.IsPromoted)
            .ThenByDescending(x => x.NativeIcon != null)
            .ThenBy(x => x.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public static void ActivateTrayApp(TrayAppItem item, Action? openVeloraHub = null)
    {
        try
        {
            if (item.ProcessId == Environment.ProcessId)
            {
                openVeloraHub?.Invoke();
                return;
            }

            // Try to find and restore a real top-level window owned by this process (skip tiny/hidden helper windows)
            IntPtr target = IntPtr.Zero;
            EnumWindows((h, _) =>
            {
                GetWindowThreadProcessId(h, out uint pid);
                if (pid == item.ProcessId && GetWindowTextLength(h) > 0 && GetWindowRect(h, out var r) &&
                    (r.Right - r.Left) > 120 && (r.Bottom - r.Top) > 80)
                {
                    target = h;
                    return false;
                }
                return true;
            }, IntPtr.Zero);

            if (target != IntPtr.Zero)
            {
                ShowWindow(target, SW_RESTORE);
                ShowWindow(target, SW_SHOW);
                SetForegroundWindow(target);
                return;
            }

            // Fallback: re-launching single-instance tray apps (Steam, Discord, PowerToys, OpenRGB, OneDrive) pops open their UI
            if (File.Exists(item.ExePath))
            {
                Process.Start(new ProcessStartInfo(item.ExePath) { UseShellExecute = true });
            }
        }
        catch { }
    }

    public static SystemTrayStatus ReadSystemStatus()
    {
        // Volume via NAudio CoreAudio
        int vol = 50;
        bool muted = false;
        bool hasAudio = false;
        try
        {
            _audioEnum ??= new MMDeviceEnumerator();
            using var dev = _audioEnum.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            if (dev?.AudioEndpointVolume != null)
            {
                vol = (int)Math.Round(dev.AudioEndpointVolume.MasterVolumeLevelScalar * 100f);
                muted = dev.AudioEndpointVolume.Mute;
                hasAudio = true;
            }
        }
        catch { }

        // Network
        bool netUp = false, isWifi = false;
        string netName = "Sem conexão";
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up) continue;
                if (nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
                var props = nic.GetIPProperties();
                if (props.GatewayAddresses.Count == 0) continue;
                netUp = true;
                isWifi = nic.NetworkInterfaceType == NetworkInterfaceType.Wireless80211;
                netName = nic.Name;
                break;
            }
        }
        catch { }

        // Battery
        bool hasBat = false, charging = false;
        int batPct = 100;
        try
        {
            var ps = System.Windows.Forms.SystemInformation.PowerStatus;
            if (ps.BatteryChargeStatus != System.Windows.Forms.BatteryChargeStatus.NoSystemBattery &&
                ps.BatteryChargeStatus != System.Windows.Forms.BatteryChargeStatus.Unknown)
            {
                hasBat = true;
                batPct = (int)Math.Round(Math.Clamp(ps.BatteryLifePercent, 0f, 1f) * 100f);
                charging = ps.PowerLineStatus == System.Windows.Forms.PowerLineStatus.Online;
            }
        }
        catch { }

        return new SystemTrayStatus(vol, muted, hasAudio, netUp, isWifi, netName, hasBat, batPct, charging);
    }

    public static void ToggleMute()
    {
        try
        {
            _audioEnum ??= new MMDeviceEnumerator();
            using var dev = _audioEnum.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            if (dev?.AudioEndpointVolume != null)
                dev.AudioEndpointVolume.Mute = !dev.AudioEndpointVolume.Mute;
        }
        catch { }
    }

    public static void StepMasterVolume(float deltaScalar)
    {
        try
        {
            _audioEnum ??= new MMDeviceEnumerator();
            using var dev = _audioEnum.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            if (dev?.AudioEndpointVolume != null)
            {
                float cur = dev.AudioEndpointVolume.MasterVolumeLevelScalar;
                dev.AudioEndpointVolume.MasterVolumeLevelScalar = Math.Clamp(cur + deltaScalar, 0f, 1f);
                if (deltaScalar > 0 && dev.AudioEndpointVolume.Mute)
                    dev.AudioEndpointVolume.Mute = false;
            }
        }
        catch { }
    }

    public static void OpenQuickSettings() => SendWinChord(VK_A);
    public static void OpenNotificationCenter() => SendWinChord(VK_N);
    public static void FocusNativeTray() => SendWinChord(VK_B);

    private static readonly object NativeMenuLock = new();

    /// <summary>
    /// Dispatches a genuine Left-Click or Right-Click directly onto the app's REAL Windows tray icon button
    /// on a dedicated STA thread (required for Windows 11 XAML Island UIA providers), repositioning any opened
    /// native popup menu (#32768) right to where the user clicked on Velora.
    /// </summary>
    public static void DispatchNativeTrayClickAsync(
        TrayAppItem item,
        bool rightClick,
        int clickScreenX,
        int clickScreenY,
        Action? openVeloraHub = null,
        Action<TrayAppItem>? onNotFoundFallback = null)
    {
        // For Velora itself
        if (item.ProcessId == Environment.ProcessId)
        {
            if (rightClick)
            {
                var cm = BuildVeloraOwnMenu(openVeloraHub);
                cm.IsOpen = true;
            }
            else
            {
                openVeloraHub?.Invoke();
            }
            return;
        }

        // PRIORITY 1: 100% NATIVE 0ms PostMessage directly to the app's tray HWND (ZERO Windows taskbar flash!)
        var nativeIcon = item.NativeIcon ?? NativeTrayHostService.FindByKeyOrProcess(null, item.ProcessId, item.ExePath);
        if (nativeIcon != null &&
            NativeTrayHostService.SendNativeClick(nativeIcon, rightClick, clickScreenX, clickScreenY))
        {
            WriteDiagLog($"[{DateTime.Now:HH:mm:ss}] NATIVE 0ms {(rightClick ? "RIGHT" : "LEFT")}-CLICK -> '{item.Name}' HWND=0x{nativeIcon.OwnerHwnd.ToInt64():X} Msg=0x{nativeIcon.CallbackMessage:X} Ver={nativeIcon.Version} at ({clickScreenX},{clickScreenY})");
            return;
        }

        // PRIORITY 2 (fallback for elevated admin apps): STA UIA dispatch on Explorer's real taskbar
        var sta = new Thread(() =>
        {
            bool handled = InvokeNativeTrayClickCore(item, rightClick, clickScreenX, clickScreenY);
            if (!handled)
            {
                if (!rightClick)
                {
                    ActivateTrayApp(item, openVeloraHub);
                }
                else if (onNotFoundFallback != null)
                {
                    System.Windows.Application.Current?.Dispatcher.BeginInvoke(() => onNotFoundFallback(item));
                }
            }
        });
        sta.SetApartmentState(ApartmentState.STA);
        sta.IsBackground = true;
        sta.Start();
    }

    private static bool InvokeNativeTrayClickCore(TrayAppItem item, bool rightClick, int clickX, int clickY)
    {
        if (!Monitor.TryEnter(NativeMenuLock, 300)) return false;

        IntPtr trayHwnd = NativeTrayHostService.RealExplorerTrayHwnd;
        if (trayHwnd == IntPtr.Zero) { Monitor.Exit(NativeMenuLock); return false; }

        var log = new StringBuilder();
        log.AppendLine($"[{DateTime.Now:HH:mm:ss}] {(rightClick ? "RIGHT" : "LEFT")}-CLICK Target: Name='{item.Name}' Exe='{item.ExePath}' PID={item.ProcessId} Click=({clickX},{clickY})");

        bool wasHidden = !IsWindowVisible(trayHwnd);
        bool openedOverflow = false;
        IntPtr ovHwnd = IntPtr.Zero;

        try
        {
            TaskbarStylerService.PauseNativeHide = true;

            var existingMenus = SnapshotPopupMenus(item.ProcessId);

            // Make Shell_TrayWnd visible cleanly (NEVER force WS_EX_LAYERED onto Win11 XAML taskbar or UIA returns 0 buttons!)
            TaskbarStylerService.EnsureOpaque(trayHwnd);
            if (wasHidden)
            {
                ShowWindow(trayHwnd, SW_SHOWNA);
                Thread.Sleep(180);
            }

            // If Windows native taskbar is auto-hidden (height <= 4px or offscreen), wake it via Win+B
            if (GetWindowRect(trayHwnd, out var tbRect))
            {
                log.AppendLine($"Shell_TrayWnd Rect=({tbRect.Left},{tbRect.Top},{tbRect.Right},{tbRect.Bottom}) Vis={IsWindowVisible(trayHwnd)}");
                if (tbRect.Bottom - tbRect.Top <= 6 || tbRect.Top >= System.Windows.Forms.Screen.PrimaryScreen!.Bounds.Bottom - 4)
                {
                    FocusNativeTray();
                    Thread.Sleep(180);
                }
            }

            var keywords = CollectMatchKeywords(item);
            log.AppendLine("Keywords: " + string.Join(", ", keywords));

            // 1. Search promoted icons on Shell_TrayWnd AND its DesktopWindowContentBridge children
            var btn = FindBestTrayButtonDeep(trayHwnd, keywords, log, "Shell_TrayWnd");

            // 2. If not on main taskbar, open Windows Overflow ("^") and search TopLevelWindowForOverflowXamlIsland
            if (btn == null)
            {
                var chevron = FindOverflowChevronDeep(trayHwnd, log);
                if (chevron != null)
                {
                    openedOverflow = InvokeOrClickElement(chevron);
                }
                else
                {
                    // Fallback: Win+B focuses chevron on Win11, Enter opens Overflow XAML Island!
                    log.AppendLine("Chevron not found via UIA; waking overflow via Win+B + Enter");
                    FocusNativeTray();
                    Thread.Sleep(140);
                    SendKeyTap(VK_RETURN);
                    openedOverflow = true;
                }

                if (openedOverflow)
                {
                    Thread.Sleep(240);
                    ovHwnd = FindOverflowWindow();
                    log.AppendLine($"Overflow HWND={ovHwnd}");
                    if (ovHwnd != IntPtr.Zero)
                    {
                        btn = FindBestTrayButtonDeep(ovHwnd, keywords, log, "OverflowWindow");
                    }
                }
            }

            if (btn == null)
            {
                log.AppendLine("RESULT: Tray button not found in Shell_TrayWnd or Overflow.");
                WriteDiagLog(log.ToString());
                RestoreAfterClick(trayHwnd, wasHidden, ovHwnd, openedOverflow);
                return false;
            }

            var rect = btn.Current.BoundingRectangle;
            log.AppendLine($"MATCHED BUTTON: Name='{btn.Current.Name}' AutoId='{btn.Current.AutomationId}' Rect=({rect.Left:0},{rect.Top:0},{rect.Width:0}x{rect.Height:0})");

            if (rect.IsEmpty || rect.Width < 2 || rect.Height < 2)
            {
                WriteDiagLog(log.ToString());
                RestoreAfterClick(trayHwnd, wasHidden, ovHwnd, openedOverflow);
                return false;
            }

            int cx = (int)(rect.Left + rect.Width / 2);
            int cy = (int)(rect.Top + rect.Height / 2);

            SetCursorPos(cx, cy);
            Thread.Sleep(35);
            if (rightClick) SendMouseClick(MOUSEEVENTF_RIGHTDOWN, MOUSEEVENTF_RIGHTUP);
            else SendMouseClick(MOUSEEVENTF_LEFTDOWN, MOUSEEVENTF_LEFTUP);

            // Move cursor RIGHT BACK to Velora's bar ~12ms after UP so apps calling GetCursorPos()
            // inside WM_RBUTTONUP / WM_LBUTTONUP open their native menu directly on Velora's bar!
            Thread.Sleep(12);
            SetCursorPos(clickX, clickY);

            // Immediately dismiss Overflow & hidden native taskbar so native tray does not linger on screen
            if (openedOverflow && ovHwnd != IntPtr.Zero && IsWindow(ovHwnd))
                ShowWindow(ovHwnd, SW_HIDE);
            if (wasHidden)
                ShowWindow(trayHwnd, SW_HIDE);

            // Wait for the app's real native popup menu (#32768 or app popup) and snap it onto Velora's bar if needed
            IntPtr menuHwnd = IntPtr.Zero;
            for (int attempt = 0; attempt < 16; attempt++)
            {
                Thread.Sleep(35);
                var nowMenus = SnapshotPopupMenus(item.ProcessId);
                menuHwnd = nowMenus.FirstOrDefault(h => !existingMenus.Contains(h));
                if (menuHwnd != IntPtr.Zero) break;
            }

            if (menuHwnd != IntPtr.Zero)
            {
                if (GetWindowRect(menuHwnd, out var mr))
                {
                    int mw = Math.Max(120, mr.Right - mr.Left);
                    int mh = Math.Max(60, mr.Bottom - mr.Top);
                    var scr = System.Windows.Forms.Screen.FromPoint(new System.Drawing.Point(clickX, clickY)).Bounds;

                    // Only reposition if the menu didn't already open near clickX/clickY
                    bool alreadyNear = Math.Abs(mr.Left - clickX) < mw + 60 && Math.Abs(mr.Top - clickY) < mh + 80;
                    if (!alreadyNear)
                    {
                        int tx = Math.Clamp(clickX, scr.Left + 6, Math.Max(scr.Left + 6, scr.Right - mw - 6));
                        int ty = clickY < scr.Top + scr.Height / 2
                            ? Math.Clamp(clickY + 6, scr.Top + 6, Math.Max(scr.Top + 6, scr.Bottom - mh - 6))
                            : Math.Clamp(clickY - mh - 6, scr.Top + 6, Math.Max(scr.Top + 6, scr.Bottom - mh - 6));

                        SetWindowPos(menuHwnd, HWND_TOPMOST, tx, ty, 0, 0, SWP_NOSIZE | SWP_NOACTIVATE);
                        log.AppendLine($"REPOSITIONED native menu HWND={menuHwnd} ({mw}x{mh}) -> ({tx},{ty})");
                    }
                    else
                    {
                        log.AppendLine($"Native menu HWND={menuHwnd} ({mw}x{mh}) opened directly at Velora bar ({mr.Left},{mr.Top})!");
                    }
                }

                WriteDiagLog(log.ToString());
                TaskbarStylerService.PauseNativeHide = false;
                return true;
            }
            else
            {
                log.AppendLine($"Native {(rightClick ? "right" : "left")}-click delivered (no #32768 popup detected).");
                WriteDiagLog(log.ToString());
                TaskbarStylerService.PauseNativeHide = false;
                return true;
            }
        }
        catch (Exception ex)
        {
            log.AppendLine("EXCEPTION: " + ex.Message);
            WriteDiagLog(log.ToString());
            RestoreAfterClick(trayHwnd, wasHidden, ovHwnd, openedOverflow);
            return false;
        }
        finally
        {
            Monitor.Exit(NativeMenuLock);
        }
    }

    private static void RestoreAfterClick(IntPtr trayHwnd, bool wasHidden, IntPtr ovHwnd, bool openedOverflow)
    {
        try
        {
            if (openedOverflow && ovHwnd != IntPtr.Zero && IsWindow(ovHwnd))
                ShowWindow(ovHwnd, SW_HIDE);
            TaskbarStylerService.EnsureOpaque(trayHwnd);
            if (wasHidden)
                ShowWindow(trayHwnd, SW_HIDE);
        }
        catch { }
        finally
        {
            TaskbarStylerService.PauseNativeHide = false;
        }
    }

    private static void SendMouseClick(uint downFlag, uint upFlag)
    {
        var down = new INPUT { type = INPUT_MOUSE, mi = new MOUSEINPUT { dwFlags = downFlag } };
        var up = new INPUT { type = INPUT_MOUSE, mi = new MOUSEINPUT { dwFlags = upFlag } };
        SendInput(1, new[] { down }, Marshal.SizeOf<INPUT>());
        Thread.Sleep(35);
        SendInput(1, new[] { up }, Marshal.SizeOf<INPUT>());
    }

    private static void SendKeyTap(byte vk)
    {
        keybd_event(vk, 0, 0, UIntPtr.Zero);
        Thread.Sleep(20);
        keybd_event(vk, 0, KEYEVENTF_KEYUP, UIntPtr.Zero);
    }

    private static AutomationElement? FindBestTrayButtonDeep(IntPtr parentHwnd, List<string> keywords, StringBuilder log, string tag)
    {
        var found = FindBestTrayButton(parentHwnd, keywords, log, tag);
        if (found != null) return found;

        // Also inspect child HWNDs (Windows 11 DesktopWindowContentBridge / TrayNotifyWnd / ToolbarWindow32)
        var children = new List<IntPtr>();
        EnumChildWindows(parentHwnd, (ch, _) => { children.Add(ch); return true; }, IntPtr.Zero);
        var cls = new StringBuilder(96);
        foreach (var ch in children)
        {
            cls.Clear();
            GetClassName(ch, cls, cls.Capacity);
            string c = cls.ToString();
            if (c.Contains("Bridge", StringComparison.OrdinalIgnoreCase) ||
                c.Contains("Tray", StringComparison.OrdinalIgnoreCase) ||
                c.Contains("Toolbar", StringComparison.OrdinalIgnoreCase))
            {
                found = FindBestTrayButton(ch, keywords, log, $"{tag}/{c}");
                if (found != null) return found;
            }
        }
        return null;
    }

    private static AutomationElement? FindOverflowChevronDeep(IntPtr trayHwnd, StringBuilder log)
    {
        var c = FindOverflowChevron(trayHwnd, log);
        if (c != null) return c;
        var children = new List<IntPtr>();
        EnumChildWindows(trayHwnd, (ch, _) => { children.Add(ch); return true; }, IntPtr.Zero);
        foreach (var ch in children)
        {
            c = FindOverflowChevron(ch, log);
            if (c != null) return c;
        }
        return null;
    }

    private static bool InvokeOrClickElement(AutomationElement el)
    {
        try
        {
            if (el.TryGetCurrentPattern(InvokePattern.Pattern, out object? invObj) && invObj is InvokePattern inv)
            {
                inv.Invoke();
                return true;
            }
            var r = el.Current.BoundingRectangle;
            if (!r.IsEmpty && r.Width > 2 && r.Height > 2)
            {
                SetCursorPos((int)(r.Left + r.Width / 2), (int)(r.Top + r.Height / 2));
                Thread.Sleep(20);
                var down = new INPUT { type = INPUT_MOUSE, mi = new MOUSEINPUT { dwFlags = 0x0002 /* LEFTDOWN */ } };
                var up = new INPUT { type = INPUT_MOUSE, mi = new MOUSEINPUT { dwFlags = 0x0004 /* LEFTUP */ } };
                SendInput(1, new[] { down }, Marshal.SizeOf<INPUT>());
                Thread.Sleep(25);
                SendInput(1, new[] { up }, Marshal.SizeOf<INPUT>());
                return true;
            }
        }
        catch { }
        return false;
    }

    private static IntPtr FindOverflowWindow()
    {
        IntPtr h = FindWindow("TopLevelWindowForOverflowXamlIsland", null);
        if (h != IntPtr.Zero && IsWindowVisible(h)) return h;
        h = FindWindow("NotifyIconOverflowWindow", null);
        if (h != IntPtr.Zero && IsWindowVisible(h)) return h;
        return IntPtr.Zero;
    }

    private static HashSet<IntPtr> SnapshotPopupMenus(int appPid)
    {
        var set = new HashSet<IntPtr>();
        var cls = new StringBuilder(96);
        EnumWindows((h, _) =>
        {
            if (!IsWindowVisible(h)) return true;
            cls.Clear();
            GetClassName(h, cls, cls.Capacity);
            string c = cls.ToString();
            if (c == "#32768" || c.Contains("Popup", StringComparison.OrdinalIgnoreCase) || c.Contains("Menu", StringComparison.OrdinalIgnoreCase))
            {
                set.Add(h);
                return true;
            }
            GetWindowThreadProcessId(h, out uint pid);
            if (pid == appPid && GetWindowRect(h, out var r))
            {
                int w = r.Right - r.Left, hh = r.Bottom - r.Top;
                if (w is > 80 and < 520 && hh is > 40 and < 900)
                    set.Add(h);
            }
            return true;
        }, IntPtr.Zero);
        return set;
    }

    private static List<string> CollectMatchKeywords(TrayAppItem item)
    {
        var list = new List<string>();
        void Add(string? s)
        {
            if (string.IsNullOrWhiteSpace(s)) return;
            s = s.Trim();
            if (s.Length >= 2 && !list.Contains(s, StringComparer.OrdinalIgnoreCase))
                list.Add(s);
        }

        Add(item.Name);
        string stem = Path.GetFileNameWithoutExtension(item.ExePath);
        Add(stem);

        // Read PE VersionInfo (crucial for nvcontainer -> NVIDIA, OneDrive, Spotify, LogiTune, etc.)
        try
        {
            if (File.Exists(item.ExePath))
            {
                var vi = FileVersionInfo.GetVersionInfo(item.ExePath);
                Add(vi.ProductName);
                Add(vi.FileDescription);
                Add(vi.CompanyName);
            }
        }
        catch { }

        string lowStem = stem.ToLowerInvariant();
        if (lowStem.Contains("nvcontainer") || lowStem.Contains("nvdisplay")) Add("NVIDIA");
        if (lowStem.Contains("onedrive")) Add("OneDrive");
        if (lowStem.Contains("spotify")) Add("Spotify");
        if (lowStem.Contains("whatsapp")) Add("WhatsApp");
        if (lowStem.Contains("discord")) Add("Discord");
        if (lowStem.Contains("steam")) Add("Steam");
        if (lowStem.Contains("openrgb")) Add("OpenRGB");
        if (lowStem.Contains("logitune")) { Add("Logi"); Add("Tune"); }
        if (lowStem.Contains("powertoys.awake")) Add("Awake");
        if (lowStem.Contains("powertoys")) Add("PowerToys");
        if (lowStem.Contains("translucenttb")) Add("TranslucentTB");
        if (lowStem.Contains("openvpn")) Add("OpenVPN");

        return list;
    }

    private static readonly HashSet<string> StopWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "windows", "microsoft", "for", "the", "app", "gui", "client", "service", "host",
        "helper", "tray", "icon", "system", "desktop", "suite", "corporation", "inc", "llc", "ltd"
    };

    private static AutomationElement? FindBestTrayButton(IntPtr hwnd, List<string> keywords, StringBuilder log, string sourceTag)
    {
        try
        {
            var root = AutomationElement.FromHandle(hwnd);
            if (root == null) return null;
            var buttons = root.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button));
            bool isOverflow = sourceTag.StartsWith("Overflow", StringComparison.OrdinalIgnoreCase);
            log.AppendLine($"{sourceTag}: {buttons.Count} buttons found");

            AutomationElement? best = null;
            int bestScore = 0;

            foreach (AutomationElement el in buttons)
            {
                string name = (el.Current.Name ?? "").Trim();
                string aid = (el.Current.AutomationId ?? "").Trim();
                if (string.IsNullOrWhiteSpace(name)) continue;

                // CRITICAL: On Shell_TrayWnd, ONLY match real app tray icons (AutoId == NotifyItemIcon)!
                // System icons (Input Indicator, Clock, Volume, Network, Chevron) have AutoId == SystemTrayIcon and must NEVER be matched!
                bool isNotifyIcon = aid.Equals("NotifyItemIcon", StringComparison.OrdinalIgnoreCase)
                                    || aid.Contains("NotifyItem", StringComparison.OrdinalIgnoreCase);

                if (!isOverflow && !isNotifyIcon)
                    continue;

                int score = ScoreMatch(name, isNotifyIcon, keywords);
                log.AppendLine($"   [{aid}] '{name.Replace("\r", "").Replace("\n", " | ")}' -> score={score}");
                if (score > bestScore)
                {
                    bestScore = score;
                    best = el;
                }
            }

            return bestScore >= 45 ? best : null;
        }
        catch (Exception ex)
        {
            log.AppendLine($"{sourceTag} UIA err: {ex.Message}");
            return null;
        }
    }

    private static int ScoreMatch(string uiaName, bool isNotify, List<string> keywords)
    {
        int best = 0;
        string firstLine = uiaName.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.Trim() ?? uiaName;

        for (int i = 0; i < keywords.Count; i++)
        {
            string kw = keywords[i];
            if (StopWords.Contains(kw)) continue;

            if (string.Equals(firstLine, kw, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(uiaName, kw, StringComparison.OrdinalIgnoreCase))
                best = Math.Max(best, 100 - i);
            else if (uiaName.Contains(kw, StringComparison.OrdinalIgnoreCase) && kw.Length >= 4)
                best = Math.Max(best, 80 - i + Math.Min(15, kw.Length));
            else if (kw.Contains(firstLine, StringComparison.OrdinalIgnoreCase) && firstLine.Length >= 4 && !StopWords.Contains(firstLine))
                best = Math.Max(best, 65 - i);
            else
            {
                var tokens = kw.Split(new[] { ' ', '-', '_', '.', '—' }, StringSplitOptions.RemoveEmptyEntries)
                    .Where(t => t.Length >= 3 && !StopWords.Contains(t))
                    .ToList();
                int hits = tokens.Count(t => uiaName.Contains(t, StringComparison.OrdinalIgnoreCase));
                if (hits > 0) best = Math.Max(best, 46 + hits * 16);
            }
        }
        if (best > 0 && isNotify) best += 15;
        return best;
    }

    private static AutomationElement? FindOverflowChevron(IntPtr trayHwnd, StringBuilder log)
    {
        try
        {
            var root = AutomationElement.FromHandle(trayHwnd);
            if (root == null) return null;
            var buttons = root.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button));
            foreach (AutomationElement el in buttons)
            {
                string aid = el.Current.AutomationId ?? "";
                string name = el.Current.Name ?? "";
                if (name.Contains("ocult", StringComparison.OrdinalIgnoreCase) ||
                    name.Contains("hidden", StringComparison.OrdinalIgnoreCase) ||
                    name.Contains("overflow", StringComparison.OrdinalIgnoreCase) ||
                    aid.Contains("Overflow", StringComparison.OrdinalIgnoreCase) ||
                    aid.Contains("Chevron", StringComparison.OrdinalIgnoreCase))
                {
                    log.AppendLine($"Found Overflow Chevron: [{aid}] '{name}'");
                    return el;
                }
            }
        }
        catch { }
        return null;
    }

    private static void WriteDiagLog(string text)
    {
        try
        {
            string p = Path.Combine(Velora.Core.AppConfig.AppDir, "tray_menu.log");
            File.WriteAllText(p, text);
        }
        catch { }
    }

    private static ContextMenu BuildVeloraOwnMenu(Action? openVeloraHub)
    {
        var cm = new ContextMenu();
        AddItem(cm, "✦ Abrir Velora Hub", () => openVeloraHub?.Invoke());
        AddItem(cm, "↺ Restaurar Barra Nativa do Windows", TaskbarStylerService.RestoreNativeTaskbar);
        cm.Items.Add(new Separator());
        AddItem(cm, "✕ Sair do Velora", () => System.Windows.Application.Current?.Shutdown());
        return cm;
    }

    /// <summary>
    /// Minimal fallback ONLY if an app's native tray button does not exist in Windows UIA.
    /// </summary>
    public static ContextMenu BuildMinimalFallbackMenu(TrayAppItem app, Action? openVeloraHub = null)
    {
        var cm = new ContextMenu();
        AddItem(cm, $"↗ Abrir {app.Name}", () => ActivateTrayApp(app, openVeloraHub));
        if (File.Exists(app.ExePath))
        {
            AddItem(cm, "📂 Abrir local do arquivo", () =>
            {
                try { Process.Start("explorer.exe", $"/select,\"{app.ExePath}\""); } catch { }
            });
        }
        cm.Items.Add(new Separator());
        AddItem(cm, "✕ Encerrar aplicativo", () =>
        {
            try
            {
                using var p = Process.GetProcessById(app.ProcessId);
                if (!p.CloseMainWindow()) p.Kill();
            }
            catch { }
        });
        return cm;
    }

    private static void AddItem(ContextMenu cm, string header, Action onClick)
    {
        var mi = new MenuItem { Header = header };
        mi.Click += (_, _) => onClick();
        cm.Items.Add(mi);
    }

    private static void SendWinChord(byte vk)
    {
        try
        {
            keybd_event(VK_LWIN, 0, 0, UIntPtr.Zero);
            keybd_event(vk, 0, 0, UIntPtr.Zero);
            keybd_event(vk, 0, KEYEVENTF_KEYUP, UIntPtr.Zero);
            keybd_event(VK_LWIN, 0, KEYEVENTF_KEYUP, UIntPtr.Zero);
        }
        catch { }
    }
}
