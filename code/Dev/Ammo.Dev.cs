using Il2CppInterop.Runtime.InteropTypes;
using Il2CppMenace.Items;
using Il2CppMenace.States;
using Il2CppMenace.Strategy;
using Jiangyu.Sdk;

namespace WOMENACE.Code;

// Dev verbs for a support team's Loadout (AmmoLoadout), invoked over the dev-loader bridge, for
// example: verb "AmmoVerbs.Give" --args '["accessory.porcelain_hedp_grenade", 2]' --mutate.
[DevVerb]
public static class AmmoVerbs
{
    // Hires every team with a Loadout that is not hired yet and adds copies of each of its boxes
    // to the inventory, for testing all the teams at once.
    [MutatingVerb]
    public static object Setup(int count = 4)
    {
        var roster = StrategyState.Get()?.Roster;
        if (roster == null)
            return new { error = "no strategy state / roster" };
        var results = new List<object>();
        foreach (var team in SupportTeams.All.Where(t => t.HasAmmoLoadout))
        {
            var hired = IsHired(roster, team.LeaderId);
            var hiredNow = false;
            if (!hired)
            {
                var template = Templates.ById<UnitLeaderTemplate>(team.LeaderId);
                hiredNow = template != null && roster.HireLeader(template) != null;
            }
            var boxes = AmmoLoadout.Boxes
                .Where(b => b.Team == team.Name)
                .Select(b => Give(b.Id, count))
                .ToArray();
            results.Add(new { team = team.Name, alreadyHired = hired, hiredNow, boxes });
        }
        return results;
    }

    private static bool IsHired(Roster roster, string leaderId)
    {
        var leaders = roster.m_HiredLeaders;
        for (var i = 0; i < leaders.Count; i++)
            if (leaders[i]?.LeaderTemplate?.GetID() == leaderId)
                return true;
        return false;
    }

    // Adds copies of a box to the inventory.
    [MutatingVerb]
    public static object Give(string boxId, int count = 1)
    {
        var template = Templates.ById<AccessoryTemplate>(boxId);
        if (template == null || AmmoLoadout.BoxOf(template) == null)
            return new { error = $"'{boxId}' is not a registered ammo box" };
        var owned = Jiangyu.Game.Strategy.Inventory.Owned;
        if (owned == null)
            return new { error = "no strategy state / owned items" };
        var added = 0;
        for (var i = 0; i < count; i++)
            if ((owned.AddItem(template, false, false) as Il2CppObjectBase)?.TryCast<Item>() != null)
                added++;
        return new { boxId, added };
    }

    // Puts a free copy of the box into a slot of the team's Loadout, or empties the slot when
    // boxId is empty.
    [MutatingVerb]
    public static object Slot(string team, int slot, string boxId = "")
    {
        var context = AmmoLoadout.Context;
        var target = SupportTeams.All.FirstOrDefault(t => t.Name == team);
        if (context == null || target == null)
            return new { error = context == null ? "loadout not initialised" : $"no team '{team}'" };
        Item item = null;
        if (!string.IsNullOrEmpty(boxId))
        {
            var template = Templates.ById<AccessoryTemplate>(boxId);
            item = AmmoLoadout.FreeCopy(template, AmmoLoadout.Loadout(context, target));
            if (item == null)
                return new { error = $"no free copy of '{boxId}' (Ammo.Give adds one)" };
        }
        return AmmoLoadout.TrySetSlot(context, target, slot, item, out var error)
            ? Show(team)
            : new { error };
    }

    // The team's Loadout, slot by slot, and what it adds to each fire skill.
    public static object Show(string team)
    {
        var context = AmmoLoadout.Context;
        var target = SupportTeams.All.FirstOrDefault(t => t.Name == team);
        if (context == null || target == null)
            return new { error = context == null ? "loadout not initialised" : $"no team '{team}'" };
        var slots = AmmoLoadout.LoadoutOrNull(context, target) ?? new string[AmmoLoadout.SlotCount];
        var boxes = slots.Select(guid => AmmoLoadout.BoxOf(AmmoLoadout.ResolveItem(guid))).ToArray();
        return new
        {
            team,
            slots = slots.Select((guid, i) => new { slot = i, guid, box = boxes[i]?.Id }).ToArray(),
            fires = AmmoLoadout.FiresOf(target).Select(fire => new
            {
                fire,
                boxes = boxes.Count(b => b != null && Array.IndexOf(b.FireSkillIds, fire) >= 0),
                bonus = boxes.Where(b => b != null && Array.IndexOf(b.FireSkillIds, fire) >= 0).Sum(b => b.UsesPerBox),
            }).ToArray(),
        };
    }
}
