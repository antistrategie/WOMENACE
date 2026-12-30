using System.IO;
using System.IO.Compression;
using System.Numerics;

namespace WOMENACE.Code;

// What the stage's screen shows for a song: how high each of its bars stands all the way through, and
// the colours behind them. scripts/rhythm/make_screen.py works both out from the song's music and its
// cover, and describes the file.
internal sealed class RhythmScreenData
{
    private const double FramesPerSecond = RhythmHearing.FramesPerSecond;

    private readonly byte[] _levels;
    private readonly Vector3[] _colours;

    internal int Bars { get; }
    internal int Frames { get; }
    // How many colours there are across the screen and down it.
    internal int Across { get; }
    internal int Down { get; }
    // How brightly the cover is shown, up to 255. A pale one is held down further, so it does not
    // outshine the notes.
    internal byte Cover { get; }
    internal double Milliseconds => Frames * 1000 / FramesPerSecond;

    internal RhythmScreenData(Stream packed)
    {
        using var reader = new BinaryReader(new GZipStream(packed, CompressionMode.Decompress));
        Bars = reader.ReadByte();
        Across = reader.ReadByte();
        Down = reader.ReadByte();
        Cover = reader.ReadByte();
        Frames = reader.ReadUInt16();
        _colours = new Vector3[Across * Down];
        for (var i = 0; i < _colours.Length; i++)
            _colours[i] = new Vector3(reader.ReadByte(), reader.ReadByte(), reader.ReadByte());
        _levels = reader.ReadBytes(Bars * Frames);
        if (_levels.Length != Bars * Frames)
            throw new InvalidDataException($"the bars end after {_levels.Length} of {Bars * Frames}");
        for (var i = 0; i < _levels.Length; i++)
            if (i % Frames != 0)
                _levels[i] += _levels[i - 1];
    }

    // The same, for a song that was listened to in the game (RhythmHearing).
    internal RhythmScreenData(byte[] levels, int bars, Vector3[] colours, int across, byte cover)
    {
        (_levels, Bars, Frames) = (levels, bars, levels.Length / bars);
        (_colours, Across, Down, Cover) = (colours, across, colours.Length / across, cover);
    }

    // How high a bar stands at a moment of the song, 0 to 1, from the bass to the treble. It is on the
    // floor before the song and after it.
    internal double Level(int bar, double milliseconds)
    {
        var at = milliseconds * FramesPerSecond / 1000;
        if (!(at >= 0) || at >= Frames - 1)
            return 0;
        var frame = (int)at;
        var line = bar * Frames + frame;
        return (_levels[line] + (_levels[line + 1] - _levels[line]) * (at - frame)) / 255;
    }

    // How loud the song is all the way through, 0 to 1, as a number of columns.
    internal float[] Loudness(int columns)
    {
        var loudness = new float[columns];
        for (var column = 0; column < columns; column++)
        {
            int from = column * Frames / columns, to = Math.Max(from + 1, (column + 1) * Frames / columns);
            var sum = 0;
            for (var bar = 0; bar < Bars; bar++)
                for (var frame = from; frame < to; frame++)
                    sum += _levels[bar * Frames + frame];
            loudness[column] = (float)sum / ((to - from) * Bars);
        }
        var (least, most) = (loudness.Min(), loudness.Max());
        for (var column = 0; column < columns; column++)
            loudness[column] = most > least ? (loudness[column] - least) / (most - least) : 1f;
        return loudness;
    }

    internal Vector3 Colour(int across, int down) => _colours[down * Across + across];

    // The colour at a place on the screen, given as shares of its width and its height.
    internal Vector3 ColourAt(float x, float y)
    {
        float across = Math.Clamp(x, 0, 1) * (Across - 1), down = Math.Clamp(y, 0, 1) * (Down - 1);
        int left = Math.Min((int)across, Across - 2), top = Math.Min((int)down, Down - 2);
        return Vector3.Lerp(
            Vector3.Lerp(Colour(left, top), Colour(left + 1, top), across - left),
            Vector3.Lerp(Colour(left, top + 1), Colour(left + 1, top + 1), across - left), down - top);
    }
}
