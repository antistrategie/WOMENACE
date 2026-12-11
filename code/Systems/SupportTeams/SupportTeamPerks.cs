using Il2CppMenace.Tactical;
using Il2CppMenace.Tactical.Skills;
using Il2CppMenace.Tactical.Skills.Effects;
using Il2CppMenace.Tactical.Skills.SkillFilters;
using Jiangyu.Sdk;

namespace WOMENACE.Code;

// Points Crew Drill's ChangeActionPointCost at the attacks of the teams' own weapons. The handler
// is Quick Hands' own (its CostDelta and CostMin carry over), and its SkillFilter is an
// Odin-routed ISkillFilter that KDL cannot author, so it is replaced once templates are applied.
//
// Firepower! is Murdock's Overtime with a higher threshold. Overtime follows up only on a hit that
// takes the target from above HpThreshold to at or below it (OvertimeHandler.OnTargetHit, RVA
// 0x800360, compares m_HpPctBefore from OnBeforeTargetHit with the HP after the hit). Firepower!
// follows up on any hit that leaves the target alive at or below it, so for its handler alone the
// HP before the hit is read as full.
//
// The support Camouflage Kit's effect is Steady Gun's, and its handler is rewritten in KDL, which
// builds a fresh one without Steady Gun's Odin-only StationaryCondition. The condition is put back
// once templates are applied, so the Concealment holds only after a turn standing still.
public sealed class SupportTeamPerkSystem : JiangyuSystem
{
    private const string CrewDrillId = "perk.wmgfl_support_crew_drill";
    private const string FirepowerId = "perk.wmgfl_porcelain_firepower";
    private const string CamouflageId = "effect.wmgfl_support_camouflage";

    private IntPtr _firepowerOvertime;

    public override void OnInit()
    {
        Context.Patches.Postfix(typeof(OvertimeHandler).FullName, nameof(OvertimeHandler.OnBeforeTargetHit), OnOvertimeBeforeTargetHit);
    }

    private void OnOvertimeBeforeTargetHit(PatchInfo info)
    {
        try
        {
            if (_firepowerOvertime == IntPtr.Zero)
                return;
            var handler = (info.Instance as Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase)?.TryCast<OvertimeHandler>();
            if (handler?.m_Template?.Pointer == _firepowerOvertime)
                handler.m_HpPctBefore = 1f;
        }
        catch (Exception ex)
        {
            Context.Log.Warn($"support team perks: firepower hit failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    public override void OnTemplatesApplied()
    {
        InstallCrewDrillFilter();
        FindFirepower();
        InstallCamouflageCondition();
    }

    private void InstallCamouflageCondition()
    {
        try
        {
            var handlers = Templates.ById<SkillTemplate>(CamouflageId)?.EventHandlers;
            for (var i = 0; handlers != null && i < handlers.Count; i++)
            {
                if (handlers[i]?.TryCast<ChangePropertyConditional>() is not { } change)
                    continue;
                change.Condition = new StationaryCondition().Cast<ITacticalCondition>();
                return;
            }
            Context.Log.Warn($"support team perks: {CamouflageId} has no ChangePropertyConditional handler");
        }
        catch (Exception ex)
        {
            Context.Log.Warn($"support team perks: camouflage condition failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private void FindFirepower()
    {
        _firepowerOvertime = IntPtr.Zero;
        try
        {
            var handlers = Templates.ById<SkillTemplate>(FirepowerId)?.EventHandlers;
            var overtime = handlers != null && handlers.Count > 0 ? handlers[0]?.TryCast<Overtime>() : null;
            if (overtime == null)
            {
                Context.Log.Warn($"support team perks: {FirepowerId} has no Overtime at 0");
                return;
            }
            _firepowerOvertime = overtime.Pointer;
        }
        catch (Exception ex)
        {
            Context.Log.Warn($"support team perks: firepower lookup failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private void InstallCrewDrillFilter()
    {
        try
        {
            var handlers = Templates.ById<SkillTemplate>(CrewDrillId)?.EventHandlers;
            var cost = handlers != null && handlers.Count > 0
                ? handlers[0]?.TryCast<ChangeActionPointCost>()
                : null;
            if (cost == null)
            {
                Context.Log.Warn($"support team perks: {CrewDrillId} has no ChangeActionPointCost at 0");
                return;
            }
            cost.SkillFilter = new SupportWeaponAttackFilter().Cast<ISkillFilter>();
        }
        catch (Exception ex)
        {
            Context.Log.Warn($"support team perks: crew drill filter failed: {ex.GetType().Name}: {ex.Message}");
        }
    }
}

// A shot of a team's own weapon: an attack, or a fire skill its Loadout can switch to. The
// SPARCS Round is no attack, because it rolls no hit, and still counts. Switch Ammo and Set Up come
// from the same weapon and are neither, so they keep their cost.
[JiangyuType("SupportWeaponAttackFilter", Interfaces = new[] { typeof(ISkillFilter) })]
public sealed partial class SupportWeaponAttackFilter : Il2CppSystem.Object
{
    private static HashSet<string> _fires;

    public bool Matches(Skill _skill)
    {
        try
        {
            if (_skill == null)
                return false;
            var id = _skill.GetItem()?.GetTemplate()?.GetID();
            if (id == null)
                return false;
            foreach (var team in SupportTeams.All)
                if (team.WeaponId == id)
                    return _skill.IsAttack() || Fires().Contains(_skill.GetTemplate()?.GetID() ?? "");
            return false;
        }
        catch
        {
            return false;
        }
    }

    private static HashSet<string> Fires()
    {
        if (_fires == null)
        {
            var fires = new HashSet<string>();
            foreach (var team in SupportTeams.All)
                fires.UnionWith(AmmoLoadout.FiresOf(team));
            _fires = fires;
        }
        return _fires;
    }
}

// Lemonade, Limonad's starting perk. Each drink gives the team ActionPoints and one more stack
// of Tipsy, which stays to the end of the mission. The drinks are counted by Tipsy's stack
// count, which a mid-mission save keeps, so MaxDrinks is a cap for the whole mission while the
// skill's own uses are a budget the game refills every turn. The uses are set back to the
// drinks left at each turn start, and IsUsable holds the cap if a refill lands after that.
//
// A drink can take the team past its maximum AP. Actor.SetActionPoints caps AP at the maximum
// (RVA 0x677FC0), so a drink sets them uncapped and raises the maximum by what goes over it until
// the turn ends, as vanilla's GainActionPointsHandler does. Without the raise, the next AP the
// team spends would cap them back.
[JiangyuType("Lemonade")]
public sealed partial class Lemonade : SkillEventHandlerTemplate
{
    public int ActionPoints = 50;
    public int MaxDrinks = 3;
    public SkillTemplate Tipsy;

    public override SkillEventHandler Create()
        => new LemonadeHandler { ActionPoints = ActionPoints, MaxDrinks = MaxDrinks, Tipsy = Tipsy };
}

[JiangyuType("LemonadeHandler")]
public sealed partial class LemonadeHandler : SkillEventHandler
{
    public int ActionPoints = 50;
    public int MaxDrinks = 3;
    public SkillTemplate Tipsy;

    // What the drinks have raised the maximum AP by this turn.
    private int _raisedMax;

    public override bool IsUsable()
    {
        try
        {
            return Drinks(GetActor()) < MaxDrinks;
        }
        catch
        {
            return true;
        }
    }

    public override void OnMissionStarted()
    {
        _raisedMax = 0;
        SyncUses();
    }

    public override void OnTurnStart() => SyncUses();

    // The raise comes off the current properties as well, since nothing may rebuild them before
    // the next turn fills the team's AP from its maximum.
    public override void OnTurnEnd()
    {
        if (_raisedMax == 0)
            return;
        try
        {
            var properties = GetActor()?.GetCurrentProperties();
            if (properties != null)
                properties.ActionPoints -= _raisedMax;
        }
        catch (Exception ex)
        {
            Log.Warn($"lemonade: maximum AP reset failed: {ex.GetType().Name}: {ex.Message}");
        }
        _raisedMax = 0;
    }

    public override void OnUpdate(EntityProperties properties)
    {
        if (_raisedMax > 0 && properties != null)
            properties.ActionPoints += _raisedMax;
    }

    public override void OnRoundStart() => SyncUses();

    public override void OnUse(Actor _user, Tile _targetTile, UsageParameter _usageParams, ref bool _applyToTile)
    {
        try
        {
            var actor = _user ?? GetActor();
            if (actor == null)
                return;
            var points = actor.GetActionPoints() + ActionPoints;
            var properties = actor.GetCurrentProperties();
            var over = properties == null ? 0 : points - properties.GetActionPoints();
            if (over > 0)
            {
                _raisedMax += over;
                properties.ActionPoints += over;
            }
            actor.SetActionPointsUnsafe(points);
            actor.MarkMovementTilesAsDirty();
            AddDrink(actor);
        }
        catch (Exception ex)
        {
            Log.Warn($"lemonade: drink failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private int Drinks(Actor actor)
    {
        if (actor == null || Tipsy == null)
            return 0;
        var tipsy = SkillEffects.FindInstance(actor.GetSkills(), Tipsy);
        return tipsy == null ? 0 : Math.Max(1, tipsy.StackCount);
    }

    private void AddDrink(Actor actor)
    {
        if (Tipsy == null)
            return;
        var skills = actor.GetSkills();
        var tipsy = SkillEffects.FindInstance(skills, Tipsy);
        if (tipsy == null)
        {
            if (!SkillEffects.TryAddEffect(actor, Tipsy, message => Log.Warn($"lemonade: {message}")))
                return;
            tipsy = SkillEffects.FindInstance(skills, Tipsy);
            if (tipsy != null)
                tipsy.StackCount = 1;
        }
        else
            tipsy.StackCount = Math.Min(MaxDrinks, Math.Max(1, tipsy.StackCount) + 1);
        RallyBarsSystem.RefreshStatusIcons(actor);
    }

    // The game consumes a use after OnUse returns, so the uses are only set where no use is in
    // flight.
    private void SyncUses()
    {
        try
        {
            var parent = ParentSkill;
            if (parent == null)
                return;
            parent.SetMaxUses(MaxDrinks);
            parent.SetUses(Math.Max(0, MaxDrinks - Drinks(GetActor())));
        }
        catch (Exception ex)
        {
            Log.Warn($"lemonade: uses sync failed: {ex.GetType().Name}: {ex.Message}");
        }
    }
}

// Tipsy, the stacks Lemonade leaves. Each stack takes AccuracyPenaltyPerStack off the team's
// Accuracy, and the icon shows the count.
[JiangyuType("Tipsy")]
public sealed partial class Tipsy : SkillEventHandlerTemplate
{
    public float AccuracyPenaltyPerStack = 0.1f;

    public override SkillEventHandler Create() => new TipsyHandler { AccuracyPenaltyPerStack = AccuracyPenaltyPerStack };
}

[JiangyuType("TipsyHandler")]
public sealed partial class TipsyHandler : SkillEventHandler
{
    public float AccuracyPenaltyPerStack = 0.1f;

    public override bool HasStackCountDisplayed() => true;

    public override void OnUpdate(EntityProperties properties)
    {
        var parent = ParentSkill;
        if (properties == null || parent == null)
            return;
        var stacks = Math.Max(1, parent.StackCount);
        properties.AccuracyMult *= Math.Max(0f, 1f - AccuracyPenaltyPerStack * stacks);
    }
}

// Fire Correction, Fabric's starting perk: an attack on a target with one of the team's allies
// within Radius tiles of it deals DamageBonus more damage. The bonus is counted when the attack is
// built, and a shot that gets it raises the perk's floating text.
[JiangyuType("SpotterDamage")]
public sealed partial class SpotterDamage : SkillEventHandlerTemplate
{
    public float DamageBonus = 0.15f;
    public int Radius = 5;

    public override SkillEventHandler Create() => new SpotterDamageHandler { DamageBonus = DamageBonus, Radius = Radius };
}

[JiangyuType("SpotterDamageHandler")]
public sealed partial class SpotterDamageHandler : SkillEventHandler
{
    public float DamageBonus = 0.15f;
    public int Radius = 5;

    private Skill _builtSkill;
    private bool _builtSpotted;

    public override void OnBeforeAnySkillUsed(Skill _skill, Tile _fromTile, Tile _targetTile, EntityProperties _properties, Entity _overrideTargetEntity)
    {
        try
        {
            if (_skill == null || !_skill.IsAttack() || _properties == null)
                return;
            var target = _overrideTargetEntity?.GetTile() ?? _targetTile;
            _builtSkill = _skill;
            _builtSpotted = HasSpotter(GetActor(), target);
            if (_builtSpotted)
                _properties.DamageMult *= 1f + DamageBonus;
        }
        catch (Exception ex)
        {
            Log.Warn($"fire correction: pre-attack failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    // The damage preview shows no number for the bonus, so a real attack that gets it says so over
    // the team. Attacks are built for every hovered tile as well as for the shot, so the use reads
    // the last build, which is the shot's own target.
    public override void OnAnySkillUsed(Skill _skill)
    {
        try
        {
            if (_builtSpotted && _skill != null && _skill.Pointer == _builtSkill?.Pointer && _skill.IsAttack())
                ParentSkill?.TriggerDisplayText(GetActor());
        }
        catch (Exception ex)
        {
            Log.Warn($"fire correction: text failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private bool HasSpotter(Actor owner, Tile target)
    {
        if (owner == null || target == null)
            return false;
        var found = false;
        TacticalManager.Get()?.ForEachActor((Il2CppSystem.Action<Actor>)(Action<Actor>)(other =>
        {
            if (found || other == null || other.Pointer == owner.Pointer || !other.IsAlive() || !other.IsAlliedWith(owner))
                return;
            if (other.GetTile() is { } tile && Pierce.Distance(target, tile) <= Radius)
                found = true;
        }));
        return found;
    }
}
