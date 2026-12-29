using UnityEngine.UIElements;

namespace WOMENACE.Code;

// A speaker cone. It is a key of the lanes, and a step of a dance's strength in the results.
internal sealed class RhythmCone
{
    private readonly VisualElement _glow, _body, _lit, _push;

    internal VisualElement Root { get; }

    internal RhythmCone(VisualElement parent)
    {
        Root = RhythmField.Make("wm-rhythm-cone", parent);
        _glow = RhythmField.Make("wm-rhythm-cone-glow", Root);
        _body = RhythmField.Make("wm-rhythm-cone-part wm-rhythm-cone-ring", Root);
        _lit = RhythmField.Make("wm-rhythm-cone-part wm-rhythm-cone-lit", _body);
        _push = RhythmField.Make("wm-rhythm-cone-part wm-rhythm-cone-push", _body);
        Show(1, 0, 0);
    }

    // Scale is the whole cone's, light how far it is lit, and push how far its middle is pushed in.
    internal void Show(double scale, double light, double push)
    {
        RhythmField.SetScale(_body, (float)scale);
        RhythmField.SetScale(_push, (float)(1 - 0.12 * push));
        RhythmBackdrop.SetOpacity(_lit, light);
        RhythmBackdrop.SetOpacity(_glow, light * 0.75);
    }
}
