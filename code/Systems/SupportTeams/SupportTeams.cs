using Il2CppMenace.Strategy;
using Il2CppMenace.Tactical;
using Il2CppMenace.Tactical.Skills;

namespace WOMENACE.Code;

// GFL2's Armed Echelons ("SupportTeam" in the client), fielded as roster leaders whose one element
// is the whole crew. A team is not a Doll: its speaker's Tags carry no wmgfl token, so every system
// keyed on Affinity's marker skips it, and team identity comes from this registry instead.
//
// A team is named by its GFL2 code (ATG01). Its leader and squad templates are
// squad_leader.<name> and player_squad.<name>, and its body is <name>/default/main. Its own tag
// is wmgfl_team_<name>, never wmgfl_<name>: Calibration takes a wmgfl_<name> tag beside a
// weapon.<name> for a Doll and her calibratable weapon.
public static class SupportTeams
{
    public sealed class Team
    {
        public Team(string code, string name, params Member[] crew)
            : this(code, name, null, crew) { }

        public Team(string code, string name, RifleMember rifle, params Member[] crew)
        {
            Code = code;
            Name = name;
            Rifle = rifle;
            Crew = crew;
        }

        public string Code { get; }
        public string Name { get; }
        // Optional rifle member for a team whose crew includes a rifle carrier, or null.
        public RifleMember Rifle { get; }
        public bool HasRifle => Rifle != null;
        // The crew standing in the team's one element, leader first.
        public Member[] Crew { get; }
        public int CrewCount => Crew.Length;
        public string LeaderId => "squad_leader." + Name;
        public string SquadId => "player_squad." + Name;
        public string BodyAsset => Name + "/default/main";
        // The squad type row's icon: the team's skill icon in black and white.
        public string TypeIconAsset => Name + "__unit_type";
        // A team with a Loadout of ammo boxes in its special-weapon slot (AmmoLoadout) names its
        // base fire here, the fire skill its weapon shows when no other ammo is chosen. Its
        // weapon also grants active.<name>_switch_ammo, which opens the panel that changes it.
        public string AmmoBaseFire { get; init; }
        public bool HasAmmoLoadout => AmmoBaseFire != null;
        public string SwitchAmmoId => "active." + Name + "_switch_ammo";
        private readonly string _weaponId;
        // The team's own weapon and outfit, which it is hired with and never parts with.
        public string WeaponId { get => _weaponId ?? "weapon." + Name; init => _weaponId = value; }
        public string ArmorId => "armor." + Name + "_default";
        // On the team's squad, and on an item made for this team alone, as a tag or in its
        // OnlyEquipableBy.
        public string Tag => "wmgfl_team_" + Name;

        // Whether the team's slots list an item: one for every team, or one for this team.
        public bool Accepts(Il2CppMenace.Items.BaseItemTemplate template)
            => HasTag(template?.Tags, SupportItemTag) || HasTag(template?.Tags, Tag)
               || HasTag(template?.TryCast<Il2CppMenace.Items.ItemTemplate>()?.OnlyEquipableBy, Tag);
    }

    // A crew member: her node in the team's body (GFL2's member rig, which holds her Root_M) and
    // the name the roster shows for her.
    public sealed class Member
    {
        public Member(string node, string name)
        {
            Node = node;
            Name = name;
        }

        public string Node { get; }
        public string Name { get; }
    }

    // A team's rifle member: her rig node, rifle prop node, innate skill id and muzzle node.
    public sealed class RifleMember
    {
        public RifleMember(string memberNode, string propNode, string skillId, string muzzleName = "muzzle2")
        {
            MemberNode = memberNode;
            PropNode = propNode;
            SkillId = skillId;
            MuzzleName = muzzleName;
        }

        public string MemberNode { get; }
        public string PropNode { get; }
        public string SkillId { get; }
        public string MuzzleName { get; }
    }

    // An item any team may take.
    public const string SupportItemTag = "wmgfl_support_item";

    // Whether an item is made for support teams, for every team or for one, and so for no one else.
    public static bool ForTeams(Il2CppMenace.Items.BaseItemTemplate template)
    {
        foreach (var team in All)
            if (team.Accepts(template))
                return true;
        return false;
    }

    // The accessories every team may take (tagged wmgfl_support_item), in id order.
    public static List<Il2CppMenace.Items.AccessoryTemplate> SharedItems()
    {
        var items = new List<Il2CppMenace.Items.AccessoryTemplate>();
        foreach (var template in Templates.All<Il2CppMenace.Items.AccessoryTemplate>())
            if (HasTag(template?.Tags, SupportItemTag))
                items.Add(template);
        items.Sort((a, b) => string.CompareOrdinal(a.GetID(), b.GetID()));
        return items;
    }

    private static bool HasTag(Il2CppSystem.Collections.Generic.List<Il2CppMenace.Tags.TagTemplate> tags, string id)
    {
        if (tags == null)
            return false;
        for (var i = 0; i < tags.Count; i++)
            if (tags[i]?.GetID() == id)
                return true;
        return false;
    }

    public static readonly Team[] All =
    {
        new("ATG01", "limonad",
            new Member("ATG01_MemberA", "Tarkhun"),
            new Member("ATG01_MemberC", "Citro"),
            new Member("ATG01_MemberB", "Bakhmaro"))
        {
            AmmoBaseFire = "active.limonad_launch_rocket",
        },
        // Chiffon spots with the flag and binoculars, Cashmere loads the round, and Taffeta
        // carries and fires the mortar.
        new("MTR01", "fabric",
            new Member("MTR01_MemberC", "Chiffon"),
            new Member("MTR01_MemberB", "Cashmere"),
            new Member("MTR01_MemberA", "Taffeta"))
        {
            AmmoBaseFire = "active.fabric_launch_mortar_frag",
        },
        new("AGL01", "porcelain",
            new RifleMember("AGL01_MemberC", "porcelain_ClukaySR01_WL", "active.porcelain_rifle_suppressive_fire"),
            new Member("AGL01_MemberA", "Celadon"),
            new Member("AGL01_MemberC", "Blanc"),
            new Member("AGL01_MemberB", "Sancai"))
        {
            AmmoBaseFire = "active.porcelain_launch_frag_grenade_salvo",
        },
        // Maggie leads and provides rifle security, Corva operates the coax-rotor UAV and Gleda
        // runs the laptop ground control station.
        new("UAV01", "falconer",
            new RifleMember("UAV01_MemberA", "falconer_AndorisR01_WL", "active.falconer_rifle_security_burst"),
            new Member("UAV01_MemberA", "Maggie"),
            new Member("UAV01_MemberB", "Corva"),
            new Member("UAV01_MemberC", "Gleda"))
        {
            WeaponId = "weapon.wmgfl_falconer",
            AmmoBaseFire = "active.falconer_direct_strike",
        },
    };

    private static readonly Dictionary<string, Team> BySquadId = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, Team> ByLeaderId = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, Team> ByTag = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, Team> ByLockedItemId = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, Team> ByRifleSkillId = new(StringComparer.Ordinal);

    static SupportTeams()
    {
        foreach (var team in All)
        {
            BySquadId[team.SquadId] = team;
            ByLeaderId[team.LeaderId] = team;
            ByTag[team.Tag] = team;
            ByLockedItemId[team.WeaponId] = team;
            ByLockedItemId[team.ArmorId] = team;
            if (team.HasRifle)
                ByRifleSkillId[team.Rifle.SkillId] = team;
        }
    }

    // Verdicts by template pointer, one cache for each id map: these sit under every squaddie
    // validation pass, every body pick and every item removal, and the id string otherwise
    // marshals each time. Il2cpp does not move objects, so a pointer stays a stable key until the
    // templates are rebuilt.
    private static readonly Dictionary<IntPtr, Team> SquadByTemplate = new();
    private static readonly Dictionary<IntPtr, Team> LockedByTemplate = new();
    private static readonly Dictionary<IntPtr, Team> RifleBySkillTemplate = new();
    private static readonly Dictionary<IntPtr, Team> LeaderByTemplate = new();

    public static void ClearCache()
    {
        SquadByTemplate.Clear();
        LeaderByTemplate.Clear();
        LockedByTemplate.Clear();
        RifleBySkillTemplate.Clear();
    }

    // Set by SupportTeamSystem, so a failed lookup is reported.
    internal static Jiangyu.Sdk.IModLog Log;
    private static readonly HashSet<string> Reported = new(StringComparer.Ordinal);

    // A strategy-layer leader. GetTemplate returns the unit template (player_squad.<name>).
    public static Team Of(BaseUnitLeader leader)
    {
        try
        {
            var template = leader?.GetTemplate();
            return template == null ? null : Lookup(template, static t => t.GetID() ?? t.name, BySquadId, SquadByTemplate);
        }
        catch (Exception ex) { return Failed("leader lookup", ex); }
    }

    public static Team Of(EntityTemplate template)
    {
        try
        {
            return template == null ? null : Lookup(template, static t => t.GetID() ?? t.name, BySquadId, SquadByTemplate);
        }
        catch (Exception ex) { return Failed("entity lookup", ex); }
    }

    // A leader template (squad_leader.<name>), which is what a leader's attributes know it by.
    public static Team Of(UnitLeaderTemplate template)
    {
        try
        {
            return template == null ? null : Lookup(template, static t => t.GetID() ?? t.name, ByLeaderId, LeaderByTemplate);
        }
        catch (Exception ex) { return Failed("leader template lookup", ex); }
    }

    // The team whose own tag (wmgfl_team_<name>) this is, or null.
    public static Team OfTag(string tag)
        => tag != null && ByTag.TryGetValue(tag, out var team) ? team : null;

    public static bool IsTeam(BaseUnitLeader leader) => Of(leader) != null;

    public static Team OfRifleSkill(Skill skill)
    {
        try
        {
            var template = skill?.GetTemplate();
            return template == null ? null : Lookup(template, static t => t.GetID() ?? t.name, ByRifleSkillId, RifleBySkillTemplate);
        }
        catch (Exception ex) { return Failed("rifle skill lookup", ex); }
    }

    // A team's own weapon or outfit in that team's own container, which no removal may take off
    // it. The same item anywhere else (another leader's container, should it ever get there) is
    // an ordinary item. Item removals run for every item in the game, so the template verdict is
    // cached and the container's owner is only read for a team's own items.
    public static bool IsLocked(Il2CppMenace.Items.ItemContainer container, Il2CppMenace.Items.Item item)
    {
        try
        {
            var template = item?.GetTemplate();
            var team = template == null ? null : Lookup(template, static t => t.GetID(), ByLockedItemId, LockedByTemplate);
            return team != null && OwnerTeam(container) == team;
        }
        catch (Exception ex)
        {
            Failed("item lock", ex);
            return false;
        }
    }

    // The team a container belongs to: a strategy leader's, or a team's entity in a mission.
    private static Team OwnerTeam(Il2CppMenace.Items.ItemContainer container)
    {
        var owner = container?.GetOwner() as Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase;
        if (owner == null)
            return null;
        if (owner.TryCast<BaseUnitLeader>() is { } leader)
            return Of(leader);
        return owner.TryCast<Entity>() is { } entity ? Of(entity.GetTemplate()) : null;
    }

    // The id is read through a static lambda so a cached verdict costs no allocation, since every
    // unit's skill and spawn point lookups ask.
    private static Team Lookup<T>(T template, Func<T, string> id, Dictionary<string, Team> map, Dictionary<IntPtr, Team> cache)
        where T : Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase
    {
        if (cache.TryGetValue(template.Pointer, out var known))
            return known;
        map.TryGetValue(id(template) ?? "", out var team);
        cache[template.Pointer] = team;
        return team;
    }

    // Reported once for each kind of lookup, since a lookup that throws throws on every call.
    private static Team Failed(string what, Exception ex)
    {
        if (Reported.Add(what))
            Log?.Warn($"support team: {what} failed: {ex.GetType().Name}: {ex.Message}");
        return null;
    }
}
