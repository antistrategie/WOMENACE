using System.Numerics;

namespace WOMENACE.Code;

// What comes off the line when a note is hit: a flash the shape of the note, light up its lane, a ring, and
// sparks that fly up and fall back, more of it the better the hit. A note that is held throws sparks for as
// long as it lasts. All of it is worked out from the time since each hit, so it is as smooth as the frame
// rate, and it knows no engine. RhythmBursts draws it from the sheet RhythmAir has the places of.
internal sealed class RhythmSparks
{
    // Most is how many hits are remembered, which has to outlast the sparks of the fastest song.
    private const int Most = 24;
    private const double Longest = 0.7;
    // How fast the air stops a spark, and how fast it falls, in units a second.
    private const float Drag = 5.5f, Fall = 900f;
    private const double HoldEvery = 1 / 46.0;

    private static readonly Vector3 White = new(255, 253, 246);

    // Late is the colour a spark cools to.
    private readonly record struct Look(Vector3 Colour, Vector3 Late, int Sparks, int Embers, float Strength, bool Shines);

    private static readonly Look Perfect = new(new(255, 214, 110), new(255, 122, 30), 17, 6, 1f, true);
    private static readonly Look Great = new(new(255, 138, 66), new(224, 52, 16), 10, 3, 0.8f, false);
    private static readonly Look Good = new(new(96, 190, 240), new(40, 96, 200), 4, 0, 0.55f, false);

    private struct Hit
    {
        internal double At;
        internal int Lane, Seed;
        internal RhythmGrade Grade;
    }

    private readonly Hit[] _hits = new Hit[Most];
    // When the note in each lane was first held and when it was let go, which has not been while it is held.
    private readonly (double From, double To)[] _holds = new (double, double)[RhythmChart.Lanes];
    private int _count;

    internal RhythmSparks()
    {
        Array.Fill(_hits, new Hit { At = double.NegativeInfinity });
        Array.Fill(_holds, (double.NegativeInfinity, double.NegativeInfinity));
    }

    internal void Strike(int lane, RhythmGrade grade, double now)
    {
        if (grade == RhythmGrade.Miss)
            return;
        _hits[_count % Most] = new Hit { At = now, Lane = lane, Seed = _count, Grade = grade };
        _count++;
    }

    internal void Hold(int lane, bool held, double now)
    {
        var (_, to) = _holds[lane];
        if (held == double.IsPositiveInfinity(to))
            return;
        if (held)
            _holds[lane] = (now, double.PositiveInfinity);
        else
            _holds[lane].To = now;
    }

    // Line is how far down the lanes the line is.
    internal void Fill(double now, float line, List<RhythmAir.Quad> into)
    {
        into.Clear();
        foreach (var hit in _hits)
            if (now - hit.At is >= 0 and < Longest)
                Light(hit, (float)(now - hit.At), Middle(hit.Lane, line), into);
        for (var lane = 0; lane < _holds.Length; lane++)
            Grind(lane, now, Middle(lane, line), into);
        foreach (var hit in _hits)
            if (now - hit.At is >= 0 and < Longest)
                Scatter(hit, (float)(now - hit.At), Middle(hit.Lane, line), into);
    }

    private static Vector2 Middle(int lane, float line) => new(RhythmLane.Width * (lane + 0.5f), line);

    private static Look LookOf(RhythmGrade grade) => grade switch
    {
        RhythmGrade.Perfect => Perfect,
        RhythmGrade.Great => Great,
        _ => Good,
    };

    // Everything of a hit that is light and does not fly.
    private static void Light(in Hit hit, float t, Vector2 at, List<RhythmAir.Quad> into)
    {
        var look = LookOf(hit.Grade);
        void Add(RhythmAir.Cell cell, Vector2 where, Vector2 size, Vector3 colour, float alpha, float angle = 0f)
        {
            if (alpha > 0.004f)
                into.Add(new RhythmAir.Quad { Cell = cell, At = where, Size = size, Colour = colour, Alpha = Math.Min(alpha, 1f), Angle = angle });
        }
        // The glow is wide and low, so that it does not hide the notes that come next. It is of the warmer
        // colour, because a pale one laid thinly over the dark lanes looks dirty.
        var glow = Vector3.Lerp(look.Colour, look.Late, 0.55f);
        Add(RhythmAir.Cell.Halo, at, new Vector2(200f, 116f) * (0.8f + 0.2f * look.Strength), glow, 0.72f * look.Strength * Left(t, 0.26f, 1.6f));
        Add(RhythmAir.Cell.Halo, at - new Vector2(0f, 46f), new Vector2(62f, 250f) * (0.7f + 0.3f * look.Strength), glow, 0.62f * look.Strength * Left(t, 0.2f, 1.5f));
        if (hit.Grade != RhythmGrade.Good)
        {
            var open = Ease.OutCubic(t / 0.34f);
            Add(RhythmAir.Cell.Ring, at, new Vector2(64f + 104f * open, 26f + 40f * open), Vector3.Lerp(White, glow, open), 0.8f * look.Strength * Left(t, 0.34f, 1.7f));
        }
        // The note itself lights up, swells and is gone.
        var swell = Ease.OutCubic(t / 0.16f);
        var flash = new Vector2(108f + 42f * swell, 62f + 6f * swell);
        Add(RhythmAir.Cell.Flash, at, flash * 1.18f, Vector3.Lerp(look.Colour, look.Late, t / 0.2f), look.Strength * Left(t, 0.2f, 1.4f));
        Add(RhythmAir.Cell.Flash, at, flash, White, look.Strength * Left(t, 0.12f, 1.2f));
        if (look.Shines)
        {
            var turn = 0.3f * (Pick(hit.Seed, 0, 9) - 0.5f);
            Add(RhythmAir.Cell.Glint, at, new Vector2(270f, 190f) * (0.6f + 0.4f * Ease.OutCubic(t / 0.08f)), Vector3.Lerp(White, look.Colour, t / 0.15f), Left(t, 0.22f, 1.5f), turn);
        }
    }

    private static void Scatter(in Hit hit, float t, Vector2 at, List<RhythmAir.Quad> into)
    {
        var look = LookOf(hit.Grade);
        for (var i = 0; i < look.Sparks; i++)
        {
            // They share the fan out between them, so that none is ever all to one side.
            var side = (i + Pick(hit.Seed, i, 1)) / look.Sparks * 2f - 1f;
            var pace = (440f + 900f * Pick(hit.Seed, i, 2) * Pick(hit.Seed, i, 3) + 160f * (1f - MathF.Abs(side))) * (0.62f + 0.38f * look.Strength);
            Spark(t, 0.26f + 0.3f * Pick(hit.Seed, i, 4), at + new Vector2(side * 26f, -3f), side * 1.02f, pace, 3f + 3f * Pick(hit.Seed, i, 5), look, into);
        }
        for (var i = 0; i < look.Embers; i++)
        {
            // Embers hang in the air after the sparks are gone, and flicker as they go out.
            var life = 0.4f + 0.3f * Pick(hit.Seed, i, 11);
            if (t >= life)
                continue;
            var spent = (1f - MathF.Exp(-4f * t)) / 4f;
            var aim = (Pick(hit.Seed, i, 12) - 0.5f) * 2.5f;
            var flown = new Vector2(MathF.Sin(aim), -MathF.Cos(aim)) * (150f + 250f * Pick(hit.Seed, i, 13)) * spent;
            var flicker = 0.7f + 0.3f * MathF.Sin(t * 46f + 6f * Pick(hit.Seed, i, 14));
            into.Add(new RhythmAir.Quad
            {
                Cell = RhythmAir.Cell.Dot,
                At = at + flown + new Vector2(0f, 26f * t),
                Size = new Vector2(7f + 7f * Pick(hit.Seed, i, 15)),
                Colour = Vector3.Lerp(look.Colour, look.Late, t / life),
                Alpha = flicker * Math.Min(t / 0.08f, 1f) * Left(t, life, 0.8f),
            });
        }
    }

    // The sparks of a note that is held come one after another, and the last of them outlive it.
    private void Grind(int lane, double now, Vector2 at, List<RhythmAir.Quad> into)
    {
        const float longest = 0.4f;
        var (from, to) = _holds[lane];
        var until = Math.Min(now, to);
        if (now - to > longest || double.IsNegativeInfinity(from))
            return;
        var last = (int)((until - from) / HoldEvery);
        for (var i = Math.Max(0, (int)((now - longest - from) / HoldEvery)); i <= last; i++)
        {
            var t = (float)(now - from - i * HoldEvery);
            if (t < 0f)
                continue;
            var seed = i * 7 + lane;
            var side = Pick(seed, i, 21) * 2f - 1f;
            Spark(t, 0.18f + 0.2f * Pick(seed, i, 22), at + new Vector2(side * 28f, -2f), side * 0.95f, 260f + 420f * Pick(seed, i, 23), 2.6f + 2f * Pick(seed, i, 24), Perfect, into);
        }
    }

    // One spark, this long after it was thrown. Aim is its angle from straight up. It is drawn as far back
    // along its way as it is fast, white hot at first and then cooling.
    private static void Spark(float t, float life, Vector2 from, float aim, float pace, float width, in Look look, List<RhythmAir.Quad> into)
    {
        if (t >= life)
            return;
        var slowed = MathF.Exp(-Drag * t);
        var spent = (1f - slowed) / Drag;
        var thrown = new Vector2(MathF.Sin(aim), -MathF.Cos(aim)) * pace;
        var falls = new Vector2(0f, Fall / Drag);
        var speed = thrown * slowed + falls * (1f - slowed);
        var fast = speed.Length();
        var age = t / life;
        var length = Math.Clamp(fast * 0.05f, 6f, Math.Max(6f, 10f + fast * t));
        var way = fast > 1f ? speed / fast : -Vector2.UnitY;
        var head = from + thrown * spent + falls * (t - spent);
        into.Add(new RhythmAir.Quad
        {
            Cell = RhythmAir.Cell.Spark,
            At = head - way * length / 2f,
            // The picture of a spark is mostly the glow round it.
            Size = new Vector2(length + 2f * width, width * 4.4f * (1f - 0.6f * age)),
            Angle = MathF.Atan2(way.Y, way.X),
            Colour = age < 0.35f ? Vector3.Lerp(White, look.Colour, age / 0.35f) : Vector3.Lerp(look.Colour, look.Late, (age - 0.35f) / 0.65f),
            Alpha = Left(t, life, 0.4f),
        });
    }

    // How much is left of what lasts this long, going the faster at first the higher the power.
    private static float Left(float t, float lasts, float power) => t >= lasts ? 0f : MathF.Pow(1f - t / lasts, power);

    // A number from 0 to 1 that is always the same for the same spark.
    private static float Pick(int seed, int i, int salt)
    {
        var mixed = unchecked((uint)(seed * 73856093 ^ i * 19349663 ^ salt * 83492791));
        mixed = unchecked((mixed ^ (mixed >> 13)) * 0x5bd1e995);
        mixed = unchecked((mixed ^ (mixed >> 15)) * 0x85ebca6b);
        return ((mixed ^ (mixed >> 16)) & 0xffffff) / 16777216f;
    }
}
