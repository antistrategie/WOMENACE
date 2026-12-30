using Il2CppInterop.Runtime;
using UnityEngine;
using UnityEngine.UIElements;

namespace WOMENACE.Code;

// What the pieces of the rhythm game that draw themselves have in common.
internal static class RhythmMesh
{
    // How far back the panel has everything. It is kept, or the engine would be asked for it with every vertex.
    internal static readonly float Near = Vertex.nearZ;

    internal static void Draw(VisualElement element, Action<MeshGenerationContext> paint)
        => element.generateVisualContent += DelegateSupport.ConvertDelegate<Il2CppSystem.Action<MeshGenerationContext>>(paint);

    internal static Vertex Corner(float x, float y, Color32 colour)
    {
        var vertex = new Vertex { tint = colour };
        vertex.position.x = x;
        vertex.position.y = y;
        vertex.position.z = Near;
        return vertex;
    }

    // The two triangles of a box, whose corners are given clockwise.
    internal static void Turn(Span<ushort> indices, int at, int a, int b, int c, int d)
    {
        indices[at] = indices[at + 5] = (ushort)a;
        indices[at + 1] = (ushort)b;
        indices[at + 2] = indices[at + 3] = (ushort)c;
        indices[at + 4] = (ushort)d;
    }
}
