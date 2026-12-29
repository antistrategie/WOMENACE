using Jiangyu.Game.Ui;
using Jiangyu.Sdk;
using UnityEngine.UIElements;

namespace WOMENACE.Code;

// The pictures of How to play: three small rigs built from the pieces of the real one, each playing a
// few notes by itself over and over. The first shows notes, the second long notes, and the third what
// misses and hits do to the life and the dance's strength.
internal sealed class RhythmHowTo
{
    private readonly Rig[] _rigs;
    private readonly double _start = RhythmAudio.Now;

    internal RhythmHowTo(VisualElement notes, VisualElement holds, VisualElement meters, IReadOnlyList<string> keyNames)
    {
        var played = new List<Step>();
        for (var i = 0; i < 11; i++)
            played.Add(new Step(i * 0.5, (i * 2 + i / 2) % RhythmChart.Lanes, Hit: i is < 1 or > 3));
        _rigs = new[]
        {
            new Rig(notes, keyNames, 2, new List<Step> { new(0, 0), new(0.5, 2), new(1, 1), new(1.5, 3) }, false),
            new Rig(holds, keyNames, 3, new List<Step> { new(0, 0, 1), new(1.5, 2, 1) }, false),
            new Rig(meters, keyNames, 5.5, played, true),
        };
    }

    internal void Tick()
    {
        var now = RhythmAudio.Now;
        foreach (var rig in _rigs)
            rig.Tick(now, now - _start);
    }

    // A note at a time of the loop, in seconds, with the length it is held for.
    private readonly record struct Step(double At, int Lane, double Length = 0, bool Hit = true);

    private sealed class Rig
    {
        // The lanes end 122 above the rig's bottom and the line is 12 above that, as rhythm.uss has them.
        private const float Height = 440f, Line = Height - 122f - 12f, NoteHeight = 18f;
        // How long a note takes to come down, how long one that is missed goes on, and how long a key is down.
        private const double Fall = 1.3, Past = 0.3, Tap = 0.1;
        // How long after the line a miss is given.
        private const double Late = 0.13;
        private const int LifeBars = 22;
        private const float LifeBarHeight = 10f;
        // Three misses take most of the life and three steps of strength, and the eight hits give them back.
        private const double LifeLost = 0.28, LifeWon = 0.12, StrengthLost = 1, StrengthWon = 0.375, LowLife = 0.25;

        private readonly double _period;
        private readonly List<Step> _steps;
        private readonly VisualElement[] _notes;
        // How many times each note has been struck and let go of.
        private readonly int[] _struck, _ended;
        private readonly RhythmLane[] _lanes = new RhythmLane[RhythmChart.Lanes];
        private readonly bool[] _held = new bool[RhythmChart.Lanes];
        private readonly RhythmBursts _bursts;
        private readonly Label _grade;
        private readonly VisualElement _life;
        private readonly VisualElement[] _strength;
        private double _last, _graded = double.NegativeInfinity;
        private double _lifeNow = 1, _lifeShown = 1, _strengthNow = RhythmStrength.Most, _strengthShown = RhythmStrength.Most;

        internal Rig(VisualElement picture, IReadOnlyList<string> keyNames, double period, List<Step> steps, bool meters)
        {
            _period = period;
            _steps = steps;
            picture.Clear();
            var rig = RhythmField.Make("wm-rhythm-howto-rig", picture);
            rig.EnableInClassList("wm-rhythm-howto-rig--short", keyNames.All(name => name.Length <= 2));
            RhythmField.Make("wm-rhythm-rails", rig);
            RhythmField.Make("wm-rhythm-base", rig);
            var lanes = RhythmField.Make("wm-rhythm-lanes", rig);
            var lights = RhythmField.Make("wm-rhythm-lights", lanes);
            for (var i = 1; i < RhythmChart.Lanes; i++)
                RhythmField.Make($"wm-rhythm-divider wm-rhythm-divider-{i}", lanes);
            var line = RhythmField.Make("wm-rhythm-line", lanes);
            RhythmField.Make("wm-rhythm-line-glow", line);
            RhythmField.Make("wm-rhythm-line-core", line);
            if (meters)
                (_life, _strength) = Meters(rig);
            var cones = RhythmField.Make("wm-rhythm-cones", rig);
            var hits = RhythmField.Make("wm-rhythm-hits", rig);
            for (var i = 0; i < _lanes.Length; i++)
                _lanes[i] = new RhythmLane(i, keyNames[i], lights, hits, cones);
            _bursts = new RhythmBursts(hits, RhythmChart.Lanes);
            _grade = new Label { pickingMode = PickingMode.Ignore };
            _grade.AddToClassList("wm-rhythm-grade");
            _grade.AddToClassList("wm-rhythm-display");
            rig.Add(_grade);
            _notes = new VisualElement[steps.Count];
            _struck = new int[steps.Count];
            _ended = new int[steps.Count];
            for (var i = 0; i < _notes.Length; i++)
            {
                var note = _notes[i] = RhythmField.Make("wm-rhythm-note", lanes);
                note.EnableInClassList("wm-rhythm-outer", RhythmLane.IsOuter(steps[i].Lane));
                note.style.left = RhythmLane.Width * steps[i].Lane;
                if (steps[i].Length > 0)
                    RhythmField.Make("wm-rhythm-body", note);
                RhythmField.Make("wm-rhythm-head", note);
                note.SetVisible(false);
            }
        }

        private static (VisualElement Life, VisualElement[] Strength) Meters(VisualElement rig)
        {
            var names = RhythmField.Make("wm-rhythm-howto-names", rig);
            names.Add(new Label(Locale.Text("WOMENACE::ui/rhythm/life", "Life")));
            names.Add(new Label(Locale.Text("WOMENACE::ui/rhythm/dance_strength", "Dance strength")));
            var life = RhythmField.Make("wm-rhythm-life", rig);
            RhythmField.Make("wm-rhythm-life-bars wm-rhythm-life-off", life);
            var fill = RhythmField.Make("wm-rhythm-life-fill", life);
            RhythmField.Make("wm-rhythm-life-bars wm-rhythm-life-on", fill);
            var cells = RhythmField.Make("wm-rhythm-strength", rig);
            var strength = new VisualElement[RhythmStrength.Most];
            for (var i = 0; i < strength.Length; i++)
            {
                strength[i] = RhythmField.Make("wm-rhythm-strength-fill", RhythmField.Make("wm-rhythm-strength-cell", cells));
                strength[i].EnableInClassList("wm-rhythm-strength-top", i == strength.Length - 1);
            }
            return (fill, strength);
        }

        // Time is how long the loop has been going, which begins with the lanes empty.
        internal void Tick(double now, double time)
        {
            time -= Fall;
            for (var i = 0; i < _notes.Length; i++)
                Move(i, time - _steps[i].At);
            for (var i = 0; i < _lanes.Length; i++)
                _lanes[i].Show(now, 0, _held[i]);
            _bursts.Tick(now);
            RhythmField.ShowGrade(_grade, now - _graded);
            if (_life != null)
                ShowMeters(now, 1 - Math.Exp(-Math.Clamp(time - _last, 0, 0.1) * 8));
            _last = time;
        }

        // Since is the time from when the note was first at the line.
        private void Move(int index, double since)
        {
            var step = _steps[index];
            // The note's own time, from where it comes into sight: 0 is at the line.
            var at = since < -Fall ? -Fall : (since + Fall) % _period - Fall;
            if (Passed(ref _struck[index], since - (step.Hit ? 0 : Late)))
                Strike(step);
            if (step.Hit && Passed(ref _ended[index], since - Math.Max(step.Length, Tap)))
                End(step);
            var note = _notes[index];
            note.SetVisible(at > -Fall && at < (step.Hit ? step.Length : Past));
            note.EnableInClassList("wm-rhythm-lost", !step.Hit && at > Late);
            note.EnableInClassList("wm-rhythm-note--held", step.Hit && at >= 0);
            // The head of a note that is held stays on the line while the rest runs down into it.
            var head = step.Hit ? Math.Min(at, 0) : at;
            var length = (float)((step.Length - (at - head)) / Fall) * Line;
            note.style.top = Line * (float)(1 + head / Fall) - length - NoteHeight / 2f;
            note.style.height = length + NoteHeight;
        }

        // Whether another turn of the loop has gone by since the last look.
        private bool Passed(ref int count, double since)
        {
            var turns = (int)Math.Floor(since / _period) + 1;
            if (turns <= count)
                return false;
            count = turns;
            return true;
        }

        private void Strike(Step step)
        {
            if (!step.Hit)
            {
                _lanes[step.Lane].Lose();
                Give(RhythmGrade.Miss, -LifeLost, -StrengthLost);
                return;
            }
            _lanes[step.Lane].Press(true);
            _held[step.Lane] = step.Length > 0;
            _bursts.Add(step.Lane, Line, RhythmGrade.Perfect);
            Give(RhythmGrade.Perfect, LifeWon, StrengthWon);
        }

        private void End(Step step)
        {
            _lanes[step.Lane].Press(false);
            _held[step.Lane] = false;
            if (step.Length <= 0)
                return;
            _bursts.Add(step.Lane, Line, RhythmGrade.Perfect);
            Give(RhythmGrade.Perfect, 0, 0);
        }

        private void Give(RhythmGrade grade, double life, double strength)
        {
            _grade.text = RhythmField.GradeName(grade).ToUpperInvariant();
            RhythmField.SetGrade(_grade, grade);
            _graded = RhythmAudio.Now;
            _lifeNow = Math.Clamp(_lifeNow + life, 0, 1);
            _strengthNow = Math.Clamp(_strengthNow + strength, 0, RhythmStrength.Most);
        }

        private void ShowMeters(double now, double part)
        {
            _lifeShown += (_lifeNow - _lifeShown) * part;
            _strengthShown += (_strengthNow - _strengthShown) * part;
            _life.style.height = (float)Math.Round(_lifeShown * LifeBars) * LifeBarHeight;
            var low = _lifeShown < LowLife;
            _life.EnableInClassList("wm-rhythm-life--low", low);
            RhythmBackdrop.SetOpacity(_life, low ? 0.75 + 0.25 * Math.Sin(now * 14) : 1);
            for (var i = 0; i < _strength.Length; i++)
                RhythmField.SetScale(_strength[i], 1f, (float)Math.Clamp(_strengthShown - i, 0, 1));
        }
    }
}
