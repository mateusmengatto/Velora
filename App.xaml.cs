using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;
using Velora.Core;
using Velora.Overlays;
using Velora.Services;
using Velora.UI;
using Velora.Widgets;

namespace Velora;

public partial class App : System.Windows.Application
{
    private Mutex? _singleInstance;
    private AppConfig _cfg = null!;
    private ThemePalette _theme = null!;

    private SysMonitorService _sysMon = null!;
    private WeatherService _weather = null!;
    private AudioTapService _audioTap = null!;
    private AmbientSoundService _ambient = null!;
    private MediaRadioService _media = null!;
    private SystemMediaSessionService _sysMedia = null!;

    private ClockWidget _clockWidget = null!;
    private SystemWidget _sysWidget = null!;
    private WeatherWidget _weatherWidget = null!;
    private CalendarWidget _calWidget = null!;
    private NotesWidget _notesWidget = null!;
    private PlayerWidget _playerWidget = null!;
    private FolderWidget _folderWidget = null!;
    private TaskbarWidget _taskbarWidget = null!;
    private BentoFrameWidget _bentoFrame = null!;
    private List<WidgetShellWindow> _coreWidgets = null!;
    private List<WidgetShellWindow> _allWidgets = null!;

    private EffectsOverlayWindow _fxOverlay = null!;
    private VisualizerOverlayWindow _visOverlay = null!;
    private MainHubWindow _hub = null!;
    private TrayController _tray = null!;

    private DispatcherTimer _animTimer = null!;
    private DispatcherTimer _secTimer = null!;
    private DispatcherTimer _weatherTimer = null!;
    private readonly Stopwatch _frameWatch = Stopwatch.StartNew();
    private double _lastFrameSec;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        _singleInstance = new Mutex(true, "Velora_DesktopSuite_SingleInstance_v1", out bool createdNew);
        if (!createdNew)
        {
            System.Windows.MessageBox.Show("O Velora já está em execução na bandeja do sistema (perto do relógio).", "Velora");
            Shutdown();
            return;
        }

        // Exit guard ensures cursors & audio are always cleanly restored
        AppDomain.CurrentDomain.ProcessExit += (_, _) => SafeCleanup();
        DispatcherUnhandledException += (_, ex) => { ex.Handled = true; };

        _cfg = AppConfig.Load();
        _theme = Themes.Resolve(_cfg);
        NotesStore.Load();

        // Start 100% Native System Tray Host (Shell_TrayWnd WM_COPYDATA proxy + Explorer forwarder)
        NativeTrayHostService.Start();
        NativeTrayHostService.Start();

        // Services
        _sysMon = new SysMonitorService();
        _weather = new WeatherService();
        _audioTap = new AudioTapService();
        _ambient = new AmbientSoundService();
        _media = new MediaRadioService();
        _sysMedia = new SystemMediaSessionService();

        // Overlays (created before widgets so they stay behind)
        _fxOverlay = new EffectsOverlayWindow(_cfg, _theme);
        _visOverlay = new VisualizerOverlayWindow(_cfg, _theme, _audioTap);

        // 7 Desktop Widgets
        _clockWidget = new ClockWidget(_cfg, _theme);
        _sysWidget = new SystemWidget(_cfg, _theme, _sysMon);
        _weatherWidget = new WeatherWidget(_cfg, _theme, _weather);
        _calWidget = new CalendarWidget(_cfg, _theme);
        _notesWidget = new NotesWidget(_cfg, _theme);
        _playerWidget = new PlayerWidget(_cfg, _theme, _media, _sysMedia);
        _folderWidget = new FolderWidget(_cfg, _theme);
        _taskbarWidget = new TaskbarWidget(_cfg, _theme, _sysMon, _sysMedia) { OpenHubAction = ShowHub };
        _bentoFrame = new BentoFrameWidget(_cfg, _theme, _sysMon, _weather, _media, _sysMedia) { OpenHubAction = ShowHub };

        _coreWidgets = new List<WidgetShellWindow>
        {
            _clockWidget, _sysWidget, _weatherWidget, _calWidget, _notesWidget, _playerWidget
        };
        _allWidgets = new List<WidgetShellWindow>
        {
            _clockWidget, _sysWidget, _weatherWidget, _calWidget, _notesWidget, _playerWidget, _folderWidget, _taskbarWidget, _bentoFrame
        };

        foreach (var w in _allWidgets)
        {
            w.OpenHubRequested += ShowHub;
            w.ConfigChanged += ApplyAll;
        }

        // Hub & Tray
        _hub = new MainHubWindow(_cfg, _theme, _media, _sysMedia, _ambient, _weather, ApplyAll, RestoreDesktopDefaults);
        MainWindow = _hub;
        _tray = new TrayController();
        _tray.OpenHubRequested += ShowHub;
        _tray.ToggleWidgetsRequested += ToggleAllWidgets;
        _tray.MuteToggleRequested += () => { _cfg.AudioMuted = !_cfg.AudioMuted; _cfg.Save(); ApplyAll(); };
        _tray.RestoreSystemRequested += RestoreDesktopDefaults;
        _tray.ExitRequested += ExitApp;

        // Initial apply
        ApplyAll();
        _ = _sysMedia.StartAsync();
        _ = _weather.RefreshAsync(_cfg.WeatherCity);

        // Timers
        _animTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(33) }; // ~30 FPS silky & light
        _animTimer.Tick += (_, _) =>
        {
            double now = _frameWatch.Elapsed.TotalSeconds;
            double dt = Math.Clamp(now - _lastFrameSec, 0.008, 0.08);
            _lastFrameSec = now;
            _fxOverlay.StepFrame(dt);
            _visOverlay.StepFrame(dt);
            _playerWidget.StepSpin();
            _bentoFrame.StepSpin();
        };
        _animTimer.Start();

        int secTick = 0;
        _secTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _secTimer.Tick += (_, _) =>
        {
            _sysMon.Sample();
            _clockWidget.Tick();
            _sysWidget.Tick();
            _bentoFrame.Tick();
            _taskbarWidget.Tick();
            if (_cfg.NativeTaskbarStyle != "default" || (_cfg.TaskbarHideNative && (_cfg.TaskbarWidgetEnabled || (_cfg.FrameModeEnabled && _cfg.FrameIncludeTaskbar))))
                TaskbarStylerService.ApplyNativeTaskbar(_cfg, _theme, force: false);
            if (++secTick % 2 == 0) _ = _sysMedia.PollAsync();
        };
        _secTimer.Start();

        _weatherTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(15) };
        _weatherTimer.Tick += (_, _) => _ = _weather.RefreshAsync(_cfg.WeatherCity);
        _weatherTimer.Start();

        if (!e.Args.Contains("--minimized"))
            ShowHub();
    }

    private void ShowHub()
    {
        _hub.Show();
        if (_hub.WindowState == WindowState.Minimized) _hub.WindowState = WindowState.Normal;
        _hub.Activate();
    }

    private void ToggleAllWidgets()
    {
        bool anyOn = _cfg.ClockEnabled || _cfg.SysEnabled || _cfg.WeatherEnabled || _cfg.CalendarEnabled || _cfg.NotesEnabled || _cfg.PlayerEnabled || _cfg.FolderEnabled;
        bool next = !anyOn;
        _cfg.ClockEnabled = next;
        _cfg.SysEnabled = next;
        _cfg.WeatherEnabled = next;
        _cfg.NotesEnabled = next;
        _cfg.PlayerEnabled = next;
        if (!next) { _cfg.CalendarEnabled = false; _cfg.FolderEnabled = false; }
        _cfg.Save();
        ApplyAll();
    }

    private void ApplyAll()
    {
        _theme = Themes.Resolve(_cfg);
        _fxOverlay.ApplyConfig(_theme);
        _visOverlay.ApplyConfig(_theme);
        if (_cfg.FrameModeEnabled)
        {
            foreach (var w in _coreWidgets)
                if (w.IsVisible) w.Hide();
            if (_cfg.FrameIncludeFiles) { if (_folderWidget.IsVisible) _folderWidget.Hide(); }
            else _folderWidget.ApplyConfig(_theme);
            if (_cfg.FrameIncludeTaskbar) { if (_taskbarWidget.IsVisible) _taskbarWidget.Hide(); }
            else _taskbarWidget.ApplyConfig(_theme);
            _bentoFrame.ApplyConfig(_theme);
        }
        else
        {
            AppBarService.Unregister(_bentoFrame);
            if (_bentoFrame.IsVisible) _bentoFrame.Hide();
            foreach (var w in _coreWidgets) w.ApplyConfig(_theme);
            _folderWidget.ApplyConfig(_theme);
            _taskbarWidget.ApplyConfig(_theme);
        }
        _ambient.ApplyVolumes(_cfg.AmbientVolumes, _cfg.MasterSoundVolume, _cfg.AudioMuted);
        _media.SetVolume(_cfg.RadioVolume, _cfg.AudioMuted);
        CursorSkinService.Apply(_cfg, _theme);
        TaskbarStylerService.ApplyNativeTaskbar(_cfg, _theme, force: true);
        _hub.ApplyThemeToHub(_theme);
    }

    private void RestoreDesktopDefaults()
    {
        _cfg.CursorEnabled = false;
        _cfg.HideDesktopIcons = false;
        _cfg.TaskbarAutoHide = false;
        _cfg.NativeTaskbarStyle = "default";
        _cfg.TaskbarHideNative = false;
        _cfg.Save();
        AppBarService.UnregisterAll();
        CursorSkinService.RestoreSystemCursors();
        TaskbarStylerService.RestoreNativeTaskbar();
        SystemControls.SetDesktopIconsHidden(false);
        SystemControls.SetTaskbarAutoHide(false);
        _tray.ShowToast("Velora", "Cursor, ícones e barra de tarefas restaurados.");
    }

    private void ExitApp()
    {
        SafeCleanup();
        Shutdown();
    }

    private void SafeCleanup()
    {
        try { _animTimer?.Stop(); } catch { }
        try { _secTimer?.Stop(); } catch { }
        try { _weatherTimer?.Stop(); } catch { }
        try { NativeTrayHostService.Stop(); } catch { }
        try { AppBarService.UnregisterAll(); } catch { }
        try { NativeTrayHostService.Stop(); } catch { }
        try { CursorSkinService.RestoreSystemCursors(); } catch { }
        try { TaskbarStylerService.RestoreNativeTaskbar(); } catch { }
        try { if (_cfg?.HideDesktopIcons == true) SystemControls.SetDesktopIconsHidden(false); } catch { }
        try { _media?.Dispose(); } catch { }
        try { _sysMedia?.Dispose(); } catch { }
        try { _ambient?.Dispose(); } catch { }
        try { _audioTap?.Dispose(); } catch { }
        try { _sysMon?.Dispose(); } catch { }
        try { _tray?.Dispose(); } catch { }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        SafeCleanup();
        _singleInstance?.ReleaseMutex();
        _singleInstance?.Dispose();
        base.OnExit(e);
    }
}
