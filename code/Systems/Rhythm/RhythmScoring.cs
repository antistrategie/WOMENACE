using Jiangyu.Game.Ui;
using Jiangyu.Sdk;
using UnityEngine.UIElements;

namespace WOMENACE.Code;

// The pictures of How to play's second page: what each grade is worth, the score each step of a dance's
// strength takes and how far a song of each difficulty goes, and the dances as a mission offers them.
// Every number is the rules' own.
internal static class RhythmScoring
{
    // The steps go up by this much each.
    private const float FirstStep = 46f, StepUp = 26f;
    // One column of the steps and the next, as rhythm.uss has them.
    private const float ColumnWidth = 58f, ColumnPitch = 63.5f;

    internal static void DrawGrades(VisualElement picture)
    {
        picture.Clear();
        foreach (var grade in Enum.GetValues<RhythmGrade>())
        {
            var row = RhythmField.Make("wm-rhythm-scoring-grade", picture);
            var fill = RhythmField.Make("wm-rhythm-scoring-fill", row);
            RhythmField.SetGrade(fill, grade);
            fill.style.width = Length.Percent((float)RhythmJudge.Worth(grade));
            var name = Write(RhythmField.GradeName(grade), "wm-rhythm-scoring-name", row);
            RhythmField.SetGrade(name, grade);
            Write(Percent(RhythmJudge.Worth(grade)), "wm-rhythm-scoring-worth", row);
        }
    }

    internal static void DrawStrength(VisualElement picture)
    {
        picture.Clear();
        var steps = RhythmField.Make("wm-rhythm-scoring-steps", picture);
        for (var strength = 1; strength <= RhythmStrength.Most; strength++)
        {
            var step = RhythmField.Make("wm-rhythm-scoring-step", steps);
            step.style.height = FirstStep + StepUp * (strength - 1);
            step.EnableInClassList("wm-rhythm-scoring-step--top", strength == RhythmStrength.Most);
            Write(strength == 1 ? Locale.Text("WOMENACE::ui/rhythm/clear", "Clear") : Percent(RhythmStrength.Needed(strength)),
                "wm-rhythm-scoring-needed", step);
        }
        foreach (var difficulty in Enum.GetValues<RhythmDifficulty>())
        {
            var reach = RhythmField.Make("wm-rhythm-scoring-reach wm-rhythm-level-" + difficulty.ToString().ToLowerInvariant(), picture);
            reach.style.width = ColumnWidth + ColumnPitch * (RhythmStrength.Cap(difficulty) - 1);
            Write(RhythmSongList.DifficultyName(difficulty), "wm-rhythm-scoring-difficulty", reach);
        }
    }

    // A setlist partway through a mission: one dance to pick, one that lasts longer, and one that is used.
    internal static void DrawDances(VisualElement picture)
    {
        picture.Clear();
        var panel = RhythmField.Make("wm-rhythm-scoring-panel", picture);
        Write(Locale.Text("WOMENACE::ui/dances", "DANCES"), "wm-rhythm-scoring-title", panel);
        AddDance(panel, 1, RhythmBuff.Accuracy, 3, fullCombo: false, danced: false);
        AddDance(panel, 2, RhythmBuff.Damage, 4, fullCombo: true, danced: false);
        AddDance(panel, 3, RhythmBuff.DamageReduction, 2, fullCombo: false, danced: true);
    }

    private static void AddDance(VisualElement panel, int number, RhythmBuff buff, int strength, bool fullCombo, bool danced)
    {
        var row = RhythmField.Make("wm-rhythm-scoring-dance", panel);
        row.EnableInClassList("wm-rhythm-scoring-dance--used", danced);
        Write($"{number}", "wm-rhythm-scoring-key", row);
        RhythmField.Make("wm-rhythm-scoring-glyph " + RhythmSongList.GlyphClass(buff), row);
        Write(RhythmSongList.BuffName(buff), "wm-rhythm-scoring-buff", row);
        if (fullCombo)
            Write(RhythmSongList.TurnsText(RhythmStrength.Turns(true)), "wm-rhythm-scoring-turns", row);
        Write(RhythmSongList.AmountOf(buff, strength), "wm-rhythm-scoring-amount", row);
    }

    internal static string DancesSay() => Locale.Format("WOMENACE::ui/rhythm/scoring_missions_say",
        "Pick a dance from your setlist to buff all allies. Hit every note for a full combo and it lasts {0} turns.", RhythmStrength.Turns(true));

    private static string Percent(double value) => Locale.Format("WOMENACE::ui/rhythm/percent", "{0}%", value);

    private static Label Write(string text, string name, VisualElement parent)
    {
        var label = new Label(text) { pickingMode = PickingMode.Ignore };
        label.AddToClassList(name);
        label.AddToClassList("wm-rhythm-display");
        parent.Add(label);
        return label;
    }
}
