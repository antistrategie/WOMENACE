namespace WOMENACE.Code;

// Two keys that take a step one way or the other, and go on taking them while one is held. The one that went
// down last counts. It knows no engine, so tests/Rhythm covers it.
internal sealed class RhythmRepeat
{
    // How long a key is held before it takes another step, and from one step to the next, in seconds. Steps
    // are far enough apart for each to have its own click.
    internal const double After = 0.35, Every = 0.125;

    private int _way;
    private double _next;

    // Pressed is which way a key went down in this frame, -1 or 1, and less and more are whether each is held.
    // Gives the step to take now, or 0.
    internal int Tick(int pressed, bool less, bool more, double now)
    {
        if (pressed != 0)
        {
            (_way, _next) = (pressed, now + After);
            return pressed;
        }
        if (_way == 0 || !(_way < 0 ? less : more))
        {
            _way = 0;
            return 0;
        }
        if (now < _next)
            return 0;
        _next = now + Every;
        return _way;
    }

    // A key that is still held takes no more steps until it is pressed again.
    internal void Rest() => _way = 0;
}
