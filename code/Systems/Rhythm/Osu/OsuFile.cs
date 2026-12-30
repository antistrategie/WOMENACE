using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;

namespace WOMENACE.Code;

// Why nothing in a file can be played.
internal enum OsuTrouble
{
    None,
    // It has no osu!mania map for four keys.
    NoMaps,
    Unreadable,
}

// A map in one of the player's files: what the list shows of it. Its notes are read when it is chosen.
internal sealed class OsuMap
{
    internal OsuFile File { get; init; }
    // Its name in the file, and one that is the same wherever it is found, which the player's best is kept under.
    internal string Entry { get; init; }
    internal string Id { get; init; }
    internal string Title { get; init; }
    internal string Artist { get; init; }
    internal string Mapper { get; init; }
    internal string Name { get; init; }
    internal string Music { get; init; }
    // The name of its picture in the file, or null.
    internal string Cover { get; init; }
    internal double NotesPerSecond { get; init; }
    internal int LastEnd { get; init; }
    internal (double Slowest, double Fastest) Speed { get; init; }
    // How much later its music starts in the game than in osu!, in milliseconds.
    internal double Shift { get; init; }
    // What its music and its picture are like, once one has been heard and the other seen, and null before.
    internal RhythmHeard Heard { get; set; }
    internal OsuLook Look { get; set; }
}

// A file of the player's from osu!: an archive with a song's maps, its music and its picture. Everything in it
// is somebody else's, so nothing is taken for granted, and nothing is ever written where it asks to be.
internal sealed class OsuFile
{
    internal const string Extension = ".osz";
    private const string IdPrefix = "osu:", MapExtension = ".osu", Mp3 = ".mp3";
    // More than any map, picture or song comes to, for a file that is made to fill the memory.
    private const long MostMap = 32 << 20, MostPicture = 64 << 20, MostMusic = 256 << 20;
    // A map with this many notes a second or fewer is judged as gently as the mod's own beginner songs, which
    // have up to 2.3 where its easy ones start at 3.7.
    private const double Gentle = 3;
    // Where osu! plays a song from when its map does not say, as a share of it.
    private const double DefaultPreview = 0.4;

    internal string Path { get; }
    // What the file is called, for one with no song to name it by.
    internal string Name => System.IO.Path.GetFileName(Path);
    internal long Length { get; }
    internal DateTime Written { get; }
    internal OsuTrouble Trouble { get; private init; }
    // From the easiest to the hardest.
    internal IReadOnlyList<OsuMap> Maps { get; private set; } = Array.Empty<OsuMap>();

    private OsuFile(FileInfo file) => (Path, Length, Written) = (file.FullName, file.Length, file.LastWriteTimeUtc);

    internal bool IsStill(FileInfo file) => file.Length == Length && file.LastWriteTimeUtc == Written;

    // Reads what is in a file. One that is no good says so and does not throw.
    internal static OsuFile Read(FileInfo file)
    {
        var read = new OsuFile(file);
        try
        {
            using var archive = ZipFile.OpenRead(file.FullName);
            read.Maps = ReadMaps(read, archive);
        }
        catch (Exception)
        {
            return new OsuFile(file) { Trouble = OsuTrouble.Unreadable };
        }
        return read.Maps.Count > 0 ? read : new OsuFile(file) { Trouble = OsuTrouble.NoMaps };
    }

    private static OsuMap[] ReadMaps(OsuFile file, ZipArchive archive)
    {
        var maps = new List<OsuMap>();
        // The maps of a song mostly share their music.
        var shifts = new Dictionary<string, double>(StringComparer.Ordinal);
        Exception wrong = null;
        foreach (var entry in archive.Entries)
        {
            if (!entry.FullName.EndsWith(MapExtension, StringComparison.OrdinalIgnoreCase))
                continue;
            try
            {
                var bytes = Bytes(entry, MostMap);
                var chart = Chart(bytes);
                if (!chart.FourKeys || chart.Notes.Count == 0 || Find(archive, chart.Music) is not { } music)
                    continue;
                if (!shifts.TryGetValue(music.FullName, out var shift))
                {
                    using var sound = music.Open();
                    shifts[music.FullName] = shift = OsuMusicStart.Milliseconds(sound);
                }
                var song = RhythmSong.Of(null, chart, shift);
                maps.Add(new OsuMap
                {
                    File = file,
                    Entry = entry.FullName,
                    Id = IdPrefix + Convert.ToHexString(MD5.HashData(bytes)).ToLowerInvariant(),
                    Title = chart.Title.Length > 0 ? chart.Title : System.IO.Path.GetFileNameWithoutExtension(file.Path),
                    Artist = chart.Artist,
                    Mapper = chart.Mapper,
                    Name = chart.Name,
                    Music = music.FullName,
                    Cover = Find(archive, chart.Cover)?.FullName,
                    NotesPerSecond = Pace(chart.Notes),
                    LastEnd = song.Chart.LastEnd,
                    Speed = song.Tempo.Range(),
                    Shift = shift,
                });
            }
            // One map that is broken does not take the others with it.
            catch (Exception ex) when (ex is FormatException or InvalidDataException)
            {
                wrong = ex;
            }
        }
        if (maps.Count == 0 && wrong != null)
            throw wrong;
        return maps.OrderBy(map => map.NotesPerSecond).ThenBy(map => map.Name, StringComparer.Ordinal).ToArray();
    }

    internal static RhythmDifficulty DifficultyOf(IReadOnlyList<RhythmNote> notes)
        => Pace(notes) <= Gentle ? RhythmDifficulty.Beginner : RhythmDifficulty.Normal;

    internal static double PreviewOf(OsuChart chart)
        => chart.Preview >= 0 ? chart.Preview : chart.Notes.Count == 0 ? 0 : chart.Notes[^1].Start * DefaultPreview;

    private static double Pace(IReadOnlyList<RhythmNote> notes)
        => notes.Count / Math.Max(1, (notes[^1].Start - notes[0].Start) / 1000.0);

    private static OsuChart Chart(byte[] bytes)
    {
        using var reader = new StreamReader(new MemoryStream(bytes));
        return OsuChart.Read(reader);
    }

    // The song of a map, with its notes.
    internal static RhythmSong Song(OsuMap map)
    {
        using var archive = ZipFile.OpenRead(map.File.Path);
        var entry = archive.GetEntry(map.Entry) ?? throw new FileNotFoundException($"no {map.Entry}");
        return RhythmSong.Of(map, Chart(Bytes(entry, MostMap)), map.Shift);
    }

    // The bytes of a map's picture, or null.
    internal static byte[] Picture(OsuMap map)
    {
        if (map.Cover == null)
            return null;
        using var archive = ZipFile.OpenRead(map.File.Path);
        return archive.GetEntry(map.Cover) is { } entry ? Bytes(entry, MostPicture) : null;
    }

    // Writes a map's music to a file of the game's own and says where. The game only plays a file by what its
    // name ends in, and what a map calls its music is not always what it is. With a stretch only that much of an
    // MP3 is written (OsuMp3.Cut), and begins is at what second of the music that is. It is null for all of it.
    internal static (string Path, double? Begins) CopyMusic(OsuMap map, string withoutExtension, (double From, double Seconds)? stretch = null)
    {
        using var archive = ZipFile.OpenRead(map.File.Path);
        var entry = archive.GetEntry(map.Music) ?? throw new FileNotFoundException($"no {map.Music}");
        var bytes = Bytes(entry, MostMusic);
        var path = withoutExtension + Kind(bytes);
        double? begins = null;
        if (stretch is { } part && Kind(bytes) == Mp3 && OsuMp3.Cut(bytes, part.From, part.Seconds) is { } cut)
            (bytes, begins) = cut;
        File.WriteAllBytes(path, bytes);
        return (path, begins);
    }

    private static string Kind(ReadOnlySpan<byte> bytes)
        => bytes.StartsWith("OggS"u8) ? ".ogg" : bytes.StartsWith("RIFF"u8) ? ".wav" : Mp3;

    // An archive says how long a thing in it is, and may not be telling the truth.
    private static byte[] Bytes(ZipArchiveEntry entry, long most)
    {
        if (entry.Length > most)
            throw new InvalidDataException($"{entry.FullName} is too long");
        using var from = entry.Open();
        var into = new MemoryStream((int)entry.Length);
        var some = new byte[81920];
        while (from.Read(some, 0, some.Length) is > 0 and var read)
        {
            if (into.Length + read > most)
                throw new InvalidDataException($"{entry.FullName} is too long");
            into.Write(some, 0, read);
        }
        return into.ToArray();
    }

    // osu! is a Windows game, where the case of a name says nothing.
    private static ZipArchiveEntry Find(ZipArchive archive, string name)
    {
        if (string.IsNullOrEmpty(name))
            return null;
        name = name.Replace('\\', '/');
        return archive.Entries.FirstOrDefault(entry => string.Equals(entry.FullName.Replace('\\', '/'), name, StringComparison.OrdinalIgnoreCase));
    }
}
