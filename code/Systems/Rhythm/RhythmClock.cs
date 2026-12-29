namespace WOMENACE.Code;

// Where the audio clock is, read more finely than it moves. Unity's audio clock steps forward by a
// whole buffer each time one is mixed, up to 21 ms, and not evenly, so a reading is anything up to
// that much behind. The stopwatch runs smoothly but keeps slightly different time from the sound
// card. The largest lead the audio clock has shown over the stopwatch in a while is a reading taken
// just after a step, which is where the clock truly is, and following it slowly keeps the two
// together over a whole song without a jump that could be seen or judged.
//
// When the sound itself stops for a moment, as it can while the sound card starts, the audio clock
// stops with it and every lead from before is one it will not reach again. Those are dropped as soon
// as a whole block of readings has stayed behind them.
internal sealed class RhythmAudioClock
{
    // A frame rarely falls just after a step, so the best reading takes seconds to come by. Two
    // clocks drift apart by no more than a millisecond or two in the time looked back over.
    private const double BlockSeconds = 0.5;
    private const int Blocks = 32;
    // How fast the reading moves to a new lead, in seconds a second, and the difference that is a
    // break in the audio instead of drift and is taken at once. It is more than the longest buffer and
    // a slow frame together, which is how far behind the best reading of a block can be.
    private const double SlewRate = 0.001;
    private const double Break = 0.04;

    private readonly double[] _leads = new double[Blocks];
    private double _blockEnd = double.NaN;
    private double _last;
    private double _lead;
    private int _block;

    internal RhythmAudioClock() => Array.Fill(_leads, double.NegativeInfinity);

    // Both clocks in seconds, read together, once a frame.
    internal void Sample(double stopwatch, double audio)
    {
        var lead = audio - stopwatch;
        if (double.IsNaN(_blockEnd))
        {
            _blockEnd = stopwatch + BlockSeconds;
            _lead = lead;
            _last = stopwatch;
        }
        while (stopwatch >= _blockEnd)
        {
            var newest = _leads[_block];
            if (!double.IsNegativeInfinity(newest) && _leads.Max() - newest > Break)
            {
                Array.Fill(_leads, double.NegativeInfinity);
                _leads[_block] = newest;
            }
            _block = (_block + 1) % Blocks;
            _leads[_block] = double.NegativeInfinity;
            _blockEnd += BlockSeconds;
        }
        _leads[_block] = Math.Max(_leads[_block], lead);
        var target = _leads.Max();
        var most = (stopwatch - _last) * SlewRate;
        _last = stopwatch;
        var off = target - _lead;
        _lead = Math.Abs(off) > Break ? target : _lead + Math.Clamp(off, -most, most);
    }

    // Takes the current best lead without the slow approach, for the moment before a song starts.
    internal void Settle() => _lead = _leads.Max();

    internal double At(double stopwatch) => stopwatch + _lead;
}
