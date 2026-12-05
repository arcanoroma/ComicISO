namespace ComicISO.UI;

/// <summary>Requires repeated, deliberate wheel input after reaching a page edge.</summary>
public sealed class PageTurnResistance
{
    private int _direction;
    private double _pressure;
    private long _startedAt;
    private long _lastAt;
    private long _cooldownUntil;

    public double Progress => Math.Clamp(_pressure / 2.5, 0, 1);

    public int Push(double wheelDeltaY, bool atTop, bool atBottom, long milliseconds)
    {
        var direction = wheelDeltaY < 0 ? 1 : wheelDeltaY > 0 ? -1 : 0;
        if (direction == 0 || (direction > 0 ? !atBottom : !atTop))
        {
            Reset();
            return 0;
        }
        if (milliseconds < _cooldownUntil)
            return 0;
        if (direction != _direction || milliseconds - _lastAt > 700)
        {
            _direction = direction;
            _pressure = 0;
            _startedAt = milliseconds;
        }
        _lastAt = milliseconds;
        // A single large wheel event must never skip a page.
        _pressure += Math.Min(Math.Abs(wheelDeltaY), 1);
        if (_pressure < 2.5 || milliseconds - _startedAt < 170)
            return 0;

        Reset();
        _cooldownUntil = milliseconds + 450;
        return direction;
    }

    public void Reset()
    {
        _direction = 0;
        _pressure = 0;
        _startedAt = 0;
        _lastAt = 0;
    }
}
