using Jiangyu.Game.Ui;
using Jiangyu.Sdk;
using UnityEngine;
using UnityEngine.UIElements;

namespace WOMENACE.Code;

// Draws a run on the speaker rig: four lanes, the line the notes are played on, the notes coming
// down to it, and what a hit sets off. Every note is placed once, at its own time on one tall sheet,
// and only the sheet moves, so a frame costs the same however many notes are in sight. Notes are made
// as they come into view and used again once they are gone.
internal sealed class RhythmField
{
    private const float NoteHeight = 18f;
    // How long a note that was missed keeps falling past the line.
    private const double Past = 700;
    // The countdown to the first note starts at this many seconds.
    private const int CountFrom = 3;

    // How long things last, in seconds. A judgement is in full view for the first half of its time.
    private const double GradeSeconds = 0.5, PopSeconds = 0.09, GoldSeconds = 0.5;

    private const int LifeBars = 50;
    private const float LifeBarHeight = 10f, LowLife = 0.25f;
    private const int ShownCombos = 5, GoldCombos = 50;
    private const int ProgressParts = 2000;

    private static readonly string[] GradeClasses = { "wm-rhythm-miss", "wm-rhythm-good", "wm-rhythm-great", "wm-rhythm-perfect" };

    private sealed class NoteView
    {
        internal VisualElement Root;
        internal int Index;
        internal bool Held, Broken;
    }

    private readonly RhythmRun _run;
    private readonly VisualElement _rig, _hud, _lanes, _sheet, _line, _life, _progress, _band;
    private readonly RhythmErrorBar _errors;
    private readonly Label _combo, _grade, _side, _accuracy, _count, _banner;
    private readonly RhythmLane[] _keys = new RhythmLane[RhythmChart.Lanes];
    private readonly RhythmBursts _bursts;
    private readonly VisualElement[] _strength = new VisualElement[RhythmStrength.Most];
    private readonly List<NoteView> _views = new();
    private readonly Stack<NoteView> _spareTaps = new(), _spareHolds = new();
    private readonly List<(VisualElement Line, double At)> _bars = new();
    private readonly Stack<VisualElement> _spareBars = new();
    private readonly bool[] _done;
    private readonly double _speed;
    private double _last = RhythmAudio.Now;
    private double _graded = double.NegativeInfinity, _golden = double.NegativeInfinity, _counted = double.NegativeInfinity;
    private int _shownCombo = -1, _shownAccuracy = -1, _shownCount = -1, _shownBars = -1, _shownPart = -1;
    private int _next, _nextBar;
    private float _lineY, _height;
    private double _scale, _easedLife = 1, _easedStrength;
    private bool _over;

    internal RhythmField(VisualElement root, RhythmRun run, double speed, IReadOnlyList<string> keyNames, Texture2D sparkSheet)
    {
        _run = run;
        _speed = speed;
        _done = new bool[run.Chart.Notes.Count];
        // The lines of the bars come down through the quiet before the music as well.
        _nextBar = run.Song.Tempo.BarAt(run.Time);
        VisualElement Find(string name) => UI.Find(root, UiSelector.Name("wm-rhythm-" + name)) ?? throw new InvalidOperationException($"no element {name}");
        VisualElement Empty(string name)
        {
            var found = Find(name);
            found.Clear();
            return found;
        }
        _rig = Find("rig");
        _hud = Find("hud");
        _lanes = Find("lanes");
        _line = Find("line");
        _life = Find("life-fill");
        _progress = Find("progress-fill");
        _combo = Find("combo").Cast<Label>();
        _grade = Find("grade").Cast<Label>();
        _side = Find("side").Cast<Label>();
        _accuracy = Find("accuracy").Cast<Label>();
        _count = Find("count").Cast<Label>();
        _banner = Find("banner").Cast<Label>();
        _errors = new RhythmErrorBar(Find("errors"));
        _sheet = new VisualElement { pickingMode = PickingMode.Ignore, usageHints = UsageHints.GroupTransform };
        _sheet.AddToClassList("wm-rhythm-sheet");
        _band = Make("wm-rhythm-band", _sheet);
        _band.SetVisible(false);
        Empty("track").Add(_sheet);
        VisualElement lights = Empty("lights"), hits = Empty("hits"), cones = Empty("cones"), strength = Empty("strength");
        for (var i = 0; i < _keys.Length; i++)
            _keys[i] = new RhythmLane(i, keyNames[i], lights, hits, cones);
        _bursts = new RhythmBursts(hits, sparkSheet);
        var cap = RhythmStrength.Cap(run.Chart.Difficulty);
        for (var i = 0; i < _strength.Length; i++)
        {
            var cell = Make("wm-rhythm-strength-cell", strength);
            cell.EnableInClassList("wm-rhythm-strength-cell--shut", i >= cap);
            _strength[i] = Make("wm-rhythm-strength-fill", cell);
            _strength[i].EnableInClassList("wm-rhythm-strength-top", i == cap - 1);
        }
        run.KeyChanged += OnKey;
        run.Judge.Marked += OnMark;
        run.Judge.Strayed += OnStray;
        _combo.text = _grade.text = _side.text = _count.text = _banner.text = "";
        _banner.EnableInClassList("wm-rhythm-banner--in", false);
    }

    internal static VisualElement Make(string classes, VisualElement parent)
    {
        var element = new VisualElement { pickingMode = PickingMode.Ignore, usageHints = UsageHints.DynamicTransform };
        foreach (var name in classes.Split(' '))
            element.AddToClassList(name);
        parent.Add(element);
        return element;
    }

    internal static T Add<T>(T element, string classes, VisualElement parent) where T : VisualElement
    {
        // Text is never what is clicked, but what it stands on may be.
        if (element is Label)
            element.pickingMode = PickingMode.Ignore;
        foreach (var name in classes.Split(' '))
            element.AddToClassList(name);
        parent.Add(element);
        return element;
    }

    internal static VisualElement Add(string classes, VisualElement parent) => Add(new VisualElement(), classes, parent);

    internal static Label Write(string text, string classes, VisualElement parent) => Add(new Label(text), classes, parent);

    // Brings the rig up onto the stage, or takes it off.
    internal void Raise(bool up)
    {
        _rig.EnableInClassList("wm-rhythm-rig--in", up);
        _hud.EnableInClassList("wm-rhythm-hud--in", up);
    }

    internal void Tick()
    {
        if (!Measure())
            return;
        var time = _run.Time;
        var now = RhythmAudio.Now;
        var step = Math.Min(now - _last, 0.1);
        _last = now;
        _sheet.style.translate = new StyleTranslate(new Translate(0f, (float)(time * _scale)));
        Spawn(time);
        Sweep(time);
        ShowBand();
        Move(now);
        _errors.Tick(now, step);
        ShowTotals(time, now, step);
        if (!_over && _run.Phase is RhythmPhase.Failing or RhythmPhase.Ending)
            End();
    }

    // The lanes' height and the line's place in them, once they have laid out.
    private bool Measure()
    {
        var height = _lanes.layout.height;
        if (!(height > 1f))
            return false;
        if (height == _height)
            return true;
        _height = height;
        _lineY = _line.layout.y;
        _scale = _lineY / (RhythmAdvice.FallAtSpeedOne / _speed);
        _sheet.style.top = _lineY;
        foreach (var view in _views)
            Place(view);
        foreach (var (line, at) in _bars)
            line.style.top = (float)(-at * _scale);
        return true;
    }

    private void Spawn(double time)
    {
        var notes = _run.Chart.Notes;
        var ahead = time + _lineY / _scale + 50;
        for (; _next < notes.Count && notes[_next].Start <= ahead; _next++)
        {
            if (_done[_next] || notes[_next].End < time - Past)
                continue;
            var hold = notes[_next].IsHold;
            var spare = hold ? _spareHolds : _spareTaps;
            var view = spare.Count > 0 ? spare.Pop() : new NoteView { Root = MakeNote(_sheet, hold) };
            view.Index = _next;
            view.Held = view.Broken = false;
            view.Root.EnableInClassList("wm-rhythm-lost", false);
            view.Root.EnableInClassList("wm-rhythm-note--held", false);
            view.Root.EnableInClassList("wm-rhythm-outer", RhythmLane.IsOuter(notes[_next].Lane));
            view.Root.style.left = new StyleLength(new Length(notes[_next].Lane * 100f / RhythmChart.Lanes, LengthUnit.Percent));
            Place(view);
            view.Root.SetVisible(true);
            _views.Add(view);
        }
        double Bar(int index) => _run.Song.Tempo.TimeOfBar(index);
        for (; Bar(_nextBar) <= ahead; _nextBar++)
        {
            var at = Bar(_nextBar);
            if (at < time - Past || Bar(_nextBar - 1) > _run.Chart.LastEnd)
                continue;
            var line = _spareBars.Count > 0 ? _spareBars.Pop() : Make("wm-rhythm-bar", _sheet);
            line.style.top = (float)(-at * _scale);
            line.SetVisible(true);
            line.SendToBack();
            _bars.Add((line, at));
        }
    }

    internal static VisualElement MakeNote(VisualElement parent, bool hold)
    {
        var note = Make("wm-rhythm-note", parent);
        if (hold)
            Make("wm-rhythm-body", note);
        Make("wm-rhythm-head", note);
        return note;
    }

    // Puts a note's head at a height, with this much of it above.
    internal static void Stretch(VisualElement note, float head, float length)
    {
        note.style.top = head - length - NoteHeight / 2f;
        note.style.height = length + NoteHeight;
    }

    private void Place(NoteView view)
    {
        var note = _run.Chart.Notes[view.Index];
        Stretch(view, note, note.Start);
    }

    // A hold is drawn from a moment to its end. While it is held that moment is now, so its head
    // stays on the line and the rest runs down into it.
    private void Stretch(NoteView view, RhythmNote note, double from)
        => Stretch(view.Root, (float)(-from * _scale), (float)((note.End - from) * _scale));

    private void Sweep(double time)
    {
        var notes = _run.Chart.Notes;
        for (var i = _views.Count - 1; i >= 0; i--)
        {
            var view = _views[i];
            var note = notes[view.Index];
            if (_done[view.Index] || note.End < time - Past)
            {
                view.Root.SetVisible(false);
                (note.IsHold ? _spareHolds : _spareTaps).Push(view);
                _views.RemoveAt(i);
                continue;
            }
            if (_run.Judge.HoldIn(note.Lane) != view.Index)
                continue;
            var held = _run.Judge.Holding(note.Lane);
            if (held != view.Held)
            {
                view.Held = held;
                view.Root.EnableInClassList("wm-rhythm-note--held", held);
            }
            if (held == view.Broken)
            {
                view.Broken = !held;
                view.Root.EnableInClassList("wm-rhythm-lost", !held);
            }
            if (held)
                Stretch(view, note, Math.Clamp(time, note.Start, note.End));
        }
        for (var i = _bars.Count - 1; i >= 0; i--)
        {
            if (_bars[i].At >= time - Past)
                continue;
            _bars[i].Line.SetVisible(false);
            _spareBars.Push(_bars[i].Line);
            _bars.RemoveAt(i);
        }
    }

    // The part of the song that is played over after a pause, shaded up to where play goes on.
    private void ShowBand()
    {
        var back = _run.Phase == RhythmPhase.Returning;
        _band.SetVisible(back);
        if (!back)
            return;
        _band.style.top = (float)(-_run.PausedAt * _scale);
        _band.style.height = (float)(RhythmRun.Rewind * _scale) + _height;
    }

    private void OnKey(int lane, bool down) => _keys[lane].Press(down);

    private void OnMark(RhythmMark mark)
    {
        if (mark.Pressed)
            _errors.Add(mark.Error, mark.Grade);
        var note = _run.Chart.Notes[mark.Note];
        var hit = mark.Grade != RhythmGrade.Miss;
        if (hit)
        {
            if (!note.IsHold || mark.Tail)
                _done[mark.Note] = true;
            _bursts.Add(mark.Lane, mark.Grade);
        }
        else
        {
            // A tap pressed too early is used up and goes at once. One that was let past, and a
            // hold, keep falling, dimmed.
            if (mark.Pressed && !note.IsHold)
                _done[mark.Note] = true;
            foreach (var view in _views)
                if (view.Index == mark.Note)
                {
                    view.Broken = true;
                    view.Root.EnableInClassList("wm-rhythm-lost", true);
                }
        }
        // The end of a hold that was missed whole says nothing the head did not.
        if (mark.Tail && !hit && _graded > RhythmAudio.Now - GradeSeconds)
            return;
        if (!hit)
            _keys[mark.Lane].Lose();
        ShowGrade(mark);
    }

    private void ShowGrade(RhythmMark mark)
    {
        ShowMark(_grade, _side, mark);
        _graded = RhythmAudio.Now;
    }

    // Writes a judgement, and under it which side of the note the press was on.
    internal static void ShowMark(Label grade, Label side, RhythmMark mark)
    {
        grade.text = GradeName(mark.Grade).ToUpperInvariant();
        SetGrade(grade, mark.Grade);
        side.text = !mark.Pressed || mark.Grade is RhythmGrade.Perfect ? ""
            : mark.Error < 0 ? Locale.Text("WOMENACE::ui/rhythm/early", "Early")
            : Locale.Text("WOMENACE::ui/rhythm/late", "Late");
        side.EnableInClassList("wm-rhythm-side--early", mark.Error < 0);
    }

    internal static string GradeName(RhythmGrade grade) => grade switch
    {
        RhythmGrade.Perfect => Locale.Text("WOMENACE::ui/rhythm/perfect", "Perfect"),
        RhythmGrade.Great => Locale.Text("WOMENACE::ui/rhythm/great", "Great"),
        RhythmGrade.Good => Locale.Text("WOMENACE::ui/rhythm/good", "Good"),
        _ => Locale.Text("WOMENACE::ui/rhythm/miss", "Miss"),
    };

    internal static void SetGrade(VisualElement element, RhythmGrade grade)
    {
        for (var i = 0; i < GradeClasses.Length; i++)
            element.EnableInClassList(GradeClasses[i], i == (int)grade);
    }

    private void OnStray(int lane, bool costs)
    {
        if (costs)
            _keys[lane].Lose();
    }

    // Everything that answers a key or a hit, and dies away after it.
    private void Move(double now)
    {
        var thump = _run.Phase is RhythmPhase.Playing or RhythmPhase.Returning ? RhythmTempo.Pulse(_run.Beat) : 0;
        for (var i = 0; i < _keys.Length; i++)
        {
            var held = _run.Phase == RhythmPhase.Playing && _run.Judge.Holding(i);
            _keys[i].Show(now, thump, held);
            _bursts.Hold(i, held);
        }
        _bursts.Tick(now, _lineY);
        RhythmBackdrop.SetOpacity(_side, ShowGrade(_grade, now - _graded));
        var golden = now - _golden;
        _combo.EnableInClassList("wm-rhythm-combo--gold", golden < GoldSeconds);
        SetScale(_combo, (float)((1 + 0.09 * (1 - Ease((now - _counted) / PopSeconds))) * (1 + 0.22 * (1 - Ease(golden / GoldSeconds)))));
    }

    // Shows a judgement as it is this many seconds after it was given, and says how much of it is left.
    internal static double ShowGrade(VisualElement label, double seen)
    {
        var opacity = seen < GradeSeconds / 2 ? 1 : 2 - 2 * seen / GradeSeconds;
        RhythmBackdrop.SetOpacity(label, opacity);
        SetScale(label, (float)(1 + 0.28 * (1 - Ease(seen / PopSeconds))));
        return opacity;
    }

    internal static double Ease(double part)
    {
        var left = 1 - Math.Clamp(part, 0, 1);
        return 1 - left * left * left;
    }

    internal static void SetScale(VisualElement element, float x, float y)
    {
        var now = element.resolvedStyle.scale.value;
        if (Math.Abs(now.x - x) > 0.002f || Math.Abs(now.y - y) > 0.002f)
            element.style.scale = new StyleScale(new Scale(new Vector3 { x = x, y = y, z = 1f }));
    }

    internal static void SetScale(VisualElement element, float scale) => SetScale(element, scale, scale);

    private void ShowTotals(double time, double now, double step)
    {
        var judge = _run.Judge;
        if (judge.Combo != _shownCombo)
        {
            if (judge.Combo > _shownCombo)
                _counted = now;
            _shownCombo = judge.Combo;
            _combo.text = _shownCombo >= ShownCombos ? _shownCombo.ToString() : "";
            if (_shownCombo > 0 && _shownCombo % GoldCombos == 0)
                _golden = now;
        }
        var accuracy = (int)Math.Floor(judge.Accuracy * 100);
        if (accuracy != _shownAccuracy)
        {
            _shownAccuracy = accuracy;
            _accuracy.text = $"{accuracy / 100.0:0.00}%";
        }
        var life = judge.Life / RhythmJudge.FullLife;
        _easedLife += (life - _easedLife) * (1 - Math.Exp(-step * 9));
        var bars = life <= 0 ? 0 : Math.Clamp((int)Math.Round(_easedLife * LifeBars), 1, LifeBars);
        if (bars != _shownBars)
        {
            _shownBars = bars;
            _life.style.height = bars * LifeBarHeight;
            _life.EnableInClassList("wm-rhythm-life--low", bars < LowLife * LifeBars);
        }
        RhythmBackdrop.SetOpacity(_life, bars < LowLife * LifeBars ? 0.75 + 0.25 * Math.Sin(now * 14) : 1);
        _easedStrength += (RhythmStrength.Of(judge.Accuracy, _run.Chart.Difficulty) - _easedStrength) * (1 - Math.Exp(-step * 7));
        for (var i = 0; i < _strength.Length; i++)
            SetScale(_strength[i], 1f, (float)Math.Clamp(_easedStrength - i, 0, 1));
        // It takes a pixel at a time, because the panel lays itself out again for each change.
        var part = (int)(Math.Clamp(time / _run.Chart.LastEnd, 0, 1) * ProgressParts);
        if (part != _shownPart)
        {
            _shownPart = part;
            _progress.style.width = Length.Percent(100f * part / ProgressParts);
        }
        var left = CountDown(time);
        if (left == _shownCount)
            return;
        _shownCount = left;
        _count.text = left > 0 ? left.ToString() : "";
        // The countdown stands where the combo does.
        _combo.SetVisible(left == 0);
    }

    // The last seconds before the first note, or before play goes on after a pause.
    private int CountDown(double time)
    {
        var notes = _run.Chart.Notes;
        var to = _run.Judge.Judged == 0 && notes.Count > 0 ? notes[0].Start : double.NegativeInfinity;
        if (_run.Phase == RhythmPhase.Returning)
            to = Math.Max(to, _run.PausedAt);
        var left = Math.Ceiling((to - time) / 1000);
        return left is > 0 and <= CountFrom ? (int)left : 0;
    }

    // The last note is judged, or life has run out: the rig goes down and the stage says how it went.
    private void End()
    {
        _over = true;
        Raise(false);
        if (_run.Phase == RhythmPhase.Failing)
            return;
        _banner.text = _run.Judge.FullCombo
            ? RhythmResult.FullComboName()
            : Locale.Text("WOMENACE::ui/rhythm/cleared", "Cleared");
        _banner.EnableInClassList("wm-rhythm-banner--in", true);
    }
}
