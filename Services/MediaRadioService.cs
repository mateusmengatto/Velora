using System.IO;
using NAudio.Wave;

namespace Velora.Services;

public sealed record RadioStation(string Id, string Name, string Genre, string StreamUrl);

public sealed class MediaRadioService : IDisposable
{
    public static readonly IReadOnlyList<RadioStation> Stations = new[]
    {
        new RadioStation("lofi",     "Groove Salad",       "Chill / Downtempo", "https://ice2.somafm.com/groovesalad-128-mp3"),
        new RadioStation("vapor",    "Vaporwaves",         "Synthwave / Retro", "https://ice2.somafm.com/vaporwaves-128-mp3"),
        new RadioStation("space",    "Deep Space One",     "Ambient / Focus",   "https://ice2.somafm.com/deepspaceone-128-mp3"),
        new RadioStation("drone",    "Drone Zone",         "Atmospheric",       "https://ice2.somafm.com/dronezone-128-mp3"),
        new RadioStation("jazz",     "Sonic Universe",     "Nu-Jazz / Lounge",  "https://ice2.somafm.com/sonicuniverse-128-mp3"),
        new RadioStation("indie",    "Indie Pop Rocks!",   "Indie / Alt",       "https://ice2.somafm.com/indiepop-128-mp3"),
        new RadioStation("defcon",   "DEF CON Radio",      "Coding / Cyber",    "https://ice2.somafm.com/defcon-128-mp3"),
        new RadioStation("classic",  "Lush Vocal",         "Dreamy / Relax",    "https://ice2.somafm.com/lush-128-mp3"),
    };

    private static readonly string[] AudioExts = { ".mp3", ".wav", ".m4a", ".flac", ".wma", ".aac" };

    private WaveOutEvent? _out;
    private WaveStream? _reader;
    private List<string> _localTracks = new();
    private int _trackIndex = -1;
    private readonly Random _rng = new();
    private CancellationTokenSource? _loadCts;
    private float _volume = 0.55f;
    private bool _muted;

    public bool IsPlaying { get; private set; }
    public bool IsLoading { get; private set; }
    public bool IsLocalMode { get; private set; }
    public bool Shuffle { get; set; }
    public string CurrentTitle { get; private set; } = "Velora Radio";
    public string CurrentSubtitle { get; private set; } = "Clique em Play para sintonizar";
    public string ActiveStationId { get; private set; } = "lofi";
    public string? LastError { get; private set; }

    public event Action? StateChanged;

    public TimeSpan Position => _reader?.CurrentTime ?? TimeSpan.Zero;
    public TimeSpan Duration => IsLocalMode ? (_reader?.TotalTime ?? TimeSpan.Zero) : TimeSpan.Zero;

    public void SetVolume(double vol, bool muted)
    {
        _volume = (float)Math.Clamp(vol, 0, 1);
        _muted = muted;
        try
        {
            if (_out != null) _out.Volume = _muted ? 0f : _volume;
        }
        catch { }
    }

    public void PlayStation(string stationId)
    {
        var st = Stations.FirstOrDefault(s => s.Id == stationId) ?? Stations[0];
        ActiveStationId = st.Id;
        IsLocalMode = false;
        CurrentTitle = st.Name;
        CurrentSubtitle = $"{st.Genre} · Conectando...";
        LastError = null;
        StartStreamAsync(st.StreamUrl, st.Name, st.Genre);
    }

    public int LoadLocalFolder(string folderPath)
    {
        if (string.IsNullOrWhiteSpace(folderPath) || !Directory.Exists(folderPath)) return 0;
        _localTracks = Directory.EnumerateFiles(folderPath, "*.*", SearchOption.TopDirectoryOnly)
            .Where(f => AudioExts.Contains(Path.GetExtension(f).ToLowerInvariant()))
            .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (_localTracks.Count > 0)
        {
            IsLocalMode = true;
            _trackIndex = 0;
            PlayLocalIndex(0);
        }
        return _localTracks.Count;
    }

    private void PlayLocalIndex(int index)
    {
        if (_localTracks.Count == 0) return;
        _trackIndex = ((index % _localTracks.Count) + _localTracks.Count) % _localTracks.Count;
        string path = _localTracks[_trackIndex];
        string name = Path.GetFileNameWithoutExtension(path);
        string folder = Path.GetFileName(Path.GetDirectoryName(path) ?? "Local");
        IsLocalMode = true;
        StartStreamAsync(path, name, $"Local · {_trackIndex + 1}/{_localTracks.Count} ({folder})");
    }

    private void StartStreamAsync(string uriOrPath, string title, string subtitle)
    {
        _loadCts?.Cancel();
        _loadCts = new CancellationTokenSource();
        var ct = _loadCts.Token;

        StopInternal();
        IsLoading = true;
        IsPlaying = false;
        CurrentTitle = title;
        CurrentSubtitle = subtitle;
        StateChanged?.Invoke();

        _ = Task.Run(() =>
        {
            try
            {
                if (ct.IsCancellationRequested) return;
                WaveStream reader = new MediaFoundationReader(uriOrPath);
                if (ct.IsCancellationRequested) { reader.Dispose(); return; }
                var wo = new WaveOutEvent { DesiredLatency = 200 };
                wo.Init(reader);
                wo.Volume = _muted ? 0f : _volume;
                wo.PlaybackStopped += (_, _) =>
                {
                    if (IsLocalMode && IsPlaying && !ct.IsCancellationRequested &&
                        _reader != null && _reader.Position >= _reader.Length - 4096)
                    {
                        Next();
                    }
                };
                wo.Play();

                _reader = reader;
                _out = wo;
                IsLoading = false;
                IsPlaying = true;
                LastError = null;
                CurrentSubtitle = subtitle.Replace(" · Conectando...", " · Ao vivo");
                StateChanged?.Invoke();
            }
            catch (Exception ex)
            {
                if (ct.IsCancellationRequested) return;
                IsLoading = false;
                IsPlaying = false;
                LastError = ex.Message;
                CurrentSubtitle = "Erro ao reproduzir";
                StateChanged?.Invoke();
            }
        }, ct);
    }

    public void TogglePlayPause()
    {
        if (IsLoading) return;
        if (_out == null)
        {
            if (IsLocalMode && _localTracks.Count > 0) PlayLocalIndex(Math.Max(0, _trackIndex));
            else PlayStation(ActiveStationId);
            return;
        }
        try
        {
            if (IsPlaying) { _out.Pause(); IsPlaying = false; }
            else { _out.Play(); IsPlaying = true; }
            StateChanged?.Invoke();
        }
        catch { }
    }

    public void Next()
    {
        if (IsLocalMode && _localTracks.Count > 0)
        {
            int next = Shuffle ? _rng.Next(_localTracks.Count) : _trackIndex + 1;
            PlayLocalIndex(next);
            return;
        }
        int idx = 0;
        for (int i = 0; i < Stations.Count; i++)
            if (Stations[i].Id == ActiveStationId) { idx = i; break; }
        PlayStation(Stations[(idx + 1) % Stations.Count].Id);
    }

    public void Prev()
    {
        if (IsLocalMode && _localTracks.Count > 0)
        {
            PlayLocalIndex(_trackIndex - 1);
            return;
        }
        int idx = 0;
        for (int i = 0; i < Stations.Count; i++)
            if (Stations[i].Id == ActiveStationId) { idx = i; break; }
        PlayStation(Stations[(idx - 1 + Stations.Count) % Stations.Count].Id);
    }

    public void Stop()
    {
        _loadCts?.Cancel();
        StopInternal();
        IsPlaying = false;
        IsLoading = false;
        CurrentSubtitle = "Pausado";
        StateChanged?.Invoke();
    }

    private void StopInternal()
    {
        try { _out?.Stop(); } catch { }
        try { _out?.Dispose(); } catch { }
        try { _reader?.Dispose(); } catch { }
        _out = null;
        _reader = null;
    }

    public void Dispose()
    {
        _loadCts?.Cancel();
        StopInternal();
    }
}
