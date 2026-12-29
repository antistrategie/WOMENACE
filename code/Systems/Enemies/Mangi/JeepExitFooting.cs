namespace WOMENACE.Code;

// Where the weight-bearing foot is through each way out of the Mangi jeep, in metres back from the
// landing and up from the ground. The humanoid clips scale all their travel by the length of the
// body's legs, and the jeep's floor, side bar and rear wall do not shrink with it, so a body with
// shorter legs than the clips were made on is moved by the difference.
internal static class JeepExitFooting
{
    // Animator.humanScale of the Mangi infantry the clips were made on.
    public const float SourceScale = 1.272f;

    private const float Floor = 0.75f, Bar = 0.42f, Bed = 1.17f, Wall = 1.75f;

    // Seconds into a clip at which the last foot leaves the jeep and the first is on the ground.
    private const float StepOff = 0.57f, StepDown = 0.8f, HopOff = 0.83f, HopDown = 1.33f;

    private static readonly (float Time, float Back, float Up)[] Step =
    {
        (0f, 1.07f, Floor), (0.23f, 1.07f, Floor), (0.4f, 0.63f, Bar), (0.57f, 0.63f, Bar), (0.8f, 0.1f, 0f), (1.33f, 0f, 0f),
    };

    private static readonly (float Time, float Back, float Up)[] HopBack =
    {
        (0f, 1.13f, Bed), (0.2f, 1.25f, Bed), (0.47f, 1.25f, Bed), (0.6f, 0.8f, Wall), (0.83f, 0.77f, Wall), (1.33f, 0.1f, 0f), (1.87f, 0f, 0f),
    };

    private static readonly (float Time, float Back, float Up)[] HopFront =
    {
        (0f, 1.69f, Bed), (0.2f, 1.3f, Bed), (0.47f, 1.25f, Bed), (0.6f, 0.8f, Wall), (0.83f, 0.77f, Wall), (1.33f, 0.1f, 0f), (1.87f, 0f, 0f),
    };

    // How much of the way from the jeep to the ground is behind the soldier, from 0 to 1.
    public static float Landed(int way, float time)
    {
        var (off, down) = way <= 2 ? (StepOff, StepDown) : (HopOff, HopDown);
        var t = Math.Clamp((time - off) / (down - off), 0f, 1f);
        return t * t * (3f - 2f * t);
    }

    // How far a body of this scale is moved, back and up. Way counts as JeepExits does.
    public static (float Back, float Up) Shift(int way, float time, float scale)
    {
        var keys = way <= 2 ? Step : way == 3 ? HopBack : HopFront;
        var last = keys[^1];
        var (back, up) = (last.Back, last.Up);
        for (var i = 1; i < keys.Length; i++)
        {
            if (time >= keys[i].Time)
                continue;
            var (a, b) = (keys[i - 1], keys[i]);
            var t = Math.Clamp((time - a.Time) / (b.Time - a.Time), 0f, 1f);
            t = t * t * (3f - 2f * t);
            (back, up) = (a.Back + (b.Back - a.Back) * t, a.Up + (b.Up - a.Up) * t);
            break;
        }
        var part = 1f - scale / SourceScale;
        return (back * part, up * part);
    }
}
