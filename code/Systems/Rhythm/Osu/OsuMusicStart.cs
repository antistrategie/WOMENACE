using System.IO;
using System.Text;

namespace WOMENACE.Code;

// How much later a song starts in the game than its map means it to, in milliseconds. A map's times count
// from the first moment of the music itself. What an MP3 has before that, the game plays: an encoder leaves a
// stretch of quiet at the front, and most write a frame that only describes the file. The one that says "Info"
// is played as sound, and the one that says "Xing" is not. Both were measured in the game against ffmpeg, which
// starts where the maps do, and came out exact to the sample.
internal static class OsuMusicStart
{
    // The notes of a map come this much before the sound they are for, on average over the maps it was measured
    // on, where the mod's own come with it.
    private const double Early = 17;
    // What a decoder adds to the quiet an encoder says it left.
    private const int DecoderDelay = 529;
    private const int Enough = 4096;

    internal static double Milliseconds(Stream music) => Early + Quiet(music);

    private static double Quiet(Stream music)
    {
        var head = new byte[10];
        if (Fill(music, head) < head.Length)
            return 0;
        var left = OsuMp3.TagLength(head) - head.Length;
        if (left > 0)
            head = Array.Empty<byte>();
        var skipped = new byte[Enough];
        while (left > 0)
        {
            var read = music.Read(skipped, 0, Math.Min(left, skipped.Length));
            if (read <= 0)
                return 0;
            left -= read;
        }
        var start = new byte[Enough];
        head.CopyTo(start, 0);
        var length = head.Length + Fill(music, start.AsSpan(head.Length));
        return Quiet(start.AsSpan(0, length));
    }

    private static int Fill(Stream stream, Span<byte> into)
    {
        var filled = 0;
        while (filled < into.Length && stream.Read(into[filled..]) is > 0 and var read)
            filled += read;
        return filled;
    }

    private static double Quiet(ReadOnlySpan<byte> bytes)
    {
        if (OsuMp3.Find(bytes, 0) is not (>= 0 and var at) || !OsuMp3.Read(bytes[at..], out var frame))
            return 0;
        var tag = at + frame.Description;
        var name = OsuMp3.NameIn(bytes[at..], frame);
        if (name is not ("Info" or OsuMp3.Unplayed) || tag + 8 > bytes.Length)
            return 0;
        var samples = name == OsuMp3.Unplayed ? 0 : frame.Samples;
        // What the description holds is told by its flags, and the encoder's own part comes after it.
        var flags = bytes[tag + 7];
        var encoder = tag + 8 + ((flags & 1) != 0 ? 4 : 0) + ((flags & 2) != 0 ? 4 : 0) + ((flags & 4) != 0 ? 100 : 0) + ((flags & 8) != 0 ? 4 : 0);
        if (encoder + 24 <= bytes.Length && Encoding.ASCII.GetString(bytes.Slice(encoder, 4)) is "LAME" or "Lavf" or "Lavc")
            samples += (bytes[encoder + 21] << 4 | bytes[encoder + 22] >> 4) + DecoderDelay;
        return samples * 1000.0 / frame.Rate;
    }
}
