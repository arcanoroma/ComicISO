namespace ComicISO.UI;

/// <summary>Absorbs the remainder of a wheel gesture after a page turn.</summary>
public sealed class WheelPageAnchor
{
    private bool _active;
    private long _lastAt;
    public void Start(long milliseconds) { _active = true; _lastAt = milliseconds; }
    public bool Consume(long milliseconds)
    {
        if (!_active) return false;
        if (milliseconds - _lastAt >= 250) { Reset(); return false; }
        _lastAt = milliseconds;
        return true;
    }
    public void Reset() => _active = false;
}
