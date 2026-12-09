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
using UnityEngine.UIElements;

namespace WOMENACE.Code;

// The small panel Switch Ammo opens over the team's weapon on the skill bar: a card for the base
// fire and for each fire skill a loaded box names, with its icon, name and uses left. The
// chosen one is outlined. A card with no uses left, or every other card while the unit cannot
// pay the switch's AP, is greyed and refuses a click. Choosing a card goes to
// AmmoSwapSystem.Select. The panel closes on a choice, on Switch Ammo again, on Esc and when
// another unit is selected.
internal sealed class AmmoSwitchPanel
{
    private const string PanelName = "wmgfl-ammo-switch";
    private const float CardWidth = 88f;
    private const float CardHeight = 92f;

    private static readonly Color Backdrop = new(20f / 255f, 20f / 255f, 18f / 255f, 0.94f);
    private static readonly Color Edge = new(184f / 255f, 151f / 255f, 134f / 255f);
    private static readonly Color Chosen = new(214f / 255f, 178f / 255f, 96f / 255f);
    private static readonly Color NameColour = new(228f / 255f, 225f / 255f, 180f / 255f);
    private static readonly Color ShortColour = new(220f / 255f, 96f / 255f, 80f / 255f);

    private VisualElement _root;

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
            system.Context.Log.Warn("load out: no weapon slot on the skill bar to open the switch panel over");
            return;
        }
        _root = Build(system, actor, switchSkill, ammo);
        parent.Add(_root);
        var x = anchor.layout.x;
        _root.style.left = new StyleLength(float.IsNaN(x) ? 0f : x);
        Sound.Click();
    }

    public void Close()
    {
        if (_root == null)
            return;
        try { _root.RemoveFromHierarchy(); }
        catch { }
        _root = null;
    }

    // The scene took the panel with it.
    public void Forget() => _root = null;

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
        root.style.paddingLeft = new StyleLength(6f);
        root.style.paddingRight = new StyleLength(6f);
        root.style.paddingTop = new StyleLength(4f);
        root.style.paddingBottom = new StyleLength(6f);
        root.style.backgroundColor = new StyleColor(Backdrop);
        SetBorder(root, Edge, 1f);

        var cost = switchSkill.GetActionPointCost();
        var affordable = actor.GetActionPoints() >= cost;
        var header = new Label(affordable
            ? Locale.Text("WOMENACE::ui/switch_ammo", "SWITCH AMMO") + $" · {cost} AP"
            : Locale.Text("WOMENACE::ui/switch_ammo_short", "NEEDS") + $" {cost} AP");
        header.style.fontSize = new StyleLength(10f);
        header.style.color = new StyleColor(affordable ? Edge : ShortColour);
        header.style.marginBottom = new StyleLength(4f);
        header.style.paddingLeft = new StyleLength(0f);
        root.Add(header);

        var cards = new VisualElement();
        cards.style.flexDirection = new StyleEnum<FlexDirection>(FlexDirection.Row);
        root.Add(cards);

        var skills = SkillsById(actor);
        foreach (var fire in AmmoLoadout.FiresOf(ammo.Team))
        {
            if (fire != ammo.Team.AmmoBaseFire && ammo.BoxesFor(fire) == 0)
                continue;
            if (!skills.TryGetValue(fire, out var skill))
                continue;
            cards.Add(Card(system, actor, switchSkill, ammo, fire, skill, affordable));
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

    private static VisualElement Card(AmmoSwapSystem system, Actor actor, Skill switchSkill, AmmoSwapSystem.Ammo ammo,
        string fire, Skill skill, bool affordable)
    {
        var template = skill.GetTemplate();
        var title = Templates.DefaultText(template?.Title, fire);
        var limited = skill.HasLimitedUses();
        var empty = limited && skill.GetUses() <= 0;
        var current = ammo.Selected == fire;
        var enabled = current || (!empty && affordable);

        var card = new Button { focusable = false };
        card.style.width = new StyleLength(CardWidth);
        card.style.height = new StyleLength(CardHeight);
        card.style.marginLeft = new StyleLength(0f);
        card.style.marginRight = new StyleLength(4f);
        card.style.paddingLeft = new StyleLength(2f);
        card.style.paddingRight = new StyleLength(2f);
        card.style.paddingTop = new StyleLength(4f);
        card.style.paddingBottom = new StyleLength(2f);
        card.style.alignItems = new StyleEnum<Align>(Align.Center);
        card.style.backgroundColor = new StyleColor(new Color(0f, 0f, 0f, 0.35f));
        card.style.opacity = new StyleFloat(enabled ? 1f : 0.4f);
        SetBorder(card, current ? Chosen : Edge, current ? 2f : 1f);

        var icon = new VisualElement { pickingMode = PickingMode.Ignore };
        icon.style.width = new StyleLength(44f);
        icon.style.height = new StyleLength(44f);
        icon.style.backgroundSize = new StyleBackgroundSize(new BackgroundSize(BackgroundSizeType.Contain));
        if (template?.Icon != null)
            icon.style.backgroundImage = new StyleBackground(template.Icon);
        card.Add(icon);

        var name = new Label(title) { pickingMode = PickingMode.Ignore };
        name.style.fontSize = new StyleLength(10f);
        name.style.color = new StyleColor(current ? Chosen : NameColour);
        name.style.marginTop = new StyleLength(3f);
        name.style.paddingLeft = new StyleLength(0f);
        name.style.maxWidth = new StyleLength(CardWidth - 6f);
        name.style.whiteSpace = new StyleEnum<WhiteSpace>(WhiteSpace.NoWrap);
        name.style.textOverflow = new StyleEnum<TextOverflow>(TextOverflow.Ellipsis);
        name.style.overflow = new StyleEnum<Overflow>(Overflow.Hidden);
        card.Add(name);

        var uses = new Label(limited ? $"{skill.GetUses()}/{skill.GetMaxUses()}" : "∞") { pickingMode = PickingMode.Ignore };
        uses.style.fontSize = new StyleLength(10f);
        uses.style.color = new StyleColor(empty ? ShortColour : Edge);
        uses.style.paddingLeft = new StyleLength(0f);
        card.Add(uses);

        card.clickable.clicked += (Action)(() =>
        {
            if (enabled)
                system.Select(actor, switchSkill, fire);
            else
                Sound.RightClick();
        });
        Tooltip.OnHover(card, () => new Tooltip("wm-ammo-switch", 240)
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
        return card;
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
