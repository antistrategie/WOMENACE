using Jiangyu.Game.Ui;
using Jiangyu.Sdk;
using UnityEngine.UIElements;
using static WOMENACE.Code.RhythmField;

namespace WOMENACE.Code;

// The player's best on every song of the dances at once, so that one screenshot has them all. Each dance is
// a column, with its easier song over its harder one.
internal static class RhythmScoreboard
{
    internal static void Draw(ModContext context, Func<string, VisualElement> find, RhythmScores scores)
    {
        var (average, fullCombos, cleared) = scores.Totals();
        find("average").Cast<Label>().text = Percent(average);
        find("combos").Cast<Label>().text = $"{fullCombos}/{RhythmSongs.All.Count}";
        find("cleared").Cast<Label>().text = $"{cleared}/{RhythmSongs.All.Count}";
        var dances = find("dances");
        dances.Clear();
        foreach (var pair in RhythmSongs.Pairs)
        {
            var dance = Add("wm-rhythm-scores-dance", dances);
            var head = Add("wm-rhythm-scores-head", dance);
            Add("wm-rhythm-scores-glyph " + RhythmSongList.GlyphClass(pair.Buff), head);
            Write(RhythmSongList.BuffName(pair.Buff), "wm-rhythm-scores-buff", head);
            foreach (var song in pair.Songs)
                DrawSong(context, dance, song, scores);
        }
    }

    private static void DrawSong(ModContext context, VisualElement dance, RhythmSong song, RhythmScores scores)
    {
        var best = scores.Of(song);
        var fullCombo = best is { FullCombo: true };
        var root = Add("wm-rhythm-scores-song", dance);
        var cover = RhythmSongList.MakeCover(context, root, song, "wm-rhythm-scores-cover");
        cover.EnableInClassList("wm-rhythm-cover--dark", best == null);
        cover.EnableInClassList("wm-rhythm-cover--locked", !scores.Unlocked(song));
        cover.EnableInClassList("wm-rhythm-thumb--full", fullCombo);
        if (fullCombo)
            Write(RhythmResult.FullComboName(), "wm-rhythm-scores-full", cover);
        Write(song.Title, "wm-rhythm-scores-title", root);
        var score = best is { } done
            ? Write(Percent(done.Score), "wm-rhythm-scores-best wm-rhythm-display", root)
            : Write(RhythmSongList.BestText(null), "wm-rhythm-scores-none", root);
        score.EnableInClassList("wm-rhythm-scores-best--full", fullCombo);
        root.EnableInClassList("wm-rhythm-scores-song--none", best == null);
    }

    private static string Percent(double score) => $"{score:0.00}%";
}
