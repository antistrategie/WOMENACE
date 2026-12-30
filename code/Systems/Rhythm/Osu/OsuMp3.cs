using System.Buffers.Binary;
using System.IO;
using System.Text;

namespace WOMENACE.Code;

// The frames of an MP3, each a fraction of a second of sound that says how long it is.
internal static class OsuMp3
{
    // What a file that only changes its rate now and then has in a frame of its own, which the game does not play.
    internal const string Unplayed = "Xing";

    private const int HeaderLength = 4, ChecksumLength = 2;
    // The most that a frame may have of its sound in the ones before it, in bytes.
    private const int MostBefore = 511;
    // Kilobits a second, for the first version of the format and for the two after it.
    private static readonly int[] FirstRates = { 0, 32, 40, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320 };
    private static readonly int[] LaterRates = { 0, 8, 16, 24, 32, 40, 48, 56, 64, 80, 96, 112, 128, 144, 160 };

    // Description is where a frame that only describes the file has the name of what it holds.
    internal readonly record struct Frame(int Length, int Samples, int Rate, int Description);

    internal static bool Read(ReadOnlySpan<byte> bytes, out Frame frame)
    {
        frame = default;
        if (bytes.Length < HeaderLength || bytes[0] != 0xFF || (bytes[1] & 0xE6) != 0xE2)
            return false;
        int version = bytes[1] >> 3 & 3, bits = bytes[2] >> 4, pitch = bytes[2] >> 2 & 3;
        if (version == 1 || bits is 0 or 15 || pitch == 3)
            return false;
        var (first, single) = (version == 3, bytes[3] >> 6 == 3);
        var rate = pitch switch { 0 => 44100, 1 => 48000, _ => 32000 } / version switch { 3 => 1, 2 => 2, _ => 4 };
        var length = (first ? 144 : 72) * (first ? FirstRates : LaterRates)[bits] * 1000 / rate + (bytes[2] >> 1 & 1);
        frame = new Frame(length, first ? 1152 : 576, rate, HeaderLength + (first ? single ? 17 : 32 : single ? 9 : 17));
        return true;
    }

    // Where the next frame starts, which another has to follow as far as can be seen, or -1. What only looks like
    // the start of one is all over a picture.
    internal static int Find(ReadOnlySpan<byte> bytes, int from)
    {
        for (var at = from; at + HeaderLength <= bytes.Length; at++)
            if (Read(bytes[at..], out var frame) && (at + frame.Length + HeaderLength > bytes.Length || Read(bytes[(at + frame.Length)..], out _)))
                return at;
        return -1;
    }

    // How long the tag at the front of a file is, which may have a whole picture in it.
    internal static int TagLength(ReadOnlySpan<byte> start)
        => start.Length >= 10 && start.StartsWith("ID3"u8) ? 10 + (start[6] << 21 | start[7] << 14 | start[8] << 7 | start[9]) : 0;

    // What a frame that describes the file is called, or anything at all for one of sound.
    internal static string NameIn(ReadOnlySpan<byte> bytes, Frame frame)
        => frame.Description + 4 <= bytes.Length ? Encoding.ASCII.GetString(bytes.Slice(frame.Description, 4)) : "";

    // Cuts a stretch out of a file, as a file of its own, and says where in the whole it begins, in seconds of
    // what the game plays. The game goes to a place in a packed MP3 by a guess that is up to half a second out,
    // and a file that starts there needs none. One from the very start begins a moment before it, with the frame of
    // silence. Null when there is no such stretch.
    internal static (byte[] Bytes, double Begins)? Cut(byte[] bytes, double from, double seconds)
    {
        var frames = new List<(int At, int Length)>();
        Frame first = default;
        for (var at = Find(bytes, Math.Min(TagLength(bytes), bytes.Length)); at >= 0;)
        {
            // What follows a frame is another, or something to be passed over.
            if (!Read(bytes.AsSpan(at), out var frame))
            {
                at = Find(bytes, at);
                continue;
            }
            if (at + frame.Length > bytes.Length)
                break;
            if (first.Length == 0)
                first = frame;
            if (frames.Count > 0 || NameIn(bytes.AsSpan(at), frame) != Unplayed)
                frames.Add((at, frame.Length));
            at += frame.Length;
        }
        if (first.Length == 0)
            return null;
        var start = (int)(from * first.Rate / first.Samples);
        var count = Math.Min(frames.Count - start, (int)Math.Ceiling(seconds * first.Rate / first.Samples) + 1);
        if (count <= 0)
            return null;
        var cut = new MemoryStream();
        cut.Write(Describe(bytes.AsSpan(frames[start].At, HeaderLength), count, frames.Skip(start).Take(count).Sum(frame => frame.Length), Before(bytes, frames, start)));
        for (var i = start; i < start + count; i++)
            cut.Write(bytes, frames[i].At, frames[i].Length);
        // The frame of silence is played before it.
        return (cut.ToArray(), (start - 1) * (double)first.Samples / first.Rate);
    }

    // The last of the sound in the frames before one, which it may need some of.
    private static byte[] Before(byte[] bytes, List<(int At, int Length)> frames, int start)
    {
        var before = Array.Empty<byte>();
        for (var i = start - 1; i >= 0 && before.Length < MostBefore; i--)
        {
            Read(bytes.AsSpan(frames[i].At), out var frame);
            var sound = frame.Description + ((bytes[frames[i].At + 1] & 1) == 0 ? ChecksumLength : 0);
            if (sound < frame.Length)
                before = bytes[(frames[i].At + sound)..(frames[i].At + frame.Length)].Concat(before).ToArray();
        }
        return before[Math.Max(0, before.Length - MostBefore)..];
    }

    // What a stretch has in front of it. One frame says how many there are, without which the game takes the length
    // from the first one's rate. One of silence after it holds what the first frames of sound need of those before
    // them. The game leaves out a frame that lacks it, and everything after comes too soon.
    private static byte[] Describe(ReadOnlySpan<byte> like, int count, int length, byte[] before)
    {
        // The longest there is, because a short one has no room for it, and without a checksum in the way.
        var header = new byte[] { like[0], (byte)(like[1] | 1), (byte)(0xE0 | like[2] & 0x0C), like[3] };
        Read(header, out var frame);
        var bytes = new byte[frame.Length * 2];
        header.CopyTo(bytes, 0);
        header.CopyTo(bytes, frame.Length);
        var room = Math.Min(before.Length, frame.Length - frame.Description);
        before[^room..].CopyTo(bytes, bytes.Length - room);
        Encoding.ASCII.GetBytes(Unplayed).CopyTo(bytes, frame.Description);
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(frame.Description + 4), 3);
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(frame.Description + 8), count + 1);
        BinaryPrimitives.WriteInt32BigEndian(bytes.AsSpan(frame.Description + 12), length + bytes.Length);
        return bytes;
    }
}
