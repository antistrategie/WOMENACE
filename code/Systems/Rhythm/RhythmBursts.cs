using UnityEngine;
using UnityEngine.UIElements;

namespace WOMENACE.Code;

// What the hits throw off, drawn over a set of lanes.
internal sealed class RhythmBursts
{
    private readonly RhythmSparks _sparks = new();
    private readonly RhythmAirLayer _layer;

    // Sheet is the picture the sparks are drawn from.
    internal RhythmBursts(VisualElement parent, Texture2D sheet)
        => _layer = new RhythmAirLayer(RhythmField.Make("wm-rhythm-fill", parent), sheet);

    internal void Add(int lane, RhythmGrade grade) => _sparks.Strike(lane, grade, RhythmAudio.Now);

    // Whether a lane's note is being held.
    internal void Hold(int lane, bool held) => _sparks.Hold(lane, held, RhythmAudio.Now);

    // Line is how far down the parent the line of the lanes is.
    internal void Tick(double now, float line)
    {
        _sparks.Fill(now, line, _layer.Quads);
        _layer.Draw();
    }
}
