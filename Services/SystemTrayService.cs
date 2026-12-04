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
    ImageSource? Icon);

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

    private const uint MOUSEEVENTF_RIGHTDOWN = 0x0008;
    private const uint MOUSEEVENTF_RIGHTUP = 0x0010;
    private const int SW_HIDE = 0;

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X, Y; }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string? cls, string? title);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT pt);

    [DllImport("user32.dll")]
    private static extern bool SetCursorPos(int X, int Y);

    [DllImport("user32.dll")]
    private static extern void mouse_event(uint dwFlags, uint dx, uint dy, uint dwData, UIntPtr dwExtraInfo);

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

                        // Priority 1: Exact Windows 11 tray PNG stored in IconSnapshot (works for Spotify/UWP, NVIDIA, PowerToys Awake, etc.!)
                        byte[]? snapBytes = sub.GetValue("IconSnapshot") as byte[];
                        ImageSource? icon = DecodeIconSnapshot(subName, snapBytes);
                        bool hasSnap = icon != null;

                        // Priority 2: Extract icon from executable file
                        if (icon == null && File.Exists(exePath))
                            icon = ShellIconService.GetIcon(exePath);

                        var candidate = new TrayAppItem(tip, exePath, pid, isPromoted, icon);

                        if (!byExe.TryGetValue(exePath, out var existing))
                        {
                            byExe[exePath] = (candidate, hasSnap);
                        }
                        else
                        {
                            // Prefer entry with real IconSnapshot, or promoted, or non-generic tooltip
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

        return byExe.Values
            .Select(v => v.Item)
            .OrderByDescending(x => x.IsPromoted)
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

            // Try to find and restore a top-level window owned by this process
            IntPtr target = IntPtr.Zero;
            EnumWindows((h, _) =>
            {
                GetWindowThreadProcessId(h, out uint pid);
                if (pid == item.ProcessId && GetWindowTextLength(h) > 0)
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

    /// <summary>
    /// Attempts to trigger the authentic Windows native tray icon right-click menu via UI Automation.
    /// Returns true if the native tray icon button was found and right-clicked.
    /// </summary>
    public static bool TryInvokeNativeTrayRightClick(TrayAppItem item)
    {
        IntPtr trayHwnd = FindWindow("Shell_TrayWnd", null);
        if (trayHwnd == IntPtr.Zero) return false;

        bool wasHidden = !IsWindowVisible(trayHwnd);
        try
        {
            if (wasHidden)
            {
                ShowWindow(trayHwnd, SW_SHOW);
                Thread.Sleep(90);
            }

            string stem = Path.GetFileNameWithoutExtension(item.ExePath);
            var btn = FindTrayButtonInWindow(trayHwnd, item.Name, stem);

            // If not directly visible on the tray bar, try opening the Windows Overflow ("^") chevron
            if (btn == null)
            {
                var overflowChevron = FindOverflowChevron(trayHwnd);
                if (overflowChevron != null && overflowChevron.TryGetCurrentPattern(InvokePattern.Pattern, out object? invObj) && invObj is InvokePattern inv)
                {
                    inv.Invoke();
                    Thread.Sleep(140);
                    IntPtr ovHwnd = FindWindow("TopLevelWindowForOverflowXamlIsland", null);
                    if (ovHwnd == IntPtr.Zero) ovHwnd = FindWindow("NotifyIconOverflowWindow", null);
                    if (ovHwnd != IntPtr.Zero)
                        btn = FindTrayButtonInWindow(ovHwnd, item.Name, stem);
                }
            }

            if (btn != null)
            {
                var rect = btn.Current.BoundingRectangle;
                if (!rect.IsEmpty && rect.Width > 2 && rect.Height > 2)
                {
                    GetCursorPos(out var orig);
                    int cx = (int)(rect.Left + rect.Width / 2);
                    int cy = (int)(rect.Top + rect.Height / 2);
                    SetCursorPos(cx, cy);
                    Thread.Sleep(25);
                    mouse_event(MOUSEEVENTF_RIGHTDOWN, 0, 0, 0, UIntPtr.Zero);
                    Thread.Sleep(25);
                    mouse_event(MOUSEEVENTF_RIGHTUP, 0, 0, 0, UIntPtr.Zero);
                    Thread.Sleep(45);
                    SetCursorPos(orig.X, orig.Y);
                    return true;
                }
            }
        }
        catch { }

        if (wasHidden)
        {
            try { ShowWindow(trayHwnd, SW_HIDE); } catch { }
        }
        return false;
    }

    private static AutomationElement? FindTrayButtonInWindow(IntPtr hwnd, string appName, string procStem)
    {
        try
        {
            var root = AutomationElement.FromHandle(hwnd);
            if (root == null) return null;
            var buttons = root.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button));
            foreach (AutomationElement el in buttons)
            {
                string name = el.Current.Name ?? "";
                if (string.IsNullOrWhiteSpace(name)) continue;
                if (name.Contains(appName, StringComparison.OrdinalIgnoreCase) ||
                    (!string.IsNullOrWhiteSpace(procStem) && procStem.Length >= 3 && name.Contains(procStem, StringComparison.OrdinalIgnoreCase)))
                {
                    return el;
                }
            }
        }
        catch { }
        return null;
    }

    private static AutomationElement? FindOverflowChevron(IntPtr trayHwnd)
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
                if (aid.Contains("SystemTrayIcon", StringComparison.OrdinalIgnoreCase) &&
                    (name.Contains("ocult", StringComparison.OrdinalIgnoreCase) || name.Contains("hidden", StringComparison.OrdinalIgnoreCase) || name.Contains("overflow", StringComparison.OrdinalIgnoreCase)))
                    return el;
                if (aid.Contains("Overflow", StringComparison.OrdinalIgnoreCase) || name.Contains("Mostrar ícones ocultos", StringComparison.OrdinalIgnoreCase) || name.Contains("Show Hidden Icons", StringComparison.OrdinalIgnoreCase))
                    return el;
            }
        }
        catch { }
        return null;
    }

    /// <summary>
    /// Builds a rich, app-aware right-click ContextMenu for any tray icon, including an option to
    /// invoke the native Windows tray menu, app-specific quick actions, open/restart/exit controls.
    /// </summary>
    public static ContextMenu BuildTrayContextMenu(
        TrayAppItem app,
        Action? openVeloraHub = null,
        SystemMediaSessionService? sysMedia = null)
    {
        var cm = new ContextMenu();
        string stem = Path.GetFileNameWithoutExtension(app.ExePath).ToLowerInvariant();
        string lowName = app.Name.ToLowerInvariant();

        // Special full menu for Velora itself
        if (app.ProcessId == Environment.ProcessId)
        {
            AddItem(cm, "✦ Abrir Velora Hub", () => openVeloraHub?.Invoke());
            AddItem(cm, "↺ Restaurar Barra Nativa do Windows", TaskbarStylerService.RestoreNativeTaskbar);
            cm.Items.Add(new Separator());
            AddItem(cm, "✕ Sair do Velora", () => System.Windows.Application.Current?.Shutdown());
            return cm;
        }

        // Primary open action
        AddItem(cm, $"↗ Abrir {app.Name}", () => ActivateTrayApp(app, openVeloraHub));
        AddItem(cm, "📋 Menu Nativo da Bandeja", () => _ = Task.Run(() => TryInvokeNativeTrayRightClick(app)));

        // App-specific quick actions!
        if (stem == "steam" || lowName.Contains("steam"))
        {
            cm.Items.Add(new Separator());
            AddItem(cm, "🎮 Biblioteca Steam", () => LaunchUri("steam://open/games"));
            AddItem(cm, "👥 Amigos", () => LaunchUri("steam://open/friends"));
            AddItem(cm, "🛒 Loja Steam", () => LaunchUri("steam://store"));
            AddItem(cm, "⬇ Downloads", () => LaunchUri("steam://open/downloads"));
            AddItem(cm, "⚙ Configurações Steam", () => LaunchUri("steam://open/settings"));
        }
        else if (stem == "spotify" || lowName.Contains("spotify"))
        {
            cm.Items.Add(new Separator());
            if (sysMedia != null)
            {
                AddItem(cm, "⏯ Play / Pausar", () => _ = sysMedia.TogglePlayPauseAsync());
                AddItem(cm, "⏭ Próxima faixa", () => _ = sysMedia.NextAsync());
                AddItem(cm, "⏮ Faixa anterior", () => _ = sysMedia.PreviousAsync());
            }
            AddItem(cm, "🎵 Abrir Spotify", () => LaunchUri("spotify:"));
        }
        else if (stem.Contains("onedrive") || lowName.Contains("onedrive"))
        {
            cm.Items.Add(new Separator());
            string od = Environment.GetEnvironmentVariable("OneDrive") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "OneDrive");
            if (Directory.Exists(od))
                AddItem(cm, "☁ Abrir pasta OneDrive", () => LaunchUri(od));
        }
        else if (stem.Contains("powertoys") || lowName.Contains("powertoys"))
        {
            cm.Items.Add(new Separator());
            AddItem(cm, "⚙ Abrir Configurações PowerToys", () => ActivateTrayApp(app, openVeloraHub));
        }
        else if (stem.Contains("nvcontainer") || lowName.Contains("nvidia"))
        {
            cm.Items.Add(new Separator());
            AddItem(cm, "🖥 Abrir Painel NVIDIA", () => LaunchUri("shell:AppsFolder\\NVIDIACorp.NVIDIAControlPanel_56jybvy8sckqj!NVIDIACorp.NVIDIAControlPanel"));
        }
        else if (stem.Contains("discord") || lowName.Contains("discord"))
        {
            cm.Items.Add(new Separator());
            AddItem(cm, "💬 Abrir Discord", () => ActivateTrayApp(app, openVeloraHub));
        }

        cm.Items.Add(new Separator());
        if (File.Exists(app.ExePath))
        {
            AddItem(cm, "📂 Abrir local do arquivo", () =>
            {
                try { Process.Start("explorer.exe", $"/select,\"{app.ExePath}\""); } catch { }
            });
            AddItem(cm, "↻ Reiniciar aplicativo", () =>
            {
                try
                {
                    using var p = Process.GetProcessById(app.ProcessId);
                    p.Kill();
                }
                catch { }
                try { Process.Start(new ProcessStartInfo(app.ExePath) { UseShellExecute = true }); } catch { }
            });
        }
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

    private static void LaunchUri(string uri)
    {
        try { Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true }); } catch { }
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
