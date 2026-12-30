using System.IO.Compression;
using System.Numerics;
using System.Text;
using WOMENACE.Code;

// The player's own songs: what is read of a map, a file and a folder of them, made here from nothing, and what
// is heard of their music.
internal static class OsuSongs
{
    private static int _checks;

    private static void Assert(bool value, string message)
    {
        if (!value) throw new Exception(message);
        _checks++;
    }

    private static void Near(double value, double wanted, double most, string what)
        => Assert(Math.Abs(value - wanted) <= most, $"{what} must be {wanted}, not {value}");

    private static OsuChart Read(string text) => OsuChart.Read(new StringReader(text));

    private static string Map(string notes, string tempos = "1000,500,4,2,0,50,1,0", string keys = "4", string mode = "3", string name = "Hard", string format = "14", string music = "audio.mp3", string preview = "31000") => $"""
        osu file format v{format}

        [General]
        AudioFilename: {music}
        PreviewTime: {preview}
        Mode: {mode}

        [Metadata]
        Title:A song: part two
        TitleUnicode:別の名前
        Artist:Somebody
        Creator:Somebody else
        Version:{name}

        [Difficulty]
        CircleSize:{keys}

        [Events]
        //Background and Video events
        Video,0,"film.avi"
        0,0,"Back Ground.jpg",0,0

        [TimingPoints]
        {tempos}

        [HitObjects]
        {notes}
        """;

    internal static void Run()
    {
        Chart();
        Tempo();
        MusicStart();
        Cut();
        Files();
        Folder();
        Rows();
        Hearing();
        Look();
        Console.WriteLine($"The player's own songs, checks passed: {_checks}");
    }

    private static void Chart()
    {
        // Lanes are read from where a note is across the screen, and the tail of a hold from what follows it.
        var chart = Read("\ufeff" + Map("64,192,1000,1,0,0:0:0:0:\n192,192,1500,5,2,0:0:0:0:\n320,192,2000.4,128,0,2500:0:0:0:0:\n448,192,2000,132,0,3000:0:0:0:0:"));
        Assert(chart.FourKeys && chart.Title == "A song: part two" && chart.Artist == "Somebody" && chart.Mapper == "Somebody else" && chart.Name == "Hard" && chart.Music == "audio.mp3" && chart.Cover == "Back Ground.jpg" && chart.Preview == 31000,
            "What a map says of itself must be read as it is written");
        Assert(chart.Notes.SequenceEqual(new RhythmNote[] { new(0, 1000, 1000), new(1, 1500, 1500), new(3, 2000, 3000), new(2, 2000, 2500) }), "Notes must be read: " + string.Join(", ", chart.Notes));
        Assert(Read(Map("0,0,10,1,0\n127,0,10,1,0\n128,0,20,1,0\n511,0,30,1,0\n600,0,40,1,0")).Notes.Select(note => note.Lane).SequenceEqual(new[] { 0, 1, 3, 3 }), "A lane is a quarter of the screen, and nothing is outside the last");

        foreach (var (written, name) in new[] { ("\"a, b.jpg\",0,0", "a, b.jpg"), ("plain.jpg,0,0", "plain.jpg"), ("\"alone.jpg\"", "alone.jpg") })
            Assert(Read(Map("64,192,1000,1,0").Replace("\"Back Ground.jpg\",0,0", written)).Cover == name, $"The picture in {written} must be {name}");

        // osu! moves everything in its oldest maps.
        chart = Read(Map("64,192,1000,1,0", format: "4"));
        Assert(chart.Notes[0].Start == 1024 && chart.Tempos[0].At == 1024 && chart.Preview == 31024, "An old map must be moved as osu! moves it");
        Assert(Read(Map("64,192,1000,1,0", format: "5")).Notes[0].Start == 1000, "A map of the fifth format must stay where it is");
        Assert(Read(Map("64,192,1000,1,0", preview: "-1")).Preview < 0, "A map may leave its preview open");

        // A hold gives way to the note after it, and of two notes in one place one is left.
        chart = Read(Map("64,0,1000,128,0,2000:0:0:0:0:\n64,0,2000,1,0\n64,0,2000,1,0\n64,0,3000,1,0\n64,0,3000,128,0,3500:0:0:0:0:"));
        Assert(chart.Notes.SequenceEqual(new RhythmNote[] { new(0, 1000, 1999), new(0, 2000, 2000), new(0, 3000, 3500) }), "A lane must be free before its next note: " + string.Join(", ", chart.Notes));
        _ = new RhythmChart(RhythmDifficulty.Normal, chart.Notes);

        // Only the lines that say a tempo are one. Those that change the scroll speed or make a joke are not.
        chart = Read(Map("64,0,1000,1,0", tempos: "1000,500,4,2,0,50,1,0\n2000,-50,4,2,0,50,0,0\n3000,300,3,2,0,50,1,0\n4000,200,4,2,0,50,0,0\n5000,0.001,4,2,0,50,1,0\n6000,60000,4,2,0,50,1,0\n7000,400"));
        Assert(chart.Tempos.SequenceEqual(new RhythmBarLine[] { new(1000, 120, 4), new(3000, 200, 3), new(7000, 150, 4) }), "Tempos: " + string.Join(", ", chart.Tempos));

        foreach (var (keys, mode) in new[] { ("7", "3"), ("4", "0"), ("4.5", "3") })
            Assert(!Read(Map("64,0,1000,1,0", keys: keys, mode: mode)).FourKeys, $"{keys} keys in mode {mode} is not a map for this game");
        Assert(Read(Map("no note at all", keys: "7")).Notes.Count == 0, "The notes of another kind of map must be left alone");
        foreach (var broken in new[] { "64,0", "64,0,abc,1,0", "64,0,NaN,1,0", "64,0,1e30,1,0", "64,0,1000,128,0,x:0" })
        {
            var threw = false;
            try { Read(Map(broken)); }
            catch (FormatException) { threw = true; }
            Assert(threw, $"{broken} must be refused");
        }
    }

    private static void Tempo()
    {
        // Bars of three after bars of four, from the middle of a bar, which is cut short and still counts.
        var tempo = RhythmTempo.Loose(new RhythmBarLine[] { new(1000, 120, 4), new(6000, 60, 3) }, 10);
        foreach (var (bar, at) in new[] { (-1, -990), (0, 1010), (1, 3010), (2, 5010), (3, 6010), (4, 9010), (5, 12010) })
        {
            Near(tempo.TimeOfBar(bar), at, 1e-6, $"The start of bar {bar}");
            Assert(tempo.BarAt(at + 1) == bar && tempo.BarAt(at - 1) == bar - 1, $"Bar {bar} must start at {at}");
        }
        Near(tempo.BeatAt(6010), 12, 1e-6, "The beat a tempo starts on");
        Near(tempo.BeatAt(7010), 13, 1e-6, "The beat after it");
        // A long song at the fastest tempo there is.
        Near(RhythmTempo.Loose(new RhythmBarLine[] { new(0, 1000, 4) }).TimeOfBar(20000), 4_800_000, 1e-3, "A bar more than an hour in");
        // Several in one place, out of order, and none at all.
        tempo = RhythmTempo.Loose(new RhythmBarLine[] { new(2000, 240, 4), new(0, 100, 4), new(0, 120, 4) });
        Assert(tempo.Bpm == 120 && tempo.Changes == 1 && tempo.BarAt(2001) == 1, "The last of two tempos in one place must count");
        Assert(RhythmTempo.Loose(Array.Empty<RhythmBarLine>()).Bpm > 0, "A map without a tempo must still have one");
        // Read either way, the mod's own songs have their bars in the same places.
        foreach (var song in RhythmSongs.All)
            for (var bar = 0; song.Tempo.TimeOfBar(bar) < song.Chart.LastEnd; bar++)
            {
                Near(song.Tempo.TimeOfBar(bar), song.Tempo.TimeOf(bar * RhythmTempo.BeatsPerBar), 1e-6, $"{song.Id}: bar {bar}");
                Assert(song.Tempo.BarAt(song.Tempo.TimeOfBar(bar) + 0.01) == bar, $"{song.Id}: bar {bar} is not where it starts");
            }
    }

    // The front of an MP3: a tag to be skipped, then a frame that describes the file.
    private static Stream Mp3(string name, byte version = 0xFB, byte rate = 0x90, byte channels = 0x00, int flags = 15, string encoder = "LAME", int delay = 576, int tag = 5000)
    {
        var bytes = new List<byte>();
        if (tag > 0)
        {
            bytes.AddRange(new byte[] { (byte)'I', (byte)'D', (byte)'3', 3, 0, 0, 0, 0, (byte)(tag >> 7), (byte)(tag & 127) });
            // What looks like a frame inside of it is not one.
            bytes.AddRange(Enumerable.Repeat((byte)0xFF, tag));
        }
        var from = bytes.Count;
        bytes.AddRange(new byte[] { 0xFF, version, rate, channels });
        var single = channels >> 6 == 3;
        bytes.AddRange(new byte[(version & 0x18) == 0x18 ? single ? 17 : 32 : single ? 9 : 17]);
        bytes.AddRange(Encoding.ASCII.GetBytes(name));
        bytes.AddRange(new byte[] { 0, 0, 0, (byte)flags });
        bytes.AddRange(new byte[((flags & 1) != 0 ? 4 : 0) + ((flags & 2) != 0 ? 4 : 0) + ((flags & 4) != 0 ? 100 : 0) + ((flags & 8) != 0 ? 4 : 0)]);
        bytes.AddRange(Encoding.ASCII.GetBytes(encoder.PadRight(21, '\0')));
        bytes.AddRange(new byte[] { (byte)(delay >> 4), (byte)(delay << 4), 0 });
        // The frame of sound after it.
        Assert(OsuMp3.Read(bytes.ToArray().AsSpan(from), out var frame), "The start of a frame must be read");
        bytes.AddRange(new byte[from + frame.Length - bytes.Count]);
        bytes.AddRange(new byte[] { 0xFF, version, rate, channels });
        bytes.AddRange(new byte[frame.Length - 4]);
        return new MemoryStream(bytes.ToArray());
    }

    // A second of sound is a little over 38 frames, and each here has its own number in it.
    private static void Cut()
    {
        byte[] Sound(int number, byte rate)
        {
            var header = new byte[] { 0xFF, 0xFB, rate, 0x40 };
            OsuMp3.Read(header, out var frame);
            var bytes = new byte[frame.Length];
            header.CopyTo(bytes, 0);
            BitConverter.GetBytes(number).CopyTo(bytes, 40);
            return bytes;
        }
        int[] Numbers(byte[] file)
        {
            var numbers = new List<int>();
            for (var at = 0; at < file.Length;)
            {
                Assert(OsuMp3.Read(file.AsSpan(at), out var frame) && at + frame.Length <= file.Length, "A stretch must be whole frames");
                numbers.Add(BitConverter.ToInt32(file, at + 40));
                if (at == 0)
                {
                    Assert(Encoding.ASCII.GetString(file, 36, 4) == "Xing" && (file[46] << 8 | file[47]) > 0, "A stretch must say how long it is");
                    numbers[0] = file[46] << 8 | file[47];
                }
                at += frame.Length;
            }
            return numbers.ToArray();
        }
        foreach (var described in new[] { "Info", "Xing", null })
        {
            var rates = new byte[] { 0x90, 0xB0, 0x92, 0x50 };
            var file = new List<byte>(described == null ? Array.Empty<byte>() : ((MemoryStream)Mp3(described, channels: 0x40)).ToArray()[..(5010 + 417)]);
            // The one that is played counts as sound.
            var before = described == "Info" ? 1 : 0;
            for (var i = before; i < 4000; i++)
            {
                file.AddRange(Sound(i, rates[i % 4]));
                if (i == 1200)
                    file.AddRange(new byte[] { 1, 2, 0xFF, 0xFB, 0x90, 7, 7 });
            }
            var bytes = file.ToArray();
            foreach (var from in new[] { 0, 0.03, 20, 31.3, 100 })
            {
                var cut = OsuMp3.Cut(bytes, from, 24)!.Value;
                // What is played first is silence, in a frame of its own.
                var start = (int)Math.Round(cut.Begins * 44100 / 1152) + 1;
                var numbers = Numbers(cut.Bytes);
                Assert(cut.Begins <= from && from - cut.Begins < 2.01 * 1152 / 44100, $"{described}: a stretch from {from} s must begin just before it, not at {cut.Begins} s");
                Assert(numbers[0] == numbers.Length - 1 && numbers[1] == 0 && numbers[0] * 1152 / 44100.0 >= Math.Min(24, 4000 * 1152 / 44100.0 - from), $"{described}: a stretch must be long enough");
                Assert(numbers.Skip(2).Select((number, i) => number - i).Skip(start == 0 ? before : 0).All(number => number == start), $"{described}: a stretch from {from} s must be the frames from there on");
            }
            Assert(OsuMp3.Cut(bytes, 200, 24) == null, "There is no stretch after the end");
        }
        Assert(OsuMp3.Cut(new byte[3000], 0, 24) == null && OsuMp3.Cut(Array.Empty<byte>(), 0, 24) == null, "What is not an MP3 has no stretch");
    }

    private static void MusicStart()
    {
        var none = OsuMusicStart.Milliseconds(new MemoryStream(new byte[5000]));
        void Starts(Stream music, double samples, int rate, string what) => Near(OsuMusicStart.Milliseconds(music) - none, samples * 1000 / rate, 1e-6, what);
        Starts(Mp3("Info"), 1152 + 576 + 529, 44100, "An MP3 of one rate");
        Starts(Mp3("Info", tag: 0), 1152 + 576 + 529, 44100, "One with no tag");
        Starts(Mp3("Info", encoder: "Lavf", delay: 1105, rate: 0x94), 1152 + 1105 + 529, 48000, "One from ffmpeg at 48 kHz");
        Starts(Mp3("Info", channels: 0xC0), 1152 + 576 + 529, 44100, "One with a single channel");
        Starts(Mp3("Info", flags: 3), 1152 + 576 + 529, 44100, "One with a shorter description");
        Starts(Mp3("Info", version: 0xF3), 576 + 576 + 529, 22050, "One of the second version");
        Starts(Mp3("Xing"), 576 + 529, 44100, "An MP3 of a changing rate");
        Starts(Mp3("Info", encoder: "Other"), 1152, 44100, "One from an encoder that says nothing");
        Starts(Mp3("none"), 0, 44100, "One with no description");
        Starts(new MemoryStream("OggS"u8.ToArray()), 0, 44100, "An OGG");
        Starts(new MemoryStream(), 0, 44100, "An empty file");
    }

    private static void Put(string path, params (string Name, string Text)[] entries)
    {
        File.Delete(path);
        using var archive = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var (name, text) in entries)
        {
            using var writer = new StreamWriter(archive.CreateEntry(name).Open());
            writer.Write(text);
        }
    }

    private static string Notes(int count, int every) => string.Join('\n', Enumerable.Range(0, count).Select(i => $"{i % 4 * 128 + 64},192,{1000 + i * every},1,0,0:0:0:0:"));

    private static void Files()
    {
        var folder = Directory.CreateTempSubdirectory("womenace-tests").FullName;
        try
        {
            OsuFile Of(params (string, string)[] entries)
            {
                var path = Path.Combine(folder, "song.osz");
                Put(path, entries);
                return OsuFile.Read(new FileInfo(path));
            }
            var music = ("Audio.MP3", "OggS and so on");
            // From the easiest, with those left out that cannot be played, and the music found whatever its case.
            var file = Of(("hard.osu", Map(Notes(400, 100), name: "Hard")), ("easy.osu", Map(Notes(100, 500), name: "Easy")), ("seven.osu", Map(Notes(9, 100), keys: "7")),
                ("broken.osu", Map("64,0")), ("silent.osu", Map(Notes(9, 100), music: "nowhere.mp3")), ("empty.osu", Map("")), ("back ground.JPG", "a picture"), music);
            Assert(file.Trouble == OsuTrouble.None && file.Maps.Select(map => map.Name).SequenceEqual(new[] { "Easy", "Hard" }), "Maps: " + string.Join(", ", file.Maps.Select(map => map.Name)));
            var (easy, hard) = (file.Maps[0], file.Maps[1]);
            Near(easy.NotesPerSecond, 2, 0.05, "Notes a second");
            Near(hard.NotesPerSecond, 10, 0.05, "Notes a second");
            Assert(easy.Music == "Audio.MP3" && easy.Cover == "back ground.JPG" && easy.Id != hard.Id && easy.Id.StartsWith("osu:") && !easy.Id.Contains(' '), "A map must name its music, its picture and itself");
            var song = OsuFile.Song(hard);
            var late = (int)Math.Round(hard.Shift);
            Assert(song.Chart.Notes.Count == 400 && song.Chart.Notes[0].Start == 1000 + late && song.Chart.LastEnd == hard.LastEnd && song.Id == hard.Id && song.Title == "A song: part two", "A map's song must be the map");
            Near(song.Tempo.TimeOfBar(0), 1000 + hard.Shift, 1e-6, "The first bar");
            Near(song.Preview, 31000 + hard.Shift, 1e-6, "The preview");
            var state = new DanceState();
            new DanceSetlist(state, new RhythmScores(Path.Combine(folder, "scores")), _ => true).Clear(song);
            Assert(state.Cleared.Count == 0, "A song of the player's own must be no dance");
            Assert(song.Chart.Difficulty == RhythmDifficulty.Normal && OsuFile.Song(easy).Chart.Difficulty == RhythmDifficulty.Beginner, "A slow map must be as gentle as a beginner song");
            Assert(Encoding.UTF8.GetString(OsuFile.Picture(easy)).EndsWith("a picture"), "The picture must be found");
            var (copy, begins) = OsuFile.CopyMusic(hard, Path.Combine(folder, "copy"), (30, 24));
            Assert(begins == null && copy.EndsWith(".ogg") && File.ReadAllText(copy).EndsWith("so on"), "Music must be named by what it is");

            Assert(Of(("seven.osu", Map(Notes(9, 100), keys: "7")), music).Trouble == OsuTrouble.NoMaps, "A file with only other maps has none");
            Assert(Of(("notes.txt", "hello")).Trouble == OsuTrouble.NoMaps, "A file with no maps has none");
            Assert(Of(("broken.osu", Map("64,0")), music).Trouble == OsuTrouble.Unreadable, "A file with only a broken map cannot be read");
            Assert(Of(("up.osu", Map(Notes(9, 100), music: "../../song.osz")), music).Trouble == OsuTrouble.NoMaps, "Music outside of the file is not in it");
            var path = Path.Combine(folder, "song.osz");
            File.WriteAllText(path, "no archive");
            Assert(OsuFile.Read(new FileInfo(path)).Trouble == OsuTrouble.Unreadable, "A file that is no archive cannot be read");

            // The same map is the same song in another file.
            var again = Of(("other name.osu", Map(Notes(400, 100), name: "Hard")), music);
            Assert(again.Maps[0].Id == hard.Id, "A map must keep its scores wherever it is");
            var bests = new RhythmScores(Path.Combine(folder, "scores"));
            Assert(bests.Add(song, new RhythmBest(91.5, true)) && new RhythmScores(Path.Combine(folder, "scores")).Of(again.Maps[0].Id) == new RhythmBest(91.5, true), "A map's best must be kept");
            Assert(bests.Unlocked(song), "A map is never locked");
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    private static void Folder()
    {
        var path = Directory.CreateTempSubdirectory("womenace-tests").FullName;
        try
        {
            var now = 0.0;
            var folder = new OsuFolder(path);
            // Until it has been looked through again, or it is plain that nothing is new.
            bool Looked()
            {
                now += 10;
                for (var i = 0; i < 400; i++)
                {
                    if (folder.Tick(now))
                        return true;
                    Thread.Sleep(1);
                }
                return false;
            }
            string At(string name) => Path.Combine(path, name);
            Assert(folder.Files == null && Looked() && folder.Files is { Count: 0 }, "An empty folder must be known to be empty");
            Put(At("b.osz"), ("map.osu", Map(Notes(9, 100)).Replace("A song: part two", "Zebra")), ("audio.mp3", ""));
            Put(At("c.OSZ"), ("map.osu", Map(Notes(9, 100)).Replace("A song: part two", "apple")), ("audio.mp3", ""));
            File.WriteAllText(At("a.osz"), "still being copied");
            File.WriteAllText(At("readme.txt"), "not a song");
            Assert(Looked() && folder.Files.Select(file => file.Name).SequenceEqual(new[] { "c.OSZ", "b.osz", "a.osz" }), "Files must be in the order of their titles, with those that are no good last: " + string.Join(", ", folder.Files.Select(file => file.Name)));
            var kept = folder.Files[1];
            Assert(!Looked(), "Nothing has changed");
            Put(At("a.osz"), ("map.osu", Map(Notes(9, 100)).Replace("A song: part two", "Middle")), ("audio.mp3", ""));
            Assert(Looked() && folder.Files.Select(file => file.Name).SequenceEqual(new[] { "c.OSZ", "a.osz", "b.osz" }) && folder.Files[2] == kept, "A file that has been finished must be read, and the others not again");

            // The player asks for it without waiting, and a file that was no good is tried again.
            bool Asked()
            {
                folder.Rescan();
                var changed = false;
                for (var i = 0; i < 400 && folder.Rescanning; i++)
                {
                    changed |= folder.Tick(now);
                    Thread.Sleep(1);
                }
                Assert(!folder.Rescanning, "The folder must be looked through when the player asks");
                return changed;
            }
            Put(At("d.osz"), ("map.osu", Map(Notes(9, 100)).Replace("A song: part two", "zz")), ("audio.mp3", ""));
            var (whole, written) = (File.ReadAllBytes(At("d.osz")), File.GetLastWriteTimeUtc(At("d.osz")));
            void Write(byte[] bytes)
            {
                File.WriteAllBytes(At("d.osz"), bytes);
                File.SetLastWriteTimeUtc(At("d.osz"), written);
            }
            Write(new byte[whole.Length]);
            Assert(Asked() && folder.Files.Count == 4 && folder.Files[3].Trouble == OsuTrouble.Unreadable, "A new file must be there when the player asks");
            var bad = folder.Files[3];
            Assert(!Asked() && folder.Files[3] == bad, "A file that is still no good must stay as it was");
            Write(whole);
            Assert(!Looked(), "A file that looks the same is left alone until the player asks");
            Assert(Asked() && folder.Files.Count == 4 && folder.Files[3].Trouble == OsuTrouble.None && folder.Files[2] == kept, "A file that was no good must be tried again when the player asks, and the others not");
            File.Delete(At("d.osz"));
            Assert(Looked() && folder.Files.Count == 3, "A file that is gone must go");
            File.Delete(At("c.OSZ"));
            Assert(Looked() && folder.Files.Count == 2, "A file that is gone must go");
            Directory.Delete(path, recursive: true);
            Assert(Looked() && folder.Files.Count == 0, "A folder that is gone has nothing in it");
        }
        finally
        {
            if (Directory.Exists(path))
                Directory.Delete(path, recursive: true);
        }
    }

    // The rows of the list, opened, closed and scrolled at random for a second or so at a time.
    private static void Rows()
    {
        const float High = 577, Gap = 6;
        var random = new Random(4);
        for (var round = 0; round < 120; round++)
        {
            var good = round % 40 == 0 ? 0 : random.Next(1, 40);
            var maps = Enumerable.Range(0, good).Select(_ => random.Next(1, round % 3 == 0 ? 40 : 9)).Concat(new int[random.Next(3)]).ToArray();
            var chosen = good == 0 ? -1 : random.Next(good);
            var line = good == 0 ? 0 : random.Next(maps[chosen]);
            var rows = new OsuRows();
            rows.Set(maps, chosen, line);
            Assert(rows.High == 0 && !rows.Fit(0) && !rows.Fit(float.NaN), "A window with no height yet must be waited for");
            Assert(rows.Fit(High) && !rows.Fit(High), "The window has its height once");

            // Where everything is on the screen.
            float[] Now() => Enumerable.Range(0, maps.Length).SelectMany(row => new[] { rows.Top(row) - rows.Shown, rows.CardHeight(row), rows.MapsHeight(row) }).ToArray();
            void Covered()
            {
                var seen = Enumerable.Range(0, maps.Length).Where(rows.InSight).ToArray();
                Assert(rows.Shown >= 0 && rows.Shown <= Math.Max(0, rows.Whole - High) + 1, $"The rows must stay in the window: {rows.Shown} of {rows.Whole}");
                if (maps.Length == 0)
                    return;
                Assert(seen.Length > 0 && seen[^1] - seen[0] == seen.Length - 1, "The rows in sight must be one after another");
                var (first, last) = (seen[0], seen[^1]);
                Assert(rows.Top(first) <= rows.Shown + Gap && rows.Top(last) + rows.CardHeight(last) + rows.MapsHeight(last) >= Math.Min(rows.Shown + High, rows.Whole) - Gap - 0.1f, "The rows in sight must fill the window");
            }
            void Still(bool found)
            {
                Assert(!rows.Tick(1 / 60.0), "Everything must come to rest");
                for (var row = 0; row < maps.Length; row++)
                    Assert(rows.IsOpen(row) == (row == chosen) && rows.CardHeight(row) == (row == chosen ? 118 : 50) && rows.MapsHeight(row) == (row == chosen ? 25 + 34 * maps[row] : 0), "Only the chosen row is open, and all of it");
                if (!found || chosen < 0)
                    return;
                var (top, map) = (rows.Top(chosen) - rows.Shown, rows.Top(chosen) - rows.Shown + 118 + 25 + 34 * line);
                Assert(map >= -0.6f && map + 34 <= High + 0.6f, $"The chosen map must be in sight: {map}");
                if (118 + rows.MapsHeight(chosen) <= High)
                    Assert(top >= -0.6f && top + 118 + rows.MapsHeight(chosen) <= High + 0.6f, "All of the chosen file must be in sight where there is room");
            }

            Covered();
            Still(true);
            for (var turn = 0; turn < 12; turn++)
            {
                var before = Now();
                var scrolled = chosen < 0 || random.Next(3) == 0;
                if (scrolled)
                    rows.Scroll(random.Next(-3000, 3000));
                else
                {
                    chosen = random.Next(good);
                    line = random.Next(maps[chosen]);
                    rows.Choose(chosen, line);
                }
                Assert(before.SequenceEqual(Now()), "Nothing may jump when another song is chosen");
                Assert(chosen < 0 || rows.IsOpen(chosen), "The chosen row must have its maps before it begins to open");
                // The player may choose again before everything is in its place.
                var hurried = random.Next(3) == 0;
                for (var frame = 0; frame < (hurried ? 5 : 90); frame++)
                {
                    var from = Now();
                    rows.Tick(1 / 60.0);
                    var to = Now();
                    Assert(from.Zip(to).Where((_, i) => i % 3 == 1).All(card => Math.Abs(card.Second - card.First) <= 68 * 0.27f), "A row must open and close over several frames");
                    Covered();
                }
                if (!hurried)
                    Still(!scrolled);
                // The list is hidden while a song is played.
                var shown = Now();
                Assert(!rows.Fit(0) && !rows.Fit(High) && shown.SequenceEqual(Now()), "A list that was hidden must be as it was");
                Covered();
            }
        }
    }

    private static void Hearing()
    {
        // A tone of 997 Hz at full volume in both channels is what the measure is set by: 0 LUFS.
        float[] Tone(int rate, int channels, double seconds, double volume, double pitch, Func<double, bool> on = null)
        {
            var samples = new float[(int)(rate * seconds) * channels];
            for (var i = 0; i < samples.Length; i++)
            {
                var at = i / channels / (double)rate;
                samples[i] = on == null || on(at) ? (float)(volume * Math.Sin(2 * Math.PI * pitch * at)) : 0;
            }
            return samples;
        }
        RhythmHeard Hear(float[] samples, int rate, int channels, int piece)
        {
            var hearing = new RhythmHearing(rate, channels);
            for (var at = 0; at < samples.Length; at += piece * channels)
                hearing.Add(samples.AsSpan(at, Math.Min(piece * channels, samples.Length - at)));
            return hearing.Finish();
        }
        foreach (var rate in new[] { 32000, 44100, 48000 })
            foreach (var volume in new[] { 1, 0.5 })
            {
                var loudness = 20 * Math.Log10(volume);
                Near(Hear(Tone(rate, 2, 5, volume, 997), rate, 2, 10007).Volume, Math.Min(1, Math.Pow(10, (-14 - loudness) / 20)), 0.005, $"The volume of a tone at {rate} Hz, {loudness:F0} LUFS");
            }
        Near(Hear(Tone(44100, 1, 5, 1, 997), 44100, 1, 44100).Volume, Math.Pow(10, (-14 + 3.01) / 20), 0.005, "The volume of a tone in one channel");
        Assert(Hear(new float[44100], 44100, 1, 44100).Volume == RhythmHearing.UsualVolume, "Silence has no loudness of its own");
        Assert(Hear(new float[10], 44100, 2, 5).Levels.Length > 0 && Hear(Array.Empty<float>(), 44100, 2, 1).Levels.Length == 0, "A song may be next to nothing");

        // A tone that is on for half a second in each two stands in one bar, when it is on, however it is cut up.
        var tone = Tone(44100, 2, 20, 0.5, 400, at => at % 2 < 0.5);
        var heard = Hear(tone, 44100, 2, 44100 * 4);
        Assert(Hear(tone, 44100, 2, 777).Levels.SequenceEqual(heard.Levels), "It must not matter how a song is cut up");
        var frames = heard.Levels.Length / RhythmHearing.Bars;
        Assert(frames == 20 * RhythmHearing.FramesPerSecond, $"There must be a frame for each thirtieth of a second, not {frames}");
        var bar = (int)(Math.Log(400 / 45.0) / Math.Log(11000 / 45.0) * RhythmHearing.Bars);
        for (var frame = 0; frame < frames; frame++)
        {
            var at = frame / (double)RhythmHearing.FramesPerSecond % 2;
            var level = heard.Levels[bar * frames + frame];
            if (at is > 0.05 and < 0.45)
                Assert(level > 240, $"The tone's bar must be up at frame {frame}, not {level}");
            else if (at is > 0.55 and < 1.95)
                Assert(level < 10, $"The tone's bar must be down at frame {frame}, not {level}");
        }
    }

    private static void Look()
    {
        Vector3[] Picture(int width, int height, Func<int, int, Vector3> colour)
            => Enumerable.Range(0, width * height).Select(i => colour(i % width, i / width)).ToArray();
        var heard = new RhythmHeard { Volume = 1, Levels = new byte[RhythmHearing.Bars * 3] };
        // Red has most of it, and the light is a red that can be seen, however dark the picture is.
        var look = OsuLook.Of(Picture(64, 36, (x, _) => x < 40 ? new Vector3(90, 12, 20) : new Vector3(10, 20, 60)), 64);
        Assert(look.Colour is { Red: > 230, Green: < 110, Blue: < 120 }, $"The light of a dark red picture is {look.Colour}");
        var screen = look.Screen(heard);
        Assert(screen.Colour(0, 0).X > screen.Colour(0, 0).Z && screen.Colour(screen.Across - 1, 0).Z > screen.Colour(screen.Across - 1, 0).X, "What is behind the bars must have its colours where the picture does");
        // A white picture is shown dark enough for the words, and a grey one has no colour to give.
        look = OsuLook.Of(Picture(30, 40, (_, _) => new Vector3(255, 255, 255)), 30);
        screen = look.Screen(heard);
        for (var down = 0; down < screen.Down; down++)
            for (var across = 0; across < screen.Across; across++)
                Assert(screen.Colour(across, down).X < 60, "A white picture must leave the screen dark");
        Assert(look.Colour == OsuLook.Plain.Colour, "A picture with no colour has the plain light");
        foreach (var (width, height) in new[] { (1, 1), (64, 1), (1, 64), (3, 2) })
            _ = OsuLook.Of(Picture(width, height, (x, y) => new Vector3(x, y, 200)), width).Screen(heard);
    }
}
