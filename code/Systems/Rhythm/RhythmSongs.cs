using System.IO;
using System.Reflection;

namespace WOMENACE.Code;

// A dance's two songs. The harder one can make it stronger, and is locked until the player has done well
// enough on the easier one.
internal readonly record struct RhythmPair(RhythmBuff Buff, RhythmSong Easier, RhythmSong Harder)
{
    internal RhythmSong[] Songs => new[] { Easier, Harder };
}

// The songs the mod ships. A song is a file under Songs/, embedded in the mod's own assembly, and
// its music is the clip rhythm/<id> in the mod bundles.
internal static class RhythmSongs
{
    private const string Prefix = "rhythm/", ScreenPrefix = "rhythm-screen/";

    // The order the dances are listed in, each with its easier song and then its harder one.
    private static readonly (RhythmBuff Buff, string Easier, string Harder)[] Listed =
    {
        (RhythmBuff.Accuracy, "1_2_beat", "chronos"),
        (RhythmBuff.Damage, "one_hit_kill", "pretty_pretty_spark"),
        (RhythmBuff.DamageReduction, "what_am_i_fighting_for", "tragedy_eternity"),
        (RhythmBuff.ArmourPenetration, "pit_a_pet", "chewingood"),
        (RhythmBuff.Suppression, "youre_under_arrest", "overcome_me"),
        (RhythmBuff.ActionPoints, "crazy", "under_construxion"),
        (RhythmBuff.CriticalChance, "all_the_time", "invisible_frenzy"),
    };

    private static IReadOnlyList<RhythmPair> _pairs;
    private static IReadOnlyList<RhythmSong> _all;

    internal static IReadOnlyList<RhythmPair> Pairs
        => _pairs ??= Listed.Select(dance => new RhythmPair(dance.Buff, Load(dance.Easier), Load(dance.Harder))).ToArray();

    // Every song, in the order of the dances.
    internal static IReadOnlyList<RhythmSong> All => _all ??= Pairs.SelectMany(Both).ToArray();

    // Named, because the compiler cannot write a lambda that gives an array against the game's assemblies.
    private static IEnumerable<RhythmSong> Both(RhythmPair pair) => pair.Songs;

    // The other song of its dance, or null when it is not the harder, or the easier, of the two.
    internal static RhythmSong EasierThan(RhythmSong song) => Pairs.FirstOrDefault(pair => pair.Harder == song).Easier;

    internal static RhythmSong HarderThan(RhythmSong song) => Pairs.FirstOrDefault(pair => pair.Easier == song).Harder;

    internal static RhythmBuff BuffOf(RhythmSong song) => Pairs.First(pair => pair.Easier == song || pair.Harder == song).Buff;

    // The song of this name, or null.
    internal static RhythmSong Find(string id) => All.FirstOrDefault(song => song.Id == id);

    internal static string ClipName(RhythmSong song) => "rhythm__" + song.Id;

    // What the stage's screen shows for it, which is a file beside the song's own. One of the player's own songs
    // has it from being heard, and null before then.
    internal static RhythmScreenData LoadScreen(RhythmSong song)
    {
        if (song.Map is { } map)
            return map.Heard is { } heard ? (map.Look ?? OsuLook.Plain).Screen(heard) : null;
        using var file = Assembly.GetExecutingAssembly().GetManifestResourceStream(ScreenPrefix + song.Id)
            ?? throw new FileNotFoundException($"no screen for {song.Id}");
        return new RhythmScreenData(file);
    }

    // Every song file in the assembly, listed above or not.
    internal static IEnumerable<string> Embedded => Assembly.GetExecutingAssembly().GetManifestResourceNames()
        .Where(name => name.StartsWith(Prefix, StringComparison.Ordinal))
        .Select(name => name[Prefix.Length..]);

    private static RhythmSong Load(string id)
    {
        var file = Assembly.GetExecutingAssembly().GetManifestResourceStream(Prefix + id)
            ?? throw new FileNotFoundException($"no song {id}");
        using var reader = new StreamReader(file);
        return RhythmSong.Parse(id, reader);
    }
}
