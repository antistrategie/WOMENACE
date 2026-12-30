using System.Numerics;

namespace WOMENACE.Code;

// What the air is like at a moment: the room and the size of it, where the song that plays is in beats (NaN
// when none does), its colour, how far the stage's lamps are up, and the paper that has been thrown.
internal struct RhythmWeather
{
    internal RhythmScene Scene;
    internal float Width, Height;
    internal double Seconds, Beat;
    internal Vector3 Colour;
    internal double Heat;
    // Seconds since the paper was thrown, below 0 before it is, and how many pieces of it there are.
    internal double Thrown;
    internal int Pieces;
    internal bool Gold;
}

// What floats in the air behind the menus and the stage: light that falls in from above in the song's
// colour, dust that shows where the light is, lamps out of focus, a glint round Yoohee on each beat, and the
// paper that is thrown for a cleared song. All of it is worked out from the time, so nothing is kept from
// one frame to the next, and it knows no engine. RhythmAirLayer draws it.
internal sealed class RhythmAir
{
    // The pictures of the sheet that scripts/rhythm/make_ui.py draws, in the order of Cells.
    internal enum Cell { Beam, Disc, Glint, Dot, Paper, Halo, Ring, Flash, Spark }

    // Where each picture is on the sheet: left, top, width and height, as shares of it.
    internal static readonly Vector4[] Cells =
    {
        new(0f, 0f, 0.25f, 1f), new(0.25f, 0f, 0.25f, 0.5f), new(0.5f, 0f, 0.25f, 0.5f),
        new(0.25f, 0.5f, 0.125f, 0.25f), new(0.40625f, 0.5625f, 0.0625f, 0.125f),
        new(0.75f, 0f, 0.25f, 0.5f), new(0.75f, 0.5f, 0.25f, 0.5f), new(0.5f, 0.5f, 0.25f, 0.25f), new(0.5f, 0.75f, 0.25f, 0.125f),
    };

    // At is the middle, and the angle is in radians.
    internal struct Quad
    {
        internal Cell Cell;
        internal Vector2 At, Size;
        internal float Angle, Alpha;
        internal Vector3 Colour;
    }

    private struct Shaft
    {
        internal Vector2 From, Down;
        internal float Lean, Width, Strength;
    }

    internal const int MostPieces = 150;
    private const int Specks = 96, Lamps = 12, Glints = 4;
    private const float ShaftLength = 1100f;
    // How much of the width the song list leaves free, where what floats behind it can be seen.
    private const float Free = 0.56f;
    private const double PaperSeconds = 7, Drag = 1.7;
    // A song's beat, for when there is none to follow.
    private const double IdleBeats = 1.6;

    private static readonly Vector3 Warm = new(255, 226, 184), White = new(255, 250, 242), Gilt = new(255, 200, 72), Orange = new(255, 91, 31);

    // Eight numbers from 0 to 1 for each thing, which make it what it is.
    private readonly float[,] _specks = Seeds(Specks, 7), _lamps = Seeds(Lamps, 21), _paper = Seeds(MostPieces, 33);
    private readonly Shaft[] _shafts = new Shaft[3];

    private static float[,] Seeds(int count, int seed)
    {
        var random = new Random(seed);
        var seeds = new float[count, 8];
        for (var i = 0; i < count; i++)
            for (var j = 0; j < 8; j++)
                seeds[i, j] = random.NextSingle();
        return seeds;
    }

    // Behind Yoohee: the light, the lamps out of focus, and some of the paper.
    internal void Far(in RhythmWeather air, List<Quad> into)
    {
        into.Clear();
        if (air.Scene is RhythmScene.Failed or RhythmScene.Stage)
            return;
        Aim(air);
        var pulse = (float)RhythmTempo.Pulse(air.Beat);
        if (air.Scene == RhythmScene.Backstage)
            foreach (var shaft in _shafts)
                into.Add(new Quad
                {
                    Cell = Cell.Beam,
                    At = shaft.From + shaft.Down * ShaftLength / 2,
                    Size = new(shaft.Width, ShaftLength),
                    Angle = -shaft.Lean,
                    Colour = Vector3.Lerp(Warm, air.Colour, 0.55f),
                    Alpha = shaft.Strength * (0.4f + 0.14f * pulse),
                });
        for (var i = 0; i < Lamps; i++)
            into.Add(Lamp(air, i, pulse));
        Paper(air, into, behind: true);
    }

    // In front of her: the dust, the glints and the rest of the paper.
    internal void Near(in RhythmWeather air, List<Quad> into)
    {
        into.Clear();
        Aim(air);
        var pulse = (float)RhythmTempo.Pulse(air.Beat);
        Dust(air, into, pulse);
        if (air.Scene is RhythmScene.Failed or RhythmScene.Stage)
            return;
        Glint(air, into);
        Paper(air, into, behind: false);
    }

    // The light comes in over her left shoulder and sways a little, each shaft at its own pace.
    private void Aim(in RhythmWeather air)
    {
        for (var i = 0; i < _shafts.Length; i++)
        {
            var lean = (float)((i == 0 ? 0.62 : i == 1 ? 0.4 : 0.22) + 0.045 * Math.Sin(air.Seconds * (0.21 + 0.07 * i) + i * 2.1));
            _shafts[i] = new Shaft
            {
                From = new Vector2(air.Width * (i == 0 ? -0.06f : i == 1 ? 0.07f : 0.24f), -70f),
                Lean = lean,
                Down = new Vector2(MathF.Sin(lean), MathF.Cos(lean)),
                Width = i == 1 ? 430f : 300f,
                Strength = i == 1 ? 1f : 0.7f,
            };
        }
    }

    // How much of the light falls on a place, as the picture of a shaft has it.
    private float Lit(Vector2 at)
    {
        var lit = 0f;
        foreach (var shaft in _shafts)
        {
            var away = at - shaft.From;
            var along = Vector2.Dot(away, shaft.Down) / ShaftLength;
            if (along is <= 0f or >= 1f)
                continue;
            var off = MathF.Abs(away.X * shaft.Down.Y - away.Y * shaft.Down.X) / (shaft.Width / 2 * (0.05f + 0.87f * along));
            lit += shaft.Strength * Math.Max(0f, 1f - off) * (1f - along);
        }
        return Math.Min(lit * 1.6f, 1f);
    }

    // Specks that wander up and across, the near ones larger and faster. Each turns over as it goes and
    // catches the light for a moment when it does.
    private void Dust(in RhythmWeather air, List<Quad> into, float pulse)
    {
        const float edge = 30f;
        var (wide, high, t) = (air.Width * (air.Scene == RhythmScene.Backstage ? Free : 1f) + 2 * edge, air.Height + 2 * edge, air.Seconds);
        for (var i = 0; i < Specks; i++)
        {
            float near = _specks[i, 2] * _specks[i, 2], phase = _specks[i, 3] * MathF.Tau;
            var x = Around(_specks[i, 0] * wide + (4 + 15 * near) * t + 20 * Math.Sin(t * 0.23 + phase) + 8 * Math.Sin(t * 0.61 + phase * 3), wide) - edge;
            var y = Around(_specks[i, 1] * high - (5 + 17 * near) * t + 14 * Math.Sin(t * 0.31 + phase * 2), high) - edge;
            var at = new Vector2(x, y);
            var turned = MathF.Pow(MathF.Max(0f, (float)Math.Sin(t * (0.5 + 1.1 * _specks[i, 4]) + phase)), 5f);
            var light = air.Scene switch
            {
                RhythmScene.Backstage => 0.25f + 0.75f * Lit(at),
                RhythmScene.Failed => 0.2f,
                RhythmScene.Stage => 0.3f + 0.5f * (float)air.Heat,
                _ => 0.6f,
            };
            into.Add(new Quad
            {
                Cell = Cell.Dot,
                At = at,
                Size = new Vector2(5f + 10f * near + 4f * turned),
                Colour = Vector3.Lerp(_specks[i, 5] < 0.3f ? air.Colour : Warm, White, 0.25f + 0.6f * turned),
                Alpha = Math.Clamp(light * (0.5f + 0.5f * turned) * (1f + 0.4f * pulse), 0f, 1f),
            });
        }
    }

    // A lamp a long way out of focus.
    private Quad Lamp(in RhythmWeather air, int i, float pulse)
    {
        var (t, phase) = (air.Seconds, _lamps[i, 3] * MathF.Tau);
        var across = (i + _lamps[i, 0]) / Lamps * (air.Scene == RhythmScene.Backstage ? Free : 1f);
        var size = 24f + 52f * _lamps[i, 2] * _lamps[i, 2];
        var breath = 0.75f + 0.25f * (float)Math.Sin(t * (0.3 + 0.35 * _lamps[i, 4]) + phase);
        return new Quad
        {
            Cell = Cell.Disc,
            Size = new Vector2(size * (1f + 0.03f * pulse)),
            At = new Vector2((float)(air.Width * across + 26 * Math.Sin(t * 0.11 + phase)),
                (float)(air.Height * (0.16 + 0.6 * _lamps[i, 1]) + 18 * Math.Sin(t * 0.16 + phase * 2))),
            Colour = Vector3.Lerp(_lamps[i, 5] < 0.6f ? air.Colour : Warm, White, 0.15f),
            Alpha = (0.12f + 0.18f * _lamps[i, 6]) * breath * (1f + 0.35f * pulse),
        };
    }

    // One on every beat, somewhere round her, gone before its turn comes again.
    private static void Glint(in RhythmWeather air, List<Quad> into)
    {
        var beat = double.IsNaN(air.Beat) ? air.Seconds * IdleBeats : air.Beat;
        var middle = air.Scene == RhythmScene.Result ? new Vector2(air.Width - 330f, 300f) : new Vector2(320f, 300f);
        for (var i = 0; i < Glints; i++)
        {
            var turn = (beat - i) / Glints;
            var round = Math.Floor(turn);
            var at = (turn - round) * Glints / 1.7;
            if (at >= 1)
                continue;
            float Pick(int salt) => (float)Around(Math.Sin((round * Glints + i) * 12.9898 + salt * 78.233) * 43758.5453, 1);
            // It comes up at once and goes slowly.
            var shown = (float)(at < 0.14 ? at / 0.14 : Math.Pow(1 - (at - 0.14) / 0.86, 1.8));
            var angle = Pick(1) * MathF.Tau;
            var reach = 0.55f + 0.45f * MathF.Sqrt(Pick(2));
            into.Add(new Quad
            {
                Cell = Cell.Glint,
                At = middle + new Vector2(MathF.Cos(angle) * 250f, MathF.Sin(angle) * 235f) * reach,
                Size = new Vector2((34f + 52f * Pick(3)) * (0.45f + 0.55f * shown)),
                Angle = 0.25f * (float)at,
                Colour = Vector3.Lerp(air.Colour, White, 0.7f),
                Alpha = shown,
            });
        }
    }

    // Thrown up from the foot of the screen on both sides of her. The air stops each piece, and it turns over
    // all the way down.
    private void Paper(in RhythmWeather air, List<Quad> into, bool behind)
    {
        if (air.Scene != RhythmScene.Result || air.Thrown is < 0 or >= PaperSeconds)
            return;
        for (var i = 0; i < Math.Min(air.Pieces, MostPieces); i++)
        {
            var t = air.Thrown - 0.14 * _paper[i, 7];
            if (t < 0 || behind != (i % 5 is 0 or 3))
                continue;
            var left = i % 2 == 0;
            // The angle it is thrown at, from straight up and towards the other side.
            var aim = (left ? 1 : -1) * (0.08 + 0.55 * _paper[i, 0]);
            var pace = 780 + 780 * _paper[i, 1];
            double spent = (1 - Math.Exp(-Drag * t)) / Drag, phase = _paper[i, 3] * Math.Tau;
            var fall = 78 + 74 * _paper[i, 2];
            var x = air.Width * (left ? 0.5 : 1.0) + Math.Sin(aim) * pace * spent + 26 * Math.Sin(t * (1.3 + _paper[i, 4]) + phase) * Math.Min(1, t);
            var y = air.Height + 24 - Math.Cos(aim) * pace * spent + fall * (t - spent);
            if (y > air.Height + 30)
                continue;
            var turn = Math.Cos(t * (4.5 + 5 * _paper[i, 5]) + phase);
            var colour = air.Gold && i % 3 != 0 ? Gilt : (i % 4) switch { 0 => White, 1 => Orange, _ => Vector3.Lerp(air.Colour, White, 0.1f) };
            into.Add(new Quad
            {
                Cell = Cell.Paper,
                At = new Vector2((float)x, (float)y),
                Size = new Vector2((8f + 7f * _paper[i, 6]) * (0.12f + 0.88f * (float)Math.Abs(turn)), 11f + 7f * _paper[i, 4]),
                Angle = (float)(phase + t * (1.2 + 2 * _paper[i, 0]) * (left ? 1 : -1)),
                // The side away from the light is darker.
                Colour = colour * (turn > 0 ? 1f : 0.62f),
                Alpha = (float)Math.Clamp((PaperSeconds - air.Thrown) / 0.8, 0, 1),
            });
        }
    }

    private static float Around(double value, double length) => (float)(value - Math.Floor(value / length) * length);
}
