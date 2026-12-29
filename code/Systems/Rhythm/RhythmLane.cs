using UnityEngine.UIElements;

namespace WOMENACE.Code;

// What answers a lane's key and its notes: the light up the lane, its cone, the glow under a note that
// is held, and the red of a miss.
internal sealed class RhythmLane
{
    internal const float Width = 76f;

    // How long things last, in seconds.
    private const double KickSeconds = 0.18, UnlightSeconds = 0.16, MissSeconds = 0.3;
    // A key's light goes most of the way down at once and then the rest of it.
    private const double LightDrop = 0.067, LightGone = 0.167;
    private const double KeyLight = 0.34, KeyLightLeft = 0.1;

    private readonly VisualElement _light, _held, _missed;
    private readonly RhythmCone _cone;
    private bool _down;
    private double _pressed = double.NegativeInfinity, _released = double.NegativeInfinity, _lost = double.NegativeInfinity;

    internal RhythmLane(int lane, string keyName, VisualElement lights, VisualElement hits, VisualElement cones)
    {
        var side = IsOuter(lane) ? "wm-rhythm-outer" : "wm-rhythm-inner";
        _light = RhythmField.Make("wm-rhythm-light", RhythmField.Make($"wm-rhythm-lane {side}", lights));
        _held = RhythmField.Make($"wm-rhythm-held {side}", hits);
        _missed = RhythmField.Make("wm-rhythm-missed", hits);
        _held.style.left = _missed.style.left = Width * (lane + 0.5f);
        _cone = new RhythmCone(cones);
        var key = new Label(keyName) { pickingMode = PickingMode.Ignore };
        key.AddToClassList("wm-rhythm-key");
        key.EnableInClassList("wm-rhythm-key--long", keyName.Length > 6);
        _cone.Root.Add(key);
    }

    internal static bool IsOuter(int lane) => lane is 0 or RhythmChart.Lanes - 1;

    internal void Press(bool down)
    {
        _down = down;
        if (down)
            _pressed = RhythmAudio.Now;
        else
            _released = RhythmAudio.Now;
    }

    internal void Lose() => _lost = RhythmAudio.Now;

    // Thump is how far the cone moves with the beat, and held whether a note is being held.
    internal void Show(double now, double thump, bool held)
    {
        double since = now - _pressed, gone = now - _released;
        var light = _down ? KeyLight
            : gone < LightDrop ? Between(KeyLight, KeyLightLeft, gone / LightDrop)
            : Between(KeyLightLeft, 0, (gone - LightDrop) / (LightGone - LightDrop));
        RhythmBackdrop.SetOpacity(_light, light);
        RhythmField.SetScale(_light, 1f, _down ? 1f : (float)Between(1, 0.25, gone / LightGone));
        var kick = since < KickSeconds ? Math.Sin(since / KickSeconds * Math.PI) : 0;
        _cone.Show(1 + 0.035 * thump + 0.09 * kick, _down ? 1 : 1 - gone / UnlightSeconds, Math.Max(kick, _down ? 0.8 : 0));
        RhythmBackdrop.SetOpacity(_held, held ? 0.7 + 0.3 * Math.Sin(now * 40) : 0);
        RhythmBackdrop.SetOpacity(_missed, 0.75 * (1 - (now - _lost) / MissSeconds));
    }

    private static double Between(double from, double to, double part) => from + (to - from) * Math.Clamp(part, 0, 1);
}
