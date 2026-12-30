using Il2CppInterop.Runtime;
using Il2CppMenace.UI.Tactical;
using Jiangyu.Game;
using Jiangyu.Game.Audio;
using Jiangyu.Game.Ui;
using Jiangyu.Game.Ui.Components;
using Jiangyu.Sdk;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.UIElements;

namespace WOMENACE.Code;

// A panel of choices over a button of the skill bar, drawn as the HUD's Objectives panel is: a row for
// each choice, with its number key, icon, name and a note. The one in force is marked in gold, and one
// that cannot be made is greyed and refuses a pick. A row is picked by a click or its number key. Its
// owner closes it on a choice, on the same button again, on Esc and when another unit is selected.
internal sealed class SkillBarPanel
{
    // Bad is a note in red. An aside stands before the note, in a column of its own.
    internal readonly record struct Row(string Title, Sprite Icon, string Note, bool Bad, bool Chosen, bool Enabled, Action Pick, Func<Tooltip> Tip,
        string Aside = null);

    private const float RowHeight = 26f;
    // Wide enough for any note that has an aside, so the asides end at one line.
    private const float NoteWidth = 34f;

    // The Objectives panel's colours and the skill bar's uses colour, sampled from the HUD. The ground
    // shows through less than it does there, since a panel here can stand over lit sand.
    private static readonly Color Backdrop = new(16f / 255f, 15f / 255f, 13f / 255f, 0.95f);
    private static readonly Color Frame = new(110f / 255f, 116f / 255f, 100f / 255f);
    private static readonly Color FrameLight = new(224f / 255f, 223f / 255f, 222f / 255f, 0.55f);
    private static readonly Color TitleColour = new(152f / 255f, 157f / 255f, 148f / 255f);
    private static readonly Color NameColour = new(250f / 255f, 250f / 255f, 249f / 255f);
    private static readonly Color Chosen = new(217f / 255f, 183f / 255f, 104f / 255f);
    private static readonly Color ChosenWash = new(217f / 255f, 183f / 255f, 104f / 255f, 0.1f);
    private static readonly Color HoverWash = new(1f, 1f, 1f, 0.06f);
    private static readonly Color NoteColour = new(130f / 255f, 157f / 255f, 170f / 255f);
    private static readonly Color BadColour = new(184f / 255f, 72f / 255f, 65f / 255f);
    private static readonly Color KeyEdge = new(74f / 255f, 74f / 255f, 68f / 255f);

    private readonly string _name;
    private VisualElement _root;
    // What each row's number key does, in row order from 1.
    private readonly List<Action> _picks = new();
    // The number key that picked a row, until it is let go.
    private KeyControl _heldKey;

    internal SkillBarPanel(string name) => _name = name;

    public bool IsOpen => _root != null && _root.panel != null;

    internal static SkillBar Bar()
        => MissionHud.Screen()?.GetSkillBar();

    // Opens over an element of the bar.
    public void Open(ModContext context, VisualElement anchor, string title, IEnumerable<Row> rows)
    {
        Close();
        var parent = anchor?.parent;
        if (parent == null)
        {
            context.Log.Warn($"{_name}: nothing on the skill bar to open the panel over");
            return;
        }
        _root = Build(title, rows);
        MissionHud.UseFont(_root);
        parent.Add(_root);
        var x = anchor.layout.x;
        _root.style.left = new StyleLength(float.IsNaN(x) ? 0f : x);
        context.Coroutines.Start(WatchKeys(_root));
        Sound.Click();
    }

    public void Close()
    {
        if (_root == null)
            return;
        try { _root.RemoveFromHierarchy(); }
        catch { }
        _root = null;
        _picks.Clear();
    }

    // The scene took the panel with it.
    public void Forget()
    {
        _root = null;
        _heldKey = null;
        _picks.Clear();
    }

    // Whether a number key is the panel's this frame: one that picks a row while the panel is
    // open, or the key that picked one until it is let go. Vanilla's skill hotkeys share these
    // keys, and its handler is skipped for them whether it acts on the key going down or coming
    // up. A row is picked once, as its key goes down.
    public bool TakeKey()
    {
        var keyboard = Keyboard.current;
        if (keyboard == null)
            return false;
        if (_heldKey != null)
        {
            if (_heldKey.isPressed || _heldKey.wasReleasedThisFrame)
                return true;
            _heldKey = null;
        }
        if (!IsOpen)
            return false;
        for (var i = 0; i < _picks.Count; i++)
        {
            var key = Digit(keyboard, i);
            if (key == null || !key.wasPressedThisFrame)
                continue;
            _heldKey = key;
            _picks[i]();
            return true;
        }
        return false;
    }

    private static KeyControl Digit(Keyboard keyboard, int index) => index switch
    {
        0 => keyboard.digit1Key,
        1 => keyboard.digit2Key,
        2 => keyboard.digit3Key,
        3 => keyboard.digit4Key,
        4 => keyboard.digit5Key,
        5 => keyboard.digit6Key,
        6 => keyboard.digit7Key,
        7 => keyboard.digit8Key,
        8 => keyboard.digit9Key,
        _ => null,
    };

    // A key that no skill hotkey is bound to never reaches TrySelectSkill, so the panel also
    // looks for its keys every frame it stands. A pick closes the panel, and the key that made it
    // is watched on until the frame after it is let go. Vanilla calls TrySelectSkill only as a
    // hotkey comes up, so nothing else would forget the key, and every later press of it, the
    // attack's key 1 among them, would be taken as the panel's.
    private System.Collections.IEnumerator WatchKeys(VisualElement root)
    {
        while (_root == root && root.panel != null)
        {
            TakeKey();
            yield return null;
        }
        while (_heldKey != null && _root == null)
        {
            TakeKey();
            yield return null;
        }
    }

    private VisualElement Build(string title, IEnumerable<Row> rows)
    {
        var root = new VisualElement { name = _name };
        root.style.position = new StyleEnum<Position>(Position.Absolute);
        root.style.bottom = Length.Percent(100);
        // Clear of the slot art (keybind label, uses pips) that overflows above the bar.
        root.style.marginBottom = 24f;
        root.style.minWidth = new StyleLength(220f);
        root.style.paddingTop = new StyleLength(5f);
        root.style.paddingBottom = new StyleLength(4f);
        root.style.backgroundColor = new StyleColor(Backdrop);
        SetBorder(root, Frame, 1f);

        // The light line down the Objectives panel's left edge.
        var edge = new VisualElement { pickingMode = PickingMode.Ignore };
        edge.style.position = new StyleEnum<Position>(Position.Absolute);
        edge.style.left = edge.style.top = edge.style.bottom = new StyleLength(0f);
        edge.style.width = new StyleLength(1f);
        edge.style.backgroundColor = new StyleColor(FrameLight);
        root.Add(edge);

        var header = new Label(title) { pickingMode = PickingMode.Ignore };
        header.style.fontSize = new StyleLength(12f);
        header.style.letterSpacing = new StyleLength(0.8f);
        header.style.color = new StyleColor(TitleColour);
        header.style.marginLeft = new StyleLength(8f);
        header.style.marginBottom = new StyleLength(3f);
        header.style.paddingLeft = header.style.paddingTop = header.style.paddingBottom = new StyleLength(0f);
        root.Add(header);

        _picks.Clear();
        foreach (var row in rows)
            root.Add(MakeRow(row));
        return root;
    }

    private VisualElement MakeRow(Row row)
    {
        var rest = row.Chosen ? ChosenWash : Color.clear;

        var button = new Button { focusable = false };
        button.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
        button.style.alignItems = new StyleEnum<Align>(Align.Center);
        button.style.height = new StyleLength(RowHeight);
        button.style.marginLeft = button.style.marginRight = button.style.marginTop = button.style.marginBottom = new StyleLength(0f);
        button.style.paddingLeft = new StyleLength(6f);
        button.style.paddingRight = new StyleLength(8f);
        button.style.paddingTop = button.style.paddingBottom = new StyleLength(0f);
        button.style.backgroundColor = new StyleColor(rest);
        button.style.opacity = new StyleFloat(row.Enabled ? 1f : 0.4f);
        SetBorder(button, Color.clear, 0f);

        if (row.Chosen)
        {
            var mark = new VisualElement { pickingMode = PickingMode.Ignore };
            mark.style.position = new StyleEnum<Position>(Position.Absolute);
            mark.style.left = new StyleLength(0f);
            mark.style.top = mark.style.bottom = new StyleLength(3f);
            mark.style.width = new StyleLength(2f);
            mark.style.backgroundColor = new StyleColor(Chosen);
            button.Add(mark);
        }

        var key = new Label($"{_picks.Count + 1}") { pickingMode = PickingMode.Ignore };
        key.style.width = key.style.height = new StyleLength(10f);
        key.style.fontSize = new StyleLength(7f);
        key.style.color = new StyleColor(Color.white);
        key.style.backgroundColor = new StyleColor(Color.black);
        key.style.unityTextAlign = new StyleEnum<TextAnchor>(TextAnchor.MiddleCenter);
        key.style.paddingLeft = key.style.paddingRight = key.style.paddingTop = key.style.paddingBottom = new StyleLength(0f);
        key.style.marginLeft = key.style.marginTop = key.style.marginBottom = new StyleLength(0f);
        key.style.marginRight = new StyleLength(6f);
        SetBorder(key, KeyEdge, 1f);
        button.Add(key);

        var icon = new VisualElement { pickingMode = PickingMode.Ignore };
        icon.style.width = icon.style.height = new StyleLength(20f);
        icon.style.flexShrink = new StyleFloat(0f);
        icon.style.marginRight = new StyleLength(6f);
        icon.style.backgroundSize = new StyleBackgroundSize(new BackgroundSize(BackgroundSizeType.Contain));
        if (row.Icon != null)
            icon.style.backgroundImage = new StyleBackground(row.Icon);
        button.Add(icon);

        var name = new Label(row.Title) { pickingMode = PickingMode.Ignore };
        name.style.flexGrow = new StyleFloat(1f);
        name.style.fontSize = new StyleLength(10f);
        name.style.color = new StyleColor(row.Chosen ? Chosen : NameColour);
        name.style.whiteSpace = new StyleEnum<WhiteSpace>(WhiteSpace.NoWrap);
        // A button centres its text, and its labels take that from it.
        name.style.unityTextAlign = new StyleEnum<TextAnchor>(TextAnchor.MiddleLeft);
        name.style.paddingLeft = name.style.paddingRight = name.style.paddingTop = name.style.paddingBottom = new StyleLength(0f);
        name.style.marginRight = new StyleLength(10f);
        button.Add(name);

        if (row.Aside != null)
            button.Add(MakeNote(row.Aside, NoteColour));
        var note = MakeNote(row.Note, row.Bad ? BadColour : NoteColour);
        note.style.minWidth = new StyleLength(row.Aside != null ? NoteWidth : 0f);
        button.Add(note);

        Action pick = () =>
        {
            if (row.Enabled)
                row.Pick();
            else
                Sound.RightClick();
        };
        _picks.Add(pick);
        button.clickable.clicked += pick;
        // Inline styles outrank a stylesheet's :hover, so the row lights itself.
        if (row.Enabled && !row.Chosen)
        {
            button.RegisterCallback(DelegateSupport.ConvertDelegate<EventCallback<PointerEnterEvent>>(
                (Action<PointerEnterEvent>)(_ => button.style.backgroundColor = new StyleColor(HoverWash))));
            button.RegisterCallback(DelegateSupport.ConvertDelegate<EventCallback<PointerLeaveEvent>>(
                (Action<PointerLeaveEvent>)(_ => button.style.backgroundColor = new StyleColor(rest))));
        }
        Tooltip.OnHover(button, row.Tip);
        return button;
    }

    private static Label MakeNote(string text, Color colour)
    {
        var note = new Label(text) { pickingMode = PickingMode.Ignore };
        note.style.fontSize = new StyleLength(9f);
        note.style.color = new StyleColor(colour);
        note.style.unityTextAlign = new StyleEnum<TextAnchor>(TextAnchor.MiddleRight);
        note.style.paddingLeft = note.style.paddingRight = note.style.paddingTop = note.style.paddingBottom = new StyleLength(0f);
        return note;
    }

    private static void SetBorder(VisualElement element, Color colour, float width)
    {
        element.style.borderLeftWidth = new StyleFloat(width);
        element.style.borderRightWidth = new StyleFloat(width);
        element.style.borderTopWidth = new StyleFloat(width);
        element.style.borderBottomWidth = new StyleFloat(width);
        element.style.borderLeftColor = new StyleColor(colour);
        element.style.borderRightColor = new StyleColor(colour);
        element.style.borderTopColor = new StyleColor(colour);
        element.style.borderBottomColor = new StyleColor(colour);
    }
}
