using Jiangyu.Game.Ui;
using UnityEngine.UIElements;

namespace WOMENACE.Code;

// The bursts of the hits, each a sheet of frames that is moved behind a tile, and used again in turn.
internal sealed class RhythmBursts
{
    // The sheets, as scripts/rhythm/make_ui.py lays them out.
    private const int Across = 6, Frames = 24;
    private const float Width = 256f, Height = 192f, Line = 142f;
    private const double Frame = 1 / 60.0;

    private sealed class Burst
    {
        internal VisualElement Root, Sheet;
        internal double At;
        internal int Frame = -1;
    }

    private readonly Burst[] _bursts;
    private int _next;

    internal RhythmBursts(VisualElement parent, int count)
    {
        _bursts = new Burst[count];
        for (var i = 0; i < count; i++)
        {
            var tile = RhythmField.Make("wm-rhythm-burst", parent);
            _bursts[i] = new Burst { Root = tile, Sheet = RhythmField.Make("wm-rhythm-burst-sheet", tile), Frame = Frames };
            tile.SetVisible(false);
        }
    }

    // Line is how far down the parent the line of the lanes is.
    internal void Add(int lane, float line, RhythmGrade grade)
    {
        var burst = _bursts[_next++ % _bursts.Length];
        burst.At = RhythmAudio.Now;
        burst.Frame = -1;
        RhythmField.SetGrade(burst.Root, grade);
        burst.Root.style.left = RhythmLane.Width * (lane + 0.5f) - Width / 2f;
        burst.Root.style.top = line - Line;
        burst.Root.SetVisible(true);
    }

    internal void Tick(double now)
    {
        foreach (var burst in _bursts)
        {
            if (burst.Frame >= Frames)
                continue;
            var frame = (int)((now - burst.At) / Frame);
            if (frame == burst.Frame)
                continue;
            burst.Frame = frame;
            if (frame >= Frames)
                burst.Root.SetVisible(false);
            else
                burst.Sheet.style.translate = new StyleTranslate(new Translate(-(frame % Across) * Width, -(frame / Across) * Height));
        }
    }
}
