using CanvasManagement.Extension.VLCPlayer;
using Xunit;

namespace CanvasManagement.Extensions.Tests;

/// <summary>When the VLC player connects a live stream again, and when it must leave the media alone.</summary>
public class LiveWatchTests
{
    private readonly LiveWatch _watch = new();
    private int _now;

    private static TimeSpan S(int seconds) => TimeSpan.FromSeconds(seconds);

    /// <summary>One look per second; the seconds at which the stream was connected again.</summary>
    private List<int> Run(int seconds, PlayPhase phase, Func<int, long> time, long length = 0,
        Func<int, long>? pictures = null)
    {
        var again = new List<int>();
        for (var i = 1; i <= seconds; i++)
            if (_watch.Lost(phase, time(i), pictures?.Invoke(i) ?? 0, length, S(++_now)))
                again.Add(i);
        return again;
    }

    [Fact]
    public void A_camera_that_keeps_playing_is_left_alone()
    {
        _watch.Begin(true, S(0));
        Assert.Empty(Run(600, PlayPhase.Playing, i => i * 1000));
    }

    [Fact]
    public void A_camera_that_stands_still_is_connected_again()
    {
        _watch.Begin(true, S(0));
        Run(5, PlayPhase.Playing, i => i * 1000);
        Assert.Equal(10, Run(15, PlayPhase.Playing, _ => 5000).First());
    }

    [Fact]
    public void A_camera_that_stays_away_is_tried_until_it_is_back()
    {
        _watch.Begin(true, S(0));
        Run(5, PlayPhase.Playing, i => i * 1000);
        // Every attempt fails at once: 3, 6, 12, 24 and then every 30 seconds.
        var tries = new List<int>();
        for (var i = 1; i <= 200; i++)
            if (_watch.Lost(PlayPhase.Over, 0, 0, 0, S(++_now)))
                tries.Add(i);
        Assert.Equal(new[] { 4, 11, 24, 49, 80, 111, 142, 173 }, tries);

        Run(5, PlayPhase.Playing, i => i * 1000);
        Assert.Equal(4, Run(10, PlayPhase.Over, _ => 0).First());
    }

    [Fact]
    public void A_connection_that_never_opens_is_given_up()
    {
        _watch.Begin(true, S(0));
        Assert.Equal(new[] { 20, 40, 60 }, Run(60, PlayPhase.Opening, _ => 0));
    }

    [Fact]
    public void A_stream_without_a_telling_address_counts_once_it_has_played()
    {
        _watch.Begin(false, S(0));
        Assert.Empty(Run(60, PlayPhase.Playing, _ => 0));
        Run(5, PlayPhase.Playing, i => i * 1000);
        Assert.Single(Run(12, PlayPhase.Playing, _ => 5000));
        Assert.True(_watch.IsLive);
    }

    [Fact]
    public void An_mjpeg_camera_has_no_time_but_pictures()
    {
        _watch.Begin(false, S(0));
        Assert.Empty(Run(60, PlayPhase.Playing, _ => 0, pictures: i => i * 10));
        Assert.Equal(new[] { 10 }, Run(15, PlayPhase.Playing, _ => 0, pictures: _ => 600));

        _watch.Begin(false, S(_now));
        Run(5, PlayPhase.Playing, _ => 0, pictures: i => i * 10);
        Assert.Equal(4, Run(10, PlayPhase.Over, _ => 0).First());
    }

    [Fact]
    public void A_file_is_never_connected_again()
    {
        _watch.Begin(true, S(0));
        Run(5, PlayPhase.Playing, i => i * 1000, 90000);
        Assert.Empty(Run(60, PlayPhase.Playing, _ => 5000, 90000));
        Assert.Empty(Run(60, PlayPhase.Over, _ => 0));
        Assert.False(_watch.IsLive);
    }

    [Fact]
    public void The_end_of_other_media_is_its_end()
    {
        _watch.Begin(false, S(0));
        Run(5, PlayPhase.Playing, i => i * 1000);
        Assert.Empty(Run(60, PlayPhase.Over, _ => 0));
    }

    [Fact]
    public void Paused_is_not_dead()
    {
        _watch.Begin(true, S(0));
        Run(5, PlayPhase.Playing, i => i * 1000);
        Assert.Empty(Run(600, PlayPhase.Idle, _ => 5000));
        Assert.Empty(Run(9, PlayPhase.Playing, _ => 5000));
    }

    [Theory]
    [InlineData("http://cam/flv?stream=a&user=me&password=secret", "http://cam/flv?stream=a&user=me&password=***")]
    [InlineData("rtsp://me:secret@cam:554/live", "rtsp://me:***@cam:554/live")]
    [InlineData("http://nas/film.mp4", "http://nas/film.mp4")]
    [InlineData(@"C:\films\a.mkv", @"C:\films\a.mkv")]
    public void The_log_never_shows_a_password(string url, string shown) =>
        Assert.Equal(shown, VLCMediaPlayerExtension.HidePassword(url));
}
