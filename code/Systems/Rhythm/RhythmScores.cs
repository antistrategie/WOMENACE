using System.Globalization;
using System.IO;
using UnityEngine;

namespace WOMENACE.Code;

// The most a player has done on a song. A full combo counts on any run, not only the best one.
internal readonly record struct RhythmBest(double Score, bool FullCombo);

// The player's best on every song they have cleared. It is theirs and not a campaign's, so no score has to
// be got twice. What a campaign asks for is in DanceState. A song from osu! is kept under a name made from its
// map, so it is the same song wherever its file is. The file has a line for each song: its name, the
// score, and "full" after a full combo.
internal sealed class RhythmScores
{
    // The score on a dance's easier song that unlocks its harder one.
    internal const double UnlockScore = 85;

    private const string Full = "full";

    private static RhythmScores _player;
    private readonly string _path;
    private readonly Dictionary<string, RhythmBest> _bests = new(StringComparer.Ordinal);

    internal RhythmScores(string path)
    {
        _path = path;
        if (!File.Exists(path))
            return;
        foreach (var line in File.ReadAllLines(path))
        {
            var words = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (words.Length >= 2 && double.TryParse(words[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var score))
                _bests[words[0]] = new RhythmBest(score, words.Length > 2 && words[2] == Full);
        }
    }

    // The player's own, which the song list and the missions share.
    internal static RhythmScores Player
        => _player ??= new RhythmScores(Path.GetFullPath(Path.Combine(Application.dataPath, "..", "UserData", "womenace-rhythm-scores")));

    internal RhythmBest? Of(RhythmSong song) => Of(song.Id);

    internal RhythmBest? Of(string song) => _bests.TryGetValue(song, out var best) ? best : null;

    // How strong the player's best on a song makes its dance, or 0 before it is cleared. Yoohee knows the
    // first song from the start, so that one is worth something without a score.
    internal int Strength(RhythmSong song)
        => Of(song) is { } best ? RhythmStrength.Of(best.Score, song.Chart.Difficulty) : song == RhythmSongs.All[0] ? 1 : 0;

    // How strong she dances a song that this campaign has cleared. One without a score still gives the least.
    internal int DanceStrength(RhythmSong song) => Math.Max(1, Strength(song));

    internal int Turns(RhythmSong song) => RhythmStrength.Turns(Of(song) is { FullCombo: true });

    // Whether every song can be played, for testing.
    internal static bool AllUnlocked { get; set; }

    internal bool Unlocked(RhythmSong song)
        => AllUnlocked || RhythmSongs.EasierThan(song) is not { } easier || Of(easier) is { Score: >= UnlockScore };

    // Keeps a cleared run, and says whether it beat the player's best score.
    internal bool Add(RhythmSong song, RhythmBest run)
    {
        var before = Of(song);
        var beaten = before is not { } old || run.Score > old.Score;
        var best = new RhythmBest(Math.Max(run.Score, before?.Score ?? 0), run.FullCombo || before is { FullCombo: true });
        if (best == before)
            return false;
        _bests[song.Id] = best;
        Save();
        return beaten;
    }

    // Written beside the old file and moved over it, so a crash partway loses nothing.
    private void Save()
    {
        var fresh = _path + ".new";
        File.WriteAllLines(fresh, _bests.OrderBy(entry => entry.Key, StringComparer.Ordinal)
            .Select(entry => string.Create(CultureInfo.InvariantCulture, $"{entry.Key} {entry.Value.Score:0.00}")
                + (entry.Value.FullCombo ? " " + Full : "")));
        File.Move(fresh, _path, overwrite: true);
    }
}
