using Jiangyu.Sdk;
using UnityEngine.UIElements;

namespace WOMENACE.Code;

// The pictures of How to play's second page: the fingers on the keys, the bar that shows how early or late
// a press was, and the music offset putting the notes back with music that is heard late.
internal sealed class RhythmTiming
{
    private readonly KeyHands _hands;
    private readonly Presses _presses;
    private readonly LateMusic _music;
    private readonly double _start = RhythmAudio.Now;

    internal RhythmTiming(VisualElement hands, VisualElement presses, VisualElement music, IReadOnlyList<string> keyNames)
    {
        _hands = new KeyHands(hands, keyNames);
        _presses = new Presses(presses);
        _music = new LateMusic(music);
    }

    internal void Tick()
    {
        var now = RhythmAudio.Now;
        _hands.Tick(now - _start);
        _presses.Tick(now, now - _start);
        _music.Tick(now - _start);
    }

    // The four keys under the fingers that press them, lit one after another.
    private sealed class KeyHands
    {
        private const double Every = 0.5, Lit = 0.22;
        private static readonly int[] Order = { 0, 2, 1, 3 };
        // The keyboard's rows down the picture, with how far each is to the left of the one the hands are on,
        // and where along that one the four keys are.
        private static readonly (float Top, float Left)[] Rows = { (-9, 20), (39, 11), (87, 0) };
        private const int Across = 8;
        private const float FirstKey = 6f, KeyStep = 43.5f;
        private static readonly int[] Played = { 1, 2, 4, 5 };

        private readonly VisualElement[] _lights = new VisualElement[RhythmChart.Lanes];

        internal KeyHands(VisualElement picture, IReadOnlyList<string> keyNames)
        {
            picture.Clear();
            foreach (var (top, left) in Rows)
                for (var i = 0; i < Across; i++)
                {
                    var key = RhythmField.Make("wm-rhythm-hands-key", picture);
                    key.style.left = FirstKey + KeyStep * i - left;
                    key.style.top = top;
                }
            for (var i = 0; i < _lights.Length; i++)
            {
                var key = RhythmField.Make("wm-rhythm-hands-key wm-rhythm-hands-key--played " + RhythmLane.SideClass(i), picture);
                key.style.left = FirstKey + KeyStep * Played[i];
                key.style.top = Rows[^1].Top;
                _lights[i] = RhythmField.Make("wm-rhythm-hands-light", key);
                RhythmField.Write(keyNames[i], "wm-rhythm-hands-name wm-rhythm-display", key).EnableInClassList("wm-rhythm-hands-name--long", keyNames[i].Length > 2);
            }
            RhythmField.Make("wm-rhythm-hand", picture);
            RhythmField.Make("wm-rhythm-hand wm-rhythm-hand--right", picture);
        }

        internal void Tick(double time)
        {
            var turn = (int)(time / Every);
            for (var i = 0; i < _lights.Length; i++)
                RhythmBackdrop.SetOpacity(_lights[i], Order[turn % Order.Length] == i ? 1 - (time - turn * Every - Lit) / 0.1 : 0);
        }
    }

    // The judgement and the bar of the stage, with the same presses over and over.
    private sealed class Presses
    {
        private const double Every = 0.9;
        private static readonly int[] Errors = { 58, 14, -52, -8, 98, 22, -88, 4 };

        private readonly RhythmErrorBar _bar;
        private readonly Label _grade, _side;
        private int _pressed;
        private double _last, _graded = double.NegativeInfinity;

        internal Presses(VisualElement picture)
        {
            picture.Clear();
            var panel = RhythmField.Make("wm-rhythm-timing-panel", picture);
            _grade = RhythmField.Write("", "wm-rhythm-grade wm-rhythm-display", panel);
            _side = RhythmField.Write("", "wm-rhythm-side", panel);
            _bar = new RhythmErrorBar(RhythmField.Make("wm-rhythm-errors", panel));
            var ends = RhythmField.Make("wm-rhythm-timing-ends", panel);
            RhythmField.Write(Locale.Text("WOMENACE::ui/rhythm/early", "Early"), "wm-rhythm-timing-early", ends);
            RhythmField.Write(Locale.Text("WOMENACE::ui/rhythm/late", "Late"), "wm-rhythm-timing-late", ends);
        }

        internal void Tick(double now, double time)
        {
            if (time >= (_pressed + 0.5) * Every)
            {
                var error = Errors[_pressed++ % Errors.Length];
                var grade = RhythmWindows.Standard.Grade(error);
                _bar.Add(error, grade);
                RhythmField.ShowMark(_grade, _side, new RhythmMark(0, 0, grade, Tail: false, Pressed: true, error));
                _graded = now;
            }
            _bar.Tick(now, Math.Clamp(time - _last, 0, 0.1));
            _last = time;
            // It stays longer than on the stage, to be read.
            RhythmBackdrop.SetOpacity(_side, RhythmField.ShowGrade(_grade, (now - _graded) * 0.6));
        }
    }

    // Four notes over the music they belong to. The music is late, and the offset goes up until the notes are
    // where it is heard.
    private sealed class LateMusic
    {
        private const int Delay = 180;
        // The music is drawn as bars this far apart, and a note, and how late the music is, are whole bars.
        private const float BarStep = 7f, BarWidth = 4f, Tallest = 60f, Shortest = 6f, Fall = 2.2f;
        private const int Bars = 40, FirstNote = 3, NoteEvery = 10, Behind = 3;
        // The notes stand still, go over to the music, and stand there.
        private const double Before = 1.4, Rise = 1.8, After = 2.2;

        private readonly VisualElement _notes, _more;
        private readonly Label _value;
        private int _shown = -1;

        internal LateMusic(VisualElement picture)
        {
            picture.Clear();
            var panel = RhythmField.Make("wm-rhythm-timing-panel", picture);
            RhythmField.Write(Locale.Text("WOMENACE::ui/rhythm/howto_notes", "Notes"), "wm-rhythm-late-name wm-rhythm-late-name-notes", panel);
            var music = RhythmField.Make("wm-rhythm-late-music", panel);
            for (var i = 0; i < Bars; i++)
            {
                // The music is loudest where a note belongs and falls away after it.
                var since = (i - FirstNote - Behind + NoteEvery) % NoteEvery;
                var height = Shortest + (Tallest - Shortest) * (float)Math.Exp(-since / Fall);
                var bar = RhythmField.Make("wm-rhythm-late-bar", music);
                bar.style.left = i * BarStep;
                bar.style.width = BarWidth;
                bar.style.height = height;
            }
            var name = RhythmField.Make("wm-rhythm-late-name wm-rhythm-late-name-music", panel);
            RhythmField.Make("wm-rhythm-late-glyph", name);
            RhythmField.Write(Locale.Text("WOMENACE::ui/rhythm/music", "Music"), "wm-rhythm-late-word", name);
            RhythmField.Make("wm-rhythm-late-lane", panel);
            _notes = RhythmField.Make("wm-rhythm-late-notes", panel);
            for (var i = 0; i < RhythmChart.Lanes; i++)
            {
                var note = RhythmField.Make("wm-rhythm-late-note " + RhythmLane.SideClass(i), _notes);
                note.style.left = BarStep * (FirstNote + NoteEvery * i) + BarWidth / 2f;
                RhythmField.Make("wm-rhythm-late-stem", note);
                RhythmField.Make("wm-rhythm-late-head", note);
            }
            var setting = RhythmField.Make("wm-rhythm-late-setting", panel);
            RhythmField.Write(Locale.Text("WOMENACE::ui/rhythm/music_offset", "Music offset"), "wm-rhythm-late-setting-name", setting);
            RhythmField.Write("–", "wm-rhythm-late-step wm-rhythm-display", setting);
            _value = RhythmField.Write("", "wm-rhythm-late-value wm-rhythm-display", setting);
            _more = RhythmField.Write("+", "wm-rhythm-late-step wm-rhythm-display", setting);
        }

        internal void Tick(double time)
        {
            var at = time % (Before + Rise + After) - Before;
            var part = Math.Clamp(at / Rise, 0, 1);
            var value = (int)Math.Round(part * Delay);
            _more.EnableInClassList("wm-rhythm-late-step--at", part is > 0 and < 1);
            if (value == _shown)
                return;
            _shown = value;
            _value.text = RhythmView.Milliseconds(value);
            _notes.style.translate = new StyleTranslate(new Translate(BarStep * Behind * (float)part, 0f));
        }
    }
}
