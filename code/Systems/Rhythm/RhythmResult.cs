using Jiangyu.Game.Ui;
using Jiangyu.Sdk;
using UnityEngine.UIElements;

namespace WOMENACE.Code;

// The results of a run that was cleared. The score counts up, the cones of its strength light one
// after another, and the bars show how early and late the hits were.
internal sealed class RhythmResult
{
    private const double CountSeconds = 0.9, FirstCone = 0.45, ConeEvery = 0.17, FlashSeconds = 0.4;
    private const double BarsFrom = 0.5, BarsSeconds = 0.7;
    private const double LitCone = 0.14;
    // The histogram has a bar for each part of the time a hit may be out by, early to late.
    private const int Bars = 41;
    private const float BarWidth = 5.3f, BarStep = 7.3f, BarHeight = 120f;

    private readonly RhythmCone[] _cones = new RhythmCone[RhythmStrength.Most];
    private readonly VisualElement[] _rungs = new VisualElement[RhythmStrength.Most];
    private readonly VisualElement[] _bars = new VisualElement[Bars];
    private readonly Label _score;
    private readonly double _total, _opened = RhythmAudio.Now;
    private readonly int _strength;
    private readonly Action _reveal;
    private int _revealed, _shown = -1;

    internal int Strength => _strength;
    // When the last of its cones lights, in seconds from now.
    internal double LastCone => FirstCone + (_strength - 1) * ConeEvery;

    internal static string FullComboName() => Locale.Text("WOMENACE::ui/rhythm/full_combo", "Full combo");

    // Best is whether the run beat the player's best score, and unlocked the song it opened, or null.
    // Reveal is called as each cone lights.
    internal RhythmResult(VisualElement root, RhythmRun run, bool best, RhythmSong unlocked, Action reveal)
    {
        _reveal = reveal;
        VisualElement Find(string name) => UI.Find(root, UiSelector.Name("wm-rhythm-result-" + name)) ?? throw new InvalidOperationException($"no element result-{name}");
        Label Text(string name) => Find(name).Cast<Label>();
        var judge = run.Judge;
        _total = judge.ShownScore;
        var cap = RhythmStrength.Cap(run.Chart.Difficulty);
        _strength = RhythmStrength.Of(_total, run.Chart.Difficulty);
        _score = Text("score");
        Text("song").text = run.Song.Title;
        Text("level").text = RhythmSongList.DifficultyName(run.Song);
        // A song of the player's own is for practice, and has no dance to make stronger or to last longer.
        if (run.Song.Map == null)
            Reward(RhythmSongs.BuffOf(run.Song), cap, judge.FullCombo, Find);
        else
            Text("turns").text = FullComboName();
        Text("turns").SetVisible(run.Song.Map == null || judge.FullCombo);
        Text("turns").EnableInClassList("wm-rhythm-result-turns--full", judge.FullCombo);
        Text("best").text = Locale.Text("WOMENACE::ui/rhythm/new_best", "New best");
        Text("best").SetVisible(best);
        Text("unlocked").text = unlocked == null ? "" : Locale.Format("WOMENACE::ui/rhythm/unlocked", "Unlocked {0}", unlocked.Title);
        Text("unlocked").SetVisible(unlocked != null);
        var rows = Find("rows");
        rows.Clear();
        foreach (var grade in new[] { RhythmGrade.Perfect, RhythmGrade.Great, RhythmGrade.Good, RhythmGrade.Miss })
            Row(rows, RhythmField.GradeName(grade), judge.Count(grade).ToString());
        Row(rows, Locale.Text("WOMENACE::ui/rhythm/best_combo", "Max combo"), judge.BestCombo.ToString());
        Row(rows, StraysName(), judge.Strays.ToString());
        var off = (int)Math.Round(judge.AverageError);
        Text("average").text = off > 0 ? Locale.Format("WOMENACE::ui/rhythm/ms_late", "{0} ms late on average", off)
            : off < 0 ? Locale.Format("WOMENACE::ui/rhythm/ms_early", "{0} ms early on average", -off)
            : Locale.Text("WOMENACE::ui/rhythm/on_time", "0 ms on average");
        Draw(Find("bars"), judge);
    }

    // How strong the run made its dance and for how long, and what the strengths it fell short of take.
    private void Reward(RhythmBuff buff, int cap, bool fullCombo, Func<string, VisualElement> find)
    {
        find("strength").Cast<Label>().text = $"{RhythmSongList.BuffName(buff)} {RhythmSongList.AmountOf(buff, _strength)}";
        find("turns").Cast<Label>().text = fullCombo
            ? Locale.Format("WOMENACE::ui/rhythm/full_turns", "Full combo: lasts {0} turns", RhythmStrength.Turns(true))
            : Locale.Format("WOMENACE::ui/rhythm/turns", "Lasts {0} turn ({1} with a full combo)", RhythmStrength.Turns(false), RhythmStrength.Turns(true));
        var cones = find("cones");
        cones.Clear();
        for (var i = 0; i < _cones.Length; i++)
        {
            // Under each cone is what it gives, and under one the run fell short of the score it takes.
            _rungs[i] = RhythmField.Make("wm-rhythm-result-rung", cones);
            _cones[i] = new RhythmCone(_rungs[i]);
            _cones[i].Root.EnableInClassList("wm-rhythm-cone--shut", i >= cap);
            RhythmField.Write(RhythmSongList.AmountOf(buff, i + 1), "wm-rhythm-result-gives wm-rhythm-display", _rungs[i]);
            if (i >= _strength && i < cap)
                RhythmField.Write(Locale.Format("WOMENACE::ui/rhythm/score_needed", "Score {0}", RhythmScoring.Needed(i + 1)), "wm-rhythm-result-takes", _rungs[i]);
        }
    }

    internal static string StraysName() => Locale.Text("WOMENACE::ui/rhythm/strays", "Extra presses");

    internal static void Row(VisualElement rows, string name, string value)
    {
        var row = RhythmField.Make("wm-rhythm-result-row", rows);
        row.Add(new Label(name) { pickingMode = PickingMode.Ignore });
        RhythmField.Write(value, "wm-rhythm-display", row);
    }

    private void Draw(VisualElement parent, RhythmJudge judge)
    {
        parent.Clear();
        var counts = new int[Bars];
        const int middle = Bars / 2;
        var windows = RhythmWindows.Standard;
        foreach (var error in judge.Errors)
            counts[Math.Clamp((int)Math.Round((error / windows.Good + 1) * middle), 0, Bars - 1)]++;
        var most = Math.Max(1, counts.Max());
        for (var i = 0; i < Bars; i++)
        {
            var bar = RhythmField.Make("wm-rhythm-result-bar", parent);
            RhythmField.SetGrade(bar, windows.Grade((i / (double)middle - 1) * windows.Good));
            bar.style.left = i * BarStep;
            bar.style.width = BarWidth;
            bar.style.height = Math.Max(1.5f, BarHeight * counts[i] / most);
            _bars[i] = bar;
        }
    }

    internal void Tick(double beat)
    {
        var since = RhythmAudio.Now - _opened;
        var score = (int)Math.Round(_total * RhythmField.Ease(since / CountSeconds) * 100);
        if (score != _shown)
        {
            _shown = score;
            _score.text = $"{score / 100.0:0.00}%";
        }
        for (var i = 0; i < _cones.Length && _cones[i] != null; i++)
        {
            var lit = since - FirstCone - i * ConeEvery;
            var on = i < _strength && lit > 0;
            if (on && _revealed == i)
            {
                _revealed++;
                _reveal();
            }
            var flash = on ? Math.Clamp(1 - lit / FlashSeconds, 0, 1) : 0;
            _cones[i].Show(1 + 0.24 * flash * flash + (on ? 0.04 * RhythmTempo.Pulse(beat) : 0), on ? LitCone + (1 - LitCone) * flash : 0, flash);
            _cones[i].Root.EnableInClassList("wm-rhythm-cone--off", !on);
            _rungs[i].EnableInClassList("wm-rhythm-result-rung--on", on);
        }
        var grown = (float)RhythmField.Ease((since - BarsFrom) / BarsSeconds);
        foreach (var bar in _bars)
            RhythmField.SetScale(bar, 1f, grown);
    }
}
