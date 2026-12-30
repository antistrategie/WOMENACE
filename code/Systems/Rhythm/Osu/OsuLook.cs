using System.Numerics;

namespace WOMENACE.Code;

// The colours a song of the player's own is shown in, taken from its picture: what lies behind the bars of the
// stage's screen, how brightly the picture itself is shown there, and what the bars are lit in. The mod's own
// songs have the first two from scripts/rhythm/make_screen.py, whose numbers these are, and the last by hand.
internal sealed class OsuLook
{
    private const int Across = 8, Down = 4;
    // The shape of the screen.
    private const float Shape = 1018f / 430f;
    private const float Back = 0.42f, BackMean = 38f, Cover = 0.84f, CoverMean = 118f;
    // The colours of a picture are counted in this many parts of the circle, and one with less colour than this
    // in it has none to speak of.
    private const int Hues = 24;
    private const float Grey = 0.03f;
    // What the bars are lit in is at least this far from grey, and this bright.
    private const float LeastColour = 0.6f, Bright = 245f;
    private static readonly (byte, byte, byte) Pale = (214, 226, 228);

    private readonly Vector3[] _behind;
    private readonly byte _shown;

    internal (byte Red, byte Green, byte Blue) Colour { get; }

    // For a song with no picture.
    internal static OsuLook Plain { get; } = new(Enumerable.Repeat(new Vector3(14, 18, 22), Across * Down).ToArray(), 255, Pale);

    private OsuLook(Vector3[] behind, byte shown, (byte, byte, byte) colour) => (_behind, _shown, Colour) = (behind, shown, colour);

    // From a small copy of the picture, a colour for each point along its rows from the top.
    internal static OsuLook Of(Vector3[] picture, int width)
    {
        var height = picture.Length / width;
        // The middle of it, as wide as it goes in the screen's shape.
        float wide = Math.Min(width, height * Shape), high = Math.Min(height, width / Shape);
        var behind = new Vector3[Across * Down];
        for (var down = 0; down < Down; down++)
            for (var across = 0; across < Across; across++)
                behind[down * Across + across] = Average(picture, width,
                    (width - wide) / 2 + wide * across / Across, (height - high) / 2 + high * down / Down, wide / Across, high / Down);
        var share = Math.Min(Back, BackMean / Math.Max(Mean(behind), 1f));
        for (var i = 0; i < behind.Length; i++)
            behind[i] *= share;
        return new OsuLook(behind, (byte)Math.Round(255 * Math.Min(Cover, CoverMean / Math.Max(Mean(picture), 1f))), Lit(picture));
    }

    internal RhythmScreenData Screen(RhythmHeard heard) => new(heard.Levels, RhythmHearing.Bars, _behind, Across, _shown);

    private static float Mean(Vector3[] colours) => colours.Average(colour => (colour.X + colour.Y + colour.Z) / 3);

    private static Vector3 Average(Vector3[] picture, int width, float x, float y, float wide, float high)
    {
        int left = Math.Clamp((int)x, 0, width - 1), top = Math.Clamp((int)y, 0, picture.Length / width - 1);
        int right = Math.Clamp((int)Math.Ceiling(x + wide), left + 1, width), bottom = Math.Clamp((int)Math.Ceiling(y + high), top + 1, picture.Length / width);
        var sum = Vector3.Zero;
        for (var row = top; row < bottom; row++)
            for (var column = left; column < right; column++)
                sum += picture[row * width + column];
        return sum / ((right - left) * (bottom - top));
    }

    // The colour there is most of, brought up to where the bars can be seen in it.
    private static (byte, byte, byte) Lit(Vector3[] picture)
    {
        var (sums, weights) = (new Vector3[Hues], new float[Hues]);
        foreach (var colour in picture)
        {
            float most = Math.Max(colour.X, Math.Max(colour.Y, colour.Z)), range = most - Math.Min(colour.X, Math.Min(colour.Y, colour.Z));
            if (range < 1)
                continue;
            var hue = most == colour.X ? (colour.Y - colour.Z) / range : most == colour.Y ? 2 + (colour.Z - colour.X) / range : 4 + (colour.X - colour.Y) / range;
            var part = (int)((hue + 6) / 6 * Hues) % Hues;
            // A strong colour counts for more than a lot of a weak one.
            var weight = range / most * (range / 255);
            sums[part] += colour * weight;
            weights[part] += weight;
        }
        if (weights.Sum() / picture.Length < Grey)
            return Pale;
        // With the parts on either side, for a colour that lies between two.
        float Around(int part) => weights[part] + (weights[(part + 1) % Hues] + weights[(part + Hues - 1) % Hues]) / 2;
        var best = Enumerable.Range(0, Hues).MaxBy(Around);
        var chosen = sums[best] / weights[best];
        float top = Math.Max(chosen.X, Math.Max(chosen.Y, chosen.Z)), low = Math.Min(chosen.X, Math.Min(chosen.Y, chosen.Z));
        var from = Math.Max((top - low) / top, LeastColour);
        // The strongest of its three goes all the way up, the weakest as far under it as it was, and the other between.
        float To(float value) => Bright * (1 - from * (top - value) / Math.Max(top - low, 1f));
        return ((byte)To(chosen.X), (byte)To(chosen.Y), (byte)To(chosen.Z));
    }
}
