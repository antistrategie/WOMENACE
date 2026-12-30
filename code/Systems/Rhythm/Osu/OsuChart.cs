using System.Globalization;
using System.IO;

namespace WOMENACE.Code;

// What one map of osu!'s says, as it is written: a text file in parts, each a name in brackets with its
// lines under it. Only what an osu!mania map with four keys needs is read. Changes of scroll speed are left
// out, because the player sets the speed of the notes here.
internal sealed class OsuChart
{
    private const int Mania = 3;
    // How wide osu! has its lanes between them.
    private const double Width = 512;
    private const int HoldType = 128;
    // osu! itself adds this to every time of a map older than its fifth format.
    private const int OldShift = 24, FirstWithout = 5;
    // A tempo outside these is there for how the notes move, and not of the song.
    private const double SlowestBpm = 20, FastestBpm = 1000;
    private const int MostBeatsPerBar = 16;

    internal string Title { get; private set; } = "";
    internal string Artist { get; private set; } = "";
    // Who made the map, by their name in osu!.
    internal string Mapper { get; private set; } = "";
    // What its maker calls this map among the others of the song.
    internal string Name { get; private set; } = "";
    internal string Music { get; private set; } = "";
    internal string Cover { get; private set; } = "";
    // Where osu! plays the song from in its list, in milliseconds, or below nought when the map does not say.
    internal double Preview { get; private set; } = -1;
    internal bool FourKeys => _mode == Mania && _keys == RhythmChart.Lanes;
    internal IReadOnlyList<RhythmBarLine> Tempos => _tempos;
    internal IReadOnlyList<RhythmNote> Notes => _notes;

    private readonly List<RhythmBarLine> _tempos = new();
    private List<RhythmNote> _notes = new();
    private int _mode, _shift;
    private double _keys;

    private OsuChart()
    {
    }

    internal static OsuChart Read(TextReader reader)
    {
        var chart = new OsuChart();
        var part = "";
        while (reader.ReadLine() is { } line)
        {
            line = line.Trim().TrimStart('\ufeff');
            if (line.Length == 0 || line.StartsWith("//", StringComparison.Ordinal))
                continue;
            if (part.Length == 0 && line.StartsWith("osu file format v", StringComparison.Ordinal))
                chart._shift = int.TryParse(line["osu file format v".Length..], NumberStyles.Integer, CultureInfo.InvariantCulture, out var format) && format < FirstWithout ? OldShift : 0;
            else if (line[0] == '[')
                part = line.Trim('[', ']');
            else if (part == "HitObjects")
                chart.AddNote(line.Split(','));
            else if (part == "TimingPoints")
                chart.AddTempo(line.Split(','));
            else if (part == "Events")
                chart.AddCover(line);
            else if (line.IndexOf(':') is > 0 and var colon)
                chart.AddFact(line[..colon].Trim(), line[(colon + 1)..].Trim());
            // The notes come last, and are of no use from any other kind of map.
            if (part == "HitObjects" && !chart.FourKeys)
                break;
        }
        chart._notes = Tidy(chart._notes);
        return chart;
    }

    private static double Number(string text)
        => double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && double.IsFinite(number) ? number
            : throw new FormatException($"{text} is not a number");

    private static int Whole(string text)
    {
        var number = Math.Round(Number(text));
        return Math.Abs(number) < int.MaxValue / 4 ? (int)number : throw new FormatException($"{text} is out of reach");
    }

    private void AddFact(string name, string value)
    {
        switch (name)
        {
            case "Title": Title = value; break;
            case "Artist": Artist = value; break;
            case "Creator": Mapper = value; break;
            case "Version": Name = value; break;
            case "AudioFilename": Music = value; break;
            case "PreviewTime": Preview = Number(value) is >= 0 and var at ? at + _shift : -1; break;
            case "Mode": _mode = Whole(value); break;
            case "CircleSize": _keys = Number(value); break;
        }
    }

    // The background is the first of the events that starts with a nought, and its name is in quotes, where it
    // may have commas of its own.
    private void AddCover(string line)
    {
        var words = line.Split(',', 3);
        if (Cover.Length > 0 || words.Length < 3 || words[0] is not ("0" or "Background"))
            return;
        var name = words[2].Trim();
        var end = name.StartsWith('"') ? name.IndexOf('"', 1) : name.IndexOf(',');
        Cover = (end < 0 ? name : name[..end]).Trim().Trim('"');
    }

    // When a bar starts, how long a beat is and the beats in a bar. A line for the scroll speed has a length
    // below nought, or says that it carries on from the one before.
    private void AddTempo(string[] words)
    {
        if (words.Length < 2 || Number(words[1]) is not (> 0 and var beat) || words.Length > 6 && words[6].Trim() == "0")
            return;
        var bpm = 60000 / beat;
        if (bpm is < SlowestBpm or > FastestBpm)
            return;
        var bar = words.Length > 2 && int.TryParse(words[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var beats) && beats is > 0 and <= MostBeatsPerBar ? beats : RhythmTempo.BeatsPerBar;
        _tempos.Add(new RhythmBarLine(Number(words[0]) + _shift, bpm, bar));
    }

    private void AddNote(string[] words)
    {
        if (words.Length < 4)
            throw new FormatException("a note is cut short");
        var lane = Math.Clamp((int)Math.Floor(Number(words[0]) * RhythmChart.Lanes / Width), 0, RhythmChart.Lanes - 1);
        var start = Whole(words[2]) + _shift;
        var end = start;
        if ((Whole(words[3]) & HoldType) != 0 && words.Length > 5)
            end = Math.Max(start, Whole(words[5].Split(':')[0]) + _shift);
        _notes.Add(new RhythmNote(lane, start, end));
    }

    // osu! lets a note start in the moment the one before it ends, or sit on top of another. Here a lane has to
    // be free first, so the one before gives way, and of two in the same place one is kept.
    private static List<RhythmNote> Tidy(List<RhythmNote> notes)
    {
        var tidy = new List<RhythmNote>(notes.Count);
        var last = new int[RhythmChart.Lanes];
        Array.Fill(last, -1);
        foreach (var note in notes.OrderBy(note => note.Start).ThenByDescending(note => note.End))
        {
            if (last[note.Lane] is >= 0 and var at && tidy[at] is var before && note.Start <= before.End)
            {
                if (note.Start <= before.Start + 1)
                    continue;
                tidy[at] = before with { End = note.Start - 1 };
            }
            last[note.Lane] = tidy.Count;
            tidy.Add(note);
        }
        return tidy;
    }
}
