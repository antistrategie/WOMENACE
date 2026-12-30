using System.Globalization;
using System.IO;

namespace WOMENACE.Code;

internal enum RhythmDifficulty
{
    Beginner,
    Easy,
    Normal,
}

// One note, in whole milliseconds of the song. A tap ends where it starts.
internal readonly record struct RhythmNote(int Lane, int Start, int End)
{
    internal bool IsHold => End > Start;
}

// The notes of a song, in the order they are played.
internal sealed class RhythmChart
{
    internal const int Lanes = 4;
    // How long the lanes stand before the first note is due, and the least quiet before the music. A
    // note is on its way for three seconds at the slowest speed, and the player has to find the keys.
    internal const double LeadIn = 5000;
    internal const double Quiet = 2000;

    internal RhythmDifficulty Difficulty { get; }
    internal IReadOnlyList<RhythmNote> Notes { get; }

    // What a run is marked out of: a tap is judged once, a hold on its head and on its tail.
    internal int Judgements { get; }
    internal int LastEnd { get; }

    // Where a run that plays the music from a place in it begins, which is before that place.
    internal double Opening(double from)
        => Notes.Count == 0 ? from - Quiet : Math.Min(from - Quiet, Notes[0].Start - LeadIn);

    internal RhythmChart(RhythmDifficulty difficulty, IEnumerable<RhythmNote> notes)
    {
        Difficulty = difficulty;
        var ordered = notes.OrderBy(note => note.Start).ThenBy(note => note.Lane).ToArray();
        var free = new int[Lanes];
        Array.Fill(free, int.MinValue);
        foreach (var note in ordered)
        {
            if (note.Lane is < 0 or >= Lanes)
                throw new FormatException($"note at {note.Start} is in lane {note.Lane}");
            if (note.End < note.Start)
                throw new FormatException($"hold at {note.Start} ends before it starts");
            if (note.Start <= free[note.Lane])
                throw new FormatException($"note at {note.Start} overlaps the one before it in lane {note.Lane}");
            free[note.Lane] = note.End;
            Judgements += note.IsHold ? 2 : 1;
            LastEnd = Math.Max(LastEnd, note.End);
        }
        Notes = ordered;
    }
}

// A song and its chart. The file is text, written by scripts/rhythm/import_osu.py: a line for each
// fact about the song, then "chart" with its difficulty and the notes, one a line, as "start lane"
// for a tap and "start lane end" for a hold.
internal sealed class RhythmSong
{
    internal string Id { get; private init; }
    internal string Title { get; private init; }
    internal string Artist { get; private init; }
    // Who made its chart.
    internal string Mapper { get; private init; }
    internal RhythmTempo Tempo { get; private init; }
    // What the clip is played at, which brings every song to the same loudness.
    internal float Volume { get => Map == null ? _volume : Map.Heard?.Volume ?? RhythmHearing.UsualVolume; private init => _volume = value; }
    private readonly float _volume;
    // Where the song list plays it from, in milliseconds.
    internal double Preview { get; private init; }
    // What its bars are lit in on the stage's screen.
    internal (byte Red, byte Green, byte Blue) Colour { get => Map == null ? _colour : (Map.Look ?? OsuLook.Plain).Colour; private init => _colour = value; }
    private readonly (byte Red, byte Green, byte Blue) _colour;
    internal RhythmChart Chart { get; private init; }
    // The map it is, in a file of the player's own, or null for a song of the mod's.
    internal OsuMap Map { get; private init; }

    // A song of the player's own. How loud it is and what colour it is are not known before its music has been
    // heard and its picture seen (OsuLook, RhythmHeard). Shift is how much later its music starts than the map
    // says, in milliseconds.
    internal static RhythmSong Of(OsuMap map, OsuChart chart, double shift)
    {
        var late = (int)Math.Round(shift);
        return new RhythmSong
        {
            Id = map?.Id,
            Title = map?.Title ?? chart.Title,
            Artist = chart.Artist,
            Mapper = chart.Mapper,
            Tempo = RhythmTempo.Loose(chart.Tempos, shift),
            Preview = OsuFile.PreviewOf(chart) + shift,
            Chart = new RhythmChart(OsuFile.DifficultyOf(chart.Notes), chart.Notes.Select(note => note with { Start = note.Start + late, End = note.End + late })),
            Map = map,
        };
    }

    internal static RhythmSong Parse(string id, TextReader reader)
    {
        var facts = new Dictionary<string, string>(StringComparer.Ordinal);
        var tempos = new List<(double, double)>();
        List<RhythmNote> notes = null;
        while (reader.ReadLine() is { } line)
        {
            line = line.Trim();
            if (line.Length == 0)
                continue;
            var gap = line.IndexOf(' ');
            var (word, rest) = gap < 0 ? (line, "") : (line[..gap], line[(gap + 1)..]);
            if (notes != null)
                notes.Add(ParseNote(word, rest));
            else if (word == "tempo")
                tempos.Add(ParseTempo(rest));
            else
                facts[word] = rest;
            if (word == "chart")
                notes = new List<RhythmNote>();
        }
        return new RhythmSong
        {
            Id = id,
            Title = facts["title"],
            Artist = facts["artist"],
            Mapper = facts["mapper"],
            Tempo = new RhythmTempo(tempos),
            Volume = float.Parse(facts["volume"], CultureInfo.InvariantCulture),
            Preview = facts.TryGetValue("preview", out var preview) ? double.Parse(preview, CultureInfo.InvariantCulture) : 0,
            Colour = ParseColour(facts["colour"]),
            Chart = new RhythmChart(Enum.Parse<RhythmDifficulty>(facts["chart"], ignoreCase: true), notes),
        };
    }

    private static (double, double) ParseTempo(string text)
    {
        var parts = text.Split(' ');
        return (double.Parse(parts[0], CultureInfo.InvariantCulture), double.Parse(parts[1], CultureInfo.InvariantCulture));
    }

    // Six hex digits, as a picture editor gives them.
    private static (byte, byte, byte) ParseColour(string text)
    {
        var bytes = Convert.FromHexString(text);
        return bytes.Length == 3 ? (bytes[0], bytes[1], bytes[2]) : throw new FormatException($"{text} is not a colour of six hex digits");
    }

    private static RhythmNote ParseNote(string start, string rest)
    {
        var at = int.Parse(start, CultureInfo.InvariantCulture);
        var parts = rest.Split(' ');
        return new RhythmNote(int.Parse(parts[0], CultureInfo.InvariantCulture), at,
            parts.Length > 1 ? int.Parse(parts[1], CultureInfo.InvariantCulture) : at);
    }
}
