using Il2CppMenace.Items;
using Il2CppMenace.Tactical;
using Il2CppMenace.Tactical.Skills;
using Il2CppMenace.UI.Tactical;
using Jiangyu.Game;
using Jiangyu.Game.Audio;
using Jiangyu.Game.Ui.Components;
using Jiangyu.Sdk;
using UnityEngine.UIElements;

namespace WOMENACE.Code;

// The panel Switch Ammo opens over the team's weapon on the skill bar: a row for the base fire and
// for each fire skill a loaded box names, with its uses left. A row with no uses left, or every other
// row while the unit cannot pay the switch's AP, refuses a pick. Choosing a row goes to
// AmmoSwapSystem.Select.
internal sealed class AmmoSwitchPanel
{
    private readonly SkillBarPanel _panel = new("wmgfl-ammo-switch");

    public bool IsOpen => _panel.IsOpen;

    public void Close() => _panel.Close();

    public void Forget() => _panel.Forget();

    public bool TakeKey() => _panel.TakeKey();

    public void Toggle(AmmoSwapSystem system, Actor actor, Skill switchSkill, AmmoSwapSystem.Ammo ammo)
    {
        if (IsOpen)
        {
            Close();
            Sound.Click();
            return;
        }
        _panel.Open(system.Context, WeaponSlotOf(SkillBarPanel.Bar(), switchSkill.GetItem()),
            Locale.Text("WOMENACE::ui/switch_ammo", "SWITCH AMMO"), Rows(system, actor, switchSkill, ammo));
    }

    // The bar's slot that shows this weapon, or its first weapon slot.
    private static VisualElement WeaponSlotOf(SkillBar bar, Item item)
    {
        var slots = bar?.m_WeaponSlots;
        if (slots == null || slots.Count == 0)
            return null;
        for (var i = 0; item != null && i < slots.Count; i++)
            if (slots[i]?.m_Item?.Pointer == item.Pointer)
                return slots[i];
        return slots[0];
    }

    private static IEnumerable<SkillBarPanel.Row> Rows(AmmoSwapSystem system, Actor actor, Skill switchSkill, AmmoSwapSystem.Ammo ammo)
    {
        var affordable = actor.GetActionPoints() >= switchSkill.GetActionPointCost();
        var skills = SkillsById(actor);
        foreach (var fire in AmmoLoadout.PrimaryFiresOf(ammo.Team))
        {
            if (fire != ammo.Team.AmmoBaseFire && ammo.BoxesFor(fire) == 0)
                continue;
            if (skills.TryGetValue(fire, out var skill))
                yield return Row(system, actor, switchSkill, ammo, fire, skill, affordable);
        }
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

    private static SkillBarPanel.Row Row(AmmoSwapSystem system, Actor actor, Skill switchSkill, AmmoSwapSystem.Ammo ammo,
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
        return new SkillBarPanel.Row(title, template?.Icon, limited ? $"{skill.GetUses()}/{skill.GetMaxUses()}" : "∞", Bad: empty,
            Chosen: current, Enabled: current || (!empty && affordable), () => system.Select(actor, switchSkill, fire),
            () => new Tooltip("wm-ammo-switch", 240)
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
    }
}
