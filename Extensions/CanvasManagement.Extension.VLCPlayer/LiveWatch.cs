namespace CanvasManagement.Extension.VLCPlayer;

/// <summary>What the player is doing, as far as <see cref="LiveWatch" /> cares.</summary>
internal enum PlayPhase
{
    /// <summary>Paused, stopped or never started: nothing is expected to move.</summary>
    Idle,
    Opening,
    Playing,
    /// <summary>The media ended or failed.</summary>
    Over
}

/// <summary>
///     Decides when a live stream has to be connected again. A camera whose connection dies without a word (a
///     switch or router restarts) leaves LibVLC waiting forever: it still says "playing" and shows the last
///     picture. Only the playback time and the count of pictures tell, because they stand still.
///     Media with a length (a file, a finished recording) is never touched.
/// </summary>
internal sealed class LiveWatch
{
    /// <summary>No progress for this long means the stream is dead.</summary>
    internal static readonly TimeSpan Stalled = TimeSpan.FromSeconds(10);

    /// <summary>A connection that has not shown anything after this long is given up.</summary>
    internal static readonly TimeSpan Opening = TimeSpan.FromSeconds(20);

    private static readonly TimeSpan FirstRetry = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan LastRetry = TimeSpan.FromSeconds(30);

    private int _attempts;
    private bool _hasLength;
    private bool _live;
    private bool _moved;
    private PlayPhase _phase;
    private long _pictures;
    private TimeSpan _since;
    private long _time;
    private bool _timed;

    /// <summary>A stream that is kept alive, so its end is an interruption and not the end of the media.</summary>
    public bool IsLive => _live && !_hasLength;

    /// <summary>Other media plays from here on. <paramref name="live" />: its address says it is a live stream.</summary>
    public void Begin(bool live, TimeSpan now)
    {
        _live = live;
        _hasLength = false;
        _timed = false;
        _attempts = 0;
        Connecting(now);
    }

    /// <summary>
    ///     The player as it is now, with the time and the pictures of this connection so far; true when the stream has to be connected again.
    /// </summary>
    public bool Lost(PlayPhase phase, long time, long pictures, long length, TimeSpan now)
    {
        if (length > 0)
            _hasLength = true;

        if (phase != _phase)
        {
            _phase = phase;
            _since = now;
        }

        if (_hasLength)
            return false;

        switch (phase)
        {
            case PlayPhase.Opening or PlayPhase.Playing:
                if (time != _time || pictures != _pictures)
                {
                    _time = time;
                    _pictures = pictures;
                    _since = now;
                    _timed |= time > 0;
                    _moved = true;
                    _attempts = 0;
                    return false;
                }
                // Without a live address it has to have played.
                if ((!_live && !_moved) || now - _since < (_moved ? Stalled : Opening))
                    return false;
                break;
            case PlayPhase.Over:
                // Pictures without any timeline (MJPEG) come from a camera as well.
                _live |= _moved && !_timed;
                if (!_live || now - _since < RetryDelay())
                    return false;
                break;
            default:
                return false;
        }

        // It stood still without a length, so it is live whatever its address looks like: keep trying.
        _live = true;
        _attempts++;
        Connecting(now);
        return true;
    }

    private void Connecting(TimeSpan now)
    {
        _moved = false;
        _time = 0;
        _pictures = 0;
        _phase = PlayPhase.Opening;
        _since = now;
    }

    private TimeSpan RetryDelay()
    {
        var wait = FirstRetry * Math.Pow(2, Math.Min(_attempts, 4));
        return wait < LastRetry ? wait : LastRetry;
    }
}
