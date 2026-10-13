using System.Collections.ObjectModel;
using System.Globalization;
using AuraBar.App.Controls;
using AuraBar.App.Shell;
using AuraBar.Core.Abstractions;
using AuraBar.Core.Models;
using AuraBar.Core.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace AuraBar.App.ViewModels;

/// <summary>A row in "Other sessions".</summary>
/// <param name="Id">Session id.</param>
/// <param name="Title">Track title, or the app's name when it reports none.</param>
/// <param name="Subtitle">"Artist · App".</param>
/// <param name="Color">The app's brand colour.</param>
/// <param name="Icon">"pause" while playing, otherwise "play".</param>
public sealed record MediaSessionItem(string Id, string Title, string Subtitle, Color Color, string Icon);

/// <summary>
/// Media tab. While the tab is visible it follows the media sessions (including position) and the
/// master volume, and runs a one-second timer only while something is playing; all of that stops
/// when the tab or the panel is hidden.
/// </summary>
public sealed partial class MediaViewModel : ObservableObject
{
    // Cover art (64 epx on the Controls tab) is decoded at twice the layout size so it stays sharp at up to 200% scaling.
    private const int ArtPixels = 128;

    // A handful of pixels stretched across the card become a soft wash of the cover's colours.
    private const int TintPixels = 8;

    private readonly MediaService _media;
    private readonly VolumeService _volume;
    private readonly IAppLogger _logger;
    private readonly DispatcherQueue _dispatcher;
    private readonly DispatcherQueueTimer _positionTimer;
    private IDisposable? _timeline; // position updates, followed only while the tab is visible
    private MediaSessionInfo? _shown;
    private string? _selectedId;
    private byte[]? _artBytes;
    private string _othersSignature = "";
    private bool _active;

    internal MediaViewModel(MediaService media, VolumeService volume, IAppLogger logger)
    {
        _media = media;
        _volume = volume;
        _logger = logger;
        _dispatcher = DispatcherQueue.GetForCurrentThread();

        _positionTimer = _dispatcher.CreateTimer();
        _positionTimer.Interval = TimeSpan.FromSeconds(1);
        _positionTimer.Tick += (_, _) => UpdatePosition();
    }

    /// <summary>Sessions other than the one on the big card.</summary>
    public ObservableCollection<MediaSessionItem> OtherSessions { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmpty))]
    public partial bool HasSession { get; set; }

    public bool IsEmpty => !HasSession;

    [ObservableProperty]
    public partial string Title { get; set; } = "";

    [ObservableProperty]
    public partial string Subtitle { get; set; } = "";

    [ObservableProperty]
    public partial string AppName { get; set; } = "";

    [ObservableProperty]
    public partial Color AppColor { get; set; }

    /// <summary>"pause" while playing, otherwise "play".</summary>
    [ObservableProperty]
    public partial string PlayPauseIcon { get; set; } = "play";

    [ObservableProperty]
    public partial string PlayPauseLabel { get; set; } = "Play";

    [ObservableProperty]
    public partial bool CanPlayPause { get; set; }

    [ObservableProperty]
    public partial bool CanSkipNext { get; set; }

    [ObservableProperty]
    public partial bool CanSkipPrevious { get; set; }

    [ObservableProperty]
    public partial bool CanSeek { get; set; }

    /// <summary>Playback position, 0 to 1.</summary>
    [ObservableProperty]
    public partial double Progress { get; set; }

    [ObservableProperty]
    public partial string PositionText { get; set; } = "";

    [ObservableProperty]
    public partial string RemainingText { get; set; } = "";

    /// <summary>Cover art for the 196 px square.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasArt))]
    public partial ImageSource? Art { get; set; }

    /// <summary>The same cover at a few pixels, stretched behind the card as a colour wash.</summary>
    [ObservableProperty]
    public partial ImageSource? ArtTint { get; set; }

    public bool HasArt => Art is not null;

    [ObservableProperty]
    public partial bool HasVolume { get; set; }

    /// <summary>Master volume, 0 to 1.</summary>
    [ObservableProperty]
    public partial double Volume { get; set; }

    [ObservableProperty]
    public partial string VolumeText { get; set; } = "";

    [ObservableProperty]
    public partial string DeviceName { get; set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNoOtherSessions))]
    public partial bool HasOtherSessions { get; set; }

    public bool HasNoOtherSessions => !HasOtherSessions;

    // ── Lifetime ────────────────────────────────────────────────────────────

    /// <summary>The tab became visible.</summary>
    internal void Activate()
    {
        if (_active)
            return;
        _active = true;

        _media.Changed += OnMediaChanged;
        _timeline = _media.FollowTimeline();
        Apply(_media.Snapshot);

        HasVolume = _volume.Open();
        _volume.Changed += OnVolumeChanged;
        UpdateVolume();
    }

    /// <summary>The tab or the panel was hidden: stop following everything and let the bitmaps go.</summary>
    internal void Deactivate()
    {
        if (!_active)
            return;
        _active = false;

        StopTimer();
        _media.Changed -= OnMediaChanged;
        _timeline?.Dispose();
        _timeline = null;
        _volume.Changed -= OnVolumeChanged;
        _volume.Close();

        _artBytes = null;
        Art = null;
        ArtTint = null;
    }

    // ── Commands ────────────────────────────────────────────────────────────

    [RelayCommand]
    private Task PlayPauseAsync() => _shown is { } s ? _media.TogglePlayPauseAsync(s.Id) : Task.CompletedTask;

    [RelayCommand]
    private Task NextAsync() => _shown is { } s ? _media.SkipNextAsync(s.Id) : Task.CompletedTask;

    [RelayCommand]
    private Task PreviousAsync() => _shown is { } s ? _media.SkipPreviousAsync(s.Id) : Task.CompletedTask;

    /// <summary>The seek bar was moved; only the final position is sent to the app.</summary>
    public void Seek(LevelChange change)
    {
        if (_shown is not { CanSeek: true } session)
            return;

        var target = session.Duration * change.Value;
        PositionText = MediaTimeline.Format(target);
        RemainingText = "-" + MediaTimeline.Format(session.Duration - target);
        if (change.IsFinal)
            _ = _media.SeekAsync(session.Id, target);
    }

    /// <summary>The volume bar was moved; applied continuously while dragging.</summary>
    public void SetVolume(LevelChange change)
    {
        _volume.Level = (float)change.Value;
        VolumeText = Percent(change.Value);
    }

    /// <summary>Puts another session on the big card.</summary>
    public void Select(string id)
    {
        _selectedId = id;
        Apply(_media.Snapshot);
    }

    /// <summary>Plays or pauses a session from the "Other sessions" list.</summary>
    public void Toggle(string id) => _ = _media.TogglePlayPauseAsync(id);

    // ── Media ───────────────────────────────────────────────────────────────

    private void OnMediaChanged(object? sender, MediaSnapshot snapshot) =>
        _dispatcher.TryEnqueue(() =>
        {
            if (_active)
                Apply(snapshot);
        });

    private void Apply(MediaSnapshot snapshot)
    {
        var session = snapshot.Find(_selectedId);
        _shown = session;
        HasSession = session is not null;

        if (session is null)
        {
            StopTimer();
            SetArt(null);
            UpdateOthers(snapshot, null);
            return;
        }

        Title = session.Title.Length > 0 ? session.Title : session.App.Name;
        Subtitle = session.Subtitle;
        AppName = session.App.Name;
        AppColor = ParseColor(session.App.Color);
        PlayPauseIcon = session.IsPlaying ? "pause" : "play";
        PlayPauseLabel = session.IsPlaying ? "Pause" : "Play";
        CanPlayPause = session.CanPlayPause;
        CanSkipNext = session.CanSkipNext;
        CanSkipPrevious = session.CanSkipPrevious;
        CanSeek = session.CanSeek;

        UpdatePosition();
        SetArt(session.Thumbnail);
        UpdateOthers(snapshot, session.Id);

        // The position only needs advancing while something is actually playing.
        if (session.IsPlaying && !_positionTimer.IsRunning)
        {
            _positionTimer.Start();
            _logger.Debug("Timer started: media position.");
        }
        else if (!session.IsPlaying)
        {
            StopTimer();
        }
    }

    private void UpdatePosition()
    {
        if (_shown is not { } session)
            return;

        var position = MediaTimeline.Extrapolate(session, DateTimeOffset.Now);
        var known = session.Duration > TimeSpan.Zero;
        Progress = known ? position / session.Duration : 0;
        PositionText = MediaTimeline.Format(position);
        RemainingText = known ? "-" + MediaTimeline.Format(session.Duration - position) : "";
    }

    private void StopTimer()
    {
        if (!_positionTimer.IsRunning)
            return;
        _positionTimer.Stop();
        _logger.Debug("Timer stopped: media position.");
    }

    private async void SetArt(byte[]? bytes)
    {
        if (ReferenceEquals(bytes, _artBytes) && (bytes is null || Art is not null))
            return; // same cover as before
        _artBytes = bytes;

        var art = await ArtDecoder.DecodeAsync(bytes, ArtPixels);
        var tint = await ArtDecoder.DecodeAsync(bytes, TintPixels);
        if (!ReferenceEquals(bytes, _artBytes) || !_active)
            return; // the track changed (or the tab closed) while decoding

        Art = art;
        ArtTint = tint;
    }

    private void UpdateOthers(MediaSnapshot snapshot, string? shownId)
    {
        var others = snapshot.Sessions.Where(s => s.Id != shownId).ToList();
        var signature = string.Join('\n', others.Select(s => $"{s.Id}|{s.Title}|{s.Artist}|{s.IsPlaying}"));
        if (signature == _othersSignature)
            return; // a position tick, nothing to redraw
        _othersSignature = signature;

        OtherSessions.Clear();
        foreach (var s in others)
        {
            OtherSessions.Add(new MediaSessionItem(
                s.Id,
                s.Title.Length > 0 ? s.Title : s.App.Name,
                s.Artist.Length > 0 ? $"{s.Artist} · {s.App.Name}" : s.App.Name,
                ParseColor(s.App.Color),
                s.IsPlaying ? "pause" : "play"));
        }

        HasOtherSessions = OtherSessions.Count > 0;
    }

    // ── Volume ──────────────────────────────────────────────────────────────

    private void OnVolumeChanged(object? sender, EventArgs e) =>
        _dispatcher.TryEnqueue(() =>
        {
            if (_active)
                UpdateVolume();
        });

    /// <summary>Windows switched to another output device: follow the volume of the new one.</summary>
    internal void RefreshOutputDevice()
    {
        if (!_active)
            return;
        HasVolume = _volume.Open();
        UpdateVolume();
    }

    /// <summary>Mutes or unmutes the output device.</summary>
    public void ToggleMute()
    {
        if (!HasVolume)
            return;
        _volume.IsMuted = !_volume.IsMuted;
        UpdateVolume();
    }

    private void UpdateVolume()
    {
        if (!HasVolume)
            return;
        Volume = _volume.Level;
        VolumeText = _volume.IsMuted ? "Muted" : Percent(Volume);
        DeviceName = _volume.DeviceName;
    }

    private static string Percent(double level) =>
        string.Create(CultureInfo.InvariantCulture, $"{Math.Round(level * 100):0}%");

    private static Color ParseColor(string hex) =>
        hex.Length == 7 && uint.TryParse(hex.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb)
            ? Color.FromArgb(0xFF, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb)
            : Color.FromArgb(0xFF, 0x8B, 0x7C, 0xFF);
}
