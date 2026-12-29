using UnityEngine;
using UnityEngine.UIElements;

namespace WOMENACE.Code;

// How early or late the last presses were, under the judgement: a strip of the times a hit may be
// out by with a mark for each press, early to the left, that fades as it ages. The pointer under it
// is where the presses have been lately, which is what a player with a wrong timing offset sees
// standing to one side.
internal sealed class RhythmErrorBar
{
    private const float Width = 240f;
    private const int Marks = 40;
    private const double MarkSeconds = 3;
    // How much of the pointer's place each press decides, once there have been a few.
    private const double Weight = 0.12;

    private readonly VisualElement _pointer;
    private readonly VisualElement[] _marks = new VisualElement[Marks];
    private readonly double[] _made = new double[Marks];
    private readonly double _reach;
    private double _average, _shown;
    private int _pressed;

    internal RhythmErrorBar(VisualElement parent, RhythmWindows windows)
    {
        parent.Clear();
        _reach = windows.Good;
        foreach (var (grade, window) in new[] { ("good", windows.Good), ("great", windows.Great), ("perfect", windows.Perfect) })
        {
            var zone = RhythmField.Make($"wm-rhythm-error-zone wm-rhythm-{grade}", parent);
            var width = (float)(Width * window / _reach);
            zone.style.width = width;
            zone.style.left = (Width - width) / 2f;
        }
        RhythmField.Make("wm-rhythm-error-centre", parent);
        for (var i = 0; i < Marks; i++)
        {
            _marks[i] = RhythmField.Make("wm-rhythm-error-mark", parent);
            _made[i] = double.NegativeInfinity;
        }
        _pointer = RhythmField.Make("wm-rhythm-error-pointer", parent);
    }

    // A press that took a note. One too early to count stands at the end of the strip.
    internal void Add(double error, RhythmGrade grade)
    {
        var mark = _marks[_pressed % Marks];
        _made[_pressed % Marks] = RhythmAudio.Now;
        RhythmField.SetGrade(mark, grade);
        Move(mark, error);
        mark.BringToFront();
        _pressed++;
        if (grade != RhythmGrade.Miss)
            _average += (error - _average) * Math.Max(Weight, 1.0 / _pressed);
    }

    internal void Tick(double now, double step)
    {
        for (var i = 0; i < Marks; i++)
            RhythmBackdrop.SetOpacity(_marks[i], 1 - (now - _made[i]) / MarkSeconds);
        _shown += (_average - _shown) * (1 - Math.Exp(-step * 10));
        Move(_pointer, _shown);
        RhythmBackdrop.SetOpacity(_pointer, _pressed > 0 ? 1 : 0);
    }

    private void Move(VisualElement element, double error)
        => element.style.translate = new StyleTranslate(new Translate((float)((Math.Clamp(error / _reach, -1, 1) + 1) * Width / 2), 0f));
}
