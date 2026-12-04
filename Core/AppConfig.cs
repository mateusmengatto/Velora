using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Velora.Core;

public sealed class FrameSlotItem
{
    public string Id { get; set; } = ""; // clock | weather | system | player | calendar | notes
    public int Span { get; set; } = 1;   // 1 = normal cell, 2 = wide (2 columns)
}

public sealed class AppConfig
{
    public static string AppDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Velora");
    public static string ConfigPath => Path.Combine(AppDir, "config.json");

    // Theme & Appearance
    public string ThemeName { get; set; } = "Midnight";
    public string CustomBg { get; set; } = "#14182B";
    public string CustomAccent { get; set; } = "#A878FF";
    public string SurfaceStyle { get; set; } = "glass"; // glass | solid | minimal | neon
    public double GlobalOpacity { get; set; } = 0.88;
    public bool WidgetShadows { get; set; } = true;
    public bool WidgetsLocked { get; set; } = false;
    public bool AlwaysOnTopWidgets { get; set; } = false;

    // Unified Bento Frame / Edge AppBar Mode
    public bool FrameModeEnabled { get; set; } = false;
    public string FrameDockEdge { get; set; } = "top"; // top | bottom | left | right | floating
    public bool FrameReserveWorkArea { get; set; } = true;
    public double FrameBarHeight { get; set; } = 60;   // slim horizontal bar thickness (top / bottom)
    public double FrameSideWidth { get; set; } = 290;  // vertical side bar thickness (left / right)
    public bool FrameIncludeTaskbar { get; set; } = true;
    public bool FrameIncludeFiles { get; set; } = true;
    public string FrameLayout { get; set; } = "bento2"; // sidebar | bento2 | bento3 | strip (when floating)
    public string FrameDividerStyle { get; set; } = "cards"; // cards | lines | seamless
    public double FrameWidth { get; set; } = 560;
    public double FrameGap { get; set; } = 10;
    public double FrameScale { get; set; } = 1.0;
    public double FrameX { get; set; } = 0.68;
    public double FrameY { get; set; } = 0.12;
    public List<FrameSlotItem> FrameSlots { get; set; } = DefaultFrameSlots();

    public static List<FrameSlotItem> DefaultFrameSlots() => new()
    {
        new() { Id = "files",    Span = 2 },
        new() { Id = "player",   Span = 2 },
        new() { Id = "taskbar",  Span = 2 },
        new() { Id = "weather",  Span = 1 },
        new() { Id = "system",   Span = 1 },
        new() { Id = "calendar", Span = 1 },
        new() { Id = "notes",    Span = 1 },
        new() { Id = "clock",    Span = 2 },
    };

    // Clock Widget
    public bool ClockEnabled { get; set; } = true;
    public string ClockStyle { get; set; } = "grand"; // grand | minimal | split | vertical | ring
    public string ClockFont { get; set; } = "Segoe UI";
    public bool Clock24Hour { get; set; } = true;
    public bool ClockShowSeconds { get; set; } = false;
    public bool ClockShowDate { get; set; } = true;
    public double ClockScale { get; set; } = 1.0;
    public double ClockX { get; set; } = 0.04;
    public double ClockY { get; set; } = 0.06;

    // System Monitor Widget
    public bool SysEnabled { get; set; } = true;
    public string SysStyle { get; set; } = "card"; // card | line | bars
    public bool SysShowCpu { get; set; } = true;
    public bool SysShowRam { get; set; } = true;
    public bool SysShowDisk { get; set; } = true;
    public bool SysShowNet { get; set; } = true;
    public bool SysShowPing { get; set; } = true;
    public double SysScale { get; set; } = 1.0;
    public double SysX { get; set; } = 0.78;
    public double SysY { get; set; } = 0.06;

    // Weather Widget
    public bool WeatherEnabled { get; set; } = true;
    public string WeatherCity { get; set; } = ""; // empty = auto IP geolocation
    public bool WeatherFahrenheit { get; set; } = false;
    public string WeatherStyle { get; set; } = "sky"; // sky | line | minimal
    public double WeatherScale { get; set; } = 1.0;
    public double WeatherX { get; set; } = 0.04;
    public double WeatherY { get; set; } = 0.72;

    // Calendar Widget
    public bool CalendarEnabled { get; set; } = false;
    public string CalendarStyle { get; set; } = "month"; // month | day | line
    public double CalendarScale { get; set; } = 1.0;
    public double CalendarX { get; set; } = 0.78;
    public double CalendarY { get; set; } = 0.28;

    // Notes Widget
    public bool NotesEnabled { get; set; } = true;
    public double NotesScale { get; set; } = 1.0;
    public double NotesX { get; set; } = 0.78;
    public double NotesY { get; set; } = 0.56;

    // Player Widget
    public bool PlayerEnabled { get; set; } = true;
    public string PlayerStyle { get; set; } = "vinyl"; // vinyl | card | compact
    public double PlayerScale { get; set; } = 1.0;
    public double PlayerX { get; set; } = 0.04;
    public double PlayerY { get; set; } = 0.86;

    // Folder Box / Desktop Dock Widget
    public bool FolderEnabled { get; set; } = true;
    public string FolderPath { get; set; } = Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
    public string FolderViewMode { get; set; } = "dock"; // dock | grouped | grid
    public string FolderGroupBy { get; set; } = "category"; // category | extension | none
    public bool FolderShowLabels { get; set; } = true;
    public bool FolderIncludePublicDesktop { get; set; } = true;
    public double FolderDockWidth { get; set; } = 780;
    public int FolderColumns { get; set; } = 5;
    public double FolderScale { get; set; } = 1.0;
    public double FolderX { get; set; } = 0.27;
    public double FolderY { get; set; } = 0.80;

    // Live Desktop Effects
    public string FxEffect { get; set; } = "none"; // none | rain | snow | sparks | sakura | starfield
    public double FxDensity { get; set; } = 0.55;
    public double FxSpeed { get; set; } = 1.0;
    public double FxWind { get; set; } = 0.25;
    public string FxColorHex { get; set; } = ""; // empty = follow theme
    public bool FxVhsEnabled { get; set; } = false;
    public double FxVhsStrength { get; set; } = 0.4;
    public bool FxGlitchEnabled { get; set; } = false;
    public double FxGlitchStrength { get; set; } = 0.35;

    // Audio Visualizer
    public bool VisEnabled { get; set; } = false;
    public string VisMode { get; set; } = "bars"; // bars | wave | mirror | ring | dots
    public string VisColorMode { get; set; } = "theme"; // theme | rainbow | duo | mono
    public double VisSensitivity { get; set; } = 1.25;
    public double VisScale { get; set; } = 1.0;
    public double VisX { get; set; } = 0.28;
    public double VisY { get; set; } = 0.78;

    // Ambient Soundscapes & Radio
    public bool AudioMuted { get; set; } = false;
    public double MasterSoundVolume { get; set; } = 0.65;
    public Dictionary<string, double> AmbientVolumes { get; set; } = new()
    {
        ["rain"] = 0.0,
        ["ocean"] = 0.0,
        ["wind"] = 0.0,
        ["fire"] = 0.0,
        ["forest"] = 0.0,
        ["brown"] = 0.0,
        ["focus"] = 0.0,
        ["night"] = 0.0
    };
    public string RadioStationId { get; set; } = "lofi";
    public double RadioVolume { get; set; } = 0.55;
    public string LocalMusicFolder { get; set; } = "";

    // Wallpaper & Filters
    public string WallpaperPath { get; set; } = "";
    public double WallBlur { get; set; } = 0.0;
    public double WallSaturation { get; set; } = 1.0;
    public double WallGrain { get; set; } = 0.0;
    public bool WallMirror { get; set; } = false;

    // System, Taskbar Widget & Cursor
    public bool HideDesktopIcons { get; set; } = false;
    public bool TaskbarAutoHide { get; set; } = false;
    public string NativeTaskbarStyle { get; set; } = "default"; // default | transparent | acrylic | pill
    public double NativeTaskbarPillPercent { get; set; } = 0.72;
    public bool TaskbarWidgetEnabled { get; set; } = false;
    public string TaskbarWidgetDock { get; set; } = "bottom"; // bottom | top | free
    public bool TaskbarWidgetTopmost { get; set; } = true;
    public bool TaskbarHideNative { get; set; } = false;
    public bool TaskbarWidgetShowMedia { get; set; } = true;
    public bool TaskbarWidgetShowSystem { get; set; } = true;
    public bool TaskbarWidgetShowTray { get; set; } = true;
    public double TaskbarWidgetScale { get; set; } = 1.0;
    public double TaskbarWidgetX { get; set; } = 0.28;
    public double TaskbarWidgetY { get; set; } = 0.92;
    public List<string> TaskbarPinnedPaths { get; set; } = new();
    public bool CursorEnabled { get; set; } = false;
    public string CursorShape { get; set; } = "comet"; // arrow | comet | shard | halo | pixel3d | neon
    public string CursorFillHex { get; set; } = ""; // empty = theme accent
    public string CursorOutlineHex { get; set; } = "#0D0F14";
    public double CursorScale { get; set; } = 1.0;
    public bool AutostartEnabled { get; set; } = false;

    [JsonIgnore]
    public static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    public static AppConfig Load()
    {
        try
        {
            Directory.CreateDirectory(AppDir);
            if (File.Exists(ConfigPath))
            {
                var json = File.ReadAllText(ConfigPath);
                var cfg = JsonSerializer.Deserialize<AppConfig>(json, JsonOpts);
                if (cfg != null)
                {
                    cfg.EnsureDefaults();
                    return cfg;
                }
            }
        }
        catch { }

        var fresh = new AppConfig();
        fresh.EnsureDefaults();
        return fresh;
    }

    public void EnsureDefaults()
    {
        AmbientVolumes ??= new();
        TaskbarPinnedPaths ??= new();
        if (FrameSlots == null || FrameSlots.Count == 0)
            FrameSlots = DefaultFrameSlots();
        else
        {
            foreach (var def in DefaultFrameSlots())
                if (!FrameSlots.Any(s => s.Id == def.Id))
                    FrameSlots.Add(def);
        }
        foreach (var k in new[] { "rain", "ocean", "wind", "fire", "forest", "brown", "focus", "night" })
            AmbientVolumes.TryAdd(k, 0.0);
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(AppDir);
            var tmp = ConfigPath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(this, JsonOpts));
            File.Move(tmp, ConfigPath, true);
        }
        catch { }
    }
}
