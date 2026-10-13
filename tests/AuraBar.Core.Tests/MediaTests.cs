using AuraBar.Core.Models;

namespace AuraBar.Core.Tests;

public sealed class MediaTests
{
    private static readonly DateTimeOffset T0 = new(2026, 10, 12, 21, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData("Spotify.exe", "Spotify")]
    [InlineData("SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify", "Spotify")]
    [InlineData("chrome.exe", "Google Chrome")]
    [InlineData("Chrome", "Google Chrome")]
    [InlineData("msedge.exe", "Microsoft Edge")]
    [InlineData("MSEdge", "Microsoft Edge")]
    [InlineData("firefox.exe", "Firefox")]
    [InlineData("308046B0AF4A39CB", "Firefox")]
    [InlineData("vlc.exe", "VLC media player")]
    [InlineData("Microsoft.ZuneMusic_8wekyb3d8bbwe!Microsoft.ZuneMusic", "Media Player")]
    public void Known_apps_get_their_real_name(string id, string expected)
    {
        Assert.Equal(expected, MediaApp.Resolve(id).Name);
    }

    [Theory]
    [InlineData("myplayer.exe", "Myplayer")]
    [InlineData("CoolPlayer.EXE", "CoolPlayer")]
    [InlineData("Vendor.CoolPlayer_abc123!App", "CoolPlayer")]
    [InlineData("SomeApp", "SomeApp")]
    public void Unknown_apps_get_a_readable_name(string id, string expected)
    {
        Assert.Equal(expected, MediaApp.Resolve(id).Name);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void Missing_app_id_is_handled(string? id)
    {
        var app = MediaApp.Resolve(id);

        Assert.Equal("Unknown app", app.Name);
        Assert.StartsWith("#", app.Color, StringComparison.Ordinal);
    }

    [Fact]
    public void Position_advances_while_playing_and_stops_at_the_end()
    {
        var session = Session(playing: true, position: 100, duration: 240);

        Assert.Equal(TimeSpan.FromSeconds(104), MediaTimeline.Extrapolate(session, T0.AddSeconds(4)));
        Assert.Equal(TimeSpan.FromSeconds(240), MediaTimeline.Extrapolate(session, T0.AddSeconds(900)));
    }

    [Fact]
    public void Position_does_not_move_while_paused()
    {
        var session = Session(playing: false, position: 100, duration: 240);

        Assert.Equal(TimeSpan.FromSeconds(100), MediaTimeline.Extrapolate(session, T0.AddSeconds(30)));
    }

    [Fact]
    public void Position_survives_a_clock_that_is_behind_the_report_and_unknown_durations()
    {
        Assert.Equal(TimeSpan.FromSeconds(100), MediaTimeline.Extrapolate(Session(true, 100, 240), T0.AddSeconds(-5)));
        Assert.Equal(TimeSpan.FromSeconds(110), MediaTimeline.Extrapolate(Session(true, 100, 0), T0.AddSeconds(10)));
        Assert.Equal(TimeSpan.Zero, MediaTimeline.Extrapolate(Session(false, -3, 240), T0));
    }

    [Theory]
    [InlineData(0, "0:00")]
    [InlineData(9, "0:09")]
    [InlineData(104, "1:44")]
    [InlineData(725, "12:05")]
    [InlineData(3723, "1:02:03")]
    [InlineData(-5, "0:00")]
    public void Times_are_formatted_like_a_player(int seconds, string expected)
    {
        Assert.Equal(expected, MediaTimeline.Format(TimeSpan.FromSeconds(seconds)));
    }

    [Theory]
    [InlineData("Arijit Singh", "Brahmastra", "Arijit Singh · Brahmastra")]
    [InlineData("Arijit Singh", "", "Arijit Singh")]
    [InlineData("", "Brahmastra", "Brahmastra")]
    [InlineData("", "", "")]
    public void Subtitle_joins_what_is_known(string artist, string album, string expected)
    {
        Assert.Equal(expected, Session(true, 0, 0) with { Artist = artist, Album = album } is var s ? s.Subtitle : "");
    }

    [Fact]
    public void Snapshot_picks_the_current_session_and_falls_back_sensibly()
    {
        var a = Session(true, 0, 0) with { Id = "a" };
        var b = Session(true, 0, 0) with { Id = "b" };

        Assert.Null(MediaSnapshot.Empty.Current);
        Assert.Same(b, new MediaSnapshot([a, b], "b").Current);
        Assert.Same(a, new MediaSnapshot([a, b], null).Current);
        Assert.Same(a, new MediaSnapshot([a, b], "gone").Current);
        Assert.Same(a, new MediaSnapshot([a, b], "b").Find("a"));
        Assert.Same(b, new MediaSnapshot([a, b], "b").Find("closed"));
    }

    private static MediaSessionInfo Session(bool playing, int position, int duration) => new()
    {
        Id = "x",
        App = MediaApp.Resolve("spotify.exe"),
        IsPlaying = playing,
        Position = TimeSpan.FromSeconds(position),
        Duration = TimeSpan.FromSeconds(duration),
        PositionUpdatedAt = T0,
    };
}
