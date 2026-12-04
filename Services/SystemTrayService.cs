using System.Diagnostics;
using System.IO;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Media;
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

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    private static readonly Dictionary<Guid, string> KnownFolderCache = new();
    private static MMDeviceEnumerator? _audioEnum;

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
        var results = new List<TrayAppItem>();
        var seenExes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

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
                        if (!seenExes.Add(exePath)) continue;

                        string tip = (sub.GetValue("InitialTooltip") as string ?? "").Trim();
                        if (string.IsNullOrWhiteSpace(tip)) tip = procStem;
                        // Keep first clean line of multi-line tooltips
                        int nl = tip.IndexOfAny(new[] { '\r', '\n' });
                        if (nl > 0) tip = tip[..nl].Trim();

                        object? promObj = sub.GetValue("IsPromoted");
                        bool isPromoted = promObj != null && Convert.ToInt32(promObj) == 1;
                        var icon = File.Exists(exePath) ? ShellIconService.GetIcon(exePath) : null;

                        results.Add(new TrayAppItem(tip, exePath, pid, isPromoted, icon));
                    }
                    catch { }
                }
            }
        }
        catch { }

        return results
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
