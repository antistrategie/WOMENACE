using Jiangyu.Game.Ui;
using UnityEngine;
using UnityEngine.UIElements;

namespace WOMENACE.Code;

// The lanes beside the settings, as large as they are on the stage, where the song chosen in the list
// plays itself as it is heard. What the player sets is seen here at once: how fast the notes come, whether
// they come with the music, and the keys.
internal sealed class RhythmSample
{
    private const double Tap = 80;
    // A step longer than this is the song starting again and not a slow frame, in milliseconds.
    private const double Jump = 250;

    private readonly RhythmRig _rig;
    private readonly VisualElement _root;
    private readonly IReadOnlyList<RhythmNote> _notes;
    private readonly VisualElement[] _views;
    private readonly bool[] _shown;
    // When the key of each lane comes up, and NaN when it is up.
    private readonly double[] _up = new double[RhythmChart.Lanes];
    private double _last = double.NaN;

    internal RhythmSample(VisualElement parent, RhythmChart chart, IReadOnlyList<string> keyNames, Texture2D sparkSheet)
    {
        parent.Clear();
        _root = parent;
        _notes = chart.Notes;
        _views = new VisualElement[_notes.Count];
        _shown = new bool[_notes.Count];
        _rig = new RhythmRig("wm-rhythm-fill", parent, keyNames, sparkSheet);
        Array.Fill(_up, double.NaN);
    }

    // Time is where the song is as the player hears it, in milliseconds, and NaN when nothing plays. Level is
    // how far it is turned up.
    internal void Tick(double time, double level, double speed)
    {
        var height = _root.layout.height;
        if (!(height > 1f))
            return;
        _rig.Line = height - RhythmRig.UnderLine;
        var fall = RhythmAdvice.FallAtSpeedOne / speed;
        // Notes that were due while nothing was heard are not struck all together.
        var goesOn = time - _last is >= 0 and < Jump;
        for (var lane = 0; lane < _up.Length; lane++)
            if (!double.IsNaN(_up[lane]) && (!goesOn || time >= _up[lane]))
            {
                _up[lane] = double.NaN;
                _rig.Release(lane);
            }
        for (var i = 0; i < _notes.Count; i++)
        {
            var note = _notes[i];
            if (goesOn && note.Start > _last && note.Start <= time)
            {
                _up[note.Lane] = Math.Max(note.End, note.Start + Tap);
                _rig.Press(note.Lane, note.IsHold);
            }
            if (goesOn && note.IsHold && note.End > _last && note.End <= time)
                _rig.Burst(note.Lane);
            var show = note.Start < time + fall && note.End > time;
            if (show)
            {
                _views[i] ??= _rig.MakeNote(note.Lane, note.IsHold);
                _rig.Place(_views[i], time - note.Start, note.End - note.Start, fall, hit: true);
                RhythmBackdrop.SetOpacity(_views[i], level);
            }
            if (show == _shown[i])
                continue;
            _shown[i] = show;
            _views[i].SetVisible(show);
        }
        _last = time;
        _rig.Tick(RhythmAudio.Now);
    }
}
