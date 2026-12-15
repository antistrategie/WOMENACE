using Il2CppInterop.Runtime.InteropTypes;
using Il2CppMenace.Items;
using Jiangyu.Sdk;

namespace WOMENACE.Code;

// A support team's Loadout: four ammo boxes held in its special-weapon slot. A box is owned
// equipment that stays in stock, like a weapon in OTs-14's bay, so a slot holds the box's item
// guid and the loadout survives saves through Context.State.
//
// A box loads one of the team's fire skills and adds its uses to that skill for every mission
// (AmmoSwapSystem). Boxes are counted by instance, so two copies of one box in two slots load
// that skill twice. A fire skill that no loaded box names stays hidden, apart from the team's
// base fire, which is always there.
public sealed class AmmoLoadoutState
{
    // Team name -> box guid per slot (null = empty).
    public Dictionary<string, string[]> Loadouts { get; set; } = [];
}

public static class AmmoLoadout
{
    public const int SlotCount = 4;

    // The grade of ammunition a box holds, which its description and icon name. It sets where the
    // box is found: Kalina sells Basic boxes and buys back all but Elite ones (ShopCatalogue), and
    // Procurement draws Standard and Elite ones (ProcurementCatalogue).
    public enum Tier { Basic, Standard, Elite }

    // A kind of box: the team it is for, its item template, the fire skill it loads, the uses
    // each copy adds to that skill and its tier. The uses live here because no item field can
    // carry them.
    public sealed class Box
    {
        public Box(string team, string id, string fireSkillId, int usesPerBox, Tier tier)
            : this(team, id, new[] { fireSkillId }, usesPerBox, tier) { }

        public Box(string team, string id, string[] fireSkillIds, int usesPerBox, Tier tier)
        {
            Team = team;
            Id = id;
            FireSkillIds = fireSkillIds;
            FireSkillId = fireSkillIds[0];
            UsesPerBox = usesPerBox;
            Tier = tier;
        }

        public string Team { get; }
        public string Id { get; }
        public string FireSkillId { get; }
        public string[] FireSkillIds { get; }
        public int UsesPerBox { get; }
        public Tier Tier { get; }
    }

    public static readonly Box[] Boxes =
    {
        // Each team's four boxes: the first loads its base fire, the rest one fire skill each.
        // Box I is Basic, II and III Standard, and IV Elite.
        new("porcelain", "accessory.porcelain_he_grenade", "active.porcelain_launch_frag_grenade_salvo", 5, Tier.Basic),
        new("porcelain", "accessory.porcelain_hedp_grenade", "active.porcelain_hedp_grenade", 5, Tier.Standard),
        new("porcelain", "accessory.porcelain_airburst_grenade", "active.porcelain_airburst_grenade", 5, Tier.Standard),
        new("porcelain", "accessory.porcelain_sparcs_round", "active.porcelain_sparcs_round", 3, Tier.Elite),

        new("limonad", "accessory.limonad_heat_rocket", "active.limonad_launch_rocket", 5, Tier.Basic),
        new("limonad", "accessory.limonad_thermobaric_rocket", "active.limonad_thermobaric_rocket", 5, Tier.Standard),
        new("limonad", "accessory.limonad_beehive_round", "active.limonad_beehive_round", 3, Tier.Standard),
        new("limonad", "accessory.limonad_tandem_heat_rocket", "active.limonad_tandem_heat_rocket", 3, Tier.Elite),

        new("fabric", "accessory.fabric_he_round", "active.fabric_launch_mortar_frag", 5, Tier.Basic),
        new("fabric", "accessory.fabric_white_phosphorus_round", "active.fabric_white_phosphorus_round", 3, Tier.Standard),
        new("fabric", "accessory.fabric_guided_mortar_round", "active.fabric_guided_mortar_round", 5, Tier.Standard),
        new("fabric", "accessory.fabric_nl_idfm_round", "active.fabric_nl_idfm_round", 3, Tier.Elite),

        new("falconer", "accessory.falconer_direct_strike", new[] { "active.falconer_direct_strike", "active.falconer_direct_strike_fpv" }, 5, Tier.Basic),
        new("falconer", "accessory.falconer_loitering_ambush", "active.falconer_loitering_ambush", 4, Tier.Standard),
        new("falconer", "accessory.falconer_mine_dispenser", "active.falconer_mine_dispenser", 4, Tier.Standard),
        new("falconer", "accessory.falconer_drone_swarm", new[] { "active.falconer_swarm_harassment", "active.falconer_swarm_coordinated_strike" }, 3, Tier.Elite),
    };

    private static readonly Dictionary<string, Box> ById = IndexBoxes();

    private static Dictionary<string, Box> IndexBoxes()
    {
        var byId = new Dictionary<string, Box>(StringComparer.Ordinal);
        foreach (var box in Boxes)
            byId[box.Id] = box;
        return byId;
    }

    public static Box BoxOf(ItemTemplate template)
    {
        var id = template?.GetID();
        return id != null && ById.TryGetValue(id, out var box) ? box : null;
    }

    public static Box BoxOf(Item item) => BoxOf(item?.GetTemplate());

    // Every fire skill a team's boxes can load, in registry order.
    public static List<string> FiresOf(SupportTeams.Team team)
    {
        var fires = new List<string>();
        if (team?.AmmoBaseFire == null)
            return fires;
        fires.Add(team.AmmoBaseFire);
        foreach (var box in Boxes)
            if (box.Team == team.Name)
                foreach (var fire in box.FireSkillIds)
                    if (!fires.Contains(fire))
                        fires.Add(fire);
        return fires;
    }

    // One primary fire skill per box, shown as rows in the Switch Ammo panel. A multi-mode box
    // appears once under its first skill ID and opens all of its modes together on the bar.
    public static List<string> PrimaryFiresOf(SupportTeams.Team team)
    {
        var fires = new List<string>();
        if (team?.AmmoBaseFire == null)
            return fires;
        fires.Add(team.AmmoBaseFire);
        foreach (var box in Boxes)
            if (box.Team == team.Name && !fires.Contains(box.FireSkillId))
                fires.Add(box.FireSkillId);
        return fires;
    }

    public static Box BoxForFire(SupportTeams.Team team, string fireSkillId)
    {
        if (team == null || fireSkillId == null)
            return null;
        foreach (var box in Boxes)
            if (box.Team == team.Name && Array.IndexOf(box.FireSkillIds, fireSkillId) >= 0)
                return box;
        return null;
    }

    public static string[] Loadout(ModContext context, SupportTeams.Team team)
    {
        var loadouts = context.State.Get<AmmoLoadoutState>().Loadouts;
        if (!loadouts.TryGetValue(team.Name, out var slots) || slots == null || slots.Length != SlotCount)
        {
            slots = new string[SlotCount];
            loadouts[team.Name] = slots;
        }
        return slots;
    }

    // Read paths use this, so a tooltip or a bar redraw never writes an empty loadout into the
    // save for a team that has none.
    public static string[] LoadoutOrNull(ModContext context, SupportTeams.Team team)
    {
        if (team == null)
            return null;
        var loadouts = context.State.Get<AmmoLoadoutState>().Loadouts;
        return loadouts.TryGetValue(team.Name, out var slots) && slots != null && slots.Length == SlotCount
            ? slots
            : null;
    }

    // Clears slots whose box is gone (sold, or otherwise no longer owned). Guarded on the
    // inventory being readable, since ResolveItem cannot tell a gone box from a scene that has
    // no inventory yet, and pruning on the second would empty every loadout.
    public static int Prune(ModContext context, SupportTeams.Team team)
    {
        try
        {
            if (Jiangyu.Game.Strategy.Inventory.Owned == null)
                return 0;
        }
        catch
        {
            return 0;
        }
        var slots = LoadoutOrNull(context, team);
        if (slots == null)
            return 0;
        var dropped = 0;
        for (var i = 0; i < slots.Length; i++)
        {
            if (slots[i] == null || ResolveItem(slots[i]) != null)
                continue;
            slots[i] = null;
            dropped++;
        }
        return dropped;
    }

    // An owned box by guid, or null when it is gone or some unit has it equipped. A box is never
    // equipped through the Loadout, so an equipped one got there another way and is not the
    // loadout's.
    public static Item ResolveItem(string guid)
    {
        if (string.IsNullOrEmpty(guid))
            return null;
        try
        {
            var item = (Jiangyu.Game.Strategy.Inventory.Owned?.GetItemByGuid(guid) as Il2CppObjectBase)?.TryCast<Item>();
            return item != null && Bay.IsEquipped(item) ? null : item;
        }
        catch
        {
            return null;
        }
    }

    // A copy of the box no unit holds and none of the given slots has, or null.
    public static Item FreeCopy(ItemTemplate template, string[] slots)
    {
        if (template == null)
            return null;
        var instances = (Jiangyu.Game.Strategy.Inventory.Owned?.GetInstances(template) as Il2CppObjectBase)
            ?.TryCast<Il2CppSystem.Collections.Generic.List<Item>>();
        for (var i = 0; instances != null && i < instances.Count; i++)
        {
            var candidate = instances[i];
            var guid = candidate?.GetGuid();
            if (string.IsNullOrEmpty(guid) || Bay.IsEquipped(candidate))
                continue;
            if (Array.IndexOf(slots, guid) < 0 && SlottedBy(guid) == null)
                return candidate;
        }
        return null;
    }

    // Whether the box could go into the slot, without writing anything.
    public static bool CanSlot(ModContext context, SupportTeams.Team team, int slot, Item item, out string error)
    {
        error = null;
        if (team?.HasAmmoLoadout != true)
        {
            error = "that team has no Loadout";
            return false;
        }
        if (slot < 0 || slot >= SlotCount)
        {
            error = $"slot {slot} out of range 0..{SlotCount - 1}";
            return false;
        }
        if (item == null)
            return true;
        var box = BoxOf(item);
        if (box == null || box.Team != team.Name)
        {
            error = $"'{item.GetTemplate()?.GetID()}' is not one of {team.Name}'s ammo boxes";
            return false;
        }
        if (Bay.IsEquipped(item))
        {
            error = "that box is equipped on a unit";
            return false;
        }
        var guid = item.GetGuid();
        var slots = LoadoutOrNull(context, team);
        for (var i = 0; slots != null && i < SlotCount; i++)
        {
            if (i != slot && slots[i] == guid)
            {
                error = "that box is already in another slot";
                return false;
            }
        }
        var other = SlottedBy(guid);
        if (other != null && other != team)
        {
            error = $"that box is in {other.Name}'s Loadout";
            return false;
        }
        return true;
    }

    public static bool TrySetSlot(ModContext context, SupportTeams.Team team, int slot, Item item, out string error)
    {
        if (!CanSlot(context, team, slot, item, out error))
            return false;
        Loadout(context, team)[slot] = item?.GetGuid();
        return true;
    }

    // The team whose Loadout holds the box, or null.
    public static SupportTeams.Team SlottedBy(string guid)
    {
        if (string.IsNullOrEmpty(guid) || Context == null)
            return null;
        foreach (var team in SupportTeams.All)
        {
            if (!team.HasAmmoLoadout)
                continue;
            var slots = LoadoutOrNull(Context, team);
            if (slots != null && Array.IndexOf(slots, guid) >= 0)
                return team;
        }
        return null;
    }

    // Set by each of the Loadout's systems at init, for the lookups that run without a context
    // of their own.
    internal static ModContext Context;
}
