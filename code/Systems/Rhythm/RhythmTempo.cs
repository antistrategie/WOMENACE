namespace WOMENACE.Code;

// Where a bar starts, the beats a minute from there on and the beats in a bar.
internal readonly record struct RhythmBarLine(double At, double Bpm, int Beats);

// Where a song's beats fall. A song has a tempo for each time it changes, given as where a bar starts
// and the beats a minute from there on, and scripts/rhythm/tempo.py describes how one is written. Beats
// are counted from the song's first bar and go on evenly over a change, because each one falls on a bar
// line of the tempo before it. A song of the player's own need not be so tidy (Loose).
internal sealed class RhythmTempo
{
    internal const int BeatsPerBar = 4;
    // How far a change may be from a bar line of the tempo before it, in beats.
    private const double OffTheBar = 0.02;
    // A tempo is one of the song's own when it lasts this many beats. A shorter one is on the way to another.
    private const double Settled = 16 * BeatsPerBar;
    private const double DefaultBpm = 120;

    // Beat and bar are how many come before it, and beats how many there are in a bar.
    private readonly record struct Part(double At, double Bpm, double Beat, int Bar, int Beats);

    private readonly Part[] _parts;

    // The tempo the song opens at.
    internal double Bpm => _parts[0].Bpm;
    internal int Changes => _parts.Length - 1;

    internal RhythmTempo(IReadOnlyList<(double At, double Bpm)> parts)
    {
        if (parts.Count == 0 || parts.Any(part => !(part.Bpm > 0)))
            throw new FormatException("a song needs a tempo");
        _parts = new Part[parts.Count];
        _parts[0] = new Part(parts[0].At, parts[0].Bpm, 0, 0, BeatsPerBar);
        for (var i = 1; i < parts.Count; i++)
        {
            var beats = (parts[i].At - parts[i - 1].At) * parts[i - 1].Bpm / 60000;
            var whole = Math.Round(beats / BeatsPerBar) * BeatsPerBar;
            if (whole < BeatsPerBar || Math.Abs(beats - whole) > OffTheBar)
                throw new FormatException($"the tempo at {parts[i].At} ms is {beats:F3} beats after the one before, not on a bar line");
            _parts[i] = new Part(parts[i].At, parts[i].Bpm, _parts[i - 1].Beat + whole, _parts[i - 1].Bar + (int)whole / BeatsPerBar, BeatsPerBar);
        }
    }

    private RhythmTempo(List<Part> parts) => _parts = parts.ToArray();

    // The tempo of a song that may start a bar anywhere, as one from osu! can, and have any number of beats in
    // it. A bar that is cut short by the next counts as a whole one, so what is left of its beats is passed over.
    // Shift is how much later all of it is than the lines say.
    internal static RhythmTempo Loose(IEnumerable<RhythmBarLine> lines, double shift = 0)
    {
        var parts = new List<Part>();
        foreach (var line in lines.OrderBy(line => line.At))
        {
            var at = line.At + shift;
            if (parts.Count == 0)
            {
                parts.Add(new Part(at, line.Bpm, 0, 0, line.Beats));
                continue;
            }
            var last = parts[^1];
            var bars = (at - last.At) * last.Bpm / 60000 / last.Beats;
            // Of several in one place, the last of them counts.
            if (bars < OffTheBar)
            {
                parts[^1] = last with { Bpm = line.Bpm, Beats = line.Beats };
                continue;
            }
            var whole = (int)Math.Ceiling(bars - OffTheBar);
            parts.Add(new Part(at, line.Bpm, last.Beat + whole * last.Beats, last.Bar + whole, line.Beats));
        }
        if (parts.Count == 0)
            parts.Add(new Part(shift, DefaultBpm, 0, 0, BeatsPerBar));
        return new RhythmTempo(parts);
    }

    // The slowest and the fastest the song settles at, which are the same unless it changes tempo.
    internal (double Slowest, double Fastest) Range()
    {
        var settled = _parts.Where((part, i) => i == _parts.Length - 1 || _parts[i + 1].Beat - part.Beat >= Settled)
            .Select(part => part.Bpm).ToArray();
        return (settled.Min(), settled.Max());
    }

    // A beat as something to move by: 1 as it lands and falling away to the next, and 0 when nothing plays.
    internal static double Pulse(double beat)
    {
        if (double.IsNaN(beat))
            return 0;
        var left = 1 - (beat - Math.Floor(beat));
        return left * left;
    }

    private ref readonly Part PartAt(double milliseconds)
    {
        var i = _parts.Length - 1;
        while (i > 0 && milliseconds < _parts[i].At)
            i--;
        return ref _parts[i];
    }

    // Which beat it is at a time of the song in milliseconds.
    internal double BeatAt(double milliseconds)
    {
        ref readonly var part = ref PartAt(milliseconds);
        return part.Beat + (milliseconds - part.At) * part.Bpm / 60000;
    }

    // The bar a time of the song is in, and when a bar starts.
    internal int BarAt(double milliseconds)
    {
        ref readonly var part = ref PartAt(milliseconds);
        return part.Bar + (int)Math.Floor((milliseconds - part.At) * part.Bpm / 60000 / part.Beats);
    }

    internal double TimeOfBar(int bar)
    {
        var i = _parts.Length - 1;
        while (i > 0 && bar < _parts[i].Bar)
            i--;
        return _parts[i].At + (bar - _parts[i].Bar) * _parts[i].Beats * 60000.0 / _parts[i].Bpm;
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
