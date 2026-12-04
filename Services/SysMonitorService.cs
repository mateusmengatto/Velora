using System.IO;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;

namespace Velora.Services;

public sealed record SysSnapshot(
    double CpuPercent,
    double RamPercent,
    double RamUsedGb,
    double RamTotalGb,
    double DiskPercent,
    double NetDownKbps,
    double NetUpKbps,
    int PingMs,
    TimeSpan Uptime);

public sealed class SysMonitorService : IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    private struct FILETIME { public uint Low, High; public ulong Value => ((ulong)High << 32) | Low; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MEMORYSTATUSEX
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll")]
    private static extern bool GetSystemTimes(out FILETIME idle, out FILETIME kernel, out FILETIME user);

    [DllImport("kernel32.dll")]
    private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);

    private ulong _prevIdle, _prevKernel, _prevUser;
    private long _prevRx, _prevTx;
    private DateTime _prevNetAt = DateTime.UtcNow;
    private int _lastPing = -1;
    private DateTime _lastPingAt = DateTime.MinValue;
    private bool _pingRunning;

    public SysSnapshot Current { get; private set; } = new(0, 0, 0, 0, 0, 0, 0, -1, TimeSpan.Zero);

    public SysMonitorService()
    {
        GetSystemTimes(out var i, out var k, out var u);
        _prevIdle = i.Value; _prevKernel = k.Value; _prevUser = u.Value;
        (_prevRx, _prevTx) = ReadNetTotals();
        _prevNetAt = DateTime.UtcNow;
    }

    public SysSnapshot Sample()
    {
        // CPU via GetSystemTimes delta
        double cpu = Current.CpuPercent;
        if (GetSystemTimes(out var i, out var k, out var u))
        {
            ulong idleDiff = i.Value - _prevIdle;
            ulong kernelDiff = k.Value - _prevKernel;
            ulong userDiff = u.Value - _prevUser;
            ulong total = kernelDiff + userDiff;
            if (total > 0)
                cpu = Math.Clamp((1.0 - (double)idleDiff / total) * 100.0, 0, 100);
            _prevIdle = i.Value; _prevKernel = k.Value; _prevUser = u.Value;
        }

        // RAM via GlobalMemoryStatusEx
        double ramPct = 0, ramUsed = 0, ramTotal = 0;
        var mem = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        if (GlobalMemoryStatusEx(ref mem) && mem.ullTotalPhys > 0)
        {
            ramTotal = mem.ullTotalPhys / (1024.0 * 1024 * 1024);
            ramUsed = (mem.ullTotalPhys - mem.ullAvailPhys) / (1024.0 * 1024 * 1024);
            ramPct = mem.dwMemoryLoad;
        }

        // System Disk %
        double diskPct = 0;
        try
        {
            var sysRoot = Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\";
            var di = new DriveInfo(sysRoot);
            if (di.IsReady && di.TotalSize > 0)
                diskPct = (1.0 - (double)di.AvailableFreeSpace / di.TotalSize) * 100.0;
        }
        catch { }

        // Network Rx/Tx KB/s
        var now = DateTime.UtcNow;
        double dt = Math.Max(0.2, (now - _prevNetAt).TotalSeconds);
        var (rx, tx) = ReadNetTotals();
        double downKbps = Math.Max(0, (rx - _prevRx) / 1024.0 / dt);
        double upKbps = Math.Max(0, (tx - _prevTx) / 1024.0 / dt);
        _prevRx = rx; _prevTx = tx; _prevNetAt = now;

        // Async Ping every 4s
        if (!_pingRunning && (now - _lastPingAt).TotalSeconds >= 4)
        {
            _pingRunning = true;
            _lastPingAt = now;
            _ = Task.Run(async () =>
            {
                try
                {
                    using var p = new Ping();
                    var reply = await p.SendPingAsync("1.1.1.1", 1500);
                    _lastPing = reply.Status == IPStatus.Success ? (int)reply.RoundtripTime : -1;
                }
                catch { _lastPing = -1; }
                finally { _pingRunning = false; }
            });
        }

        Current = new SysSnapshot(
            cpu, ramPct, ramUsed, ramTotal, diskPct,
            downKbps, upKbps, _lastPing,
            TimeSpan.FromMilliseconds(Environment.TickCount64));
        return Current;
    }

    private static (long rx, long tx) ReadNetTotals()
    {
        long rx = 0, tx = 0;
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up) continue;
                if (nic.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
                var stats = nic.GetIPStatistics();
                rx += stats.BytesReceived;
                tx += stats.BytesSent;
            }
        }
        catch { }
        return (rx, tx);
    }

    public void Dispose() { }
}
