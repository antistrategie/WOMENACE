using System.IO;
using System.IO.Compression;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;

namespace WOMENACE.Code;

// A chibi and her dances: flat pieces cut from one sheet, and where the bones that hold them are in
// every frame. scripts/rhythm/make_dancer.py writes the file and describes it. A pose is worked out
// between two frames, so the dance is as smooth as whatever draws it.
internal sealed class RhythmDance
{
    private const float FramesPerSecond = 30f;
    private const float Turn = 8192f, Place = 16f;
    // The numbers that place a bone: a b c d x y.
    private const int Parts = 6;

    internal sealed class Clip
    {
        internal string Name;
        internal float Seconds;
        internal int Frames;
        internal byte[] Order;
        internal sbyte[] Shown;
        internal short[] Bones;
    }

    private readonly record struct Pull(int Bone, Vector2 At, float Weight);

    private readonly Dictionary<string, Clip> _clips = new(StringComparer.Ordinal);
    private readonly int _bones, _slots;
    private readonly Matrix3x2[] _pose;
    private readonly float[] _parts = new float[Parts];
    private readonly Pull[] _pulls;
    // Where each vertex's pulls start, with one more for the end.
    private readonly int[] _first;
    // The slot of each piece, which of the slot's pieces it is, and where its vertices start.
    private readonly (int Slot, int Which, int Start)[] _pieces;

    // The triangles, from the back to the front, in every order the dances draw the pieces in. They are
    // all as long as each other.
    private readonly ushort[][] _orders;

    internal IReadOnlyDictionary<string, Clip> Clips => _clips;
    internal Vector2[] Uvs { get; }
    internal int Vertices => Uvs.Length;
    internal int Corners => _orders[0].Length;

    internal RhythmDance(Stream packed)
    {
        using var reader = new BinaryReader(new GZipStream(packed, CompressionMode.Decompress), Encoding.ASCII);
        _bones = reader.ReadUInt16();
        _slots = reader.ReadUInt16();
        _pieces = new (int, int, int)[reader.ReadUInt16()];
        var clips = new Clip[reader.ReadUInt16()];
        var uvs = new List<Vector2>();
        var pulls = new List<Pull>();
        var first = new List<int>();
        var corners = new List<ushort>[_slots];
        for (var s = 0; s < _slots; s++)
            corners[s] = new List<ushort>();
        for (var p = 0; p < _pieces.Length; p++)
        {
            int slot = reader.ReadByte(), vertices = reader.ReadUInt16(), count = reader.ReadUInt16(), start = uvs.Count;
            _pieces[p] = (slot, p > 0 && _pieces[p - 1].Slot == slot ? _pieces[p - 1].Which + 1 : 0, start);
            for (var v = 0; v < vertices; v++)
            {
                uvs.Add(new Vector2(reader.ReadSingle(), reader.ReadSingle()));
                first.Add(pulls.Count);
                for (int n = reader.ReadByte(); n > 0; n--)
                    pulls.Add(new Pull(reader.ReadUInt16(), new Vector2(reader.ReadSingle(), reader.ReadSingle()), reader.ReadSingle()));
            }
            for (var i = 0; i < count; i++)
                corners[slot].Add((ushort)(start + reader.ReadUInt16()));
        }
        first.Add(pulls.Count);
        var orders = new ushort[reader.ReadByte()][];
        for (var o = 0; o < orders.Length; o++)
        {
            var drawn = new List<ushort>();
            foreach (var slot in reader.ReadBytes(_slots))
                drawn.AddRange(corners[slot]);
            orders[o] = drawn.ToArray();
        }
        for (var c = 0; c < clips.Length; c++)
        {
            var clip = clips[c] = new Clip
            {
                Name = Encoding.ASCII.GetString(reader.ReadBytes(reader.ReadByte())),
                Seconds = reader.ReadSingle(),
                Frames = reader.ReadUInt16(),
            };
            clip.Order = reader.ReadBytes(clip.Frames);
            clip.Shown = MemoryMarshal.Cast<byte, sbyte>(reader.ReadBytes(_slots * clip.Frames)).ToArray();
            clip.Bones = MemoryMarshal.Cast<byte, short>(reader.ReadBytes(_bones * Parts * clip.Frames * sizeof(short))).ToArray();
            for (var i = 0; i < clip.Bones.Length; i++)
                if (i % clip.Frames != 0)
                    clip.Bones[i] += clip.Bones[i - 1];
        }
        (Uvs, _orders, _pulls, _first) = (uvs.ToArray(), orders, pulls.ToArray(), first.ToArray());
        _pose = new Matrix3x2[_bones];
        foreach (var clip in clips)
            _clips[clip.Name] = clip;
    }

    // Whether a bone is mirrored between two frames.
    private static bool Turns(Clip clip, int bone, int frame, int next)
    {
        int Side(int at)
        {
            var line = bone * Parts * clip.Frames + at;
            return Math.Sign(clip.Bones[line] * clip.Bones[line + 3 * clip.Frames] - clip.Bones[line + clip.Frames] * clip.Bones[line + 2 * clip.Frames]);
        }
        return Side(frame) * Side(next) < 0;
    }

    // Places every vertex as it is at a moment of a clip, in the rig's own units: up is positive and
    // the point between her feet is the origin. A piece that is not showing is drawn as nothing. Corners
    // gets the triangles over those vertices, from the back to the front.
    internal void Pose(Clip clip, double seconds, Vector2[] into, Span<ushort> corners)
    {
        var at = Math.Clamp((float)seconds, 0f, clip.Seconds) * FramesPerSecond;
        var frame = Math.Min((int)at, clip.Frames - 1);
        var next = Math.Min(frame + 1, clip.Frames - 1);
        var part = at - frame;
        // She faces the other way from one frame to the next. Anything between the two would squash her
        // flat, so she stays as she is until then, and so does a limb that turns by itself.
        var turning = 0;
        for (var b = 0; b < _bones; b++)
            if (Turns(clip, b, frame, next))
                turning++;
        for (var b = 0; b < _bones; b++)
        {
            var on = turning * 2 > _bones || turning > 0 && Turns(clip, b, frame, next) ? 0f : part;
            for (var i = 0; i < Parts; i++)
            {
                var line = (b * Parts + i) * clip.Frames;
                _parts[i] = clip.Bones[line + frame] * (1f - on) + clip.Bones[line + next] * on;
            }
            _pose[b] = new Matrix3x2(_parts[0] / Turn, _parts[2] / Turn, _parts[1] / Turn, _parts[3] / Turn, _parts[4] / Place, _parts[5] / Place);
        }
        for (var p = 0; p < _pieces.Length; p++)
        {
            var (slot, which, start) = _pieces[p];
            var end = p + 1 < _pieces.Length ? _pieces[p + 1].Start : Vertices;
            if (clip.Shown[slot * clip.Frames + frame] != which)
            {
                Array.Clear(into, start, end - start);
                continue;
            }
            for (var v = start; v < end; v++)
            {
                var sum = Vector2.Zero;
                for (var i = _first[v]; i < _first[v + 1]; i++)
                    sum += Vector2.Transform(_pulls[i].At, _pose[_pulls[i].Bone]) * _pulls[i].Weight;
                into[v] = sum;
            }
        }
        // A doll turns round by being mirrored, which turns her triangles over, and the panel draws
        // only the ones whose corners go clockwise.
        var order = _orders[clip.Order[frame]];
        for (var i = 0; i < order.Length; i += 3)
        {
            var (a, b, c) = (order[i], order[i + 1], order[i + 2]);
            var (one, two) = (into[b] - into[a], into[c] - into[a]);
            (corners[i], corners[i + 1], corners[i + 2]) = one.X * two.Y > one.Y * two.X ? (a, c, b) : (a, b, c);
        }
    }
}
