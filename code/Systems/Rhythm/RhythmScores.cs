using System.Globalization;
using System.IO;

namespace WOMENACE.Code;

// The most a player has done on a song. A full combo counts on any run, not only the best one.
internal readonly record struct RhythmBest(double Score, bool FullCombo);

// The player's best on every song they have cleared. It is theirs and not a campaign's, so a new
// campaign does not ask for the songs again. The file has a line for each: the song, the score, and
// "full" after a full combo.
internal sealed class RhythmScores
{
    // The score on a dance's easier song that unlocks its harder one.
    internal const double UnlockScore = 85;

    private const string Full = "full";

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

    internal RhythmBest? Of(RhythmSong song) => _bests.TryGetValue(song.Id, out var best) ? best : null;

    // How strong the player's best on a song makes its dance, or 0 before it is cleared.
    internal int Strength(RhythmSong song) => Of(song) is { } best ? RhythmStrength.Of(best.Score, song.Chart.Difficulty) : 0;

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
