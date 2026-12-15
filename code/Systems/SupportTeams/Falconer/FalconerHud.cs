using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes;
using Il2CppMenace.UI;
using Jiangyu.Game.Ui;
using Jiangyu.Sdk;
using UnityEngine;
using UnityEngine.UIElements;

namespace WOMENACE.Code;

// What Team Falconer's two drone views share. Each view's UXML (UI/falconer) lays out on a canvas
// 720 units tall that is scaled to the screen, so the stylesheet's sizes are the same share of the
// screen at any resolution, and the canvas is as wide as the screen's aspect makes it.
internal static class FalconerHud
{
    internal const float CanvasHeight = 720f;

    // The view's tree, filling the Dialogs layer, its labels translated. Null when there is no
    // layer to draw on or the UXML is missing, which the caller treats as the view failing to open.
    internal static VisualElement Open(ModContext context, string path, string log)
    {
        var manager = UIManager.Get();
        var host = manager?.GetLayer(PermanentUILayers.Dialogs) ?? manager?.GetPermanentLayersRoot();
        if (host == null)
        {
            context.Log.Warn($"{log}: no UI layer to draw on");
            return null;
        }
        var tree = context.Assets.Load<VisualTreeAsset>(path);
        if (tree == null)
        {
            context.Log.Warn($"{log}: uxml '{path}' is not in the mod bundles");
            return null;
        }
        // The stylesheet brings the view's fonts, which are read before any label draws with them.
        FontWarmupSystem.WarmLoaded();
        var container = tree.Instantiate();
        container.pickingMode = PickingMode.Ignore;
        container.style.position = Position.Absolute;
        container.style.left = 0f;
        container.style.top = 0f;
        container.style.right = 0f;
        container.style.bottom = 0f;
        UI.Localise(container);
        host.Add(container);
        return container;
    }

    internal static T Find<T>(VisualElement root, string name) where T : Il2CppObjectBase
        => UI.Find(root, UiSelector.Name(name))?.TryCast<T>();

    internal static VisualElement Find(VisualElement root, string name) => UI.Find(root, UiSelector.Name(name));

    internal static void SetText(VisualElement root, string name, string text)
    {
        var label = Find<Label>(root, name);
        if (label != null)
            label.text = text;
    }

    internal static void OnClick(VisualElement root, string name, Action action)
    {
        var button = Find<Button>(root, name);
        if (button != null)
            button.clickable.clicked += action;
    }

    // Steering by dragging anywhere in the view, through a catcher under everything else.
    internal static void OnDrag(VisualElement catcher, Action<bool> dragging)
    {
        if (catcher == null)
            return;
        catcher.RegisterCallback(DelegateSupport.ConvertDelegate<EventCallback<PointerDownEvent>>(
            (Action<PointerDownEvent>)(evt =>
            {
                dragging(true);
                evt.StopPropagation();
            })));
        catcher.RegisterCallback(DelegateSupport.ConvertDelegate<EventCallback<PointerUpEvent>>(
            (Action<PointerUpEvent>)(evt =>
            {
                dragging(false);
                evt.StopPropagation();
            })));
        catcher.RegisterCallback(DelegateSupport.ConvertDelegate<EventCallback<PointerLeaveEvent>>(
            (Action<PointerLeaveEvent>)(_ => dragging(false))));
    }

    // Scales the canvas to the screen's height and widens it to the screen's aspect. True when the
    // size changed since the last call, whose width and scale the caller keeps.
    internal static bool Fit(VisualElement root, VisualElement canvas, ref float width, ref float scale)
    {
        if (root == null || canvas == null)
            return false;
        var rect = root.layout;
        if (!(rect.height > 1f) || !(rect.width > 1f))
            return false;
        var k = rect.height / CanvasHeight;
        var w = rect.width / k;
        if (MathF.Abs(w - width) < 0.5f && MathF.Abs(k - scale) < 0.0005f)
            return false;
        width = w;
        scale = k;
        canvas.style.width = w;
        canvas.style.scale = new Scale(new Vector3(k, k, 1f));
        return true;
    }

    // A screen point on the canvas, or false when it is behind the camera.
    internal static bool ToCanvas(Camera camera, VisualElement root, float scale, Vector3 world, out float x, out float y, out float depth)
    {
        x = y = 0f;
        var screen = camera.WorldToScreenPoint(world);
        depth = screen.z;
        return screen.z > 0.1f && ScreenToCanvas(root, scale, screen.x, screen.y, out x, out y);
    }

    // A screen point, in pixels up from the bottom left as the camera gives them, on the canvas.
    internal static bool ScreenToCanvas(VisualElement root, float scale, float screenX, float screenY, out float x, out float y)
    {
        x = y = 0f;
        if (root?.panel == null || scale <= 0f)
            return false;
        var panel = RuntimePanelUtils.ScreenToPanel(root.panel, new Vector2(screenX, Screen.height - screenY));
        x = panel.x / scale;
        y = panel.y / scale;
        return true;
    }

    // An element moved under another parent, for a legend that sits in the side bars when they have
    // room for it and along a strip at the foot when they do not.
    internal static void MoveTo(VisualElement element, VisualElement parent)
    {
        if (element == null || parent == null || element.parent?.Pointer == parent.Pointer)
            return;
        element.RemoveFromHierarchy();
        parent.Add(element);
    }

    // Four corners of a box, drawn as eight strokes of the stylesheet's stroke class.
    internal sealed class CornerBox
    {
        private readonly VisualElement[] _strokes = new VisualElement[8];
        internal readonly VisualElement Root;

        internal CornerBox(VisualElement parent, string strokeClass)
        {
            Root = new VisualElement { pickingMode = PickingMode.Ignore };
            Root.style.position = Position.Absolute;
            Root.style.width = 0f;
            Root.style.height = 0f;
            for (var i = 0; i < _strokes.Length; i++)
            {
                var stroke = new VisualElement { pickingMode = PickingMode.Ignore };
                stroke.AddToClassList(strokeClass);
                Root.Add(stroke);
                _strokes[i] = stroke;
            }
            parent.Add(Root);
        }

        internal void Show(bool shown) => Root.style.display = shown ? DisplayStyle.Flex : DisplayStyle.None;

        // Centred on (x, y), its arms and thickness counting the strokes' edges.
        internal void Place(float x, float y, float halfWidth, float halfHeight, float arm, float thickness)
        {
            Root.style.left = x;
            Root.style.top = y;
            var left = -halfWidth;
            var top = -halfHeight;
            var right = halfWidth - thickness;
            var bottom = halfHeight - thickness;
            Set(0, left, top, arm, thickness);
            Set(1, left, top, thickness, arm);
            Set(2, halfWidth - arm, top, arm, thickness);
            Set(3, right, top, thickness, arm);
            Set(4, left, bottom, arm, thickness);
            Set(5, left, halfHeight - arm, thickness, arm);
            Set(6, halfWidth - arm, bottom, arm, thickness);
            Set(7, right, halfHeight - arm, thickness, arm);
        }

        private void Set(int i, float left, float top, float width, float height)
        {
            var s = _strokes[i].style;
            s.left = left;
            s.top = top;
            s.width = width;
            s.height = height;
        }
    }
}
