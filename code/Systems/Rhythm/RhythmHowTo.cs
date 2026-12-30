using Jiangyu.Game.Ui;
using Jiangyu.Sdk;
using UnityEngine;
using UnityEngine.UIElements;

namespace WOMENACE.Code;

// The pictures of How to play: three small rigs built from the pieces of the real one, each playing a
// few notes by itself over and over. The first shows notes, the second long notes, and the third what
// misses and hits do to the life and the dance's strength.
internal sealed class RhythmHowTo
{
    private readonly Rig[] _rigs;
    private readonly double _start = RhythmAudio.Now;

    internal RhythmHowTo(VisualElement notes, VisualElement holds, VisualElement meters, IReadOnlyList<string> keyNames, Texture2D sparkSheet)
    {
        var played = new List<Step>();
        for (var i = 0; i < 11; i++)
            played.Add(new Step(i * 0.5, (i * 2 + i / 2) % RhythmChart.Lanes, Hit: i is < 1 or > 3));
        _rigs = new[]
        {
            new Rig(notes, keyNames, sparkSheet, 2, new List<Step> { new(0, 0), new(0.5, 2), new(1, 1), new(1.5, 3) }, false),
            new Rig(holds, keyNames, sparkSheet, 3, new List<Step> { new(0, 0, 1), new(1.5, 2, 1) }, false),
            new Rig(meters, keyNames, sparkSheet, 5.5, played, true),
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
        // How tall a rig is laid out here, as rhythm.uss has it.
        private const float Height = 440f;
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
        private readonly RhythmRig _rig;
        private readonly VisualElement[] _notes;
        // How many times each note has been struck and let go of.
        private readonly int[] _struck, _ended;
        private readonly Label _grade;
        private readonly VisualElement _life;
        private readonly VisualElement[] _strength;
        private double _last, _graded = double.NegativeInfinity;
        private double _lifeNow = 1, _lifeShown = 1, _strengthNow = RhythmStrength.Most, _strengthShown = RhythmStrength.Most;

        internal Rig(VisualElement picture, IReadOnlyList<string> keyNames, Texture2D sparkSheet, double period, List<Step> steps, bool meters)
        {
            _period = period;
            _steps = steps;
            picture.Clear();
            _rig = new RhythmRig("wm-rhythm-howto-rig", picture, keyNames, sparkSheet) { Line = Height - RhythmRig.UnderLine };
            _rig.Root.EnableInClassList("wm-rhythm-howto-rig--short", keyNames.All(name => name.Length <= 2));
            if (meters)
                (_life, _strength) = Meters(_rig.Beside);
            _grade = RhythmField.Write("", "wm-rhythm-grade wm-rhythm-display", _rig.Root);
            _notes = steps.Select(step => _rig.MakeNote(step.Lane, step.Length > 0)).ToArray();
            _struck = new int[steps.Count];
            _ended = new int[steps.Count];
        }

        private static (VisualElement Life, VisualElement[] Strength) Meters(VisualElement beside)
        {
            var names = RhythmField.Make("wm-rhythm-howto-names", beside);
            names.Add(new Label(Locale.Text("WOMENACE::ui/rhythm/life", "Life")));
            names.Add(new Label(Locale.Text("WOMENACE::ui/rhythm/dance_strength", "Dance strength")));
            var life = RhythmField.Make("wm-rhythm-life", beside);
            RhythmField.Make("wm-rhythm-life-bars wm-rhythm-life-off", life);
            var fill = RhythmField.Make("wm-rhythm-life-fill", life);
            RhythmField.Make("wm-rhythm-life-bars wm-rhythm-life-on", fill);
            var cells = RhythmField.Make("wm-rhythm-strength", beside);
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
            _rig.Tick(now);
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
            _rig.Place(note, at, step.Length, Fall, step.Hit);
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
                _rig.Lose(step.Lane);
                Give(RhythmGrade.Miss, -LifeLost, -StrengthLost);
                return;
            }
            _rig.Press(step.Lane, step.Length > 0);
            Give(RhythmGrade.Perfect, LifeWon, StrengthWon);
        }

        private void End(Step step)
        {
            _rig.Release(step.Lane);
            if (step.Length <= 0)
                return;
            _rig.Burst(step.Lane);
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
