using System.Numerics;

namespace WOMENACE.Code;

// One time the curtain is drawn: it closes over whatever is on the screen, a light comes on over Yoohee
// in front of it, and it opens on what has been put behind it. Going in has the title and takes its
// time. Coming out is short. It knows no engine, so tests/Rhythm plays it.
internal sealed class RhythmStaging
{
    internal enum Part
    {
        Closing,
        // Nothing moves and nothing behind the curtain can be seen, until Changed is called.
        Shut,
        Spot,
        Opening,
        Done,
    }

    // In seconds. The foot of the cloth is still on its way for a moment after the top has arrived.
    internal const double CloseSeconds = 0.5, OpenSeconds = 0.75;
    private const double Settle = 0.12, Dawn = 0.12;
    private const double InSpot = 1.75, OutSpot = 0.7;
    private const double SpotOn = 0.18, SpotOff = 0.14, LetterDelay = 0.14, LetterSeconds = 0.5;
    // How dark it is outside the light, as an opacity.
    private const double Night = 0.8;

    private double _at, _elapsed, _lit = double.NaN;
    private double _darkFrom, _spotFrom, _floorFrom, _lettersFrom;
    private bool _hurried;

    internal Part Now { get; private set; } = Part.Closing;
    // How long the curtain has been closing, or opening.
    internal double Seconds => Now switch
    {
        Part.Closing => _at,
        Part.Opening => _at,
        // It goes on swaying after it has closed.
        _ => _elapsed,
    };

    internal bool Opening => Now is Part.Opening or Part.Done;
    // How dark it is, the size of the light as a share of its own, how far the floor she stands on is up,
    // how much of the title is lit, and how solid the title is. All but the light are 0 to 1.
    internal double Dark { get; private set; }
    internal double Spot { get; private set; }
    internal double Floor { get; private set; }
    internal double Letters { get; private set; }
    internal double Title { get; private set; } = 1;
    // She is not to be seen before the light finds her, which is how long ago in seconds.
    internal bool Dancer => !double.IsNaN(_lit);
    internal double LitSeconds => Dancer ? _elapsed - _lit : 0;
    internal bool Entering { get; }

    internal RhythmStaging(bool entering) => Entering = entering;

    // What is behind the curtain is in its place.
    internal void Changed()
    {
        if (Now == Part.Shut)
            Begin(_hurried ? Part.Opening : Part.Spot);
    }

    // Goes on to the opening as soon as it can.
    internal void Hurry()
    {
        _hurried = true;
        if (Now == Part.Spot)
            Begin(Part.Opening);
    }

    private void Begin(Part part)
    {
        (Now, _at) = (part, 0);
        (_darkFrom, _spotFrom, _floorFrom, _lettersFrom) = (Dark, Spot, Floor, Letters);
    }

    internal void Tick(double step)
    {
        _at += step;
        _elapsed += step;
        switch (Now)
        {
            case Part.Closing:
                Dark = Night * Smooth(_at / CloseSeconds);
                Floor = Out((_at - 0.12) / 0.42);
                if (_at >= CloseSeconds + Settle)
                    Begin(Part.Shut);
                break;
            case Part.Spot:
                var lit = _at - Dawn;
                var length = Entering ? InSpot : OutSpot;
                if (lit > 0 && !Dancer)
                    _lit = _elapsed;
                Spot = Pop(lit / SpotOn);
                if (Entering)
                    Letters = Clamp((lit - LetterDelay) / LetterSeconds);
                else
                    Spot *= 1 - Smooth((lit - length + SpotOff) / SpotOff);
                if (lit >= length)
                    Begin(Part.Opening);
                break;
            case Part.Opening:
                // Going in, the light grows until it is the whole room. Coming out it has gone already.
                Dark = _darkFrom * (1 - Smooth(_at / 0.55));
                Spot = Entering ? _spotFrom * (1 + 9 * In(_at / 0.55)) : _spotFrom * (1 - Smooth(_at / SpotOff));
                Floor = _floorFrom * (1 - In(_at / 0.4));
                Letters = _lettersFrom;
                Title = 1 - Smooth(_at / 0.2);
                if (_at >= OpenSeconds + Settle)
                    Now = Part.Done;
                break;
        }
    }

    internal static double Clamp(double at) => Math.Clamp(at, 0, 1);

    private static double In(double at) => Math.Pow(Clamp(at), 2.4);

    private static double Out(double at) => 1 - Math.Pow(1 - Clamp(at), 3);

    internal static double Smooth(double at)
    {
        at = Clamp(at);
        return at * at * (3 - 2 * at);
    }

    // Overshoots a little and comes back.
    private static double Pop(double at)
    {
        at = Clamp(at) - 1;
        return at <= -1 ? 0 : 1 + 2.4 * at * at * at + 1.4 * at * at;
    }
}

// One half of the curtain as a grid of points. The half hangs from the edge of the screen and is moved
// by its leading edge: that edge pulls the cloth out from where it is bunched up, and pushes it back
// into a bunch on its way out. The foot is a little behind the top, and swings when the top has stopped.
internal sealed class RhythmDrape
{
    internal const int Columns = 48, Rows = 10;
    internal const int Points = (Columns + 1) * (Rows + 1);
    // The cloth's width when it is bunched up, as a share of its width when it is closed.
    private const double Bunch = 0.2;
    // How far a half goes past the middle, how far its foot is behind, and how far that swings.
    private const double Overlap = 16, Lag = 0.12, Swing = 9;

    // Where the points are, across from the edge of the screen and down, and how much light reaches them:
    // less as the folds close up.
    internal readonly Vector2[] Places = new Vector2[Points];
    internal readonly float[] Shades = new float[Points];

    // Wide is from the edge of the screen to its middle.
    internal void Pose(double wide, double high, bool opening, double seconds)
    {
        var whole = wide + Overlap;
        for (var row = 0; row <= Rows; row++)
        {
            var down = (double)row / Rows;
            var at = seconds - Lag * Math.Pow(down, 1.5);
            var moved = RhythmStaging.Smooth(at / (opening ? RhythmStaging.OpenSeconds : RhythmStaging.CloseSeconds));
            var lead = whole * (opening ? 1 - 1.06 * moved : -0.06 + 1.06 * moved);
            var after = at - RhythmStaging.CloseSeconds;
            var swing = opening || after <= 0 ? 0 : Swing * down * down * Math.Exp(-3.4 * after) * Math.Sin(9 * after);
            var before = 0.0;
            for (var column = 0; column <= Columns; column++)
            {
                var along = (double)column / Columns;
                double across;
                if (opening)
                    across = Lower(along * whole, lead - (1 - along) * Bunch * whole, 0.1 * whole * RhythmStaging.Clamp(moved * 8));
                else
                    across = -Lower(-(lead - (1 - along) * whole), (0.06 + (1 - along) * Bunch) * whole, 0.1 * whole * RhythmStaging.Clamp((1 - moved) * 8));
                across += swing * along;
                var point = row * (Columns + 1) + column;
                Places[point] = new Vector2((float)across, (float)(down * high));
                var spread = column == 0 ? 1 : (across - before) * Columns / whole;
                Shades[point] = (float)(0.55 + 0.45 * RhythmStaging.Clamp(spread));
                before = across;
            }
            Shades[row * (Columns + 1)] = Shades[row * (Columns + 1) + 1];
        }
    }

    // The lower of two numbers, turning from one to the other within a reach of where they meet.
    private static double Lower(double one, double two, double reach)
    {
        if (reach <= 0)
            return Math.Min(one, two);
        var near = Math.Max(0, reach - Math.Abs(one - two)) / reach;
        return Math.Min(one, two) - near * near * reach / 4;
    }
}
