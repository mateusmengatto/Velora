using System.IO;
using System.Windows.Media.Imaging;
using Windows.Media.Control;
using Windows.Storage.Streams;

namespace Velora.Services;

public sealed record ExternalMediaSnapshot(
    bool HasSession,
    bool IsPlaying,
    string Title,
    string Artist,
    string Album,
    string SourceApp,
    BitmapImage? CoverArt,
    TimeSpan Position,
    TimeSpan Duration);

/// <summary>
/// Real-time two-way sync with Windows Global System Media Transport Controls (SMTC):
/// Spotify, YouTube/Chrome/Edge, Apple Music, Tidal, VLC, etc.
/// </summary>
public sealed class SystemMediaSessionService : IDisposable
{
    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private GlobalSystemMediaTransportControlsSession? _session;
    private readonly SemaphoreSlim _refreshGate = new(1, 1);
    private string _lastTrackKey = "";
    private BitmapImage? _cachedCover;
    private bool _disposed;

    public ExternalMediaSnapshot Current { get; private set; } =
        new(false, false, "", "", "", "", null, TimeSpan.Zero, TimeSpan.Zero);

    public event Action? Changed;

    public async Task StartAsync()
    {
        try
        {
            _manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            if (_manager == null || _disposed) return;

            _manager.CurrentSessionChanged += (_, _) => _ = AttachBestSessionAsync();
            _manager.SessionsChanged += (_, _) => _ = AttachBestSessionAsync();

            await AttachBestSessionAsync();
        }
        catch { }
    }

    public async Task PollAsync()
    {
        if (_disposed) return;
        if (_manager == null)
        {
            await StartAsync();
            return;
        }
        await AttachBestSessionAsync();
    }

    private async Task AttachBestSessionAsync()
    {
        if (_disposed || _manager == null) return;
        if (!await _refreshGate.WaitAsync(0)) return;

        try
        {
            var best = PickBestSession(_manager);
            if (!ReferenceEquals(best, _session))
            {
                DetachSession();
                _session = best;
                if (_session != null)
                {
                    _session.MediaPropertiesChanged += OnSessionUpdated;
                    _session.PlaybackInfoChanged += OnSessionUpdated;
                    _session.TimelinePropertiesChanged += OnSessionUpdated;
                }
            }
            await ReadSessionCoreAsync(_session);
        }
        catch { }
        finally
        {
            _refreshGate.Release();
        }
    }

    private void OnSessionUpdated(GlobalSystemMediaTransportControlsSession sender, object args)
    {
        _ = Task.Run(async () =>
        {
            if (_disposed) return;
            if (!await _refreshGate.WaitAsync(50)) return;
            try { await ReadSessionCoreAsync(_session); }
            catch { }
            finally { _refreshGate.Release(); }
        });
    }

    private static GlobalSystemMediaTransportControlsSession? PickBestSession(
        GlobalSystemMediaTransportControlsSessionManager mgr)
    {
        try
        {
            var sessions = mgr.GetSessions();
            if (sessions == null || sessions.Count == 0)
                return mgr.GetCurrentSession();

            // 1. Prefer any session actively playing (Spotify first if multiple play)
            GlobalSystemMediaTransportControlsSession? playingOther = null;
            GlobalSystemMediaTransportControlsSession? spotifyPaused = null;

            foreach (var s in sessions)
            {
                string appId = s.SourceAppUserModelId ?? "";
                bool isSpotify = appId.Contains("spotify", StringComparison.OrdinalIgnoreCase);
                bool isPlaying = false;
                try
                {
                    var pb = s.GetPlaybackInfo();
                    isPlaying = pb?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
                }
                catch { }

                if (isPlaying && isSpotify) return s;
                if (isPlaying && playingOther == null) playingOther = s;
                if (isSpotify && spotifyPaused == null) spotifyPaused = s;
            }

            if (playingOther != null) return playingOther;
            var cur = mgr.GetCurrentSession();
            if (cur != null) return cur;
            return spotifyPaused ?? sessions[0];
        }
        catch
        {
            return mgr.GetCurrentSession();
        }
    }

    private async Task ReadSessionCoreAsync(GlobalSystemMediaTransportControlsSession? session)
    {
        if (session == null)
        {
            bool had = Current.HasSession;
            _lastTrackKey = "";
            _cachedCover = null;
            Current = new ExternalMediaSnapshot(false, false, "", "", "", "", null, TimeSpan.Zero, TimeSpan.Zero);
            if (had) Changed?.Invoke();
            return;
        }

        string title = "";
        string artist = "";
        string album = "";
        string source = FriendlyAppName(session.SourceAppUserModelId);
        bool isPlaying = false;
        TimeSpan pos = TimeSpan.Zero, dur = TimeSpan.Zero;

        try
        {
            var pb = session.GetPlaybackInfo();
            isPlaying = pb?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
        }
        catch { }

        try
        {
            var tl = session.GetTimelineProperties();
            if (tl != null)
            {
                dur = tl.EndTime;
                pos = tl.Position;
                if (isPlaying && tl.LastUpdatedTime != default)
                {
                    var elapsed = DateTimeOffset.UtcNow - tl.LastUpdatedTime;
                    if (elapsed > TimeSpan.Zero && elapsed < TimeSpan.FromHours(6))
                        pos += elapsed;
                }
                if (dur > TimeSpan.Zero && pos > dur) pos = dur;
            }
        }
        catch { }

        BitmapImage? cover = _cachedCover;
        try
        {
            var props = await session.TryGetMediaPropertiesAsync();
            if (props != null)
            {
                title = (props.Title ?? "").Trim();
                artist = (props.Artist ?? "").Trim();
                album = (props.AlbumTitle ?? "").Trim();

                string key = $"{source}|{title}|{artist}|{album}";
                if (key != _lastTrackKey)
                {
                    _lastTrackKey = key;
                    cover = await ReadThumbnailAsync(props.Thumbnail);
                    _cachedCover = cover;
                }
            }
        }
        catch { }

        bool hasContent = !string.IsNullOrWhiteSpace(title) || !string.IsNullOrWhiteSpace(artist);
        var next = new ExternalMediaSnapshot(
            hasContent,
            isPlaying,
            title,
            artist,
            album,
            source,
            hasContent ? cover : null,
            pos,
            dur);

        bool changed =
            next.HasSession != Current.HasSession ||
            next.IsPlaying != Current.IsPlaying ||
            next.Title != Current.Title ||
            next.Artist != Current.Artist ||
            next.SourceApp != Current.SourceApp ||
            !ReferenceEquals(next.CoverArt, Current.CoverArt) ||
            Math.Abs((next.Position - Current.Position).TotalSeconds) >= 1.0;

        Current = next;
        if (changed) Changed?.Invoke();
    }

    private static async Task<BitmapImage?> ReadThumbnailAsync(IRandomAccessStreamReference? thumbRef)
    {
        if (thumbRef == null) return null;
        try
        {
            using var winrtStream = await thumbRef.OpenReadAsync();
            using var netStream = winrtStream.AsStreamForRead();
            using var ms = new MemoryStream();
            await netStream.CopyToAsync(ms);
            byte[] bytes = ms.ToArray();
            if (bytes.Length == 0) return null;

            var bi = new BitmapImage();
            bi.BeginInit();
            bi.CacheOption = BitmapCacheOption.OnLoad;
            bi.DecodePixelWidth = 128;
            bi.StreamSource = new MemoryStream(bytes);
            bi.EndInit();
            bi.Freeze();
            return bi;
        }
        catch { return null; }
    }

    public async Task TogglePlayPauseAsync()
    {
        try
        {
            var s = _session ?? (_manager != null ? PickBestSession(_manager) : null);
            if (s != null) await s.TryTogglePlayPauseAsync();
        }
        catch { }
    }

    public async Task NextAsync()
    {
        try
        {
            var s = _session ?? (_manager != null ? PickBestSession(_manager) : null);
            if (s != null) await s.TrySkipNextAsync();
        }
        catch { }
    }

    public async Task PreviousAsync()
    {
        try
        {
            var s = _session ?? (_manager != null ? PickBestSession(_manager) : null);
            if (s != null) await s.TrySkipPreviousAsync();
        }
        catch { }
    }

    private static string FriendlyAppName(string? appId)
    {
        if (string.IsNullOrWhiteSpace(appId)) return "Mídia";
        string low = appId.ToLowerInvariant();
        if (low.Contains("spotify")) return "Spotify";
        if (low.Contains("chrome")) return "Chrome";
        if (low.Contains("msedge") || low.Contains("edge")) return "Edge";
        if (low.Contains("firefox")) return "Firefox";
        if (low.Contains("brave")) return "Brave";
        if (low.Contains("opera")) return "Opera";
        if (low.Contains("applemusic")) return "Apple Music";
        if (low.Contains("tidal")) return "TIDAL";
        if (low.Contains("deezer")) return "Deezer";
        if (low.Contains("vlc")) return "VLC";
        if (low.Contains("zune") || low.Contains("mediaplayer")) return "Media Player";
        int bang = appId.IndexOf('!');
        string clean = bang > 0 ? appId[..bang] : appId;
        clean = Path.GetFileNameWithoutExtension(clean);
        return string.IsNullOrWhiteSpace(clean) ? "Windows Media" : clean;
    }

    private void DetachSession()
    {
        if (_session == null) return;
        try
        {
            _session.MediaPropertiesChanged -= OnSessionUpdated;
            _session.PlaybackInfoChanged -= OnSessionUpdated;
            _session.TimelinePropertiesChanged -= OnSessionUpdated;
        }
        catch { }
        _session = null;
    }

    public void Dispose()
    {
        _disposed = true;
        DetachSession();
        _refreshGate.Dispose();
    }
}
