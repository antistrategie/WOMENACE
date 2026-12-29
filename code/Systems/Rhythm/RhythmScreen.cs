using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Jiangyu.Game.Ui;
using Jiangyu.Sdk;
using UnityEngine;
using UnityEngine.UIElements;

namespace WOMENACE.Code;

// The screen at the back of the stage. During a song it shows the cover on one side of the lanes and
// bars that follow the music on both, the bass beside the lanes and the treble at the edges. The
// song's name and the player's accuracy are over it, in the field's own layer. It is dark whenever
// nothing is played on the stage, and for a player who has turned it off.
internal sealed class RhythmScreen
{
    // In panel units: the middle of the lanes from the screen's left edge, and how far from it the
    // first bar stands, which clears the frame round the lanes.
    private const float Middle = 522f, Clear = 200f;
    private const float Pitch = 19.2f, BarWidth = 15f, RowPitch = 11f, CellHeight = 8f, Foot = 8f;
    // How many cells a bar has at its highest: under the song's name, and under the accuracy.
    private const int LeftRows = 9, RightRows = 24;
    private const float Weave = 8f, Thread = 1.4f;
    // How much of its colour a cell has when it is off.
    private const float Unlit = 0.06f, Lit = 0.94f, Glint = 0.4f;
    // The share of its brightness the screen has when the stage's lamps are down.
    private const double Dim = 0.6;
    // A bar goes up at once and comes down slowly, in its whole height a second.
    private const double Rise = 45, Fall = 1.8;
    private const double PaintSeconds = 1 / 60.0;

    private readonly ModContext _context;
    private readonly VisualElement _back, _bars, _cover, _dark;
    private Il2CppStructArray<Vertex> _vertices;
    private Il2CppStructArray<ushort> _indices;
    private RhythmSong _song;
    private RhythmScreenData _data;
    private double[] _levels = Array.Empty<double>();
    private double _power, _painted;

    internal RhythmScreen(ModContext context, Func<string, VisualElement> find)
    {
        _context = context;
        _back = find("screen-back");
        _bars = find("screen-bars");
        _cover = find("screen-cover");
        _dark = find("screen-dark");
        Draw(_back, PaintBack);
        Draw(_bars, PaintBars);
    }

    // How far the screen is on, 0 to 1.
    internal double Power => _power;

    private static void Draw(VisualElement element, Action<MeshGenerationContext> paint)
        => element.generateVisualContent += DelegateSupport.ConvertDelegate<Il2CppSystem.Action<MeshGenerationContext>>(paint);

    internal void Show(RhythmSong song)
    {
        if (song == _song)
            return;
        _song = song;
        _data = RhythmSongs.LoadScreen(song);
        _levels = new double[_data.Bars];
        if (RhythmSongList.Cover(_context, song) is { } cover)
            _cover.style.backgroundImage = new StyleBackground(cover);
        var grey = _data.Cover / 255f;
        _cover.style.unityBackgroundImageTintColor = new Color { r = grey, g = grey, b = grey, a = 1f };
        _back.MarkDirtyRepaint();
        _bars.MarkDirtyRepaint();
    }

    // Goes dark at once.
    internal void Cut()
    {
        _power = 0;
        Array.Clear(_levels);
        RhythmBackdrop.SetOpacity(_dark, 1);
    }

    // Milliseconds is where the song is, and NaN when it is stopped. Lit is how far the stage's lamps
    // are up and pulse the beat, both 0 to 1.
    internal void Tick(bool on, double milliseconds, double pulse, double lit, double now, double step)
    {
        on &= _data != null && PlayerSettingsSystem.RhythmStageScreen;
        _power += ((on ? 1 : 0) - _power) * (1 - Math.Exp(-step * 6));
        // The panel blends in linear light, so what is left of the brightness is given as light.
        RhythmBackdrop.SetOpacity(_dark, 1 - Math.Pow(_power * (Dim + (1 - Dim) * lit), 2.2));
        if (_data == null || _power < 0.01)
            return;
        for (var i = 0; i < _levels.Length; i++)
        {
            var level = _data.Level(i, milliseconds);
            _levels[i] = level > _levels[i]
                ? _levels[i] + (level - _levels[i]) * (1 - Math.Exp(-step * Rise))
                : Math.Max(level, _levels[i] - step * Fall);
        }
        RhythmField.SetScale(_cover, (float)(1 + 0.02 * pulse));
        // A song runs far faster than bars need to be seen to move.
        if (now - _painted < PaintSeconds)
            return;
        _painted = now;
        _bars.MarkDirtyRepaint();
    }

    private static Color32 Solid(System.Numerics.Vector3 colour, byte alpha = 255)
        => new() { r = (byte)colour.X, g = (byte)colour.Y, b = (byte)colour.Z, a = alpha };

    private static Vertex Corner(float x, float y, Color32 colour)
    {
        var vertex = new Vertex { tint = colour };
        vertex.position.x = x;
        vertex.position.y = y;
        vertex.position.z = Vertex.nearZ;
        return vertex;
    }

    private static void Box(Il2CppStructArray<Vertex> vertices, Il2CppStructArray<ushort> indices, int firstVertex, int firstIndex,
        float x, float y, float width, float height, Color32 colour)
    {
        vertices[firstVertex] = Corner(x, y, colour);
        vertices[firstVertex + 1] = Corner(x + width, y, colour);
        vertices[firstVertex + 2] = Corner(x + width, y + height, colour);
        vertices[firstVertex + 3] = Corner(x, y + height, colour);
        Turn(indices, firstIndex, firstVertex, firstVertex + 1, firstVertex + 2, firstVertex + 3);
    }

    // The two triangles of a box, whose corners are given clockwise.
    private static void Turn(Il2CppStructArray<ushort> indices, int at, int a, int b, int c, int d)
    {
        indices[at] = indices[at + 5] = (ushort)a;
        indices[at + 1] = (ushort)b;
        indices[at + 2] = indices[at + 3] = (ushort)c;
        indices[at + 4] = (ushort)d;
    }

    // The song's colours, blended from corner to corner, with the dark threads between the lamps.
    private void PaintBack(MeshGenerationContext context)
    {
        var rect = _back.contentRect;
        if (_data == null || !(rect.width > 0 && rect.height > 0))
            return;
        int wide = _data.Across, high = _data.Down;
        int columns = (int)(rect.width / Weave), rows = (int)(rect.height / Weave);
        int vertexCount = wide * high + (columns + rows) * 4, indexCount = ((wide - 1) * (high - 1) + columns + rows) * 6;
        var vertices = new Il2CppStructArray<Vertex>(vertexCount);
        var indices = new Il2CppStructArray<ushort>(indexCount);
        for (var y = 0; y < high; y++)
            for (var x = 0; x < wide; x++)
                vertices[y * wide + x] = Corner(rect.width * x / (wide - 1), rect.height * y / (high - 1), Solid(_data.Colour(x, y)));
        var index = 0;
        for (var y = 0; y < high - 1; y++)
            for (var x = 0; x < wide - 1; x++, index += 6)
            {
                var corner = y * wide + x;
                Turn(indices, index, corner, corner + 1, corner + wide + 1, corner + wide);
            }
        var vertex = wide * high;
        var thread = new Color32 { a = 107 };
        for (var i = 0; i < columns; i++, vertex += 4, index += 6)
            Box(vertices, indices, vertex, index, i * Weave, 0, Thread, rect.height, thread);
        for (var i = 0; i < rows; i++, vertex += 4, index += 6)
            Box(vertices, indices, vertex, index, 0, i * Weave, rect.width, Thread, thread);
        var mesh = context.Allocate(vertexCount, indexCount, null);
        mesh.SetAllVertices(vertices);
        mesh.SetAllIndices(indices);
    }

    // Every cell of every bar, lit or not. A cell is a solid colour, mixed here with what is behind it,
    // because a faint one laid over the dark would come out far brighter in linear light.
    private void PaintBars(MeshGenerationContext context)
    {
        var rect = _bars.contentRect;
        if (_data == null || !(rect.width > 0 && rect.height > 0))
            return;
        var cells = _levels.Length * (LeftRows + RightRows);
        if (_vertices == null || _vertices.Length != cells * 4)
        {
            _vertices = new Il2CppStructArray<Vertex>(cells * 4);
            _indices = new Il2CppStructArray<ushort>(cells * 6);
        }
        var colour = new System.Numerics.Vector3(_song.Colour.Red, _song.Colour.Green, _song.Colour.Blue);
        var white = new System.Numerics.Vector3(255f);
        var cell = 0;
        foreach (var left in new[] { true, false })
        {
            var rows = left ? LeftRows : RightRows;
            for (var bar = 0; bar < _levels.Length; bar++)
            {
                var away = Clear + bar * Pitch;
                var x = left ? Middle - away - BarWidth : Middle + away;
                // The lowest cell is always lit, so the bars can be seen to be there when it is quiet.
                var height = Math.Max(1f, (float)_levels[bar] * rows);
                for (var row = 0; row < rows; row++, cell++)
                {
                    var y = rect.height - Foot - row * RowPitch - CellHeight;
                    var lit = Math.Clamp(height - row, 0f, 1f);
                    var top = Math.Max(0f, 1f - Math.Abs(row + 1 - height));
                    var lamp = System.Numerics.Vector3.Lerp(colour * (0.6f + 0.3f * row / rows), white, Glint * top);
                    var behind = _data.ColourAt((x + BarWidth / 2) / rect.width, (y + CellHeight / 2) / rect.height);
                    var shown = System.Numerics.Vector3.Lerp(System.Numerics.Vector3.Lerp(behind, colour, Unlit), lamp, Lit * lit);
                    Box(_vertices, _indices, cell * 4, cell * 6, x, y, BarWidth, CellHeight, Solid(shown));
                }
            }
        }
        var mesh = context.Allocate(cells * 4, cells * 6, null);
        mesh.SetAllVertices(_vertices);
        mesh.SetAllIndices(_indices);
    }
}
