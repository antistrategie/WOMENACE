using Il2CppInterop.Runtime;
using Il2CppMenace.Items;
using Il2CppMenace.Tactical;
using Il2CppMenace.Tactical.Skills;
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

// The panel Switch Ammo opens over the team's weapon on the skill bar, drawn as the HUD's
// Objectives panel is: a row for the base fire and for each fire skill a loaded box names, with
// its number key, icon, name and uses left. The loaded one is marked in gold. A row with no uses
// left, or every other row while the unit cannot pay the switch's AP, is greyed and refuses a
// pick. Choosing a row, by a click or its number key, goes to AmmoSwapSystem.Select. The panel
// closes on a choice, on Switch Ammo again, on Esc and when another unit is selected.
internal sealed class AmmoSwitchPanel
{
    private const string PanelName = "wmgfl-ammo-switch";
    private const float RowHeight = 26f;

    // The Objectives panel's colours and the skill bar's uses colour, sampled from the HUD.
    private static readonly Color Backdrop = new(16f / 255f, 15f / 255f, 13f / 255f, 0.84f);
    private static readonly Color Frame = new(110f / 255f, 116f / 255f, 100f / 255f);
    private static readonly Color FrameLight = new(224f / 255f, 223f / 255f, 222f / 255f, 0.55f);
    private static readonly Color TitleColour = new(152f / 255f, 157f / 255f, 148f / 255f);
    private static readonly Color NameColour = new(250f / 255f, 250f / 255f, 249f / 255f);
    private static readonly Color Chosen = new(217f / 255f, 183f / 255f, 104f / 255f);
    private static readonly Color ChosenWash = new(217f / 255f, 183f / 255f, 104f / 255f, 0.1f);
    private static readonly Color HoverWash = new(1f, 1f, 1f, 0.06f);
    private static readonly Color UsesColour = new(130f / 255f, 157f / 255f, 170f / 255f);
    private static readonly Color ShortColour = new(184f / 255f, 72f / 255f, 65f / 255f);
    private static readonly Color KeyEdge = new(74f / 255f, 74f / 255f, 68f / 255f);

    private VisualElement _root;
    // What each row's number key does, in row order from 1.
    private readonly List<Action> _picks = new();
    // The number key that picked a row, until it is let go.
    private KeyControl _heldKey;

    public bool IsOpen => _root != null && _root.panel != null;

    public void Toggle(AmmoSwapSystem system, Actor actor, Skill switchSkill, AmmoSwapSystem.Ammo ammo)
    {
        if (IsOpen)
        {
            Close();
            Sound.Click();
            return;
        }
        Close();
        var bar = AmmoSwapSystem.Bar();
        var anchor = WeaponSlotOf(bar, switchSkill.GetItem());
        var parent = anchor?.parent;
        if (parent == null)
        {
            system.Context.Log.Warn("loadout: no weapon slot on the skill bar to open the switch panel over");
            return;
        }
        _root = Build(system, actor, switchSkill, ammo);
        parent.Add(_root);
        var x = anchor.layout.x;
        _root.style.left = new StyleLength(float.IsNaN(x) ? 0f : x);
        system.Context.Coroutines.Start(WatchKeys(_root));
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

    // The bar's slot that shows this weapon, or its first weapon slot.
    private static SkillBarSlotWeapon WeaponSlotOf(SkillBar bar, Item item)
    {
        var slots = bar?.m_WeaponSlots;
        if (slots == null || slots.Count == 0)
            return null;
        for (var i = 0; item != null && i < slots.Count; i++)
            if (slots[i]?.m_Item?.Pointer == item.Pointer)
                return slots[i];
        return slots[0];
    }

    private VisualElement Build(AmmoSwapSystem system, Actor actor, Skill switchSkill, AmmoSwapSystem.Ammo ammo)
    {
        var root = new VisualElement { name = PanelName };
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

        var header = new Label(Locale.Text("WOMENACE::ui/switch_ammo", "SWITCH AMMO")) { pickingMode = PickingMode.Ignore };
        header.style.fontSize = new StyleLength(12f);
        header.style.letterSpacing = new StyleLength(0.8f);
        header.style.color = new StyleColor(TitleColour);
        header.style.marginLeft = new StyleLength(8f);
        header.style.marginBottom = new StyleLength(3f);
        header.style.paddingLeft = header.style.paddingTop = header.style.paddingBottom = new StyleLength(0f);
        root.Add(header);

        var affordable = actor.GetActionPoints() >= switchSkill.GetActionPointCost();
        var skills = SkillsById(actor);
        _picks.Clear();
        foreach (var fire in AmmoLoadout.PrimaryFiresOf(ammo.Team))
        {
            if (fire != ammo.Team.AmmoBaseFire && ammo.BoxesFor(fire) == 0)
                continue;
            if (!skills.TryGetValue(fire, out var skill))
                continue;
            root.Add(Row(system, actor, switchSkill, ammo, fire, skill, affordable));
        }
        return root;
    }

    private static Dictionary<string, Skill> SkillsById(Actor actor)
    {
        var byId = new Dictionary<string, Skill>(StringComparer.Ordinal);
        var all = actor?.GetSkills()?.GetAllSkills();
        for (var i = 0; all != null && i < all.Count; i++)
        {
            var skill = all[i]?.TryCast<Skill>();
            var id = skill?.GetTemplate()?.GetID();
            if (id != null)
                byId.TryAdd(id, skill);
        }
        return byId;
    }

    private VisualElement Row(AmmoSwapSystem system, Actor actor, Skill switchSkill, AmmoSwapSystem.Ammo ammo,
        string fire, Skill skill, bool affordable)
    {
        var template = skill.GetTemplate();
        var box = AmmoLoadout.BoxForFire(ammo.Team, fire);
        var title = box != null && box.FireSkillIds.Length > 1
            ? Templates.DefaultText(Templates.ById<ItemTemplate>(box.Id)?.ShortName, Templates.DefaultText(template?.Title, fire))
            : Templates.DefaultText(template?.Title, fire);
        var limited = skill.HasLimitedUses();
        var empty = limited && skill.GetUses() <= 0;
        var current = ammo.IsSelected(fire);
        var enabled = current || (!empty && affordable);
        var rest = current ? ChosenWash : Color.clear;

        var row = new Button { focusable = false };
        row.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
        row.style.alignItems = new StyleEnum<Align>(Align.Center);
        row.style.height = new StyleLength(RowHeight);
        row.style.marginLeft = row.style.marginRight = row.style.marginTop = row.style.marginBottom = new StyleLength(0f);
        row.style.paddingLeft = new StyleLength(6f);
        row.style.paddingRight = new StyleLength(8f);
        row.style.paddingTop = row.style.paddingBottom = new StyleLength(0f);
        row.style.backgroundColor = new StyleColor(rest);
        row.style.opacity = new StyleFloat(enabled ? 1f : 0.4f);
        SetBorder(row, Color.clear, 0f);

        if (current)
        {
            var mark = new VisualElement { pickingMode = PickingMode.Ignore };
            mark.style.position = new StyleEnum<Position>(Position.Absolute);
            mark.style.left = new StyleLength(0f);
            mark.style.top = mark.style.bottom = new StyleLength(3f);
            mark.style.width = new StyleLength(2f);
            mark.style.backgroundColor = new StyleColor(Chosen);
            row.Add(mark);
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
        row.Add(key);

        var icon = new VisualElement { pickingMode = PickingMode.Ignore };
        icon.style.width = icon.style.height = new StyleLength(20f);
        icon.style.flexShrink = new StyleFloat(0f);
        icon.style.marginRight = new StyleLength(6f);
        icon.style.backgroundSize = new StyleBackgroundSize(new BackgroundSize(BackgroundSizeType.Contain));
        if (template?.Icon != null)
            icon.style.backgroundImage = new StyleBackground(template.Icon);
        row.Add(icon);

        var name = new Label(title) { pickingMode = PickingMode.Ignore };
        name.style.flexGrow = new StyleFloat(1f);
        name.style.fontSize = new StyleLength(10f);
        name.style.color = new StyleColor(current ? Chosen : NameColour);
        name.style.whiteSpace = new StyleEnum<WhiteSpace>(WhiteSpace.NoWrap);
        name.style.paddingLeft = name.style.paddingRight = name.style.paddingTop = name.style.paddingBottom = new StyleLength(0f);
        name.style.marginRight = new StyleLength(10f);
        row.Add(name);

        var uses = new Label(limited ? $"{skill.GetUses()}/{skill.GetMaxUses()}" : "∞") { pickingMode = PickingMode.Ignore };
        uses.style.fontSize = new StyleLength(9f);
        uses.style.color = new StyleColor(empty ? ShortColour : UsesColour);
        uses.style.paddingLeft = uses.style.paddingRight = uses.style.paddingTop = uses.style.paddingBottom = new StyleLength(0f);
        row.Add(uses);

        Action pick = () =>
        {
            if (enabled)
                system.Select(actor, switchSkill, fire);
            else
                Sound.RightClick();
        };
        _picks.Add(pick);
        row.clickable.clicked += pick;
        // Inline styles outrank a stylesheet's :hover, so the row lights itself.
        if (enabled && !current)
        {
            row.RegisterCallback(DelegateSupport.ConvertDelegate<EventCallback<PointerEnterEvent>>(
                (Action<PointerEnterEvent>)(_ => row.style.backgroundColor = new StyleColor(HoverWash))));
            row.RegisterCallback(DelegateSupport.ConvertDelegate<EventCallback<PointerLeaveEvent>>(
                (Action<PointerLeaveEvent>)(_ => row.style.backgroundColor = new StyleColor(rest))));
        }
        Tooltip.OnHover(row, () => new Tooltip("wm-ammo-switch", 240)
            .Subheading(title)
            .Line()
            .Paragraph(fire == ammo.Team.AmmoBaseFire && ammo.BoxesFor(fire) == 0
                ? Locale.Text("WOMENACE::ui/switch_ammo_base", "The weapon's own ammo.")
                : Locale.Text("WOMENACE::ui/switch_ammo_boxes", "Boxes loaded:") + $" {ammo.BoxesFor(fire)} (+{ammo.BonusFor(fire)})")
            .Paragraph(empty
                ? Locale.Text("WOMENACE::ui/switch_ammo_empty", "No uses left this mission.")
                : current
                    ? Locale.Text("WOMENACE::ui/switch_ammo_current", "Loaded now.")
                    : Locale.Text("WOMENACE::ui/switch_ammo_cost", "Switching costs") + $" {switchSkill.GetActionPointCost()} AP."));
        return row;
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
