using Il2CppMenace.UI;
using Jiangyu.Game.Ui;
using Jiangyu.Sdk;
using UnityEngine.UIElements;

namespace WOMENACE.Code;

// Lays out the vanilla panels of a home screen's Operations view round the holotable:
//
//   - mission select boxes the operation's strip at the left and the selected mission's window
//     at the right, in the shell's style, and stands the missions on the table as cards
//
// Every change is an inline style on a vanilla element, undone before each re-apply and whenever the
// view is left, so vanilla's own USS is back in charge everywhere else.
public sealed partial class StrategyDiorama
{
    private readonly List<Action> _homeUndo = new();

    // Mission select: the mission panel's column.
    private const float MissionColumnWidth = 328f;
    private const float MissionColumnRight = 32f;

    private void SetHomeLayout(bool home, string screenName)
    {
        foreach (var undo in _homeUndo)
        {
            try { undo(); }
            catch { }
        }
        _homeUndo.Clear();
        if (!home)
        {
            _missionsLayoutWaits = 0;
            return;
        }
        var root = UIManager.Get()?.GetActiveScreen()?.m_Container?.rootVisualElement;
        if (root == null)
            return;
        if (screenName == VanillaUi.Screens.MissionSelect)
            LayOutMissions(root);
    }

    // Mission select round the holotable: the operation in a box at the left, the selected mission
    // in one at the right, and each mission standing on the table as a card.
    private void LayOutMissions(VisualElement root)
    {
        // The window's holder spans the screen, so the window is placed on the screen. It takes
        // no pointer: the room under it does.
        var details = UI.Find(root, UiSelector.Name(VanillaUi.Elements.MissionDetails));
        if (details != null)
        {
            var picking = details.pickingMode;
            details.pickingMode = PickingMode.Ignore;
            _homeUndo.Add(() => details.pickingMode = picking);
            Dress(details, s =>
            {
                s.position = Position.Absolute;
                s.left = 0;
                s.top = 0;
                s.right = 0;
                s.bottom = 0;
            }, s =>
            {
                s.position = StyleKeyword.Null;
                s.left = StyleKeyword.Null;
                s.top = StyleKeyword.Null;
                s.right = StyleKeyword.Null;
                s.bottom = StyleKeyword.Null;
            });
        }

        // The selected mission: vanilla's window as one box in the shell's style, at the right, its
        // top level with the operation box's and as tall as what it holds.
        var window = UI.Find(root, UiSelector.Name(VanillaUi.Elements.MissionWindow));
        if (window != null)
        {
            Dress(window, s =>
            {
                s.position = Position.Absolute;
                s.left = StyleKeyword.Auto;
                s.right = MissionColumnRight;
                s.top = OpsColumnTop;
                // Vanilla places the window by its margins.
                s.marginLeft = 0;
                s.marginTop = 0;
                s.width = MissionColumnWidth;
                s.height = StyleKeyword.Auto;
                s.maxHeight = OpsColumnMaxHeight;
                s.overflow = Overflow.Hidden;
                s.backgroundColor = OpsBoxFill;
                Border(s, 0.8f, OpsBoxLine);
                Pad(s, OpsBoxPad);
            }, s =>
            {
                s.position = StyleKeyword.Null;
                s.left = StyleKeyword.Null;
                s.right = StyleKeyword.Null;
                s.top = StyleKeyword.Null;
                s.marginLeft = StyleKeyword.Null;
                s.marginTop = StyleKeyword.Null;
                s.width = StyleKeyword.Null;
                s.height = StyleKeyword.Null;
                s.maxHeight = StyleKeyword.Null;
                s.overflow = StyleKeyword.Null;
                s.backgroundColor = StyleKeyword.Null;
                Border(s, null, null);
                Pad(s, null);
            });
            // The box has no heading line: the mission's name leads it. Its hairline is its edge,
            // in place of vanilla's gold ones.
            Dress(UI.Find(window, UiSelector.Name(VanillaUi.Elements.SelectedMissionCategory)),
                s => s.display = DisplayStyle.None, s => s.display = StyleKeyword.Null);
            for (var i = 0; i < window.childCount; i++)
                if (Array.IndexOf(VanillaUi.Elements.MissionWindowEdges, window.ElementAt(i).name) >= 0)
                    Dress(window.ElementAt(i), s => s.display = DisplayStyle.None, s => s.display = StyleKeyword.Null);
            // Its two parts carry their own black and insets: the box has both now.
            foreach (var name in new[] { VanillaUi.Elements.MissionWindowHeader, VanillaUi.Elements.MissionWindowBody })
                Dress(UI.Find(window, UiSelector.Name(name)), s =>
                {
                    s.backgroundColor = UnityEngine.Color.clear;
                    Border(s, 0f, null);
                    s.paddingLeft = 0;
                    s.paddingRight = 0;
                    s.height = StyleKeyword.Auto;
                    s.flexGrow = 0;
                }, s =>
                {
                    s.backgroundColor = StyleKeyword.Null;
                    Border(s, null, null);
                    s.paddingLeft = StyleKeyword.Null;
                    s.paddingRight = StyleKeyword.Null;
                    s.height = StyleKeyword.Null;
                    s.flexGrow = StyleKeyword.Null;
                });
        }

        // The operation's displays, which vanilla stands in a bar at the screen's top and one at its
        // foot, are the left box's rows.
        var screen = UI.Find(root, UiSelector.Class(VanillaUi.Elements.ScreenRootClass)) ?? root;
        var box = GatherOperationRows(root, screen, _homeUndo);
        BoxUp(box, OpsColumnTop);
        DressOperationRows(box, Dress, _homeUndo);

        // Vanilla's mission markers become the column's second box, a list. Where each stood on
        // vanilla's board is kept: the table's markers stand there.
        var board = UI.Find(root, UiSelector.Name(VanillaUi.Elements.MissionPois));
        if (board == null)
            return;
        // Its markers are only just placed on a first showing: their places are read once laid out.
        // A marker vanilla really places at the board's corner reads the same as one not placed
        // yet, so it is waited for a few times and then taken where it stands.
        var markers = UI.FindAll(board, UiSelector.TypeName(VanillaUi.Elements.MissionPoi)).ToList();
        var unplaced = markers.Any(p =>
            p.resolvedStyle.display != DisplayStyle.None && !_missions.MarkerBoard.ContainsKey(p.Pointer)
            && !(p.resolvedStyle.left > 0f || p.resolvedStyle.top > 0f));
        if (unplaced && _missionsLayoutWaits < MissionsLayoutMaxWaits)
        {
            _missionsLayoutWaits++;
            Context.Coroutines.Start(LayOutMissionsLater());
            return;
        }
        _missionsLayoutWaits = 0;
        var shown = new List<Il2CppMenace.UI.Strategy.MissionPoi>();
        foreach (var element in markers)
        {
            var poi = element.TryCast<Il2CppMenace.UI.Strategy.MissionPoi>();
            if (poi == null || poi.resolvedStyle.display == DisplayStyle.None)
                continue;
            RememberBoardPlace(poi);
            shown.Add(poi);
        }
        // The board leaves the screen for the cards' texture: its markers show on the table. Without
        // the quad the cards are made from, it stays where vanilla put it and missions stay pickable.
        if (MarkerTemplate() == null)
            return;
        var back = TakeBoardOffScreen(board, shown);
        if (back != null)
            _homeUndo.Add(back);
        ShowMarkers(shown);
        _homeUndo.Add(ClearMarkers);
    }

    private const float OpsColumnLeft = 32f;
    private const float OpsColumnTop = 80f;
    private const float OpsColumnWidth = 264f;
    // The gap between the box's sections, the height of their captions, and the fill of the
    // planet's tags, which is the mission window's own.
    private const float OpsSectionGap = 12f;
    private const float OpsCaptionHeight = 20f;
    private static readonly UnityEngine.Color OpsTagFill = new(178f / 255f, 178f / 255f, 178f / 255f);
    private const float FactionIconInset = -5f;
    // The side boxes, as the mockup draws them (its pixels at four fifths): the fill, the
    // hairline round it, the inset, and the most height the space between the bars allows.
    // The game blends its UI in linear light, where the mockup's 85% black lets far more of a
    // bright room through than it does on the mockup's canvas. This alpha looks as that one does.
    private static readonly UnityEngine.Color OpsBoxFill = new(0f, 0f, 0f, 0.975f);
    private static readonly UnityEngine.Color OpsBoxLine = new(50f / 255f, 60f / 255f, 74f / 255f);
    private const float OpsBoxPad = 13f;
    private const float OpsColumnMaxHeight = 503f;
    private const string OpsBoxClass = "wui-ops";

    // How many times in a row the markers have been waited for, two frames each time.
    private int _missionsLayoutWaits;
    private const int MissionsLayoutMaxWaits = 15;

    private System.Collections.IEnumerator LayOutMissionsLater()
    {
        yield return null;
        yield return null;
        if (_shell != null)
            ApplyHome(_homeScreen, _homeRoomShown);
    }

    // The box the operation's displays are gathered into, at the left on mission select and in the
    // ship's panel on O.C.I.
    private const string OpsRowsName = "wm-ops-rows";

    // Gathers the operation's displays into one column in the shell's order: the planet, the
    // progress, the light and the assets. The column is made in the given parent the first time,
    // where the bar the first display stands in is when that bar is the parent's, so it draws
    // under what vanilla draws over the bar. What puts the displays back where vanilla stands
    // them and takes the column away is added to the undo list.
    private static VisualElement GatherOperationRows(VisualElement root, VisualElement parent, List<Action> undo)
    {
        var column = UI.Find(parent, UiSelector.Name(OpsRowsName));
        var made = column == null;
        if (made)
        {
            column = new VisualElement { name = OpsRowsName, pickingMode = PickingMode.Ignore };
            var bar = UI.Find(root, UiSelector.TypeName(VanillaUi.Elements.OperationDisplays[0]));
            while (bar != null && bar.parent != parent)
                bar = bar.parent;
            if (bar != null)
                parent.Insert(parent.IndexOf(bar), column);
            else
                parent.Add(column);
        }
        var back = new List<Action>();
        foreach (var type in VanillaUi.Elements.OperationDisplays)
        {
            var display = UI.Find(root, UiSelector.TypeName(type));
            if (display?.parent == null || display.parent == column)
                continue;
            back.Add(PutBack(display));
            column.Add(display);
        }
        if (made || back.Count > 0)
            undo.Add(() =>
            {
                // Last moved first back, so each goes back to its own place among its siblings.
                for (var i = back.Count - 1; i >= 0; i--)
                    back[i]();
                if (made)
                    column.RemoveFromHierarchy();
            });
        return column;
    }

    // Styles the operation's displays as sections of a box in the shell's style, each under a
    // small caption. Mission select boxes them at the left of the table and O.C.I. puts them in
    // the ship's panel, each taking the styles off again its own way and keeping what else it
    // undoes in its own list.
    private void DressOperationRows(VisualElement box, Action<VisualElement, Action<IStyle>, Action<IStyle>> dress, List<Action> undo)
    {
        var first = true;
        foreach (var type in VanillaUi.Elements.OperationDisplays)
        {
            var display = UI.Find(box, UiSelector.TypeName(type));
            // The planet leads the box, and each section after it stands a gap under the last.
            var gap = first ? 0f : OpsSectionGap;
            first &= display == null;
            dress(display, s =>
            {
                s.width = Length.Percent(100);
                s.marginLeft = 0;
                s.marginRight = 0;
                s.marginTop = gap;
                s.marginBottom = 0;
            }, s =>
            {
                s.width = StyleKeyword.Null;
                s.marginLeft = StyleKeyword.Null;
                s.marginRight = StyleKeyword.Null;
                s.marginTop = StyleKeyword.Null;
                s.marginBottom = StyleKeyword.Null;
            });
            dress(display != null ? UI.Find(display, UiSelector.Name(VanillaUi.Elements.Pickable)) : null, s =>
            {
                s.backgroundColor = UnityEngine.Color.clear;
                s.flexDirection = FlexDirection.Column;
                s.alignItems = Align.FlexStart;
                s.width = Length.Percent(100);
                // Vanilla draws each display's contents back past its edge.
                s.marginLeft = 0;
                s.marginRight = 0;
                s.paddingLeft = 0;
                s.paddingRight = 0;
            }, s =>
            {
                s.backgroundColor = StyleKeyword.Null;
                s.flexDirection = StyleKeyword.Null;
                s.alignItems = StyleKeyword.Null;
                s.width = StyleKeyword.Null;
                s.marginLeft = StyleKeyword.Null;
                s.marginRight = StyleKeyword.Null;
                s.paddingLeft = StyleKeyword.Null;
                s.paddingRight = StyleKeyword.Null;
            });
            // A section's caption is a heading in the mission window's blue, as tall as the
            // reading that stands at its right.
            foreach (var caption in display != null ? UI.FindAll(display, UiSelector.Type<Label>()).Where(l => VanillaUi.Elements.OperationCaptions.Contains(l.name) || string.IsNullOrEmpty(l.name)).ToList() : new List<VisualElement>())
            {
                // Vanilla sizes a caption with this class to the space it has, over the size set here.
                if (caption.ClassListContains(VanillaUi.Elements.AutoSizeClass))
                {
                    caption.RemoveFromClassList(VanillaUi.Elements.AutoSizeClass);
                    undo.Add(() => caption.AddToClassList(VanillaUi.Elements.AutoSizeClass));
                }
                dress(caption, s =>
                {
                    s.fontSize = 10;
                    s.color = SquadBlue;
                    s.whiteSpace = WhiteSpace.NoWrap;
                    s.unityTextAlign = UnityEngine.TextAnchor.MiddleLeft;
                    s.alignSelf = Align.Stretch;
                    s.height = OpsCaptionHeight;
                    s.marginTop = 0;
                    s.marginBottom = 0;
                    s.paddingTop = 0;
                    s.paddingBottom = 0;
                }, s =>
                {
                    s.fontSize = StyleKeyword.Null;
                    s.color = StyleKeyword.Null;
                    s.whiteSpace = StyleKeyword.Null;
                    s.unityTextAlign = StyleKeyword.Null;
                    s.alignSelf = StyleKeyword.Null;
                    s.height = StyleKeyword.Null;
                    s.marginTop = StyleKeyword.Null;
                    s.marginBottom = StyleKeyword.Null;
                    s.paddingTop = StyleKeyword.Null;
                    s.paddingBottom = StyleKeyword.Null;
                });
            }
        }

        // The planet: its icons and name, and under a hairline its tags in the mission window's
        // grey, as the mission window's name stands over its own. The row keeps its own width,
        // since stretched it stretches the icons. Vanilla hangs the tags out of the display.
        dress(UI.Find(box, UiSelector.Name(VanillaUi.Elements.OperationFactionIcon))?.parent, s => s.alignItems = Align.Center, s => s.alignItems = StyleKeyword.Null);
        dress(UI.Find(box, UiSelector.Name(VanillaUi.Elements.OperationFactionIcon)), s => s.marginLeft = FactionIconInset, s => s.marginLeft = StyleKeyword.Null);
        var tags = UI.Find(box, UiSelector.Name(VanillaUi.Elements.OperationPlanetTags));
        dress(tags, s =>
        {
            s.position = Position.Relative;
            s.left = 0;
            s.top = 0;
            s.right = StyleKeyword.Auto;
            s.bottom = StyleKeyword.Auto;
            s.flexWrap = Wrap.Wrap;
            s.alignSelf = Align.Stretch;
            s.marginTop = 6;
            s.paddingTop = 8;
            s.borderTopWidth = 0.8f;
            s.borderTopColor = OpsBoxLine;
        }, s =>
        {
            s.position = StyleKeyword.Null;
            s.left = StyleKeyword.Null;
            s.top = StyleKeyword.Null;
            s.right = StyleKeyword.Null;
            s.bottom = StyleKeyword.Null;
            s.flexWrap = StyleKeyword.Null;
            s.alignSelf = StyleKeyword.Null;
            s.marginTop = StyleKeyword.Null;
            s.paddingTop = StyleKeyword.Null;
            s.borderTopWidth = StyleKeyword.Null;
            s.borderTopColor = StyleKeyword.Null;
        });
        foreach (var tag in tags != null ? UI.FindAll(tags, UiSelector.TypeName(VanillaUi.Elements.Tag)).ToList() : new List<VisualElement>())
        {
            dress(tag, s => s.marginBottom = 4, s => s.marginBottom = StyleKeyword.Null);
            dress(UI.Find(tag, UiSelector.Name(VanillaUi.Elements.Pickable)), s => s.unityBackgroundImageTintColor = OpsTagFill, s => s.unityBackgroundImageTintColor = StyleKeyword.Null);
            dress(UI.Find(tag, UiSelector.Type<Label>()), s =>
            {
                s.fontSize = 10;
                s.color = UnityEngine.Color.black;
                s.paddingLeft = 6;
                s.paddingRight = 8;
            }, s =>
            {
                s.fontSize = StyleKeyword.Null;
                s.color = StyleKeyword.Null;
                s.paddingLeft = StyleKeyword.Null;
                s.paddingRight = StyleKeyword.Null;
            });
        }

        // The progress: the mission pips at the caption's right, and the bar across the box under it.
        dress(UI.Find(box, UiSelector.Name(VanillaUi.Elements.OperationProgressBar)), s =>
        {
            s.width = Length.Percent(100);
            s.marginTop = 4;
        }, s =>
        {
            s.width = StyleKeyword.Null;
            s.marginTop = StyleKeyword.Null;
        });
        dress(UI.Find(box, UiSelector.Name(VanillaUi.Elements.OperationIdealMissions)), s => PinRight(s, OpsCaptionHeight), s => PinRight(s, null));

        // The light: the condition the mission is in at the caption's right, and the icons under it.
        dress(UI.Find(box, UiSelector.Name(VanillaUi.Elements.CurrentLightCondition)), s =>
        {
            PinRight(s, OpsCaptionHeight);
            s.unityTextAlign = UnityEngine.TextAnchor.MiddleRight;
        }, s =>
        {
            PinRight(s, null);
            s.unityTextAlign = StyleKeyword.Null;
        });
        dress(UI.Find(box, UiSelector.Name(VanillaUi.Elements.LightConditionStrip))?.parent, s => s.marginTop = 4, s => s.marginTop = StyleKeyword.Null);
    }

    // Stands a reading at the top right of its section, level with the caption, or takes it back
    // to where vanilla stands it.
    private static void PinRight(IStyle s, float? height)
    {
        s.position = height.HasValue ? Position.Absolute : StyleKeyword.Null;
        s.right = height.HasValue ? 0 : StyleKeyword.Null;
        s.top = height.HasValue ? 0 : StyleKeyword.Null;
        s.left = height.HasValue ? StyleKeyword.Auto : StyleKeyword.Null;
        s.height = height.HasValue ? height.Value : StyleKeyword.Null;
        s.alignItems = height.HasValue ? Align.Center : StyleKeyword.Null;
        s.marginTop = height.HasValue ? 0 : StyleKeyword.Null;
    }

    // Turns a container into the left column's box.
    private void BoxUp(VisualElement box, float top)
    {
        box.AddToClassList(OpsBoxClass);
        box.style.position = Position.Absolute;
        box.style.left = OpsColumnLeft;
        box.style.top = top;
        box.style.right = StyleKeyword.Auto;
        box.style.width = OpsColumnWidth;
        box.style.marginLeft = 0;
        box.style.flexDirection = FlexDirection.Column;
        box.style.alignItems = Align.Stretch;
        // The fill and the hairline on the element itself: vanilla's own rules for it outrank shell.uss.
        box.style.backgroundColor = OpsBoxFill;
        Border(box.style, 0.8f, OpsBoxLine);
        _homeUndo.Add(() =>
        {
            box.style.backgroundColor = StyleKeyword.Null;
            Border(box.style, null, null);
            box.RemoveFromClassList(OpsBoxClass);
            box.style.position = StyleKeyword.Null;
            box.style.left = StyleKeyword.Null;
            box.style.top = StyleKeyword.Null;
            box.style.right = StyleKeyword.Null;
            box.style.width = StyleKeyword.Null;
            box.style.marginLeft = StyleKeyword.Null;
            box.style.flexDirection = StyleKeyword.Null;
            box.style.alignItems = StyleKeyword.Null;
        });
    }

    // Sets inline styles on a vanilla element for the Operations view, and takes them off with it.
    private void Dress(VisualElement element, Action<IStyle> apply, Action<IStyle> undo)
    {
        if (element == null)
            return;
        apply(element.style);
        _homeUndo.Add(() => undo(element.style));
    }

    private static void Border(IStyle s, float? width, UnityEngine.Color? colour)
    {
        StyleFloat w = width is { } value ? value : StyleKeyword.Null;
        (s.borderTopWidth, s.borderBottomWidth, s.borderLeftWidth, s.borderRightWidth) = (w, w, w, w);
        if (width == null || colour != null)
        {
            StyleColor c = colour is { } tint ? tint : StyleKeyword.Null;
            (s.borderTopColor, s.borderBottomColor, s.borderLeftColor, s.borderRightColor) = (c, c, c, c);
        }
    }

    private static void Pad(IStyle s, float? pad)
    {
        StyleLength p = pad is { } value ? value : StyleKeyword.Null;
        (s.paddingTop, s.paddingBottom, s.paddingLeft, s.paddingRight) = (p, p, p, p);
    }
}
