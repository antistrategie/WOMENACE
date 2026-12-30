using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using Il2CppMenace.Strategy;

namespace WOMENACE.Code;

// The most a player has done on a song. A full combo counts on any run, not only the best one.
internal readonly record struct RhythmBest(double Score, bool FullCombo);

// The player's best on every song they have cleared. It is theirs and not a campaign's, so no score has to
// be got twice. What a campaign asks for is in DanceState. A song from osu! is kept under a name made from its
// map, so it is the same song wherever its file is. The file has a line for each song: its name, the
// score, and "full" after a full combo. It is packed, with a sum of what is in it before that, so it is not
// read or changed in a text editor. That only keeps a score from being too easy to write in, because anyone
// who reads this can work the sum out.
internal sealed class RhythmScores
{
    // The score on a dance's easier song that unlocks its harder one.
    internal const double UnlockScore = 85;

    private const string Full = "full";
    private const string Salt = "Yoohee keeps the score";

    private static RhythmScores _player;
    private readonly string _path;
    private readonly Dictionary<string, RhythmBest> _bests = new(StringComparer.Ordinal);

    internal RhythmScores(string path)
    {
        _path = path;
        if (!File.Exists(path))
            return;
        if (Unpack(File.ReadAllBytes(path)) is not { } lines)
        {
            // The next score is written to the place of this one, which may be all there is of the player's.
            SetAside = path + ".bad";
            File.Move(path, SetAside, overwrite: true);
            return;
        }
        foreach (var line in lines)
        {
            var words = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (words.Length >= 2 && double.TryParse(words[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var score))
                _bests[words[0]] = new RhythmBest(score, words.Length > 2 && words[2] == Full);
        }
    }

    // Where the file went when it was not as the game wrote it, or null.
    internal string SetAside { get; }

    // The player's own, which the song list and the missions share. They are beside the game's saves, because
    // Steam Cloud keeps whatever is in that folder.
    internal static RhythmScores Player
        => _player ??= new RhythmScores(Path.GetFullPath(Path.Combine(SaveSystem.GetAndCreateSaveFileFolderPath(), "WomenaceRhythmScores.dat")));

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

    // The average of the player's bests on the dances' songs, how many of those have a full combo, and how many
    // have been cleared. A song that has not been cleared is left out of the average.
    internal (double Average, int FullCombos, int Cleared) Totals()
    {
        var bests = RhythmSongs.All.Select(Of).OfType<RhythmBest>().ToArray();
        return (bests.Select(best => best.Score).DefaultIfEmpty().Average(), bests.Count(best => best.FullCombo), bests.Length);
    }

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
        File.WriteAllBytes(fresh, Pack(_bests.OrderBy(entry => entry.Key, StringComparer.Ordinal)
            .Select(entry => string.Create(CultureInfo.InvariantCulture, $"{entry.Key} {entry.Value.Score:0.00}")
                + (entry.Value.FullCombo ? " " + Full : ""))));
        File.Move(fresh, _path, overwrite: true);
    }

    internal static byte[] Pack(IEnumerable<string> lines)
    {
        var text = Encoding.UTF8.GetBytes(string.Join('\n', lines));
        var packed = new MemoryStream();
        packed.Write(BitConverter.GetBytes(SumOf(text)));
        using (var into = new DeflateStream(packed, CompressionMode.Compress))
            into.Write(text);
        return packed.ToArray();
    }

    // The lines of a file, or null when it is not as it was written.
    internal static string[] Unpack(byte[] file)
    {
        if (file.Length < sizeof(ulong))
            return null;
        var text = new MemoryStream();
        try
        {
            using var from = new DeflateStream(new MemoryStream(file, sizeof(ulong), file.Length - sizeof(ulong)), CompressionMode.Decompress);
            from.CopyTo(text);
        }
        catch (InvalidDataException)
        {
            return null;
        }
        return SumOf(text.ToArray()) == BitConverter.ToUInt64(file) ? Encoding.UTF8.GetString(text.ToArray()).Split('\n') : null;
    }

    // FNV-1a, begun with the salt.
    private static ulong SumOf(byte[] text)
    {
        var sum = 14695981039346656037;
        foreach (var part in Encoding.UTF8.GetBytes(Salt).Concat(text))
            sum = unchecked((sum ^ part) * 1099511628211);
        return sum;
    }
}
