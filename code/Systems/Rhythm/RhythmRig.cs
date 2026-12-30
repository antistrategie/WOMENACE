using Jiangyu.Game.Ui;
using UnityEngine;
using UnityEngine.UIElements;

namespace WOMENACE.Code;

// A set of lanes that nobody plays, for the screens that show what the game does. It is built from the
// pieces of the one on the stage, and whoever makes it says where its notes are and when they are hit.
internal sealed class RhythmRig
{
    // The lanes end 122 above the rig's bottom and the line is 12 above that, as rhythm.uss has them.
    internal const float UnderLine = 122f + 12f;

    private readonly VisualElement _notes;
    private readonly RhythmLane[] _lanes = new RhythmLane[RhythmChart.Lanes];
    private readonly bool[] _held = new bool[RhythmChart.Lanes];
    private readonly RhythmBursts _bursts;

    internal VisualElement Root { get; }
    // What stands beside the lanes goes in here, which is under the bursts.
    internal VisualElement Beside { get; }
    // How far down the rig the line is.
    internal float Line { get; set; }

    internal RhythmRig(string classes, VisualElement parent, IReadOnlyList<string> keyNames, Texture2D sparkSheet)
    {
        Root = RhythmField.Make(classes, parent);
        RhythmField.Make("wm-rhythm-rails", Root);
        RhythmField.Make("wm-rhythm-base", Root);
        _notes = RhythmField.Make("wm-rhythm-lanes", Root);
        var lights = RhythmField.Make("wm-rhythm-lights", _notes);
        for (var i = 1; i < RhythmChart.Lanes; i++)
            RhythmField.Make($"wm-rhythm-divider wm-rhythm-divider-{i}", _notes);
        var line = RhythmField.Make("wm-rhythm-line", _notes);
        RhythmField.Make("wm-rhythm-line-glow", line);
        RhythmField.Make("wm-rhythm-line-core", line);
        Beside = RhythmField.Make("wm-rhythm-fill", Root);
        var cones = RhythmField.Make("wm-rhythm-cones", Root);
        var hits = RhythmField.Make("wm-rhythm-hits", Root);
        for (var i = 0; i < _lanes.Length; i++)
            _lanes[i] = new RhythmLane(i, keyNames[i], lights, hits, cones);
        _bursts = new RhythmBursts(hits, sparkSheet);
    }

    internal VisualElement MakeNote(int lane, bool hold)
    {
        var note = RhythmField.MakeNote(_notes, hold);
        note.EnableInClassList("wm-rhythm-outer", RhythmLane.IsOuter(lane));
        note.style.left = RhythmLane.Width * lane;
        note.SetVisible(false);
        return note;
    }

    // Puts a note where it is this long after it was due, below nought for before. Fall is how long it takes
    // to come down. The head of one that is hit stays on the line while the rest runs down into it.
    internal void Place(VisualElement note, double since, double length, double fall, bool hit)
    {
        note.EnableInClassList("wm-rhythm-note--held", hit && since >= 0);
        var head = hit ? Math.Min(since, 0) : since;
        RhythmField.Stretch(note, Line * (float)(1 + head / fall), (float)((length - (since - head)) / fall) * Line);
    }

    internal void Press(int lane, bool hold)
    {
        _lanes[lane].Press(true);
        _held[lane] = hold;
        Burst(lane);
    }

    internal void Release(int lane)
    {
        _lanes[lane].Press(false);
        _held[lane] = false;
    }

    internal void Burst(int lane) => _bursts.Add(lane, RhythmGrade.Perfect);

    internal void Lose(int lane) => _lanes[lane].Lose();

    internal void Tick(double now)
    {
        for (var i = 0; i < _lanes.Length; i++)
        {
            _lanes[i].Show(now, 0, _held[i]);
            _bursts.Hold(i, _held[i]);
        }
        _bursts.Tick(now, Line);
    }
}
