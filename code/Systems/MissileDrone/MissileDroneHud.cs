using Jiangyu.Game.Ui;
using Jiangyu.Sdk;
using Il2CppMenace.PlayerSettings;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;
using MouseButton = UnityEngine.InputSystem.LowLevel.MouseButton;
using NVector3 = System.Numerics.Vector3;
using Visibility = UnityEngine.UIElements.Visibility;

namespace WOMENACE.Code;

// GFL2's missile display (UI/missile_drone) over the drone's camera or the missile's.
internal sealed class MissileDroneHud
{
    private const string Text = "WOMENACE::ui/missile_drone/";
    // The top scale turns with the view, and repeats at each of its long marks.
    private const float AxisWidth = 1103f;
    private const float AxisRepeat = 64.1f;
    private const float AxisDegrees = 10f;
    private const float RulerHeight = 300f;
    private const float FullAltitude = MissileDroneViewSystem.DroneHeight * 1.1f;
    // Marks past the picture's edge wait on it, clear of the bars, the rulers and the control panel.
    private const float EdgeSide = 74f;
    private const float EdgeTop = 76f;
    private const float EdgeBottom = 72f;
    private const float PanelWidth = 270f;
    private const float PanelHeight = 235f;

    private VisualElement _root;
    private VisualElement _canvas;
    private VisualElement _marksLayer;
    private VisualElement _axis;
    private VisualElement _zoomCaret;
    private VisualElement _altitudeCaret;
    private VisualElement _controls;
    private Label _heading;
    private Label _grid;
    private Label _altitude;
    private Label _zoom;
    private Label _optics;
    private Label _mode;
    private Label _rounds;
    private Label _warning;
    private Label _hint;
    private readonly MarkPool _enemies = new("");
    private readonly MarkPool _friends = new("wm-md-friend");
    private float _width;
    private float _scale;

    internal bool Open(ModContext context, Key fire, Key mode, Key optics)
    {
        _root = FalconerHud.Open(context, "missile_drone/drone", "missile drone");
        if (_root == null)
            return false;
        _canvas = FalconerHud.Find(_root, "wm-md-canvas");
        _marksLayer = FalconerHud.Find(_root, "wm-md-marks");
        _axis = FalconerHud.Find(_root, "wm-md-axis");
        _zoomCaret = FalconerHud.Find(_root, "wm-md-zoom-caret");
        _altitudeCaret = FalconerHud.Find(_root, "wm-md-altitude-caret");
        _controls = FalconerHud.Find(_root, "wm-md-controls");
        _heading = FalconerHud.Find<Label>(_root, "wm-md-heading");
        _grid = FalconerHud.Find<Label>(_root, "wm-md-grid");
        _altitude = FalconerHud.Find<Label>(_root, "wm-md-altitude");
        _zoom = FalconerHud.Find<Label>(_root, "wm-md-zoom");
        _optics = FalconerHud.Find<Label>(_root, "wm-md-optics");
        _mode = FalconerHud.Find<Label>(_root, "wm-md-mode");
        _rounds = FalconerHud.Find<Label>(_root, "wm-md-rounds");
        _warning = FalconerHud.Find<Label>(_root, "wm-md-warning");
        _hint = FalconerHud.Find<Label>(_root, "wm-md-hint");
        // Hidden until the first layout pass has sized it, so it never shows at the wrong size.
        _canvas.style.visibility = Visibility.Hidden;

        FalconerHud.SetText(_root, "wm-md-fire-key", $"{VanillaBinds.Label(fire)} / {KeyBinding.GetMouseButtonName(MouseButton.Left).ToUpperInvariant()}");
        FalconerHud.SetText(_root, "wm-md-mode-key", VanillaBinds.Label(mode));
        FalconerHud.SetText(_root, "wm-md-optics-key", VanillaBinds.Label(optics));
        FalconerHud.SetText(_root, "wm-md-exit-key", VanillaBinds.Label(KeyBindPlayerSetting.Back));
        return true;
    }

    internal void Close()
    {
        _root?.RemoveFromHierarchy();
        _root = null;
        _enemies.Clear();
        _friends.Clear();
        _width = 0f;
        _scale = 0f;
    }

    // Off for the launch cutscene, which GFL2 plays without its display.
    internal void Show(bool shown) => Display(_root, shown);

    internal void ShowControls(bool shown) => Display(_controls, shown);

    internal void Fit()
    {
        if (!FalconerHud.Fit(_root, _canvas, ref _width, ref _scale))
            return;
        _canvas.style.visibility = Visibility.Visible;
    }

    internal void SetState(bool guided, bool thermal, int rounds)
    {
        Write(_mode, guided ? Locale.Text(Text + "guided", "GUIDED") : Locale.Text(Text + "manual", "MANUAL"));
        Write(_optics, thermal ? Locale.Text(Text + "thermal", "THERMAL") : Locale.Text(Text + "normal", "NORMAL"));
        Write(_rounds, $"× {rounds}");
    }

    internal void SetHint(string text) => Write(_hint, text);

    internal void SetWarning(int friends)
        => Write(_warning, friends == 0 ? "" : $"{Locale.Text(Text + "danger-close", "FRIENDLIES IN BLAST AREA")}: {friends}");

    // zoom from 0, the widest, to 1.
    internal void SetReadings(float heading, string grid, float altitude, string zoomText, float zoom)
    {
        Write(_heading, $"HDG {(int)MathF.Round(heading) % 360:000}");
        Write(_grid, $"GRID {grid}");
        Write(_altitude, $"ALT {altitude:0} M");
        Write(_zoom, zoomText);
        _axis.style.left = (592f - AxisWidth) * 0.5f - heading % AxisDegrees / AxisDegrees * AxisRepeat;
        _zoomCaret.style.top = (1f - zoom) * RulerHeight - 5f;
        _altitudeCaret.style.top = (1f - Math.Clamp(altitude / FullAltitude, 0f, 1f)) * RulerHeight - 5f;
    }

    internal void BeginMarks()
    {
        _enemies.Begin();
        _friends.Begin();
    }

    internal void EndMarks()
    {
        _enemies.End();
        _friends.End();
    }

    // Corners round a unit. One outside the picture is held small at its edge, so the player sees
    // which way every enemy on the map lies.
    internal void Mark(Camera camera, NVector3 at, bool friend, bool hold)
    {
        if (_scale <= 0f || _width <= 0f)
            return;
        var screen = camera.WorldToScreenPoint(new Vector3(at.X, at.Y + 1.2f, at.Z));
        var (wide, high) = ((float)Screen.width, (float)Screen.height);
        if (screen.z <= 0.1f)
        {
            // Behind the camera a point comes out mirrored through the middle of the screen.
            if (!hold)
                return;
            screen = new Vector3(wide * 0.5f + (wide * 0.5f - screen.x) * 100f, high * 0.5f + (high * 0.5f - screen.y) * 100f, 0f);
        }
        if (!FalconerHud.ScreenToCanvas(_root, _scale, screen.x, screen.y, out var x, out var y))
            return;
        var bottom = FalconerHud.CanvasHeight - (Math.Clamp(x, EdgeSide, _width - EdgeSide) > _width - PanelWidth ? PanelHeight : EdgeBottom);
        var inside = screen.z > 0.1f && x > EdgeSide && x < _width - EdgeSide && y > EdgeTop && y < bottom;
        var half = 7f;
        if (inside)
            half = Math.Clamp(2f * FalconerHud.CanvasHeight * 0.5f / (MathF.Tan(camera.fieldOfView * MathF.PI / 360f) * screen.z), 9f, 60f);
        else if (!hold)
            return;
        else
        {
            x = Math.Clamp(x, EdgeSide, _width - EdgeSide);
            y = Math.Clamp(y, EdgeTop, bottom);
        }
        (friend ? _friends : _enemies).Next(_marksLayer).Place(x, y, half, half, MathF.Max(3f, half * 0.4f), 2f);
    }

    private static void Display(VisualElement element, bool shown)
    {
        if (element != null)
            element.style.display = shown ? DisplayStyle.Flex : DisplayStyle.None;
    }

    private static void Write(Label label, string text)
    {
        if (label != null && label.text != text)
            label.text = text;
    }

    // The boxes of one side, kept from frame to frame.
    private sealed class MarkPool
    {
        private readonly string _class;
        private readonly List<FalconerHud.CornerBox> _boxes = new();
        private int _used;

        internal MarkPool(string extraClass) => _class = extraClass;

        internal void Begin() => _used = 0;

        internal void Clear() => _boxes.Clear();

        internal void End()
        {
            for (var i = _used; i < _boxes.Count; i++)
                _boxes[i].Show(false);
        }

        internal FalconerHud.CornerBox Next(VisualElement layer)
        {
            if (_used == _boxes.Count)
            {
                var made = new FalconerHud.CornerBox(layer, "wm-md-mark");
                for (var i = 0; _class.Length > 0 && i < made.Root.childCount; i++)
                    made.Root.ElementAt(i).AddToClassList(_class);
                _boxes.Add(made);
            }
            var box = _boxes[_used++];
            box.Show(true);
            return box;
        }
    }
}
