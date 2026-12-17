using AccessTools = HarmonyLib.AccessTools;
using HarmonyMethod = HarmonyLib.HarmonyMethod;
using HarmonyPatcher = HarmonyLib.Harmony;
using Il2CppInterop.Runtime.InteropTypes;
using Il2CppMenace.Tactical;
using Il2CppMenace.Tactical.Skills;
using Jiangyu.Game.Audio;
using Jiangyu.Sdk;

namespace WOMENACE.Code;

// The ammo a support team fires in a mission, from the boxes in its Loadout (AmmoLoadout).
//
// The team's weapon grants every fire skill it can load, its base fire and Switch Ammo. The bar
// gives a weapon three buttons and skips any skill whose IsHidden is true without using one up
// (BaseSkillBarItemSlot.SetItem), and IsHidden is asked afresh on every redraw. So only the chosen
// ammo shows, and a hidden skill keeps its own uses for when it is chosen again. A box with
// several modes shows them all, and they draw on one pool of uses (SyncGroup). The chosen ammo's
// skills and the weapon's others share the slot's three buttons.
//
// - Uses: Skill.OnMissionStarted (0x712020) resets max and current uses from the template, and a
//   postfix then adds each loaded box's uses to the fire skill it loads.
// - Switch Ammo: TacticalState.TrySelectSkill is where a click and a hotkey on a skill both go.
//   For Switch Ammo it opens the panel (AmmoSwitchPanel) and selects nothing. While the panel is
//   open its number keys pick its rows, and the bar's skills that share those keys are skipped.
//   Choosing an ammo costs the switch skill's AP and redraws the bar.
// - Range bonuses: a ChangeRangesOfSkillsConditional handler (Steady Gun's) puts every range
//   back and then widens only the skills SkillContainer.QueryActives returns, which leaves out
//   hidden ones (RVA 0x7D4A70). A switch changes which fire skill is hidden, so it runs the
//   container's Update, as a skill use does, and the chosen ammo takes the bonus at once.
//
// The choice lasts for the mission. A mission loaded from a save starts back on the base fire.
public sealed class AmmoSwapSystem : JiangyuSystem
{
    internal const string EfficientPackingId = "perk.wmgfl_support_efficient_packing";
    internal static AmmoSwapSystem Instance;
    private HarmonyPatcher _harmony;

    private enum Kind { None, Base, Fire, Switch }

    private readonly record struct Role(Kind Kind, SupportTeams.Team Team, string Id);

    private static readonly Role NoRole = new(Kind.None, null, null);

    // A team's ammo in one mission: the boxes loaded for each fire skill, the uses they add and
    // the fire skill chosen.
    internal sealed class Ammo
    {
        public Ammo(SupportTeams.Team team)
        {
            Team = team;
            Selected = team.AmmoBaseFire;
            var baseBox = AmmoLoadout.BoxForFire(team, team.AmmoBaseFire);
            if (baseBox != null && baseBox.FireSkillIds.Length > 1)
                foreach (var fire in baseBox.FireSkillIds)
                    _groups[fire] = baseBox.FireSkillIds;
        }

        public SupportTeams.Team Team { get; }
        public string Selected { get; set; }
        // Whether a box loads a fire skill other than the base one, which is what makes a switch
        // worth offering.
        public bool HasOtherAmmo { get; private set; }

        private readonly Dictionary<string, int> _boxes = new(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _bonus = new(StringComparer.Ordinal);
        private readonly Dictionary<string, string[]> _groups = new(StringComparer.Ordinal);

        public int BoxesFor(string fire) => _boxes.TryGetValue(fire, out var n) ? n : 0;
        public int BonusFor(string fire) => _bonus.TryGetValue(fire, out var n) ? n : 0;
        public string[] GroupOf(string fire) => _groups.TryGetValue(fire, out var group) ? group : null;

        public bool IsSelected(string fire)
        {
            if (Selected == fire)
                return true;
            var group = GroupOf(fire);
            return group != null && Array.IndexOf(group, Selected) >= 0;
        }

        public void Add(AmmoLoadout.Box box)
        {
            if (box.FireSkillId != Team.AmmoBaseFire)
                HasOtherAmmo = true;
            foreach (var fire in box.FireSkillIds)
            {
                _boxes[fire] = BoxesFor(fire) + 1;
                _bonus[fire] = BonusFor(fire) + box.UsesPerBox;
                if (box.FireSkillIds.Length > 1)
                    _groups[fire] = box.FireSkillIds;
            }
        }
    }

    // Skill template pointer -> its part in a Loadout. IsHidden runs for every skill on every
    // bar redraw, so each template is judged once. OnTemplatesApplied drops the map.
    private readonly Dictionary<IntPtr, Role> _roles = new();
    // Actor pointer -> its ammo this mission. Cleared on every scene change.
    private readonly Dictionary<IntPtr, Ammo> _actors = new();
    private readonly AmmoSwitchPanel _panel = new();
    private readonly HashSet<string> _reported = new(StringComparer.Ordinal);

    public override void OnInit()
    {
        Instance = this;
        AmmoLoadout.Context = Context;
        // IsHidden sits under every bar redraw, so it is patched directly rather than through the
        // SDK's boxed PatchInfo.
        _harmony = new HarmonyPatcher("WOMENACE.AmmoSwapSystem");
        _harmony.Patch(AccessTools.DeclaredMethod(typeof(Skill), nameof(Skill.IsHidden))
                ?? throw new MissingMethodException(typeof(Skill).FullName, nameof(Skill.IsHidden)),
            postfix: new HarmonyMethod(typeof(AmmoSwapSystem), nameof(OnIsHidden)));
        Context.Patches.Postfix("Il2CppMenace.Tactical.Skills.Skill", "OnMissionStarted", 0, OnSkillMissionStarted);
        Context.Patches.Postfix("Il2CppMenace.Tactical.Skills.Skill", "OnAfterUse", 1, OnSkillAfterUse);
        Context.Patches.Prefix("Il2CppMenace.States.TacticalState", "TrySelectSkill", OnTrySelectSkill);
        Context.Patches.Postfix("Il2CppMenace.States.TacticalState", "OnActiveActorChanged", _ => _panel.Close());
        Context.Patches.Prefix("Il2CppMenace.UI.Tactical.SkillBar", "OnBackKeyUp", OnBackKey);
    }

    public override void OnSceneLoaded(int buildIndex, string sceneName)
    {
        _actors.Clear();
        _panel.Forget();
    }

    public override void OnTemplatesApplied() => _roles.Clear();

    public override void OnUnload()
    {
        try { _harmony?.UnpatchSelf(); }
        finally
        {
            _harmony = null;
            if (Instance == this)
                Instance = null;
        }
    }

    private Role RoleOf(SkillTemplate template)
    {
        if (template == null)
            return NoRole;
        if (_roles.TryGetValue(template.Pointer, out var role))
            return role;
        role = NoRole;
        var id = template.GetID();
        foreach (var team in SupportTeams.All)
        {
            if (!team.HasAmmoLoadout || id == null)
                continue;
            var baseBox = AmmoLoadout.BoxForFire(team, team.AmmoBaseFire);
            if (id == team.AmmoBaseFire || (baseBox != null && Array.IndexOf(baseBox.FireSkillIds, id) >= 0))
                role = new Role(Kind.Base, team, id);
            else if (id == team.SwitchAmmoId)
                role = new Role(Kind.Switch, team, id);
            else if (AmmoLoadout.FiresOf(team).Contains(id))
                role = new Role(Kind.Fire, team, id);
            if (role.Kind != Kind.None)
                break;
        }
        _roles[template.Pointer] = role;
        return role;
    }

    // The actor's ammo, read from the team's Loadout the first time it is asked for in a
    // mission. It is kept only once the inventory is readable, so an early ask cannot fix the
    // mission on an empty Loadout.
    internal Ammo For(Actor actor, SupportTeams.Team team)
    {
        if (actor == null || team == null)
            return null;
        if (_actors.TryGetValue(actor.Pointer, out var ammo))
            return ammo;
        ammo = new Ammo(team);
        bool readable;
        try { readable = Jiangyu.Game.Strategy.Inventory.Owned != null; }
        catch { readable = false; }
        var slots = AmmoLoadout.LoadoutOrNull(Context, team);
        for (var i = 0; slots != null && i < slots.Length; i++)
        {
            var box = AmmoLoadout.BoxOf(AmmoLoadout.ResolveItem(slots[i]));
            if (box != null && box.Team == team.Name)
                ammo.Add(box);
        }
        if (readable)
        {
            _actors[actor.Pointer] = ammo;
            Context.Log.Debug($"loadout: '{team.Name}' fields {string.Join(", ", AmmoLoadout.FiresOf(team).Select(f => $"{f} x{ammo.BoxesFor(f)} (+{ammo.BonusFor(f)})"))}");
        }
        return ammo;
    }

    private static void OnIsHidden(Skill __instance, ref bool __result)
    {
        var self = Instance;
        if (__result || self == null || __instance == null)
            return;
        try
        {
            var role = self.RoleOf(__instance.GetTemplate());
            if (role.Kind == Kind.None)
                return;
            // With no actor (a strategy screen), the weapon shows its base fire only.
            var ammo = self.For(__instance.GetActor(), role.Team);
            __result = role.Kind switch
            {
                Kind.Base => ammo != null && !ammo.IsSelected(role.Id),
                Kind.Fire => ammo == null || !ammo.IsSelected(role.Id) || ammo.BoxesFor(role.Id) == 0,
                Kind.Switch => ammo == null || !ammo.HasOtherAmmo,
                _ => false,
            };
        }
        catch (Exception ex) { self.ReportOnce("hide rule", ex); }
    }

    private void OnSkillMissionStarted(PatchInfo info)
    {
        try
        {
            var skill = (info.Instance as Il2CppObjectBase)?.TryCast<Skill>();
            var role = RoleOf(skill?.GetTemplate());
            if (role.Kind is not (Kind.Base or Kind.Fire))
                return;
            var actor = skill.GetEntity()?.TryCast<Actor>() ?? skill.GetActor();
            var ammo = For(actor, role.Team);
            if (ammo == null)
            {
                Context.Log.Warn($"loadout: '{role.Id}' started a mission with no actor, so its boxes add no uses");
                return;
            }
            var boxes = ammo.BoxesFor(role.Id);
            var extraPerBox = ExtraUsesPerBox(actor);
            var bonus = ammo.BonusFor(role.Id) + boxes * extraPerBox;
            if (bonus <= 0)
                return;
            skill.SetMaxUses(skill.GetMaxUses() + bonus);
            skill.SetUses(skill.GetUses() + bonus);
            Context.Log.Debug($"loadout: '{role.Id}' +{bonus} uses from {boxes} box(es) (extraPerBox={extraPerBox}), now {skill.GetUses()}/{skill.GetMaxUses()}");
        }
        catch (Exception ex) { ReportOnce("mission-start uses", ex); }
    }

    internal static int ExtraUsesPerBox(Actor actor)
    {
        try
        {
            var skills = actor?.GetSkills()?.GetAllSkills();
            for (var i = 0; skills != null && i < skills.Count; i++)
                if (skills[i]?.TryCast<Skill>()?.GetTemplate()?.GetID() == EfficientPackingId)
                    return 1;
        }
        catch (Exception ex) { Instance?.ReportOnce("extra uses per box", ex); }
        return 0;
    }

    internal static int ExtraUsesPerBox(Il2CppMenace.Strategy.BaseUnitLeader leader)
    {
        try
        {
            if (leader == null)
                return 0;
            var perk = Templates.ById<Il2CppMenace.Strategy.PerkTemplate>(EfficientPackingId);
            return perk != null && leader.HasPerk(perk) ? 1 : 0;
        }
        catch (Exception ex) { Instance?.ReportOnce("extra uses per box", ex); }
        return 0;
    }

    private void OnSkillAfterUse(PatchInfo info)
        => SyncGroup((info.Instance as Il2CppObjectBase)?.TryCast<Skill>());

    // Modes sharing a multi-skill box deduct from one uses pool, so consuming one updates every
    // sibling mode on the actor. A skill that spends its use outside Skill.Use calls this itself.
    internal static void SyncGroup(Skill skill)
    {
        var self = Instance;
        if (self == null || skill == null)
            return;
        try
        {
            var role = self.RoleOf(skill.GetTemplate());
            if (role.Kind is not (Kind.Base or Kind.Fire))
                return;
            var actor = skill.GetEntity()?.TryCast<Actor>() ?? skill.GetActor();
            var group = self.For(actor, role.Team)?.GroupOf(role.Id);
            if (group == null || group.Length <= 1)
                return;
            var remaining = skill.GetUses();
            var all = actor?.GetSkills()?.GetAllSkills();
            for (var i = 0; all != null && i < all.Count; i++)
            {
                var other = all[i]?.TryCast<Skill>();
                var otherId = other?.GetTemplate()?.GetID();
                if (other == null || otherId == null || otherId == role.Id)
                    continue;
                if (Array.IndexOf(group, otherId) >= 0)
                    other.SetUses(remaining);
            }
        }
        catch (Exception ex) { self.ReportOnce("shared pool sync", ex); }
    }

    // A skill that runs its own effect in place of Skill.Use still counts as used: the actor is
    // marked as acted, its movement overlay redraws for the spent AP, and the perks and barks that
    // listen for skill use hear it.
    internal static void RecordManualUse(Actor actor, Skill skill, Tile tile)
    {
        actor.GetSkills()?.OnSkillUsed(skill, tile);
        actor.OnSkillUsed(skill);
        TacticalManager.Get()?.InvokeOnSkillUse(actor, skill, tile);
    }

    private void OnTrySelectSkill(PatchInfo info)
    {
        try
        {
            // A number key picks a row of the open panel, not the bar's skill that shares it.
            if (_panel.TakeKey())
            {
                info.Skip = true;
                info.Result = false;
                return;
            }
            var skill = (info.Args is { Count: > 0 } ? info.Args[0] as Il2CppObjectBase : null)?.TryCast<Skill>();
            var role = RoleOf(skill?.GetTemplate());
            if (role.Kind != Kind.Switch)
                return;
            info.Skip = true;
            info.Result = false;
            var actor = skill.GetActor();
            var ammo = For(actor, role.Team);
            if (ammo != null)
                _panel.Toggle(this, actor, skill, ammo);
        }
        catch (Exception ex) { ReportOnce("switch select", ex); }
    }

    // Esc closes the panel before it does anything else.
    private void OnBackKey(PatchInfo info)
    {
        if (!_panel.IsOpen)
            return;
        _panel.Close();
        info.Skip = true;
        info.Result = true;
    }

    // Chooses the ammo the actor fires, for the switch skill's AP. Choosing the ammo already
    // chosen only closes the panel.
    internal void Select(Actor actor, Skill switchSkill, string fire)
    {
        try
        {
            var role = RoleOf(switchSkill?.GetTemplate());
            var ammo = For(actor, role.Team);
            if (ammo == null)
                return;
            if (ammo.Selected == fire)
            {
                _panel.Close();
                return;
            }
            var cost = switchSkill.GetActionPointCost();
            if (actor.GetActionPoints() < cost)
            {
                Sound.RightClick();
                return;
            }
            actor.SetActionPoints(actor.GetActionPoints() - cost, false);
            ammo.Selected = fire;
            actor.GetSkills()?.Update();
            // A fire skill being aimed is the old ammo's, which is hidden now.
            var state = Il2CppMenace.States.TacticalState.Get();
            if (RoleOf(state?.GetSelectedSkill()?.GetTemplate()).Kind is Kind.Base or Kind.Fire)
                state.CancelCurrentAction();
            Sound.Click();
            _panel.Close();
            Bar()?.UpdateSkills();
            Context.Log.Debug($"loadout: '{ammo.Team.Name}' switched to '{fire}' for {cost} AP");
        }
        catch (Exception ex) { ReportOnce("switch", ex); }
    }

    internal static Il2CppMenace.UI.Tactical.SkillBar Bar()
        => Il2CppMenace.UI.UIManager.Get()?.GetActiveScreen()?.TryCast<Il2CppMenace.UI.UITactical>()?.GetSkillBar();

    internal void ReportOnce(string what, Exception ex)
    {
        if (_reported.Add(what))
            Context.Log.Warn($"loadout: {what} failed: {ex.GetType().Name}: {ex.Message}");
    }
}
