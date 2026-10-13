using System.Runtime.InteropServices.WindowsRuntime;
using AuraBar.Core.Abstractions;
using AuraBar.Core.Models;
using Windows.Foundation;
using Windows.Media.Control;
using Windows.Storage.Streams;

namespace AuraBar.Core.Services;

/// <summary>
/// Whatever is playing on the PC — Spotify, a browser tab, VLC… — through Windows' system media
/// transport controls. Entirely event-driven: it holds a subscription and does nothing until an
/// app reports a change, so it is safe to keep alive for the island while the panel is hidden.
/// </summary>
public sealed class MediaService : IDisposable
{
    private readonly IAppLogger? _logger;
    private readonly SemaphoreSlim _refreshGate = new(1, 1);
    private readonly Lock _sessionsGate = new();
    private readonly List<Tracked> _tracked = [];
    private readonly Dictionary<string, (string Key, byte[]? Bytes)> _thumbnails = [];
    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private volatile MediaSnapshot _snapshot = MediaSnapshot.Empty;
    private volatile bool _trackTimeline;
    private int _refreshQueued;
    private int _timelineViewers;
    private bool _disposed;

    /// <summary>Creates the service; nothing happens until <see cref="StartAsync"/>.</summary>
    public MediaService(IAppLogger? logger = null) => _logger = logger;

    /// <summary>Raised (on a worker thread) whenever <see cref="Snapshot"/> changes.</summary>
    public event EventHandler<MediaSnapshot>? Changed;

    /// <summary>The latest known state.</summary>
    public MediaSnapshot Snapshot => _snapshot;

    /// <summary>
    /// Whether position updates are followed. Apps report their position about once a second, so
    /// this is turned on only while the Media tab is visible; the island does not need it.
    /// </summary>
    public bool TrackTimeline => _trackTimeline;

    /// <summary>
    /// Starts following position updates on behalf of one viewer (the Media tab, or the notch's
    /// hover card). Dispose the result when that viewer is hidden; tracking stops when the last
    /// one is gone.
    /// </summary>
    public IDisposable FollowTimeline()
    {
        if (Interlocked.Increment(ref _timelineViewers) == 1)
            SetTrackTimeline(true);
        return new TimelineViewer(this);
    }

    private void SetTrackTimeline(bool track)
    {
        if (_trackTimeline == track)
            return;
        _trackTimeline = track;
        Resubscribe();
        if (track)
            QueueRefresh(); // positions went stale while nobody was watching
    }

    private sealed class TimelineViewer(MediaService owner) : IDisposable
    {
        private int _released;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _released, 1) == 0 && Interlocked.Decrement(ref owner._timelineViewers) == 0)
                owner.SetTrackTimeline(false);
        }
    }

    /// <summary>Connects to Windows and starts listening. Never throws; media is simply unavailable on failure.</summary>
    public async Task StartAsync()
    {
        try
        {
            _manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            _manager.SessionsChanged += OnSessionsChanged;
            _manager.CurrentSessionChanged += OnCurrentSessionChanged;
            Resubscribe();
            QueueRefresh();
        }
        catch (Exception ex)
        {
            _logger?.Error("Media sessions are not available.", ex);
        }
    }

    /// <summary>Plays or pauses the session.</summary>
    public Task TogglePlayPauseAsync(string id) => SendAsync(id, s => s.TryTogglePlayPauseAsync());

    /// <summary>Skips to the next track.</summary>
    public Task SkipNextAsync(string id) => SendAsync(id, s => s.TrySkipNextAsync());

    /// <summary>Skips to the previous track.</summary>
    public Task SkipPreviousAsync(string id) => SendAsync(id, s => s.TrySkipPreviousAsync());

    /// <summary>Jumps to <paramref name="position"/>.</summary>
    public Task SeekAsync(string id, TimeSpan position) =>
        SendAsync(id, s => s.TryChangePlaybackPositionAsync(position.Ticks));

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;

        if (_manager is not null)
        {
            _manager.SessionsChanged -= OnSessionsChanged;
            _manager.CurrentSessionChanged -= OnCurrentSessionChanged;
        }

        lock (_sessionsGate)
        {
            foreach (var tracked in _tracked)
                tracked.Unsubscribe();
            _tracked.Clear();
        }

        _refreshGate.Dispose();
    }

    // ── Subscriptions ───────────────────────────────────────────────────────

    private void OnSessionsChanged(GlobalSystemMediaTransportControlsSessionManager sender, SessionsChangedEventArgs args)
    {
        Resubscribe();
        QueueRefresh();
    }

    private void OnCurrentSessionChanged(GlobalSystemMediaTransportControlsSessionManager sender, CurrentSessionChangedEventArgs args) =>
        QueueRefresh();

    /// <summary>Drops every per-session subscription and subscribes to the sessions that exist now.</summary>
    private void Resubscribe()
    {
        if (_manager is null || _disposed)
            return;

        lock (_sessionsGate)
        {
            foreach (var tracked in _tracked)
                tracked.Unsubscribe();
            _tracked.Clear();

            try
            {
                var seen = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                foreach (var session in _manager.GetSessions())
                {
                    // One session per app is the norm; number the rare duplicates.
                    var appId = session.SourceAppUserModelId ?? "";
                    var n = seen[appId] = seen.GetValueOrDefault(appId) + 1;
                    var id = n == 1 ? appId : $"{appId}#{n}";
                    _tracked.Add(new Tracked(id, session, QueueRefresh, _trackTimeline));
                }
            }
            catch (Exception ex)
            {
                _logger?.Warn("Could not enumerate media sessions.", ex);
            }
        }
    }

    // ── Refresh ─────────────────────────────────────────────────────────────

    /// <summary>Coalesces bursts of events (a track change raises several) into one refresh.</summary>
    private void QueueRefresh()
    {
        if (_disposed || Interlocked.Exchange(ref _refreshQueued, 1) == 1)
            return;

        _ = Task.Run(async () =>
        {
            await Task.Delay(40).ConfigureAwait(false);
            Interlocked.Exchange(ref _refreshQueued, 0);
            try
            {
                await _refreshGate.WaitAsync().ConfigureAwait(false);
                try
                {
                    await RefreshAsync().ConfigureAwait(false);
                }
                finally
                {
                    _refreshGate.Release();
                }
            }
            catch (ObjectDisposedException)
            {
                // Shutting down.
            }
            catch (Exception ex)
            {
                _logger?.Warn("Media refresh failed.", ex);
            }
        });
    }

    private async Task RefreshAsync()
    {
        if (_manager is null)
            return;

        Tracked[] tracked;
        lock (_sessionsGate)
            tracked = [.. _tracked];

        string? currentAppId = null;
        try
        {
            currentAppId = _manager.GetCurrentSession()?.SourceAppUserModelId;
        }
        catch (Exception)
        {
            // No current session.
        }

        var sessions = new List<MediaSessionInfo>(tracked.Length);
        foreach (var item in tracked)
        {
            try
            {
                sessions.Add(await ReadAsync(item).ConfigureAwait(false));
            }
            catch (Exception)
            {
                // The session went away between the event and the read.
            }
        }

        // Forget cover art of sessions that no longer exist.
        foreach (var id in _thumbnails.Keys.Where(id => sessions.All(s => s.Id != id)).ToList())
            _thumbnails.Remove(id);

        var currentId = sessions.FirstOrDefault(s => s.Id == currentAppId)?.Id;
        _snapshot = new MediaSnapshot(sessions, currentId);
        Changed?.Invoke(this, _snapshot);
    }

    private async Task<MediaSessionInfo> ReadAsync(Tracked item)
    {
        var session = item.Session;
        var properties = await session.TryGetMediaPropertiesAsync();
        var playback = session.GetPlaybackInfo();
        var timeline = session.GetTimelineProperties();
        var controls = playback?.Controls;

        var title = properties?.Title ?? "";
        var artist = properties?.Artist ?? "";
        var album = properties?.AlbumTitle ?? "";

        return new MediaSessionInfo
        {
            Id = item.Id,
            App = MediaApp.Resolve(session.SourceAppUserModelId),
            Title = title,
            Artist = artist,
            Album = album,
            IsPlaying = playback?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing,
            CanPlayPause = controls?.IsPlayPauseToggleEnabled == true || controls?.IsPlayEnabled == true || controls?.IsPauseEnabled == true,
            CanSkipNext = controls?.IsNextEnabled == true,
            CanSkipPrevious = controls?.IsPreviousEnabled == true,
            CanSeek = controls?.IsPlaybackPositionEnabled == true && timeline?.EndTime > TimeSpan.Zero,
            Position = timeline?.Position ?? TimeSpan.Zero,
            Duration = timeline is null ? TimeSpan.Zero : timeline.EndTime - timeline.StartTime,
            PositionUpdatedAt = timeline?.LastUpdatedTime ?? DateTimeOffset.Now,
            Thumbnail = await ThumbnailAsync(item.Id, $"{title}\n{artist}\n{album}", properties?.Thumbnail).ConfigureAwait(false),
        };
    }

    /// <summary>Reads cover art once per track; position and play/pause events reuse the cached bytes.</summary>
    private async Task<byte[]?> ThumbnailAsync(string id, string trackKey, IRandomAccessStreamReference? reference)
    {
        if (_thumbnails.TryGetValue(id, out var cached) && cached.Key == trackKey && (cached.Bytes is not null || reference is null))
            return cached.Bytes;

        byte[]? bytes = null;
        if (reference is not null)
        {
            try
            {
                using var stream = await reference.OpenReadAsync();
                if (stream.Size is > 0 and < 8 * 1024 * 1024)
                {
                    var buffer = new Windows.Storage.Streams.Buffer((uint)stream.Size);
                    var read = await stream.ReadAsync(buffer, buffer.Capacity, InputStreamOptions.None);
                    bytes = read.ToArray();
                }
            }
            catch (Exception)
            {
                // Some apps hand out a thumbnail reference that cannot be opened; show none.
            }
        }

        _thumbnails[id] = (trackKey, bytes);
        return bytes;
    }

    private async Task SendAsync(string id, Func<GlobalSystemMediaTransportControlsSession, IAsyncOperation<bool>> command)
    {
        GlobalSystemMediaTransportControlsSession? session;
        lock (_sessionsGate)
            session = _tracked.FirstOrDefault(t => t.Id == id)?.Session;
        if (session is null)
            return;

        try
        {
            await command(session);
        }
        catch (Exception ex)
        {
            _logger?.Warn("A media command was not accepted.", ex);
        }
    }

    /// <summary>A session plus the event handlers attached to it.</summary>
    private sealed class Tracked
    {
        private readonly Action _changed;
        private readonly bool _timeline;

        public Tracked(string id, GlobalSystemMediaTransportControlsSession session, Action changed, bool timeline)
        {
            Id = id;
            Session = session;
            _changed = changed;
            _timeline = timeline;

            session.MediaPropertiesChanged += OnMediaPropertiesChanged;
            session.PlaybackInfoChanged += OnPlaybackInfoChanged;
            if (timeline)
                session.TimelinePropertiesChanged += OnTimelinePropertiesChanged;
        }

        public string Id { get; }

        public GlobalSystemMediaTransportControlsSession Session { get; }

        public void Unsubscribe()
        {
            try
            {
                Session.MediaPropertiesChanged -= OnMediaPropertiesChanged;
                Session.PlaybackInfoChanged -= OnPlaybackInfoChanged;
                if (_timeline)
                    Session.TimelinePropertiesChanged -= OnTimelinePropertiesChanged;
            }
            catch (Exception)
            {
                // The session is already gone.
            }
        }

        private void OnMediaPropertiesChanged(GlobalSystemMediaTransportControlsSession sender, MediaPropertiesChangedEventArgs args) => _changed();

        private void OnPlaybackInfoChanged(GlobalSystemMediaTransportControlsSession sender, PlaybackInfoChangedEventArgs args) => _changed();

        private void OnTimelinePropertiesChanged(GlobalSystemMediaTransportControlsSession sender, TimelinePropertiesChangedEventArgs args) => _changed();
    }
}
