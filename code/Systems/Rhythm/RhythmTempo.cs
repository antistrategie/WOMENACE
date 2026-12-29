namespace WOMENACE.Code;

// Where a song's beats fall. A song has a tempo for each time it changes, given as where a bar starts
// and the beats a minute from there on, and scripts/rhythm/tempo.py describes how one is written. Beats
// are counted from the song's first bar and go on evenly over a change, because each one falls on a bar
// line of the tempo before it.
internal sealed class RhythmTempo
{
    internal const int BeatsPerBar = 4;
    // How far a change may be from a bar line of the tempo before it, in beats.
    private const double OffTheBar = 0.02;
    // A tempo is one of the song's own when it lasts this many beats. A shorter one is on the way to another.
    private const double Settled = 16 * BeatsPerBar;

    private readonly record struct Part(double At, double Bpm, double Beat);

    private readonly Part[] _parts;

    // The tempo the song opens at.
    internal double Bpm => _parts[0].Bpm;
    internal int Changes => _parts.Length - 1;

    internal RhythmTempo(IReadOnlyList<(double At, double Bpm)> parts)
    {
        if (parts.Count == 0 || parts.Any(part => !(part.Bpm > 0)))
            throw new FormatException("a song needs a tempo");
        _parts = new Part[parts.Count];
        _parts[0] = new Part(parts[0].At, parts[0].Bpm, 0);
        for (var i = 1; i < parts.Count; i++)
        {
            var beats = (parts[i].At - parts[i - 1].At) * parts[i - 1].Bpm / 60000;
            var whole = Math.Round(beats / BeatsPerBar) * BeatsPerBar;
            if (whole < BeatsPerBar || Math.Abs(beats - whole) > OffTheBar)
                throw new FormatException($"the tempo at {parts[i].At} ms is {beats:F3} beats after the one before, not on a bar line");
            _parts[i] = new Part(parts[i].At, parts[i].Bpm, _parts[i - 1].Beat + whole);
        }
    }

    // The slowest and the fastest the song settles at, which are the same unless it changes tempo.
    internal (double Slowest, double Fastest) Range()
    {
        var settled = _parts.Where((part, i) => i == _parts.Length - 1 || _parts[i + 1].Beat - part.Beat >= Settled)
            .Select(part => part.Bpm).ToArray();
        return (settled.Min(), settled.Max());
    }

    // Which beat it is at a time of the song in milliseconds.
    internal double BeatAt(double milliseconds)
    {
        var i = _parts.Length - 1;
        while (i > 0 && milliseconds < _parts[i].At)
            i--;
        return _parts[i].Beat + (milliseconds - _parts[i].At) * _parts[i].Bpm / 60000;
    }

    // When a beat falls, in milliseconds of the song.
    internal double TimeOf(double beat)
    {
        var i = _parts.Length - 1;
        while (i > 0 && beat < _parts[i].Beat)
            i--;
        return _parts[i].At + (beat - _parts[i].Beat) * 60000 / _parts[i].Bpm;
    }
}
