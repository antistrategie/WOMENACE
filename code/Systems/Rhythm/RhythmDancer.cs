using System.Threading.Tasks;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Jiangyu.Sdk;
using UnityEngine;
using UnityEngine.UIElements;

namespace WOMENACE.Code;

// One place on the stage and the chibi who has it, drawn into its element piece by piece. The element
// is as tall as she is, and she stands on the middle of its bottom edge.
internal sealed class RhythmDancer
{
    // How tall a chibi is, in her rig's units, which are the same for every doll.
    private const float Height = 176f;
    internal const int Dances = 8;
    // Dances last six seconds. They are played a little faster or slower, to take whole bars.
    private const double DanceSeconds = 6;

    private readonly ModContext _context;
    private readonly VisualElement _element;
    private Task<RhythmDance> _loading;
    private Texture2D _sheet;
    private RhythmDance _dance;
    private System.Numerics.Vector2[] _points;
    private ushort[] _corners;
    private Il2CppStructArray<Vertex> _vertices;
    private Il2CppStructArray<ushort> _indices;
    private string _clip;
    private double _seconds;

    // How brightly she is lit, up to 255. It is seen from the next time she moves.
    internal byte Tint { get; set; } = 255;

    internal string Name { get; private set; }

    internal RhythmDancer(ModContext context, VisualElement element, string name)
    {
        _context = context;
        _element = element;
        Become(name);
        element.generateVisualContent += DelegateSupport.ConvertDelegate<Il2CppSystem.Action<MeshGenerationContext>>(
            (Action<MeshGenerationContext>)Paint);
    }

    // Gives the place to another doll. It is empty until her dances are read.
    internal void Become(string name)
    {
        if (name == Name)
            return;
        Name = name;
        _sheet = _context.Assets.Load<Texture2D>("rhythm__dancer_" + name);
        if (_sheet == null)
            _context.Log.Warn($"rhythm: texture rhythm__dancer_{name} is not in the mod bundles");
        _dance = null;
        _loading = Task.Run(() => RhythmDancers.Load(name));
        _element.MarkDirtyRepaint();
    }

    // The dance at a beat of a song, one after another from the first.
    internal void Dance(double beat, double bpm, int first = 0)
    {
        if (beat < 0)
        {
            Idle(beat * 60 / bpm + 1000);
            return;
        }
        var beats = Math.Max(1, (int)Math.Round(DanceSeconds * bpm / 60 / RhythmTempo.BeatsPerBar)) * RhythmTempo.BeatsPerBar;
        var round = (int)(beat / beats);
        Act(round + first, beat / beats % 1);
    }

    // A dance at a share of it.
    internal void Act(int dance, double at) => Show($"round{dance % Dances + 1:00}", at, whole: true);

    internal void Idle(double seconds) => Show("idle", seconds, whole: false);

    // Falls over, and gets up again.
    internal void Fall(double seconds)
    {
        if (_dance != null && seconds > _dance.Clips["fail"].Seconds)
            Idle(seconds);
        else
            Show("fail", seconds, whole: false);
    }

    // At is a share of the clip when whole, and otherwise seconds of it, going round.
    private void Show(string clip, double at, bool whole)
    {
        if (_dance == null)
        {
            if (!_loading.IsCompletedSuccessfully || _sheet == null)
                return;
            _dance = _loading.Result;
            _points = new System.Numerics.Vector2[_dance.Vertices];
            _vertices = new Il2CppStructArray<Vertex>(_dance.Vertices);
            _corners = new ushort[_dance.Corners];
            _indices = new Il2CppStructArray<ushort>(_dance.Corners);
            _clip = null;
        }
        var length = _dance.Clips[clip].Seconds;
        var seconds = whole ? at * length : at % length;
        if (clip == _clip && Math.Abs(seconds - _seconds) < 0.001)
            return;
        (_clip, _seconds) = (clip, seconds);
        _element.MarkDirtyRepaint();
    }

    private void Paint(MeshGenerationContext context)
    {
        if (_dance == null || _clip == null)
            return;
        var rect = _element.contentRect;
        if (!(rect.width > 0 && rect.height > 0))
            return;
        _dance.Pose(_dance.Clips[_clip], _seconds, _points, _corners);
        var mesh = context.Allocate(_dance.Vertices, _corners.Length, _sheet);
        // Where the panel has put the sheet, if it has packed it with others.
        var region = mesh.uvRegion;
        float scale = rect.height / Height, middle = rect.width / 2f, ground = rect.height;
        var tint = new Color32 { r = Tint, g = Tint, b = Tint, a = 255 };
        var near = Vertex.nearZ;
        var uvs = _dance.Uvs;
        for (var i = 0; i < _points.Length; i++)
        {
            var vertex = new Vertex { tint = tint };
            vertex.position.x = middle + _points[i].X * scale;
            vertex.position.y = ground - _points[i].Y * scale;
            vertex.position.z = near;
            vertex.uv.x = region.m_XMin + uvs[i].X * region.m_Width;
            vertex.uv.y = region.m_YMin + uvs[i].Y * region.m_Height;
            _vertices[i] = vertex;
        }
        for (var i = 0; i < _corners.Length; i++)
            _indices[i] = _corners[i];
        mesh.SetAllVertices(_vertices);
        mesh.SetAllIndices(_indices);
    }
}
