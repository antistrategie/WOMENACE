using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityEngine;
using UnityEngine.UIElements;

namespace WOMENACE.Code;

// Draws what is in the air into one element, all of it from one sheet and so in one go.
internal sealed class RhythmAirLayer
{
    // The mesh grows by this many quads at a time. What is left over has no size and is not seen.
    private const int Step = 32;

    private readonly VisualElement _element;
    private readonly Texture2D _sheet;
    private readonly List<RhythmAir.Quad> _quads = new();
    private Il2CppStructArray<Vertex> _vertices;
    private Il2CppStructArray<ushort> _indices;
    private int _room;
    private bool _drawn;

    internal List<RhythmAir.Quad> Quads => _quads;

    internal RhythmAirLayer(VisualElement element, Texture2D sheet)
    {
        _element = element;
        _sheet = sheet;
        RhythmMesh.Draw(element, Paint);
    }

    // After the quads have been changed. The last of them has to be taken away as well.
    internal void Draw()
    {
        var some = _quads.Count > 0;
        if (some || _drawn)
            _element.MarkDirtyRepaint();
        _drawn = some;
    }

    private void MakeRoom()
    {
        var room = (_quads.Count + Step - 1) / Step * Step;
        // It is kept as large as it has been, or a burst would make it again on every few frames.
        if (room <= _room)
            return;
        _room = room;
        _vertices = new Il2CppStructArray<Vertex>(room * 4);
        _indices = new Il2CppStructArray<ushort>(room * 6);
        for (var i = 0; i < room; i++)
            RhythmMesh.Turn(_indices.AsSpan(), i * 6, i * 4, i * 4 + 1, i * 4 + 2, i * 4 + 3);
    }

    private void Paint(MeshGenerationContext context)
    {
        if (_quads.Count == 0 || _sheet == null)
            return;
        MakeRoom();
        var mesh = context.Allocate(_room * 4, _room * 6, _sheet);
        // Where the panel has put the sheet, if it has packed it with others.
        var region = mesh.uvRegion;
        // Taken once, because the array asks the engine for its place each time it is written to.
        Span<Vertex> vertices = _vertices.AsSpan();
        for (var i = 0; i < _quads.Count; i++)
        {
            var quad = _quads[i];
            var cell = RhythmAir.Cells[(int)quad.Cell];
            var (sin, cos) = MathF.SinCos(quad.Angle);
            var tint = new Color32
            {
                r = (byte)Math.Clamp(quad.Colour.X, 0f, 255f),
                g = (byte)Math.Clamp(quad.Colour.Y, 0f, 255f),
                b = (byte)Math.Clamp(quad.Colour.Z, 0f, 255f),
                a = (byte)Math.Clamp(quad.Alpha * 255f, 0f, 255f),
            };
            // Clockwise from the top left.
            for (var j = 0; j < 4; j++)
            {
                float across = j is 1 or 2 ? 1f : 0f, down = j >= 2 ? 1f : 0f;
                float x = (across - 0.5f) * quad.Size.X, y = (down - 0.5f) * quad.Size.Y;
                var vertex = new Vertex { tint = tint };
                vertex.position.x = quad.At.X + x * cos - y * sin;
                vertex.position.y = quad.At.Y + x * sin + y * cos;
                vertex.position.z = RhythmMesh.Near;
                vertex.uv.x = region.m_XMin + (cell.X + across * cell.Z) * region.m_Width;
                vertex.uv.y = region.m_YMin + (1f - cell.Y - down * cell.W) * region.m_Height;
                vertices[i * 4 + j] = vertex;
            }
        }
        vertices[(_quads.Count * 4)..].Clear();
        mesh.SetAllVertices(_vertices);
        mesh.SetAllIndices(_indices);
    }
}
