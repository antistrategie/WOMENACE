using System.Text;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Jiangyu.Game.Ui;
using Jiangyu.Sdk;
using UnityEngine;
using UnityEngine.UIElements;

namespace WOMENACE.Code;

// The curtain the rhythm game is gone into and left behind: two halves of cloth, the floor in front of
// them with Yoohee on it, and the dark with a round hole of light in it. RhythmStaging says how each of
// them is at any moment, and this draws it.
internal sealed class RhythmCurtain
{
    // The floor and what stands on it, as the stylesheet has them, and how far down it goes to be out of sight.
    private const float FloorDepth = 340f;
    // The light: its size, and how far its middle is from the bottom of the screen.
    private const float LightRadius = 170f, LightUp = 168f, LightEdge = 3.5f;
    private const int Segments = 72;
    // The dance she is in the middle of when the light finds her on the way out, and where it is by then.
    private const int LastDance = 2;
    private const double LastFrom = 0.7, LastSeconds = 6;

    private static readonly Color Cloth = new(58f / 255f, 122f / 255f, 150f / 255f);
    private static readonly Color32 Night = new() { r = 4, g = 6, b = 10, a = 255 };

    private readonly VisualElement _root, _cloth, _floor, _night;
    private readonly Label _title;
    private readonly string _name;
    private readonly RhythmDancer _dancer;
    private readonly VisualElement _dancerPlace;
    private readonly Texture2D _picture;
    private readonly RhythmDrape _drape = new();
    private readonly Il2CppStructArray<Vertex> _clothVertices = new(RhythmDrape.Points * 2);
    private readonly Il2CppStructArray<ushort> _clothIndices = new(RhythmDrape.Columns * RhythmDrape.Rows * 6 * 2);
    private readonly Il2CppStructArray<Vertex> _nightVertices = new(Segments * 3);
    private readonly Il2CppStructArray<ushort> _nightIndices = new(Segments * 12);
    private readonly StringBuilder _text = new();
    private RhythmStaging _staging;
    private int _shownLetters = -1, _dance;
    private double _firstBeat;

    // Pressed is called for a click anywhere on it.
    internal RhythmCurtain(ModContext context, VisualElement root, Action pressed)
    {
        VisualElement Find(string name) => UI.Find(root, UiSelector.Name("wm-rhythm-curtain-" + name)) ?? throw new InvalidOperationException($"no element curtain-{name}");
        _root = root;
        _cloth = Find("cloth");
        _floor = Find("floor");
        _night = Find("night");
        _title = Find("title").Cast<Label>();
        _dancerPlace = Find("dancer");
        _name = Locale.Text("WOMENACE::ui/rhythm/title", "Dance Rehearsal").ToUpperInvariant();
        _dancer = new RhythmDancer(context, _dancerPlace, RhythmDancers.Lead);
        _picture = context.Assets.Load<Texture2D>("rhythm__curtain");
        if (_picture == null)
            context.Log.Warn("rhythm: texture rhythm__curtain is not in the mod bundles");
        SetIndices();
        Draw(_cloth, PaintCloth);
        Draw(_night, PaintNight);
        _root.RegisterCallback<PointerDownEvent>((Action<PointerDownEvent>)(_ => pressed()));
        _root.SetVisible(false);
    }

    private static void Draw(VisualElement element, Action<MeshGenerationContext> paint)
        => element.generateVisualContent += DelegateSupport.ConvertDelegate<Il2CppSystem.Action<MeshGenerationContext>>(paint);

    internal void Begin(RhythmStaging staging)
    {
        _staging = staging;
        _firstBeat = double.NaN;
        _dance = System.Random.Shared.Next(RhythmDancer.Dances);
        _shownLetters = -1;
        _root.pickingMode = PickingMode.Position;
        _root.SetVisible(true);
    }

    // It is out of the way, though the last of it can still be seen.
    internal void LetThrough() => _root.pickingMode = PickingMode.Ignore;

    internal void End()
    {
        _root.SetVisible(false);
        _staging = null;
    }

    // Beat is where the music is, in beats, and NaN when there is none for her to dance to.
    internal void Show(double beat, double bpm)
    {
        if (double.IsNaN(_firstBeat) && !double.IsNaN(beat))
            _firstBeat = beat;
        _floor.style.translate = new StyleTranslate(new Translate(0f, (float)(1 - _staging.Floor) * FloorDepth));
        _dancerPlace.SetVisible(_staging.Dancer);
        if (_staging.Dancer)
        {
            if (!_staging.Entering)
                _dancer.Act(LastDance, LastFrom + Math.Min(_staging.LitSeconds / LastSeconds, 0.29));
            else if (!double.IsNaN(beat))
                _dancer.Dance(beat - _firstBeat, bpm, _dance);
            else
                _dancer.Idle(_staging.LitSeconds);
        }
        ShowTitle();
        _cloth.MarkDirtyRepaint();
        _night.MarkDirtyRepaint();
    }

    // The letters come on one after another, orange and then white. All of them are there from the start,
    // so none of them moves.
    private void ShowTitle()
    {
        var lit = (int)Math.Ceiling(_staging.Letters * _name.Length);
        RhythmBackdrop.SetOpacity(_title, lit == 0 ? 0 : _staging.Title);
        if (lit == _shownLetters)
            return;
        _shownLetters = lit;
        var white = lit == _name.Length ? lit : Math.Max(0, lit - 2);
        _text.Clear().Append(_name, 0, white);
        if (white < lit)
            _text.Append("<color=#FF5B1F>").Append(_name, white, lit - white).Append("</color>");
        if (lit < _name.Length)
            _text.Append("<color=#FFFFFF00>").Append(_name, lit, _name.Length - lit).Append("</color>");
        _title.text = _text.ToString();
    }

    private static Vertex Corner(float x, float y, Color32 colour)
    {
        var vertex = new Vertex { tint = colour };
        vertex.position.x = x;
        vertex.position.y = y;
        vertex.position.z = Vertex.nearZ;
        return vertex;
    }

    // The triangles are always the same ones. The panel draws only those whose corners go clockwise, which
    // is the other way round on the half that is mirrored.
    private void SetIndices()
    {
        var at = 0;
        void Box(Il2CppStructArray<ushort> indices, int a, int b, int c, int d)
        {
            foreach (var corner in stackalloc[] { a, b, c, c, d, a })
                indices[at++] = (ushort)corner;
        }
        for (var half = 0; half < 2; half++)
            for (var row = 0; row < RhythmDrape.Rows; row++)
                for (var column = 0; column < RhythmDrape.Columns; column++)
                {
                    var corner = half * RhythmDrape.Points + row * (RhythmDrape.Columns + 1) + column;
                    var under = corner + RhythmDrape.Columns + 1;
                    if (half == 0)
                        Box(_clothIndices, corner, corner + 1, under + 1, under);
                    else
                        Box(_clothIndices, corner + 1, corner, under, under + 1);
                }
        at = 0;
        for (var i = 0; i < Segments; i++)
        {
            var next = (i + 1) % Segments;
            for (var ring = 0; ring < 2; ring++)
                Box(_nightIndices, (ring + 1) * Segments + i, (ring + 1) * Segments + next, ring * Segments + next, ring * Segments + i);
        }
    }

    private void PaintCloth(MeshGenerationContext context)
    {
        var rect = _cloth.contentRect;
        if (_staging == null || _picture == null || !(rect.width > 0 && rect.height > 0))
            return;
        _drape.Pose(rect.width / 2, rect.height, _staging.Opening, _staging.Seconds);
        var mesh = context.Allocate(_clothVertices.Length, _clothIndices.Length, _picture);
        // Where the panel has put the picture, if it has packed it with others.
        var region = mesh.uvRegion;
        for (var point = 0; point < RhythmDrape.Points; point++)
        {
            var place = _drape.Places[point];
            var shade = _drape.Shades[point] * 255f;
            var tint = new Color32 { r = (byte)(Cloth.r * shade), g = (byte)(Cloth.g * shade), b = (byte)(Cloth.b * shade), a = 255 };
            var vertex = Corner(place.X, place.Y, tint);
            vertex.uv.x = region.m_XMin + region.m_Width * (point % (RhythmDrape.Columns + 1)) / RhythmDrape.Columns;
            vertex.uv.y = region.m_YMin + region.m_Height * (1f - (float)(point / (RhythmDrape.Columns + 1)) / RhythmDrape.Rows);
            _clothVertices[point] = vertex;
            vertex.position.x = rect.width - place.X;
            _clothVertices[RhythmDrape.Points + point] = vertex;
        }
        mesh.SetAllVertices(_clothVertices);
        mesh.SetAllIndices(_clothIndices);
    }

    // Everything but a round hole, as rings: clear inside the light's edge, dark outside it, and dark again
    // past the corners of the screen. Without a light the hole has no size.
    private void PaintNight(MeshGenerationContext context)
    {
        var rect = _night.contentRect;
        if (_staging == null || _staging.Dark <= 0.002 || !(rect.width > 0 && rect.height > 0))
            return;
        float x = rect.width / 2, y = rect.height - LightUp, radius = (float)_staging.Spot * LightRadius;
        var edge = Math.Min(LightEdge, radius);
        var far = Math.Max(rect.width + rect.height, radius + 2 * LightEdge);
        var dark = Night;
        dark.a = (byte)(255 * _staging.Dark);
        var clear = Night;
        clear.a = radius > 0 ? (byte)0 : dark.a;
        for (var i = 0; i < Segments; i++)
        {
            var (sin, cos) = MathF.SinCos(i * MathF.Tau / Segments);
            _nightVertices[i] = Corner(x + cos * (radius - edge), y + sin * (radius - edge), clear);
            _nightVertices[Segments + i] = Corner(x + cos * (radius + edge), y + sin * (radius + edge), dark);
            _nightVertices[2 * Segments + i] = Corner(x + cos * far, y + sin * far, dark);
        }
        var mesh = context.Allocate(_nightVertices.Length, _nightIndices.Length, null);
        mesh.SetAllVertices(_nightVertices);
        mesh.SetAllIndices(_nightIndices);
    }
}
