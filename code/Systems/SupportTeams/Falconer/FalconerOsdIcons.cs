using Il2CppInterop.Runtime;
using UnityEngine;
using UnityEngine.UIElements;

namespace WOMENACE.Code;

// The FPV display's icon glyphs, drawn as a flight controller's display font draws them: white
// strokes in a black edge. Each is laid out on a cell 24 wide and 36 tall, scaled to its element.
internal static class FalconerOsdIcons
{
    private const float CellWidth = 24f;
    private const float CellHeight = 36f;
    private const float EdgeWidth = 6f;
    private const float StrokeWidth = 2.5f;
    private const float FillEdgeWidth = 2.5f;

    private static readonly Color Ink = new(1f, 1f, 1f, 1f);
    private static readonly Color Edge = new(0f, 0f, 0f, 1f);

    // A battery filled to its charge, read when the element repaints.
    internal static void Battery(VisualElement element, Func<float> charge) => Paint(element, (p, c) =>
    {
        Outlined(p, c, () => Path(p, c, true, (9, 3), (15, 3), (15, 7), (19, 7), (19, 33), (5, 33), (5, 7), (9, 7)));
        var height = 22f * Math.Clamp(charge(), 0f, 1f);
        if (height <= 0f)
            return;
        p.BeginPath();
        Path(p, c, true, (8.5f, 31f - height), (15.5f, 31f - height), (15.5f, 31f), (8.5f, 31f));
        p.fillColor = Ink;
        p.Fill(FillRule.NonZero);
    });

    internal static void Altitude(VisualElement element) => Paint(element, (p, c) => Outlined(p, c, () =>
    {
        Path(p, c, false, (12, 26), (12, 6));
        Path(p, c, false, (6, 12), (12, 6), (18, 12));
        Path(p, c, false, (4, 31), (20, 31));
    }));

    // Points up, so the element's rotation is the bearing it shows.
    internal static void Arrow(VisualElement element) => Paint(element, (p, c) =>
    {
        p.lineJoin = LineJoin.Round;
        p.BeginPath();
        Path(p, c, true, (12, 5), (20, 17), (15, 17), (15, 31), (9, 31), (9, 17), (4, 17));
        p.fillColor = Ink;
        p.Fill(FillRule.NonZero);
        p.strokeColor = Edge;
        p.lineWidth = FillEdgeWidth * c.Scale;
        p.Stroke();
    });

    internal static void Stopwatch(VisualElement element) => Paint(element, (p, c) => Outlined(p, c, () =>
    {
        p.MoveTo(c.At(21, 20));
        p.Arc(c.At(12, 20), 9f * c.Scale, new Angle(0f, AngleUnit.Degree), new Angle(360f, AngleUnit.Degree), ArcDirection.Clockwise);
        Path(p, c, false, (10, 6), (14, 6));
        Path(p, c, false, (12, 6), (12, 11));
        Path(p, c, false, (12, 20), (16, 16));
    }));

    private static void Paint(VisualElement element, Action<Painter2D, Cell> draw)
    {
        if (element == null)
            return;
        element.generateVisualContent += DelegateSupport.ConvertDelegate<Il2CppSystem.Action<MeshGenerationContext>>(
            (Action<MeshGenerationContext>)(context => draw(context.painter2D, Cell.Of(element.contentRect))));
    }

    // The path built twice, once wide in black and once narrow in white over it.
    private static void Outlined(Painter2D p, Cell c, Action build)
    {
        p.lineJoin = LineJoin.Round;
        p.lineCap = LineCap.Round;
        p.strokeColor = Edge;
        p.lineWidth = EdgeWidth * c.Scale;
        p.BeginPath();
        build();
        p.Stroke();
        p.strokeColor = Ink;
        p.lineWidth = StrokeWidth * c.Scale;
        p.BeginPath();
        build();
        p.Stroke();
    }

    // One subpath of the path being built.
    private static void Path(Painter2D p, Cell c, bool closed, params (float X, float Y)[] points)
    {
        p.MoveTo(c.At(points[0].X, points[0].Y));
        for (var i = 1; i < points.Length; i++)
            p.LineTo(c.At(points[i].X, points[i].Y));
        if (closed)
            p.ClosePath();
    }

    private readonly struct Cell
    {
        private readonly float _left;
        private readonly float _top;
        internal readonly float Scale;

        private Cell(float left, float top, float scale)
        {
            _left = left;
            _top = top;
            Scale = scale;
        }

        // Fitted to the element's height and centred across its width.
        internal static Cell Of(Rect rect)
        {
            var scale = rect.height / CellHeight;
            return new Cell(rect.x + (rect.width - CellWidth * scale) * 0.5f, rect.y, scale);
        }

        internal Vector2 At(float x, float y) => new(_left + x * Scale, _top + y * Scale);
    }
}
