using System.Globalization;

namespace AuraBar.Core.Models;

/// <summary>One media session (Spotify, a browser tab playing YouTube, VLC…) at a point in time.</summary>
public sealed record MediaSessionInfo
{
    /// <summary>Stable id for the lifetime of the session.</summary>
    public required string Id { get; init; }

    /// <summary>The app playing the media.</summary>
    public required MediaApp App { get; init; }

    /// <summary>Track or video title; empty when the app does not report one.</summary>
    public string Title { get; init; } = "";

    /// <summary>Artist or channel.</summary>
    public string Artist { get; init; } = "";

    /// <summary>Album, when known.</summary>
    public string Album { get; init; } = "";

    /// <summary>Whether it is playing right now.</summary>
    public bool IsPlaying { get; init; }

    /// <summary>Which transport controls the app accepts.</summary>
    public bool CanPlayPause { get; init; }

    /// <inheritdoc cref="CanPlayPause"/>
    public bool CanSkipNext { get; init; }

    /// <inheritdoc cref="CanPlayPause"/>
    public bool CanSkipPrevious { get; init; }

    /// <inheritdoc cref="CanPlayPause"/>
    public bool CanSeek { get; init; }

    /// <summary>Position as last reported by the app, at <see cref="PositionUpdatedAt"/>.</summary>
    public TimeSpan Position { get; init; }

    /// <summary>Total length; zero when unknown (live streams).</summary>
    public TimeSpan Duration { get; init; }

    /// <summary>When <see cref="Position"/> was reported.</summary>
    public DateTimeOffset PositionUpdatedAt { get; init; }

    /// <summary>Encoded cover art (JPEG/PNG bytes) as the app supplied it, if any.</summary>
    public byte[]? Thumbnail { get; init; }

    /// <summary>"Arijit Singh · Brahmastra", or whichever part is known.</summary>
    public string Subtitle => (Artist.Length > 0, Album.Length > 0) switch
    {
        (true, true) => $"{Artist} · {Album}",
        (true, false) => Artist,
        (false, true) => Album,
        _ => "",
    };
}

/// <summary>Everything playing on the PC right now.</summary>
/// <param name="Sessions">All sessions, in the order Windows reports them.</param>
/// <param name="CurrentId">The session Windows considers current (the one media keys control).</param>
public sealed record MediaSnapshot(IReadOnlyList<MediaSessionInfo> Sessions, string? CurrentId)
{
    /// <summary>Nothing is playing.</summary>
    public static MediaSnapshot Empty { get; } = new([], null);

    /// <summary>The current session, or the first one when Windows names none.</summary>
    public MediaSessionInfo? Current =>
        Sessions.FirstOrDefault(s => s.Id == CurrentId) ?? Sessions.FirstOrDefault();

    /// <summary>The session with <paramref name="id"/>, falling back to <see cref="Current"/>.</summary>
    public MediaSessionInfo? Find(string? id) => Sessions.FirstOrDefault(s => s.Id == id) ?? Current;
}

/// <summary>A media app's display name and brand colour.</summary>
/// <param name="Name">"Spotify", "Google Chrome"…</param>
/// <param name="Color">Brand colour as <c>#RRGGBB</c>.</param>
public sealed record MediaApp(string Name, string Color)
{
    private const string FallbackColor = "#8B7CFF";

    // Matched against the lower-cased app user model id (an exe name or a package family name).
    private static readonly (string Match, MediaApp App)[] Known =
    [
        ("spotify", new("Spotify", "#1DB954")),
        ("chrome", new("Google Chrome", "#EA4335")),
        ("msedge", new("Microsoft Edge", "#0A84FF")),
        ("firefox", new("Firefox", "#FF7139")),
        ("308046b0af4a39cb", new("Firefox", "#FF7139")),
        ("brave", new("Brave", "#FB542B")),
        ("opera", new("Opera", "#FF1B2D")),
        ("vlc", new("VLC media player", "#FF8800")),
        ("zunemusic", new("Media Player", "#0A84FF")),
        ("zunevideo", new("Movies & TV", "#0A84FF")),
        ("wmplayer", new("Windows Media Player", "#0A84FF")),
        ("itunes", new("iTunes", "#FB5BC5")),
        ("applemusic", new("Apple Music", "#FA2D48")),
        ("youtubemusic", new("YouTube Music", "#FF0000")),
        ("netflix", new("Netflix", "#E50914")),
        ("primevideo", new("Prime Video", "#00A8E1")),
        ("foobar2000", new("foobar2000", "#6E6E73")),
        ("musicbee", new("MusicBee", "#F5A623")),
        ("aimp", new("AIMP", "#F5A623")),
        ("potplayer", new("PotPlayer", "#F5C518")),
        ("mpc-hc", new("MPC-HC", "#6E6E73")),
        ("mpv", new("mpv", "#6E3FA3")),
    ];

    /// <summary>
    /// Turns an app user model id such as <c>chrome.exe</c> or
    /// <c>SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify</c> into a name and colour.
    /// </summary>
    public static MediaApp Resolve(string? appUserModelId)
    {
        var id = (appUserModelId ?? "").Trim();
        if (id.Length == 0)
            return new MediaApp("Unknown app", FallbackColor);

        var lower = id.ToLowerInvariant();
        foreach (var (match, app) in Known)
        {
            if (lower.Contains(match, StringComparison.Ordinal))
                return app;
        }

        return new MediaApp(Prettify(id), FallbackColor);
    }

    // "MyPlayer.exe" → "MyPlayer"; "Vendor.CoolPlayer_abc123!App" → "CoolPlayer".
    private static string Prettify(string id)
    {
        var name = id;
        var bang = name.IndexOf('!', StringComparison.Ordinal);
        if (bang >= 0)
            name = name[..bang];
        var underscore = name.IndexOf('_', StringComparison.Ordinal);
        if (underscore > 0)
            name = name[..underscore];
        if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            name = name[..^4];
        else if (name.LastIndexOf('.') is var dot and > 0 && dot < name.Length - 1)
            name = name[(dot + 1)..];

        return name.Length == 0 ? id : char.ToUpper(name[0], CultureInfo.InvariantCulture) + name[1..];
    }
}

/// <summary>Position maths for the seek bar.</summary>
public static class MediaTimeline
{
    /// <summary>
    /// Where playback is at <paramref name="now"/>: apps report their position only now and then,
    /// so while playing it is advanced locally by the time since the last report.
    /// </summary>
    public static TimeSpan Extrapolate(MediaSessionInfo session, DateTimeOffset now)
    {
        var position = session.Position;
        if (session.IsPlaying && now > session.PositionUpdatedAt)
            position += now - session.PositionUpdatedAt;

        if (position < TimeSpan.Zero)
            return TimeSpan.Zero;
        return session.Duration > TimeSpan.Zero && position > session.Duration ? session.Duration : position;
    }

    /// <summary>"1:44", "12:05", "1:02:03".</summary>
    public static string Format(TimeSpan time)
    {
        if (time < TimeSpan.Zero)
            time = TimeSpan.Zero;
        var total = (long)time.TotalSeconds;
        var (hours, minutes, seconds) = (total / 3600, total / 60 % 60, total % 60);
        return hours > 0
            ? string.Create(CultureInfo.InvariantCulture, $"{hours}:{minutes:00}:{seconds:00}")
            : string.Create(CultureInfo.InvariantCulture, $"{minutes}:{seconds:00}");
    }
}
