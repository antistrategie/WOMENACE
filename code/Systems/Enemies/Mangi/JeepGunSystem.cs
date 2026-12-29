using System.Collections.Concurrent;
using AccessTools = HarmonyLib.AccessTools;
using HarmonyMethod = HarmonyLib.HarmonyMethod;
using HarmonyPatcher = HarmonyLib.Harmony;
using Il2CppInterop.Runtime.InteropTypes;
using Il2CppMenace.Tactical;
using Il2CppMenace.Tactical.Skills;
using Il2CppMenace.Tactical.Skills.Effects;
using Il2CppMenace.UI;
using Il2CppMenace.UI.Tactical;
using Jiangyu.Game;
using Jiangyu.Sdk;

namespace WOMENACE.Code;

// Who fires the player's Mangi jeep. The gun is the jeep's own, so a shot is always the jeep's: its
// skill, its ammunition, and its pilot's accuracy and perks. What changes is who may use it.
//
// - With a squad aboard, the squad fires on its own turn and pays the AP (Skill.SetAPConsumer,
//   which vanilla's cost, affordability and payment all read). The squad carries two stand-in
//   skills, hidden unless it sits in a jeep, and the skill bar is given the jeep's own skill in
//   place of each. So the button, the tooltip, the range, the aim and the shot are vanilla's.
// - With nobody aboard, the pilot fires from the gunner's place, and drives from the other. A
//   marker effect that roots the jeep says which. A squad that boards sends the pilot back to the
//   wheel for nothing.
//
// Only the player's vehicle takes part. The enemy's jeep fires as any vehicle does.
public sealed class JeepGunSystem : JiangyuSystem
{
    internal static JeepGunSystem Instance { get; private set; }

    private const string JeepId = "player_vehicle.wmgfl_mangi_jeep";
    private const string AtGunId = "special.wmgfl_jeep_pilot_at_gun";

    // A light weapon grants one skill, and the plasma rifle a second to vent it.
    private static readonly string[] StandInIds = { "active.wmgfl_jeep_passenger_gun", "active.wmgfl_jeep_passenger_gun_second" };

    // The AI asks IsUsable on its worker threads, so these two are filled in from several at once.
    private readonly ConcurrentDictionary<IntPtr, bool> _jeeps = new();
    private readonly ConcurrentDictionary<IntPtr, bool> _guns = new();
    private readonly Dictionary<string, SkillTemplate> _skills = new(StringComparer.Ordinal);
    private readonly HashSet<string> _reported = new(StringComparer.Ordinal);
    private HarmonyPatcher _harmony;
    private int _refreshAt = -1;

    public override void OnInit()
    {
        Instance = this;
        // IsUsable is asked for every skill the AI weighs, and SetSkill is given another skill, so
        // both are patched directly.
        _harmony = new HarmonyPatcher("WOMENACE.JeepGunSystem");
        _harmony.Patch(AccessTools.DeclaredMethod(typeof(Skill), nameof(Skill.IsUsable), new[] { typeof(TargetUsageParams) })
                ?? throw new MissingMethodException(typeof(Skill).FullName, nameof(Skill.IsUsable)),
            postfix: new HarmonyMethod(typeof(JeepGunSystem), nameof(OnIsUsable)));
        _harmony.Patch(AccessTools.DeclaredMethod(typeof(SkillBarButton), nameof(SkillBarButton.SetSkill))
                ?? throw new MissingMethodException(typeof(SkillBarButton).FullName, nameof(SkillBarButton.SetSkill)),
            prefix: new HarmonyMethod(typeof(JeepGunSystem), nameof(OnSetSkill)));
        Context.Patches.Postfix("Il2CppMenace.Tactical.Entity", "ContainEntity", OnBoarded);
        Context.Patches.Prefix("Il2CppMenace.UI.UITactical", "SetActiveActor", OnActiveActor);
        Context.Patches.Prefix("Il2CppMenace.States.TacticalState", "TrySelectSkill", OnTrySelectSkill);
        Context.Patches.Prefix("Il2CppMenace.States.SkillAction", "HandleLeftClickOnTile", OnClickTile);
        Context.Patches.Postfix("Il2CppMenace.Tactical.Skills.Skill", "Use", 2, OnUsed);
    }

    public override void OnSceneLoaded(int buildIndex, string sceneName) => _refreshAt = -1;

    public override void OnTemplatesApplied()
    {
        _jeeps.Clear();
        _guns.Clear();
        _skills.Clear();
    }

    public override void OnUnload()
    {
        try { _harmony?.UnpatchSelf(); }
        finally
        {
            _harmony = null;
            Instance = null;
        }
    }

    internal bool IsPlayerJeep(Actor actor)
    {
        var template = actor?.TryCast<UnitActor>()?.GetTemplate();
        if (template == null)
            return false;
        if (!_jeeps.TryGetValue(template.Pointer, out var isJeep))
            _jeeps[template.Pointer] = isJeep = template.GetID() == JeepId;
        return isJeep && actor.IsPlayer();
    }

    internal static Actor PassengerOf(Actor jeep) => jeep.GetContainedEntity()?.TryCast<Actor>();

    internal bool IsPilotAtGun(Actor jeep) => SkillEffects.FindInstance(jeep.GetSkills(), Template(AtGunId)) != null;

    // The gun's skills on a jeep, in their order. Vanilla hides the twin-gun ones of a single gun.
    internal List<Skill> GunSkills(Actor jeep)
    {
        var guns = new List<Skill>();
        var all = jeep.GetSkills()?.GetAllSkills();
        for (var i = 0; all != null && i < all.Count; i++)
            if (all[i]?.TryCast<Skill>() is { } skill && !skill.IsGarbage() && IsGun(skill.GetTemplate()) && !skill.IsHidden())
                guns.Add(skill);
        return guns;
    }

    // The jeep's skill that a passenger's stand-in fires, or null when its squad sits in no jeep.
    internal Skill GunFor(Actor passenger, int index)
    {
        var jeep = passenger?.GetContainerEntity()?.TryCast<Actor>();
        if (jeep == null || !IsPlayerJeep(jeep))
            return null;
        var guns = GunSkills(jeep);
        if (index >= guns.Count)
            return null;
        Charge(guns[index], passenger);
        return guns[index];
    }

    internal void MovePilot(Actor jeep, bool toGun)
    {
        if (toGun == IsPilotAtGun(jeep))
            return;
        if (toGun)
            SkillEffects.TryAddEffect(jeep, Template(AtGunId), Context.Log.Warn);
        else
            SkillEffects.RemoveInstances(jeep.GetSkills(), Template(AtGunId));
        ShowPilot(jeep);
        Refresh();
    }

    // A frame later, once the skills added and removed have settled.
    internal void Refresh()
    {
        _refreshAt = UnityEngine.Time.frameCount + 1;
        GunnerMountSystem.Instance?.EnsureDriver();
    }

    internal void Tick()
    {
        if (_refreshAt < 0 || UnityEngine.Time.frameCount < _refreshAt)
            return;
        _refreshAt = -1;
        try
        {
            var active = TacticalManager.Get()?.GetActiveActor();
            if (active != null)
                UIManager.Get()?.GetActiveScreen()?.TryCast<UITactical>()?.UpdateActor(active, false);
        }
        catch (Exception ex) { ReportOnce("bar refresh", ex); }
    }

    private void ShowPilot(Actor jeep)
    {
        if (IsPilotAtGun(jeep) && PassengerOf(jeep) == null)
            GunnerMountSystem.Instance?.SeatPilot(jeep);
        else
            GunnerMountSystem.Instance?.UnseatPilot(jeep);
    }

    private bool IsGun(SkillTemplate template)
    {
        if (template == null)
            return false;
        if (_guns.TryGetValue(template.Pointer, out var isGun))
            return isGun;
        var handlers = template.EventHandlers;
        for (var i = 0; handlers != null && i < handlers.Count && !isGun; i++)
            isGun = handlers[i]?.TryCast<ModularVehicleSkill>() != null;
        return _guns[template.Pointer] = isGun;
    }

    private SkillTemplate Template(string id) => Templates.Resolve(id, _skills);

    private static void Charge(Skill gun, Actor payer)
    {
        if (gun.m_APConsumer?.Pointer != payer?.Pointer)
            gun.SetAPConsumer(payer);
    }

    private static void OnIsUsable(Skill __instance, ref bool __result)
    {
        var self = Instance;
        if (self == null || __instance == null)
            return;
        try
        {
            if (!self.IsGun(__instance.GetTemplate()))
                return;
            var jeep = __instance.GetActor();
            if (jeep == null || !self.IsPlayerJeep(jeep))
                return;
            var passenger = PassengerOf(jeep);
            Charge(__instance, passenger);
            if (__result)
                __result = passenger != null
                    ? TacticalManager.Get()?.GetActiveActor()?.Pointer == passenger.Pointer
                    : self.IsPilotAtGun(jeep);
        }
        catch (Exception ex) { self.ReportOnce("gun rule", ex); }
    }

    private static void OnSetSkill(ref Skill __0)
    {
        var self = Instance;
        if (self == null || __0 == null)
            return;
        try
        {
            var index = self.StandInIndex(__0.GetTemplate());
            if (index >= 0 && self.GunFor(__0.GetActor(), index) is { } gun)
                __0 = gun;
        }
        catch (Exception ex) { self.ReportOnce("passenger's button", ex); }
    }

    private int StandInIndex(SkillTemplate template)
    {
        for (var i = 0; template != null && i < StandInIds.Length; i++)
            if (Template(StandInIds[i])?.Pointer == template.Pointer)
                return i;
        return -1;
    }

    // Args: the entity that boards.
    private void OnBoarded(PatchInfo info)
    {
        try
        {
            var jeep = (info.Instance as Il2CppObjectBase)?.TryCast<Actor>();
            if (jeep == null || !IsPlayerJeep(jeep))
                return;
            MovePilot(jeep, false);
            GrantStandIns(PassengerOf(jeep));
            Refresh();
        }
        catch (Exception ex) { ReportOnce("boarding", ex); }
    }

    // Before the bar is drawn for the unit whose turn it is, so a mission loaded from a save has
    // its passengers' skills and its pilot's body too.
    private void OnActiveActor(PatchInfo info)
    {
        try
        {
            var actor = (info.Args is { Count: > 0 } ? info.Args[0] as Il2CppObjectBase : null)?.TryCast<Actor>();
            if (actor == null)
                return;
            if (IsPlayerJeep(actor))
                ShowPilot(actor);
            else if (actor.GetContainerEntity()?.TryCast<Actor>() is { } jeep && IsPlayerJeep(jeep))
                GrantStandIns(actor);
        }
        catch (Exception ex) { ReportOnce("turn start", ex); }
    }

    private void GrantStandIns(Actor passenger)
    {
        if (passenger == null)
            return;
        foreach (var id in StandInIds)
            if (SkillEffects.FindInstance(passenger.GetSkills(), Template(id)) == null)
                SkillEffects.TryAddEffect(passenger, Template(id), Context.Log.Warn);
    }

    // Vanilla holds back a selection or a click while the active unit is busy, which a firing jeep's
    // passenger is not.
    private void OnTrySelectSkill(PatchInfo info)
    {
        if (IsBusyForPassenger((info.Args is { Count: > 0 } ? info.Args[0] as Il2CppObjectBase : null)?.TryCast<Skill>()))
        {
            info.Skip = true;
            info.Result = false;
        }
    }

    private void OnClickTile(PatchInfo info)
    {
        if (IsBusyForPassenger((info.Instance as Il2CppObjectBase)?.TryCast<Il2CppMenace.States.SkillAction>()?.m_Skill))
            info.Skip = true;
    }

    private bool IsBusyForPassenger(Skill skill)
    {
        try
        {
            return skill?.m_APConsumer != null && IsGun(skill.GetTemplate())
                && skill.GetActor() is { } jeep && IsPlayerJeep(jeep) && jeep.GetSkills().IsBusy();
        }
        catch (Exception ex)
        {
            ReportOnce("busy check", ex);
            return false;
        }
    }

    // Vanilla redraws the bar for the unit that fired, which is not the one whose bar is shown.
    private void OnUsed(PatchInfo info)
    {
        try
        {
            var skill = (info.Instance as Il2CppObjectBase)?.TryCast<Skill>();
            if (skill?.m_APConsumer != null && IsGun(skill.GetTemplate()))
                Refresh();
        }
        catch (Exception ex) { ReportOnce("after the shot", ex); }
    }

    private void ReportOnce(string what, Exception ex)
    {
        bool isNew;
        lock (_reported)
            isNew = _reported.Add(what);
        if (isNew)
            Context.Log.Warn($"jeep gun: {what} failed: {ex.GetType().Name}: {ex.Message}");
    }
}

// A passenger's stand-in for one of the jeep's gun skills, by its place among them.
[JiangyuType("JeepPassengerGun")]
public sealed partial class JeepPassengerGun : SkillEventHandlerTemplate
{
    public int Index;

    public override SkillEventHandler Create() => new JeepPassengerGunHandler { Index = Index };
}

[JiangyuType("JeepPassengerGunHandler")]
public sealed partial class JeepPassengerGunHandler : SkillEventHandler
{
    public int Index;

    private Skill Gun()
    {
        try { return JeepGunSystem.Instance?.GunFor(GetActor(), Index); }
        catch { return null; }
    }

    public override bool IsHidden() => Gun() == null;

    public override bool IsUsable() => Gun() is { } gun && gun.IsUsable() && gun.IsAffordable();
}

// Moves the pilot of an empty jeep to the gun, or back to the wheel. Hidden with a squad aboard,
// when the key it shares is Eject Passengers'.
[JiangyuType("JeepSwitchSeat")]
public sealed partial class JeepSwitchSeat : SkillEventHandlerTemplate
{
    public bool ToGun;

    public override SkillEventHandler Create() => new JeepSwitchSeatHandler { ToGun = ToGun };
}

[JiangyuType("JeepSwitchSeatHandler")]
public sealed partial class JeepSwitchSeatHandler : SkillEventHandler
{
    public bool ToGun;

    public override bool IsHidden()
    {
        try
        {
            var jeeps = JeepGunSystem.Instance;
            var jeep = GetActor();
            return jeeps == null || jeep == null || !jeeps.IsPlayerJeep(jeep) || JeepGunSystem.PassengerOf(jeep) != null
                || jeeps.IsPilotAtGun(jeep) == ToGun || jeeps.GunSkills(jeep).Count == 0;
        }
        catch { return true; }
    }

    public override bool IsUsable()
    {
        try { return GetActor() is { } jeep && JeepGunSystem.PassengerOf(jeep) == null; }
        catch { return false; }
    }

    public override void OnUse(Actor _user, Tile _targetTile, UsageParameter _usageParams, ref bool _applyToTile)
    {
        try
        {
            if ((_user ?? GetActor()) is { } jeep)
                JeepGunSystem.Instance?.MovePilot(jeep, ToGun);
        }
        catch (Exception ex) { Log.Warn($"jeep gun: switching seats failed: {ex.GetType().Name}: {ex.Message}"); }
    }
}
