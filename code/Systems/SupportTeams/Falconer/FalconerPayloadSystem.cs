using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.Injection;
using Il2CppInterop.Runtime.InteropTypes;
using Il2CppMenace;
using Il2CppMenace.Tactical;
using Il2CppMenace.Tactical.AI;
using Il2CppMenace.Tactical.Skills;
using Il2CppMenace.Tactical.TileEffects;
using Il2CppStem;
using Jiangyu.Sdk;
using UnityEngine;
using NQuaternion = System.Numerics.Quaternion;
using NVector3 = System.Numerics.Vector3;

namespace WOMENACE.Code;

// Drives Team Falconer's specialised payload mechanics:
//
// - Direct Strike (active.falconer_direct_strike): strips the grenade shell mesh, trails, and
//   smoke particles and attaches a spinning Falconer coaxial UAV flying cleanly to the target.
// - Loitering Ambush (active.falconer_loitering_ambush): launches a high-concealment
//   player_falconer_loiter_drone unit with a red 3-tile perimeter border on the ground for up to
//   5 rounds. Triggers on per-tile entry (InvokeOnMovement) or enemy turn end inside range
//   (InvokeOnTurnEnd), displays "Loitering Active!" floating text, lifts off, dives into the
//   target, and deals directional AP damage across 3 elements.
// - Smoke Dispenser (active.falconer_mine_dispenser, an ID kept so saved Loadouts still find the
//   box): flies a coaxial drone down a player-chosen 5-tile line and drops a smoke canister on
//   each tile below it, each one smoking the open tiles of the 3x3 round it with vanilla's smoke
//   grenade cloud, so the run lays a 3-tile-wide strip before climbing out.
// - Drone Swarm Box: Harassment hovers 3 drones near Falconer and flies them into open tiles in
//   the target zone to spawn 3 autonomous PlayerAI mini-drones (SwarmDeploy trigger). Coordinated
//   Strike hovers 3 drones near Falconer and executes 3 consecutive converging strikes in
//   Left, Right, Rear order (SwarmAttack trigger).
public sealed class FalconerPayloadSystem : JiangyuSystem
{
    private const string DirectStrikeId = "active.falconer_direct_strike";
    private const string FalconDeployId = "active.deploy_recon_skybot";
    private const string RocketSkillId = "active.launch_rocket";
    private const string LoiterSkillId = "active.falconer_loitering_ambush";
    private const string LoiterEntityId = "player_falconer_loiter_drone";
    private const string SmokeDispenserId = "active.falconer_mine_dispenser";
    private const string SmokeEffectId = "tile_effect.smoke_grenade";
    private const string SwarmHarassId = "active.falconer_swarm_harassment";
    private const string SwarmStrikeId = "active.falconer_swarm_coordinated_strike";
    private const string SwarmDroneEntityId = "player_falconer_swarm_drone";

    private const int LoiterWatchRadius = 3;
    private const int LoiterLifetimeRounds = 5;
    private const int LoiterDamage = 100;
    private const int LoiterArmorPen = 135;
    private const int LoiterArmorDamage = 70;
    private const byte LoiterElementsHit = 3;
    private const float LoiterSuppression = 28f;
    private const int SwarmStrikeDamage = 100;
    private const int SwarmStrikeArmorPen = 135;
    private const int SwarmStrikeArmorDamage = 70;
    private const byte SwarmStrikeElementsHit = 3;
    private const float SwarmStrikeSuppression = 15f;
    private const float DirectDroneScale = 1.0f;
    private const float WaiterPropScale = 1.0f;
    private const float DispenserDroneScale = 1.0f;
    private const float SwarmDroneScale = 1.0f;
    private const float SwarmDeployHoverDuration = 0.55f;
    private const float SwarmDeployFlightDuration = 0.85f;
    private const float SwarmStrikeHoverDuration = 0.90f;
    private const float SwarmStrikeBaseFlightDuration = 1.05f;
    private const float SwarmStrikeImpactStagger = 0.24f;
    private const float DispenserCruiseHeight = 5.4f;
    private const float DispenserTransitSpeed = 28.0f;
    private const float DispenserDropSpeed = 18.0f;
    private const float DispenserExitDuration = 0.65f;
    private const float CanisterFallDuration = 0.14f;
    private const float TakeOffDuration = 0.42f;
    private const float DiveDuration = 0.46f;
    private const float ApexHeight = 5.2f;

    private static readonly Color AmbushRed = new(0.95f, 0.22f, 0.18f, 0.92f);

    internal static FalconerPayloadSystem Instance { get; private set; }

    private sealed class WaiterDrone
    {
        public Actor Actor;
        public Tile ZoneTile;
        public Actor Owner;
        public Skill Skill;
        public int RoundsLeft = LoiterLifetimeRounds;
        public GameObject RingRoot;
        public Material RingMaterial;
    }

    private sealed class ActiveDive
    {
        public Actor LoiterActor;
        public GameObject Prop;
        public Animator Animator;
        public Vector3 StartPos;
        public Tile ZoneTile;
        public Actor Owner;
        public Skill Skill;
        public Actor Target;
        public Vector3 LastTargetPos;
        public float Elapsed;
    }

    private sealed class DispenserRun
    {
        public GameObject Prop;
        public Actor Owner;
        public Skill Skill;
        public List<Tile> DropTiles;
        public int NextDropIndex;
        public Vector3 StartPos;
        public Vector3 EntryPos;
        public Vector3 LineStart;
        public Vector3 LineEnd;
        public Vector3 ForwardDir;
        public int Phase; // 0 = transit, 1 = seeding line, 2 = climb-out exit
        public float PhaseElapsed;
        public float PhaseDuration;
        public Vector3 ExitStartPos;
        public bool Announced;
    }

    private sealed class FallingCanister
    {
        public GameObject Prop;
        public Material Material;
        public Tile TargetTile;
        public Vector3 StartPos;
        public Vector3 EndPos;
        public float Elapsed;
    }

    private sealed class ActiveSwarmDeploy
    {
        public GameObject Prop;
        public EntityTemplate Template;
        public Tile TargetTile;
        public Vector3 StartPos;
        public Vector3 HoverPos;
        public Vector3 ControlPos;
        public Vector3 EndPos;
        public float PhaseOffset;
        public float Elapsed;
    }

    private sealed class ActiveSwarmStrike
    {
        public GameObject Prop;
        public Actor Owner;
        public Skill Skill;
        public Tile OwnerTile;
        public Tile TargetTile;
        public Actor TargetActor;
        public Structure TargetStructure;
        public Vector3 StartPos;
        public Vector3 HoverPos;
        public Vector3 ControlPos;
        public Vector3 LastTargetPos;
        public ArmorDirection ArmorDir;
        public float FlightDuration;
        public float PhaseOffset;
        public float Elapsed;
    }

    private readonly List<WaiterDrone> _loiters = new();
    private readonly List<ActiveDive> _dives = new();
    private readonly List<DispenserRun> _dispenserRuns = new();
    private readonly List<FallingCanister> _fallingCanisters = new();
    private readonly List<ActiveSwarmDeploy> _swarmDeploys = new();
    private readonly List<ActiveSwarmStrike> _swarmStrikes = new();
    private readonly List<(Actor Owner, Skill Skill)> _busySwarmSkills = new();
    private Actor _lastLoiterOwner;
    private Skill _lastLoiterSkill;
    private IntPtr _loiterPrefabAppliedFor;
    private IntPtr _loiterEntityTemplate;
    private float _loiterScanUntil = -1f;
    private int _pendingLoiterLaunches;
    private float _aiPauseUntil;
    private Tile _pendingDispenserStart;
    private Tile _pendingDispenserDirection;
    private readonly HashSet<string> _reported = new();

    // Skill.Use, Skill.OnUse, Skill.GetMuzzle and every projectile's SetTarget run for every unit
    // in the mission, so the payloads are told apart by template pointer and no ID string is
    // marshalled. OnTemplatesApplied drops the pointers, since a template rebuild moves them.
    private enum Payload { None, DirectStrike, Loiter, SmokeDispenser, SwarmHarass, SwarmStrike }

    private IntPtr _directStrikeSkill;
    private IntPtr _loiterSkill;
    private IntPtr _smokeDispenserSkill;
    private IntPtr _swarmHarassSkill;
    private IntPtr _swarmStrikeSkill;
    private IntPtr _swarmDroneEntity;
    private bool _pointersResolved;

    private void ResolvePointers()
    {
        if (_pointersResolved)
            return;
        _directStrikeSkill = SkillPointer(DirectStrikeId);
        _loiterSkill = SkillPointer(LoiterSkillId);
        _smokeDispenserSkill = SkillPointer(SmokeDispenserId);
        _swarmHarassSkill = SkillPointer(SwarmHarassId);
        _swarmStrikeSkill = SkillPointer(SwarmStrikeId);
        _swarmDroneEntity = Templates.ById<EntityTemplate>(SwarmDroneEntityId)?.Pointer ?? IntPtr.Zero;
        if (_loiterEntityTemplate == IntPtr.Zero)
            _loiterEntityTemplate = Templates.ById<EntityTemplate>(LoiterEntityId)?.Pointer ?? IntPtr.Zero;
        // A template that is missing stays missing until OnTemplatesApplied clears this, so it is
        // looked up once and not again for every unit's shot. Templates.ById on a missing ID logs
        // an error and walks every skill template.
        _pointersResolved = true;
    }

    private static IntPtr SkillPointer(string id) => Templates.ById<SkillTemplate>(id)?.Pointer ?? IntPtr.Zero;

    private Payload PayloadOf(Il2CppObjectBase template)
    {
        if (template == null)
            return Payload.None;
        ResolvePointers();
        var ptr = template.Pointer;
        return ptr == _directStrikeSkill ? Payload.DirectStrike
            : ptr == _loiterSkill ? Payload.Loiter
            : ptr == _smokeDispenserSkill ? Payload.SmokeDispenser
            : ptr == _swarmHarassSkill ? Payload.SwarmHarass
            : ptr == _swarmStrikeSkill ? Payload.SwarmStrike
            : Payload.None;
    }

    // Projectiles are pooled, so one dressed as a drone can come back for another skill. What was
    // hidden or added is recorded here and undone when the projectile is next fired.
    private sealed class DressedProjectile
    {
        public readonly List<Renderer> Hidden = new();
        public readonly List<TrailRenderer> Trails = new();
        public GameObject Visual;
    }

    private readonly Dictionary<IntPtr, DressedProjectile> _dressed = new();

    // A deployed drone's actor spawns after its throw animation and arc projectile land, so keep
    // scanning long enough for max-range throws and multiple launches in one turn.
    private const float LoiterScanSeconds = 15f;

    // The AI waits for a dive to land, and never longer than this, so a dive that fails to
    // resolve cannot stall the enemy turn.
    private const float AiPauseGraceSeconds = 1.5f;

    private static bool _driverRegistered;
    private GameObject _driver;
    private bool _driverFailed;

    public override void OnInit()
    {
        Instance = this;
        Context.Patches.Prefix("Il2CppMenace.Tactical.AI.AIFaction", "Process", PauseAiDuringDive);
        foreach (var type in new[] { "Il2CppMenace.Tactical.Projectile", "Il2CppMenace.Tactical.ArcProjectile" })
            Context.Patches.Postfix(type, "SetTarget", OnProjectileTarget);
        Context.Patches.Prefix("Il2CppMenace.Tactical.Skills.Skill", "GetMuzzle", 7, OnSkillGetMuzzlePre);
        Context.Patches.Prefix("Il2CppMenace.Tactical.Skills.Skill", "Use", 2, OnSkillUsePre);
        Context.Patches.Postfix("Il2CppMenace.Tactical.Skills.Skill", "Use", 2, OnSkillUsePost);
        Context.Patches.Postfix("Il2CppMenace.Tactical.Skills.Skill", "OnUse", 3, OnSkillUsed);
        Context.Patches.Postfix("Il2CppMenace.Tactical.TacticalManager", "InvokeOnMovement", OnMovementStep);
        Context.Patches.Postfix("Il2CppMenace.Tactical.TacticalManager", "InvokeOnTurnEnd", OnTurnEnd);
        Context.Patches.Postfix("Il2CppMenace.Tactical.TacticalManager", "InvokeOnDeath", OnEntityDied);
        // UpdateVisibilityForActor goes through UpdateVisibility, so this one prefix covers both.
        Context.Patches.Prefix("Il2CppMenace.Tactical.Map", "UpdateVisibility", 4, OnMapUpdateVisibility);
        Context.Hooks.Subscribe<MissionStartedContext>(_ => OnMissionStarted());
        Context.Hooks.Subscribe<RoundStartedContext>(_ => OnRoundStart());
    }

    // The loitering drone reveals nothing, not even its own tile, so the AI is never warned off
    // the ambush zone. This runs for every visibility update in the mission, so it compares
    // template pointers and never marshals an ID string.
    private void OnMapUpdateVisibility(PatchInfo info)
    {
        if (info.Args is not { Count: > 3 } args || args[3] is not Il2CppObjectBase boxed)
            return;
        try
        {
            if (_loiterEntityTemplate == IntPtr.Zero)
                _loiterEntityTemplate = Templates.ById<EntityTemplate>(LoiterEntityId)?.Pointer ?? IntPtr.Zero;
            var actor = boxed.TryCast<Actor>();
            var template = actor?.GetTemplate();
            if (template != null && template.Pointer == _loiterEntityTemplate)
            {
                info.Skip = true;
                if (actor.IsAlive() && !IsTrackedLoiter(actor))
                {
                    _loiterScanUntil = MathF.Max(_loiterScanUntil, Time.unscaledTime + 2f);
                    EnsureDriver();
                }
            }
        }
        catch (Exception ex) { ReportOnce("visibility", ex); }
    }

    public override void OnTemplatesApplied()
    {
        _loiterPrefabAppliedFor = IntPtr.Zero;
        _loiterEntityTemplate = IntPtr.Zero;
        _directStrikeSkill = _loiterSkill = _smokeDispenserSkill = IntPtr.Zero;
        _swarmHarassSkill = _swarmStrikeSkill = _swarmDroneEntity = IntPtr.Zero;
        _pointersResolved = false;
    }

    private void ReportOnce(string what, Exception ex)
    {
        if (_reported.Add(what))
            Context.Log.Warn($"falconer payload: {what} failed: {ex.GetType().Name}: {ex.Message}");
    }

    private static void Report(string what, Exception ex) => Instance?.ReportOnce(what, ex);

    public override void OnSceneLoaded(int buildIndex, string sceneName) => ClearAll();

    public override void OnUnload()
    {
        ClearAll();
        if (_driver != null)
        {
            UnityEngine.Object.Destroy(_driver);
            _driver = null;
        }
        if (Instance == this)
            Instance = null;
    }

    // The AI holds its turn while a loitering drone dives, so the target cannot fire or act before
    // the strike lands.
    private void PauseAiDuringDive(PatchInfo info)
    {
        if (_dives.Count > 0 && Time.unscaledTime < _aiPauseUntil)
            info.Skip = true;
    }

    private void ClearAll()
    {
        foreach (var w in _loiters)
            DestroyRing(w);
        _loiters.Clear();
        foreach (var d in _dives)
            if (d.Prop != null)
                UnityEngine.Object.Destroy(d.Prop);
        _dives.Clear();
        foreach (var m in _dispenserRuns)
            if (m.Prop != null)
                UnityEngine.Object.Destroy(m.Prop);
        _dispenserRuns.Clear();
        foreach (var f in _fallingCanisters)
        {
            if (f.Prop != null)
                UnityEngine.Object.Destroy(f.Prop);
            if (f.Material != null)
                UnityEngine.Object.Destroy(f.Material);
        }
        _fallingCanisters.Clear();
        foreach (var s in _swarmDeploys)
            if (s.Prop != null)
                UnityEngine.Object.Destroy(s.Prop);
        _swarmDeploys.Clear();
        foreach (var s in _swarmStrikes)
            if (s.Prop != null)
                UnityEngine.Object.Destroy(s.Prop);
        _swarmStrikes.Clear();
        ReleaseAllSwarmBusy();
        _lastLoiterOwner = null;
        _lastLoiterSkill = null;
        _loiterScanUntil = -1f;
        _pendingLoiterLaunches = 0;
        _pendingDispenserStart = null;
        _pendingDispenserDirection = null;
        _dressed.Clear();
    }

    // A loaded save brings its loitering drones back as plain units, so they are found again here
    // and their watch resumes.
    private void OnMissionStarted()
    {
        try { ApplyDroneLaunchPrefabs(); }
        catch (Exception ex) { ReportOnce("drone launch prefabs", ex); }
        try { ScanForNewLoiterDrones(); }
        catch (Exception ex) { ReportOnce("loiter rescan", ex); }
    }

    // Shares the loitering drone's skybot-speed ProjectileData (with Falconer's UAV prefab) onto
    // Direct Strike so launched drones fly at uniform drone speed, and swaps Direct Strike's
    // inherited grenade impact SFX for shaped-charge warhead explosions.
    private void ApplyDroneLaunchPrefabs()
    {
        var loiter = Templates.ById<SkillTemplate>(LoiterSkillId);
        if (loiter == null || loiter.Pointer == _loiterPrefabAppliedFor)
            return;
        if (!SummonLaunch.Apply(loiter, VehicleModels.FalconerLoiterDrone, Context))
            return;
        _loiterPrefabAppliedFor = loiter.Pointer;

        var falcon = Templates.ById<SkillTemplate>(FalconDeployId);
        var direct = Templates.ById<SkillTemplate>(DirectStrikeId);
        if (direct != null)
        {
            direct.ProjectileData = loiter.ProjectileData;
            var explosionId = ResolveWarheadExplosionId();
            direct.DefaultSoundOnImpact = explosionId;
            // A clone owns its list but shares the entries with the vanilla skill it copies, so each
            // entry is replaced by a copy rather than written to.
            var surfaces = direct.ImpactOnSurface;
            for (var i = 0; surfaces != null && i < surfaces.Count; i++)
            {
                var source = surfaces[i];
                if (source == null)
                    continue;
                surfaces[i] = new SkillOnSurfaceDefinition((SurfaceType)i)
                {
                    ImpactEffect = source.ImpactEffect,
                    Decals = source.Decals,
                    DecalChance = source.DecalChance,
                    RicochetChance = source.RicochetChance,
                    SoundOnRicochet = source.SoundOnRicochet,
                    SoundOnImpact = explosionId,
                };
            }
            var hitSounds = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Il2CppStem.ID>(1);
            hitSounds[0] = explosionId;
            direct.SoundsOnHit = hitSounds;
            if (falcon?.SoundsOnUse != null && falcon.SoundsOnUse.Length > 0)
                direct.SoundsOnUse = falcon.SoundsOnUse;
        }
    }

    private static Il2CppStem.ID ResolveWarheadExplosionId()
    {
        try
        {
            var rocket = Templates.ById<SkillTemplate>(RocketSkillId);
            if (rocket?.SoundsOnHit != null && rocket.SoundsOnHit.Length > 0)
                return rocket.SoundsOnHit[0];
        }
        catch (Exception ex) { Report("resolve warhead explosion id", ex); }
        return new Il2CppStem.ID(-389963078, 535857961);
    }

    private static Il2CppStem.ID ResolveDroneLaunchId()
    {
        try
        {
            var falcon = Templates.ById<SkillTemplate>(FalconDeployId);
            if (falcon?.SoundsOnUse != null && falcon.SoundsOnUse.Length > 0)
                return falcon.SoundsOnUse[0];
        }
        catch (Exception ex) { Report("resolve drone launch id", ex); }
        return new Il2CppStem.ID(-1583282670, 1762003860);
    }

    internal static void PlayWarheadExplosion(Vector3 pos)
    {
        try
        {
            var instance = SoundManager.GetSoundInstance(ResolveWarheadExplosionId());
            instance?.Play3D(pos);
        }
        catch (Exception ex) { Report("play warhead explosion", ex); }
    }

    internal static void PlayDroneLaunch(Vector3 pos)
    {
        try
        {
            var instance = SoundManager.GetSoundInstance(ResolveDroneLaunchId());
            instance?.Play3D(pos);
        }
        catch (Exception ex) { Report("play drone launch", ex); }
    }

    // Direct Strike and Loitering Ambush fly a coaxial Falconer UAV in place of the grenade shell,
    // its trails and its smoke. Smoke Dispenser's shell is hidden too, since its run flies its own
    // drone.
    private void OnProjectileTarget(PatchInfo info)
    {
        try
        {
            var projectile = (info.Instance as Il2CppObjectBase)?.TryCast<Projectile>();
            if (projectile == null)
                return;
            if (_dressed.Remove(projectile.Pointer, out var previous))
                Undress(previous);
            var payload = PayloadOf(projectile.m_Skill?.GetTemplate());
            if (payload is not (Payload.DirectStrike or Payload.Loiter or Payload.SmokeDispenser))
                return;

            var dressed = new DressedProjectile();
            var renderers = projectile.GetComponentsInChildren(Il2CppType.Of<Renderer>(), true);
            for (var i = 0; renderers != null && i < renderers.Length; i++)
            {
                var r = renderers[i]?.TryCast<Renderer>();
                if (r != null && r.enabled)
                {
                    r.enabled = false;
                    dressed.Hidden.Add(r);
                }
            }
            var trails = projectile.GetComponentsInChildren(Il2CppType.Of<TrailRenderer>(), true);
            for (var i = 0; trails != null && i < trails.Length; i++)
            {
                var tr = trails[i]?.TryCast<TrailRenderer>();
                if (tr != null)
                {
                    tr.Clear();
                    if (tr.enabled)
                    {
                        tr.enabled = false;
                        dressed.Trails.Add(tr);
                    }
                }
            }
            var particles = projectile.GetComponentsInChildren(Il2CppType.Of<ParticleSystem>(), true);
            for (var i = 0; particles != null && i < particles.Length; i++)
                particles[i]?.TryCast<ParticleSystem>()?.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            _dressed[projectile.Pointer] = dressed;

            if (payload == Payload.SmokeDispenser)
                return;
            var model = Context.Assets.Load<GameObject>(VehicleModels.AssetFor(VehicleModels.FalconerUav));
            if (model == null)
                return;
            var visual = UnityEngine.Object.Instantiate(model, projectile.transform);
            var direct = payload == Payload.DirectStrike;
            visual.name = direct ? "DirectStrikeDroneProjectile" : "LoiterDroneProjectile";
            visual.transform.localPosition = Vector3.zero;
            visual.transform.localRotation = Quaternion.identity;
            visual.transform.localScale = Vector3.one * (direct ? DirectDroneScale : WaiterPropScale);
            dressed.Visual = visual;
        }
        catch (Exception ex)
        {
            Context.Log.Warn($"falconer payload: projectile drone visual failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private static void Undress(DressedProjectile dressed)
    {
        if (dressed.Visual != null)
            UnityEngine.Object.Destroy(dressed.Visual);
        foreach (var r in dressed.Hidden)
            if (r != null)
                r.enabled = true;
        foreach (var tr in dressed.Trails)
            if (tr != null)
                tr.enabled = true;
    }

    private void OnRoundStart()
    {
        if (_loiters.Count == 0)
            return;
        for (var i = _loiters.Count - 1; i >= 0; i--)
        {
            var waiter = _loiters[i];
            if (waiter.Actor == null || !waiter.Actor.IsAlive())
            {
                DestroyRing(waiter);
                _loiters.RemoveAt(i);
                continue;
            }
            waiter.RoundsLeft--;
            if (waiter.RoundsLeft <= 0)
            {
                DestroyRing(waiter);
                _loiters.RemoveAt(i);
                DespawnLoiterActor(waiter.Actor);
            }
        }
        ScanForNewLoiterDrones();
    }

    private void OnEntityDied(PatchInfo info)
    {
        if (_loiters.Count == 0)
            return;
        try
        {
            var entity = Arg<Entity>(info, 0);
            if (entity == null)
                return;
            for (var i = _loiters.Count - 1; i >= 0; i--)
            {
                if (_loiters[i].Actor == null || _loiters[i].Actor.Pointer != entity.Pointer)
                    continue;
                DestroyRing(_loiters[i]);
                _loiters.RemoveAt(i);
            }
        }
        catch (Exception ex) { ReportOnce("loiter death", ex); }
    }

    private bool IsTrackedLoiter(Actor actor)
    {
        if (actor == null)
            return true;
        var ptr = actor.Pointer;
        for (var i = 0; i < _loiters.Count; i++)
            if (_loiters[i].Actor != null && _loiters[i].Actor.Pointer == ptr)
                return true;
        for (var i = 0; i < _dives.Count; i++)
            if (_dives[i].LoiterActor != null && _dives[i].LoiterActor.Pointer == ptr)
                return true;
        return false;
    }

    private void ScanForNewLoiterDrones()
    {
        var tm = TacticalManager.Get();
        if (tm == null)
            return;
        // This runs every frame while a launched drone is awaited, over every unit on the side.
        ResolvePointers();
        if (_loiterEntityTemplate == IntPtr.Zero)
            return;
        foreach (var faction in tm.GetFactions())
        {
            if (faction == null || (faction.GetIndex() != Config.PLAYER_FACTION && !faction.IsAlliedWithPlayer()))
                continue;
            foreach (var actor in faction.GetActors())
            {
                if (actor == null || !actor.IsAlive() || actor.GetTile() == null)
                    continue;
                if (actor.GetTemplate()?.Pointer != _loiterEntityTemplate)
                    continue;
                if (IsTrackedLoiter(actor))
                    continue;

                var tile = actor.GetTile();
                var (owner, skill) = _lastLoiterOwner != null ? (_lastLoiterOwner, _lastLoiterSkill) : FindLoiterOwner(faction);
                var waiter = new WaiterDrone
                {
                    Actor = actor,
                    ZoneTile = tile,
                    Owner = owner,
                    Skill = skill,
                    RoundsLeft = LoiterLifetimeRounds,
                };
                BuildAmbushRing(waiter, tile);
                _loiters.Add(waiter);
                _pendingLoiterLaunches = Math.Max(0, _pendingLoiterLaunches - 1);
                if (_pendingLoiterLaunches == 0)
                    _loiterScanUntil = -1f;
                Context.Log.Debug($"falconer payload: loitering drone deployed on ({tile.GetX()}, {tile.GetZ()})");
            }
        }
    }

    // After a load nothing records who launched a drone, so its strike is credited to whichever
    // unit on the side carries the launch skill.
    private (Actor Owner, Skill Skill) FindLoiterOwner(BaseFaction faction)
    {
        foreach (var actor in faction.GetActors())
        {
            if (actor == null || !actor.IsAlive())
                continue;
            var skills = actor.GetSkills()?.GetAllSkills();
            for (var i = 0; skills != null && i < skills.Count; i++)
            {
                var skill = skills[i]?.TryCast<Skill>();
                if (PayloadOf(skill?.GetTemplate()) == Payload.Loiter)
                    return (actor, skill);
            }
        }
        return (null, null);
    }

    // Draws a terrain-hugging red grid perimeter border matching the exact in-game tiles inside
    // the 3-tile ambush radius using primitive cubes (LineRenderer is stripped in IL2CPP).
    private void BuildAmbushRing(WaiterDrone waiter, Tile centre)
    {
        try
        {
            var map = TacticalManager.Get()?.GetMap();
            if (map == null)
                return;
            var ground = centre.GetPos();
            int cx = centre.GetX();
            int cz = centre.GetZ();
            int r2 = LoiterWatchRadius * LoiterWatchRadius + 1;

            var tileStep = 2.0f;
            var adjX = map.GetTile(cx + 1, cz) ?? map.GetTile(cx - 1, cz);
            if (adjX != null)
            {
                var d = Vector3.Distance(new Vector3(ground.x, 0f, ground.z), new Vector3(adjX.GetPos().x, 0f, adjX.GetPos().z));
                if (d > 0.25f)
                    tileStep = d;
            }
            var half = tileStep * 0.5f;

            var inside = new HashSet<(int x, int z)>();
            for (var dx = -LoiterWatchRadius; dx <= LoiterWatchRadius; dx++)
                for (var dz = -LoiterWatchRadius; dz <= LoiterWatchRadius; dz++)
                    if (dx * dx + dz * dz <= r2 && map.GetTile(cx + dx, cz + dz) != null)
                        inside.Add((cx + dx, cz + dz));

            var root = new GameObject("WOMENACE.FalconerAmbushGrid");
            root.transform.position = ground;

            var shader = Shader.Find("HDRP/Unlit") ?? Shader.Find("Sprites/Default");
            var mat = shader != null ? new Material(shader) : null;
            if (mat != null)
            {
                mat.color = AmbushRed;
                if (mat.HasProperty("_UnlitColor"))
                    mat.SetColor("_UnlitColor", AmbushRed);
            }

            var yLift = 0.14f + 0.006f * (_loiters.Count % 6);
            var edgeIdx = 0;
            foreach (var (tx, tz) in inside)
            {
                var tile = map.GetTile(tx, tz);
                if (tile == null)
                    continue;
                var tp = tile.GetPos();

                // Check each of the 4 cardinal edges and draw a red bar wherever the neighbour is outside.
                if (!inside.Contains((tx + 1, tz)))
                    AddGridEdge(root.transform, mat, map, new Vector3(tp.x + half, tp.y, tp.z), 0.08f, tileStep + 0.06f, yLift, edgeIdx++);
                if (!inside.Contains((tx - 1, tz)))
                    AddGridEdge(root.transform, mat, map, new Vector3(tp.x - half, tp.y, tp.z), 0.08f, tileStep + 0.06f, yLift, edgeIdx++);
                if (!inside.Contains((tx, tz + 1)))
                    AddGridEdge(root.transform, mat, map, new Vector3(tp.x, tp.y, tp.z + half), tileStep + 0.06f, 0.08f, yLift, edgeIdx++);
                if (!inside.Contains((tx, tz - 1)))
                    AddGridEdge(root.transform, mat, map, new Vector3(tp.x, tp.y, tp.z - half), tileStep + 0.06f, 0.08f, yLift, edgeIdx++);
            }

            waiter.RingRoot = root;
            waiter.RingMaterial = mat;
        }
        catch (Exception ex)
        {
            Context.Log.Warn($"falconer payload: ambush grid border setup failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private static void AddGridEdge(Transform parent, Material mat, Map map, Vector3 worldPt, float scaleX, float scaleZ, float yLift, int index)
    {
        var elev = map.GetElevation(worldPt, false);
        var seg = GameObject.CreatePrimitive(PrimitiveType.Cube);
        seg.name = $"AmbushEdge_{index}";
        var col = seg.GetComponent<Collider>();
        if (col != null)
            UnityEngine.Object.Destroy(col);
        seg.transform.SetParent(parent, false);
        seg.transform.position = new Vector3(worldPt.x, elev + yLift, worldPt.z);
        seg.transform.localScale = new Vector3(scaleX, 0.045f, scaleZ);

        var renderer = seg.GetComponent<Renderer>();
        if (renderer != null)
        {
            if (mat != null)
                renderer.sharedMaterial = mat;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
        }
    }

    private static void DestroyRing(WaiterDrone waiter)
    {
        if (waiter == null)
            return;
        if (waiter.RingRoot != null)
            UnityEngine.Object.Destroy(waiter.RingRoot);
        if (waiter.RingMaterial != null)
            UnityEngine.Object.Destroy(waiter.RingMaterial);
        waiter.RingRoot = null;
        waiter.RingMaterial = null;
    }

    // Per-tile entry trigger (InvokeOnMovement): wakes the loitering drone the instant a hostile
    // enters the 3-tile watch radius so fast vehicles cannot drive straight through.
    private void OnMovementStep(PatchInfo info)
    {
        if (_loiters.Count == 0)
            return;
        try
        {
            var mover = Arg<Actor>(info, 0);
            var toTile = Arg<Tile>(info, 2) ?? mover?.GetTile();
            CheckTrigger(mover, toTile);
        }
        catch (Exception ex)
        {
            Context.Log.Warn($"falconer payload: movement step trigger failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    // Turn-end backup so enemies already sitting inside the 3-tile ambush zone still trigger it.
    private void OnTurnEnd(PatchInfo info)
    {
        if (_loiters.Count == 0)
            return;
        try
        {
            var actor = Arg<Actor>(info, 0);
            if (actor != null)
                CheckTrigger(actor, actor.GetTile());
        }
        catch (Exception ex) { Report("on turn end", ex); }
    }

    private void CheckTrigger(Actor mover, Tile tile)
    {
        if (mover == null || tile == null || !mover.IsAlive() || !IsHostile(mover))
            return;

        for (var i = _loiters.Count - 1; i >= 0; i--)
        {
            var waiter = _loiters[i];
            if (waiter.Actor == null || !waiter.Actor.IsAlive())
            {
                DestroyRing(waiter);
                _loiters.RemoveAt(i);
                continue;
            }
            var zoneTile = waiter.Actor.GetTile() ?? waiter.ZoneTile;
            if (zoneTile == null)
            {
                DestroyRing(waiter);
                _loiters.RemoveAt(i);
                continue;
            }
            int dx = tile.GetX() - zoneTile.GetX();
            int dz = tile.GetZ() - zoneTile.GetZ();
            if (dx * dx + dz * dz > LoiterWatchRadius * LoiterWatchRadius + 1)
                continue;

            _loiters.RemoveAt(i);
            LaunchDiveStrike(waiter, zoneTile, mover, tile);
            break;
        }
    }

    private void LaunchDiveStrike(WaiterDrone waiter, Tile zoneTile, Actor target, Tile triggerTile)
    {
        DestroyRing(waiter);

        var startPos = zoneTile.GetPos() + Vector3.up * 0.65f;
        try { waiter.Skill?.TriggerDisplayText(waiter.Actor ?? target); }
        catch (Exception ex) { Report("launch dive strike", ex); }

        var model = Context.Assets.Load<GameObject>(VehicleModels.AssetFor(VehicleModels.FalconerLoiterDrone));
        GameObject prop = null;
        Animator animator = null;
        if (model != null)
        {
            prop = UnityEngine.Object.Instantiate(model, startPos, Quaternion.identity);
            prop.name = "WOMENACE.FalconerLoiterDive";
            prop.transform.localScale = Vector3.one * WaiterPropScale;
            animator = prop.GetComponentInChildren(Il2CppType.Of<Animator>(), true)?.TryCast<Animator>();
            if (animator != null)
                animator.speed = 1.4f;
        }

        // Hold the triggered enemy's AI worker thread as well as AIFaction.Process while diving.
        try
        {
            var agent = target?.GetAgent();
            if (agent?.m_Faction?.TryCast<AIFaction>() is { } aiFaction)
                agent.m_SleepUntil = MathF.Max(agent.m_SleepUntil, aiFaction.m_Time + TakeOffDuration + DiveDuration + 0.2f);
        }
        catch (Exception ex) { Report("launch dive strike", ex); }

        // Hide the dormant unit's visual during takeoff and keep it alive until ResolveDiveImpact
        // so the AI does not see a dead/missing target mid-step while AIFaction.Process is paused.
        HideActorRenderers(waiter.Actor);

        var targetPos = triggerTile.GetPos() + Vector3.up * 1.0f;
        _dives.Add(new ActiveDive
        {
            LoiterActor = waiter.Actor,
            Prop = prop,
            Animator = animator,
            StartPos = startPos,
            ZoneTile = zoneTile,
            Owner = waiter.Owner,
            Skill = waiter.Skill,
            Target = target,
            LastTargetPos = targetPos,
            Elapsed = 0f,
        });
        _aiPauseUntil = Time.unscaledTime + TakeOffDuration + DiveDuration + AiPauseGraceSeconds;
        EnsureDriver();
        Context.Log.Debug($"falconer payload: loiter drone activated on ({zoneTile.GetX()}, {zoneTile.GetZ()}) pursuing '{target.GetTemplate()?.GetID()}'");
    }

    private static void HideActorRenderers(Actor actor)
    {
        if (actor == null)
            return;
        try
        {
            var elem = actor.GetElement(0);
            if (elem == null)
                return;
            var renderers = elem.GetComponentsInChildren(Il2CppType.Of<Renderer>(), true);
            for (var i = 0; renderers != null && i < renderers.Length; i++)
            {
                var r = renderers[i]?.TryCast<Renderer>();
                if (r != null)
                    r.enabled = false;
            }
        }
        catch (Exception ex) { Report("hide actor renderers", ex); }
    }

    private static void DespawnLoiterActor(Actor actor)
    {
        if (actor == null || !actor.IsAlive())
            return;
        try
        {
            HideActorRenderers(actor);
            actor.Die();
        }
        catch (Exception ex) { Report("despawn loiter actor", ex); }
    }

    // Each part runs on its own, so one that throws never stops a dive landing and the AI resuming.
    internal void Tick()
    {
        var dt = Time.deltaTime;
        if (_loiterScanUntil >= 0f)
        {
            if (Time.unscaledTime > _loiterScanUntil)
                _loiterScanUntil = -1f;
            try { ScanForNewLoiterDrones(); }
            catch (Exception ex) { ReportOnce("loiter scan", ex); _loiterScanUntil = -1f; }
        }
        try { TickDives(dt); }
        catch (Exception ex) { ReportOnce("dive", ex); AbortDives(); }
        try { TickDispenserRuns(dt); }
        catch (Exception ex) { ReportOnce("smoke run", ex); }
        try { TickFallingCanisters(dt); }
        catch (Exception ex) { ReportOnce("falling canister", ex); }
        try { TickSwarmDeploys(dt); }
        catch (Exception ex) { ReportOnce("swarm deploy", ex); }
        try { TickSwarmStrikes(dt); }
        catch (Exception ex) { ReportOnce("swarm strike", ex); }
        if (_busySwarmSkills.Count > 0 && _swarmDeploys.Count == 0 && _swarmStrikes.Count == 0)
            ReleaseAllSwarmBusy();
    }

    private void AbortDives()
    {
        foreach (var dive in _dives)
        {
            if (dive.Prop != null)
                UnityEngine.Object.Destroy(dive.Prop);
            DespawnLoiterActor(dive.LoiterActor);
        }
        _dives.Clear();
    }

    private const int SmokeLineLength = 5;

    // Each canister smokes the square of this radius round the tile it lands on (1 is 3x3).
    private const int SmokeSquareRadius = 1;

    // Ensures player_falconer_swarm_drone elements carry a child "muzzle" transform before
    // Skill.GetMuzzle queries it, avoiding missing-muzzle error spam on the coaxial UAV prefab.
    private void OnSkillGetMuzzlePre(PatchInfo info)
    {
        try
        {
            ResolvePointers();
            if (_swarmDroneEntity == IntPtr.Zero || Arg<Actor>(info, 0)?.GetTemplate()?.Pointer != _swarmDroneEntity)
                return;
            var elem = Arg<Element>(info, 1);
            if (elem == null)
                return;
            if (FindChildRecursive(elem.transform, "muzzle") != null)
                return;
            var muzzle = new GameObject("muzzle");
            muzzle.transform.SetParent(elem.transform, false);
            muzzle.transform.localPosition = new Vector3(0f, 1.0f, 0.35f);
            muzzle.transform.localRotation = Quaternion.identity;
        }
        catch (Exception ex) { Report("on skill get muzzle pre", ex); }
    }

    private static Transform FindChildRecursive(Transform root, string name)
    {
        if (root == null)
            return null;
        for (var i = 0; i < root.childCount; i++)
        {
            var child = root.GetChild(i);
            if (child == null)
                continue;
            if (string.Equals(child.name, name, StringComparison.OrdinalIgnoreCase))
                return child;
            var nested = FindChildRecursive(child, name);
            if (nested != null)
                return nested;
        }
        return null;
    }

    // Smoke Dispenser's two picked tiles are read before Skill.Use clears SelectedTiles, and its run
    // starts in the postfix once Use has accepted the skill. The swarm skills replace Use outright
    // with their own formation flights.
    private void OnSkillUsePre(PatchInfo info)
    {
        try
        {
            var skill = (info.Instance as Il2CppObjectBase)?.TryCast<Skill>();
            var payload = PayloadOf(skill?.GetTemplate());
            if (payload == Payload.SmokeDispenser)
            {
                var selected = skill.SelectedTiles;
                _pendingDispenserStart = selected != null && selected.Count > 0 ? selected[0] : Arg<Tile>(info, 0);
                _pendingDispenserDirection = selected != null && selected.Count >= 2 ? selected[1] : null;
                return;
            }

            if (payload is Payload.SwarmHarass or Payload.SwarmStrike)
            {
                var targetTile = Arg<Tile>(info, 0);
                if (targetTile == null || !skill.IsUsable() || !skill.IsAffordable())
                    return;
                var actor = skill.GetEntity()?.TryCast<Actor>() ?? skill.GetActor();
                if (actor == null || !actor.IsAlive() || actor.GetSkills()?.IsBusy() == true)
                    return;

                info.Skip = true;
                info.Result = true;

                HoldSwarmBusy(actor, skill);
                var apCost = skill.GetActionPointCost();
                if (apCost > 0)
                    actor.SetActionPoints(Math.Max(0, actor.GetActionPoints() - apCost), false);
                skill.SetUses(Math.Max(0, skill.GetUses() - 1));
                AmmoSwapSystem.SyncGroup(skill);
                Il2CppMenace.States.TacticalState.Get()?.CancelCurrentAction();
                AmmoSwapSystem.RecordManualUse(actor, skill, targetTile);
                AmmoSwapSystem.Bar()?.UpdateSkills();

                var harass = payload == Payload.SwarmHarass;
                TriggerAnimator(actor, harass ? "SwarmDeploy" : "SwarmAttack");
                skill.TriggerDisplayText(actor);
                if (harass)
                    LaunchSwarmHarassment(actor, targetTile);
                else
                    LaunchSwarmCoordinatedStrike(actor, skill, targetTile);
                if (_swarmDeploys.Count == 0 && _swarmStrikes.Count == 0)
                    ReleaseAllSwarmBusy();
            }
        }
        catch (Exception ex)
        {
            Context.Log.Warn($"falconer payload: Skill.Use hook failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private void OnSkillUsePost(PatchInfo info)
    {
        var start = _pendingDispenserStart;
        var direction = _pendingDispenserDirection;
        _pendingDispenserStart = null;
        _pendingDispenserDirection = null;
        if (start == null || info.Result is not true)
            return;
        try
        {
            var skill = (info.Instance as Il2CppObjectBase)?.TryCast<Skill>();
            if (PayloadOf(skill?.GetTemplate()) != Payload.SmokeDispenser)
                return;
            LaunchDispenserRun(skill.GetEntity()?.TryCast<Actor>() ?? skill.GetActor(), skill, start, direction);
        }
        catch (Exception ex)
        {
            Context.Log.Warn($"falconer payload: smoke dispenser launch failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private void HoldSwarmBusy(Actor owner, Skill skill)
    {
        if (skill == null)
            return;
        try
        {
            owner?.GetSkills()?.SetBusy(skill);
            TacticalManager.Get()?.AddBusySkill(skill);
            _busySwarmSkills.Add((owner, skill));
        }
        catch (Exception ex) { ReportOnce("swarm busy hold", ex); }
    }

    private void ReleaseAllSwarmBusy()
    {
        for (var i = 0; i < _busySwarmSkills.Count; i++)
        {
            var (owner, skill) = _busySwarmSkills[i];
            if (skill == null)
                continue;
            try { owner?.GetSkills()?.ClearBusy(skill); }
            catch { }
            try { TacticalManager.Get()?.RemoveBusySkill(skill); }
            catch { }
        }
        _busySwarmSkills.Clear();
    }

    private void LaunchDispenserRun(Actor owner, Skill skill, Tile startTile, Tile dirTile)
    {
        var map = TacticalManager.Get()?.GetMap();
        if (startTile == null || map == null)
            return;

        var ownerTile = owner?.GetTile() ?? startTile;
        int sx = startTile.GetX();
        int sz = startTile.GetZ();

        // Straight-line direction from startTile -> dirTile in ANY direction (fallback: owner -> startTile).
        float dx = dirTile != null ? dirTile.GetX() - sx : sx - ownerTile.GetX();
        float dz = dirTile != null ? dirTile.GetZ() - sz : sz - ownerTile.GetZ();
        var len = MathF.Sqrt(dx * dx + dz * dz);
        if (len < 0.01f)
        {
            dx = 0f;
            dz = 1f;
            len = 1f;
        }
        var ux = dx / len;
        var uz = dz / len;

        // The tiles the drone passes straight over, in flight order. A canister lands on each one
        // and smokes the 3x3 around it, so a blocked tile on the line still screens its open
        // neighbours.
        var spine = new List<Tile>();
        for (var step = 0; step < SmokeLineLength; step++)
        {
            var tile = map.GetTile(sx + (int)MathF.Round(ux * step), sz + (int)MathF.Round(uz * step));
            if (tile != null && !spine.Exists(t => t.Pointer == tile.Pointer))
                spine.Add(tile);
        }
        var dropTiles = spine;

        var originPos = startTile.GetPos();
        var firstGround = spine.Count > 0 ? spine[0].GetPos() : originPos;
        var lastGround = spine.Count > 0 ? spine[^1].GetPos() : originPos + new Vector3(ux, 0f, uz) * ((SmokeLineLength - 1) * 2f);
        var passDir = lastGround - firstGround;
        passDir.y = 0f;
        var fwd = passDir.sqrMagnitude > 0.01f ? passDir.normalized : new Vector3(ux, 0f, uz).normalized;

        var startPos = ownerTile.GetPos() + Vector3.up * 2.4f;
        var lineStart = firstGround + Vector3.up * DispenserCruiseHeight;
        var lineEnd = lastGround + Vector3.up * DispenserCruiseHeight;
        var entryPos = lineStart - fwd * 1.6f;

        GameObject prop = null;
        var model = Context.Assets.Load<GameObject>(VehicleModels.AssetFor(VehicleModels.FalconerUav));
        if (model != null)
        {
            prop = UnityEngine.Object.Instantiate(model, startPos, Quaternion.LookRotation(fwd, Vector3.up));
            prop.name = "WOMENACE.FalconerSmokeDispenserDrone";
            prop.transform.localScale = Vector3.one * DispenserDroneScale;
        }

        var transitDist = Vector3.Distance(startPos, entryPos);
        _dispenserRuns.Add(new DispenserRun
        {
            Prop = prop,
            Owner = owner,
            Skill = skill,
            DropTiles = dropTiles,
            NextDropIndex = 0,
            StartPos = startPos,
            EntryPos = entryPos,
            LineStart = lineStart,
            LineEnd = lineEnd,
            ForwardDir = fwd,
            Phase = 0,
            PhaseElapsed = 0f,
            PhaseDuration = MathF.Max(0.22f, transitDist / DispenserTransitSpeed),
        });
        EnsureDriver();
        Context.Log.Debug($"falconer payload: smoke dispenser launched along a {spine.Count}-tile line ({dropTiles.Count} canisters) from ({sx}, {sz}) toward ({(dirTile != null ? dirTile.GetX() : FallbackCoord(sx, ux))}, {(dirTile != null ? dirTile.GetZ() : FallbackCoord(sz, uz))})");
    }

    private static int FallbackCoord(int origin, float unit) => origin + (int)MathF.Round(unit * (SmokeLineLength - 1));

    private void TickDispenserRuns(float dt)
    {
        for (var i = _dispenserRuns.Count - 1; i >= 0; i--)
        {
            var run = _dispenserRuns[i];
            run.PhaseElapsed += dt;
            var forward = N(run.ForwardDir);
            var entry = N(run.EntryPos);
            var passEnd = N(run.LineEnd) + forward * 1.2f;

            if (run.Phase == 0)
            {
                var t = Math.Clamp(run.PhaseElapsed / run.PhaseDuration, 0f, 1f);
                var smooth = t * t * (3f - 2f * t);
                var pos = NVector3.Lerp(N(run.StartPos), entry, smooth);
                pos.Y += MathF.Sin(t * MathF.PI) * 1.4f;
                var look = entry - pos;
                PositionProp(run.Prop, pos, look.LengthSquared() < 0.04f ? forward : look);

                if (t >= 1f)
                {
                    run.Phase = 1;
                    run.PhaseElapsed = 0f;
                    run.PhaseDuration = MathF.Max(0.28f, NVector3.Distance(entry, passEnd) / DispenserDropSpeed);
                }
            }
            else if (run.Phase == 1)
            {
                var t = Math.Clamp(run.PhaseElapsed / run.PhaseDuration, 0f, 1f);
                var pos = NVector3.Lerp(entry, passEnd, t);
                PositionProp(run.Prop, pos, forward);

                var count = run.DropTiles.Count;
                while (run.NextDropIndex < count)
                {
                    var triggerT = count == 1 ? 0.5f : 0.12f + 0.76f * (run.NextDropIndex / (float)(count - 1));
                    if (t < triggerT)
                        break;
                    var dropTile = run.DropTiles[run.NextDropIndex++];
                    SpawnFallingCanister(U(pos - NVector3.UnitY * 0.35f), dropTile);
                    if (!run.Announced)
                    {
                        run.Announced = true;
                        try { run.Skill?.TriggerDisplayText(run.Owner); }
                        catch (Exception ex) { Report("smoke run text", ex); }
                    }
                }

                if (t >= 1f)
                {
                    run.Phase = 2;
                    run.PhaseElapsed = 0f;
                    run.PhaseDuration = DispenserExitDuration;
                    run.ExitStartPos = U(passEnd);
                }
            }
            else
            {
                var t = Math.Clamp(run.PhaseElapsed / run.PhaseDuration, 0f, 1f);
                var pos = N(run.ExitStartPos) + forward * (t * 18f) + NVector3.UnitY * (t * t * 24f);
                PositionProp(run.Prop, pos, forward + NVector3.UnitY * (0.35f + 0.9f * t));

                if (t >= 1f)
                {
                    if (run.Prop != null)
                        UnityEngine.Object.Destroy(run.Prop);
                    _dispenserRuns.RemoveAt(i);
                }
            }
        }
    }

    // Tick-path conversions. Unity's vector maths is a native call from mod code, so the ticks work
    // in System.Numerics and hand Unity finished values.
    private static NVector3 N(Vector3 v) => new(v.x, v.y, v.z);

    private static Vector3 U(NVector3 v) => new(v.X, v.Y, v.Z);

    private static Vector3 Above(Tile tile, float height)
    {
        var p = tile.GetPos();
        return new Vector3(p.x, p.y + height, p.z);
    }

    private static void PositionProp(GameObject prop, NVector3 pos, NVector3 lookDir)
    {
        if (prop == null)
            return;
        if (lookDir.LengthSquared() > 0.001f)
        {
            var q = LookRotation(lookDir);
            prop.transform.SetPositionAndRotation(U(pos), new Quaternion(q.X, q.Y, q.Z, q.W));
        }
        else
        {
            prop.transform.position = U(pos);
        }
    }

    // Unity's Quaternion.LookRotation(forward, Vector3.up): the rotation taking +Z to forward with
    // +Y kept as near world up as it can be.
    private static NQuaternion LookRotation(NVector3 forward)
    {
        var f = NVector3.Normalize(forward);
        var r = NVector3.Cross(NVector3.UnitY, f);
        r = r.LengthSquared() < 1e-6f ? NVector3.UnitX : NVector3.Normalize(r);
        var u = NVector3.Cross(f, r);
        return NQuaternion.CreateFromRotationMatrix(new System.Numerics.Matrix4x4(
            r.X, r.Y, r.Z, 0f,
            u.X, u.Y, u.Z, 0f,
            f.X, f.Y, f.Z, 0f,
            0f, 0f, 0f, 1f));
    }

    private void SpawnFallingCanister(Vector3 startPos, Tile tile)
    {
        if (tile == null)
            return;
        GameObject prop = null;
        Material mat = null;
        try
        {
            prop = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            prop.name = "WOMENACE.FalconerSmokeCanister";
            var col = prop.GetComponent<Collider>();
            if (col != null)
                UnityEngine.Object.Destroy(col);
            prop.transform.position = startPos;
            prop.transform.localScale = new Vector3(0.28f, 0.07f, 0.28f);

            var shader = Shader.Find("HDRP/Unlit") ?? Shader.Find("Sprites/Default");
            if (shader != null)
            {
                mat = new Material(shader);
                var grey = new Color(0.42f, 0.44f, 0.42f, 1f);
                mat.color = grey;
                if (mat.HasProperty("_UnlitColor"))
                    mat.SetColor("_UnlitColor", grey);
            }
            var r = prop.GetComponent<Renderer>();
            if (r != null && mat != null)
                r.sharedMaterial = mat;
        }
        catch (Exception ex) { Report("spawn falling canister", ex); }

        _fallingCanisters.Add(new FallingCanister
        {
            Prop = prop,
            Material = mat,
            TargetTile = tile,
            StartPos = startPos,
            EndPos = Above(tile, 0.08f),
            Elapsed = 0f,
        });
    }

    private void TickFallingCanisters(float dt)
    {
        for (var i = _fallingCanisters.Count - 1; i >= 0; i--)
        {
            var m = _fallingCanisters[i];
            m.Elapsed += dt;
            var t = Math.Clamp(m.Elapsed / CanisterFallDuration, 0f, 1f);
            if (m.Prop != null)
                m.Prop.transform.position = U(NVector3.Lerp(N(m.StartPos), N(m.EndPos), t * t));

            if (t >= 1f)
            {
                PlaceSmokeAround(m.TargetTile);
                if (m.Prop != null)
                    UnityEngine.Object.Destroy(m.Prop);
                if (m.Material != null)
                    UnityEngine.Object.Destroy(m.Material);
                _fallingCanisters.RemoveAt(i);
            }
        }
    }

    // Tile.AddEffect is what vanilla's SpawnTileEffect handler calls (SpawnTileEffectHandler.Apply,
    // RVA 0x7F0400), and it assigns the effect to the tile, so the cloud gets its column prefab,
    // blocks line of sight and lasts the template's RemoveAfterRounds as a thrown grenade's does.
    // A tile already in this smoke keeps its cloud, which is how the squares of neighbouring
    // canisters overlap without stacking.
    private void PlaceSmokeAround(Tile centre)
    {
        if (centre == null)
            return;
        try
        {
            var smokeTemplate = Templates.ById<TileEffectTemplate>(SmokeEffectId);
            var map = TacticalManager.Get()?.GetMap();
            if (smokeTemplate == null || map == null)
                return;
            int cx = centre.GetX();
            int cz = centre.GetZ();
            for (var ox = -SmokeSquareRadius; ox <= SmokeSquareRadius; ox++)
            {
                for (var oz = -SmokeSquareRadius; oz <= SmokeSquareRadius; oz++)
                {
                    var tile = ox == 0 && oz == 0 ? centre : map.GetTile(cx + ox, cz + oz);
                    if (tile == null || tile.IsBlocked() || tile.GetEffect(smokeTemplate) != null)
                        continue;
                    if (smokeTemplate.Create(0f) is { } effect)
                        tile.AddEffect(effect);
                }
            }
        }
        catch (Exception ex)
        {
            Context.Log.Warn($"falconer payload: placing smoke failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private void TickDives(float dt)
    {
        for (var i = _dives.Count - 1; i >= 0; i--)
        {
            var dive = _dives[i];
            dive.Elapsed += dt;

            if (dive.Target != null && dive.Target.IsAlive() && dive.Target.GetTile() is { } targetTile)
                dive.LastTargetPos = Above(targetTile, 1.0f);

            var start = N(dive.StartPos);
            var target = N(dive.LastTargetPos);
            var apex = start + NVector3.UnitY * ApexHeight;
            NVector3 current;
            NVector3 look;

            if (dive.Elapsed < TakeOffDuration)
            {
                var t = Math.Clamp(dive.Elapsed / TakeOffDuration, 0f, 1f);
                var ease = 1f - (1f - t) * (1f - t);
                current = NVector3.Lerp(start, apex, ease);
                look = new NVector3(target.X, current.Y, target.Z) - current;
            }
            else if (dive.Elapsed < TakeOffDuration + DiveDuration)
            {
                var t = Math.Clamp((dive.Elapsed - TakeOffDuration) / DiveDuration, 0f, 1f);
                var ease = t * t;
                var mid = NVector3.Lerp(apex, target, 0.45f) + NVector3.UnitY * 1.6f;
                var a = NVector3.Lerp(apex, mid, ease);
                var b = NVector3.Lerp(mid, target, ease);
                current = NVector3.Lerp(a, b, ease);
                look = target - current;
            }
            else
            {
                ResolveDiveImpact(dive);
                if (dive.Prop != null)
                    UnityEngine.Object.Destroy(dive.Prop);
                _dives.RemoveAt(i);
                continue;
            }

            PositionProp(dive.Prop, current, look);
        }
    }

    private void ResolveDiveImpact(ActiveDive dive)
    {
        try
        {
            var loiterTemplate = Templates.ById<SkillTemplate>(LoiterSkillId);
            if (loiterTemplate?.DefaultImpactEffect != null)
            {
                var fx = UnityEngine.Object.Instantiate(loiterTemplate.DefaultImpactEffect, dive.LastTargetPos, Quaternion.identity);
                if (fx != null)
                    UnityEngine.Object.Destroy(fx, 5f);
            }
            PlayWarheadExplosion(dive.LastTargetPos);

            var target = dive.Target;
            if (target == null || !target.IsAlive())
                return;

            var impactTile = target.GetTile();
            var armorDir = ComputeArmorDirection(target, dive.ZoneTile);
            // Steep top-attack dive avoids heavy front glacis armour.
            if (armorDir == ArmorDirection.Front)
                armorDir = ArmorDirection.Side;
            var elemCount = target.GetElements()?.Count ?? 1;
            var elementsHit = (byte)Math.Clamp(LoiterElementsHit, 1, Math.Max(1, elemCount));

            var damageInfo = new DamageInfo
            {
                TargetTile = impactTile,
                ImpactPoint = dive.LastTargetPos,
                Damage = LoiterDamage,
                ArmorDirection = armorDir,
                ArmorPenetration = LoiterArmorPen,
                ArmorDamage = LoiterArmorDamage,
                ElementsHit = elementsHit,
                DamageVisualizationType = DamageVisualizationType.Bullet,
                IsAbleToPenetrate = true,
                IsAbleToInflictDefects = true,
            };

            Entity attacker = dive.Owner;
            target.OnDamageReceived(attacker, dive.Skill, damageInfo);

            if (target.IsAlive())
                target.ApplySuppression(LoiterSuppression, true, null, null);

            Context.Log.Debug($"falconer payload: loiter drone struck '{target.GetTemplate()?.GetID()}' from {armorDir} (dmg={LoiterDamage}, pen={LoiterArmorPen}, elems={elementsHit})");
        }
        catch (Exception ex)
        {
            Context.Log.Warn($"falconer payload: dive impact failed: {ex.GetType().Name}: {ex.Message}");
        }
        finally
        {
            DespawnLoiterActor(dive.LoiterActor);
        }
    }

    private static ArmorDirection ComputeArmorDirection(Actor target, Tile originTile)
    {
        if (target == null || originTile == null)
            return ArmorDirection.Side;
        var facing = (int)target.GetDirection();
        var incoming = (int)target.GetDirectionTo(originTile);
        var diff = Math.Abs(incoming - facing);
        if (diff > 4)
            diff = 8 - diff;
        if (diff <= 1)
            return ArmorDirection.Front;
        if (diff == 2)
            return ArmorDirection.Side;
        return ArmorDirection.Back;
    }

    private void OnSkillUsed(PatchInfo info)
    {
        try
        {
            if (info.Result is false)
                return;
            var skill = (info.Instance as Il2CppObjectBase)?.TryCast<Skill>();
            if (PayloadOf(skill?.GetTemplate()) == Payload.Loiter)
            {
                _lastLoiterOwner = skill.GetEntity()?.TryCast<Actor>() ?? skill.GetActor() ?? Arg<Actor>(info, 0);
                _lastLoiterSkill = skill;
                _pendingLoiterLaunches++;
                _loiterScanUntil = Time.unscaledTime + LoiterScanSeconds;
                EnsureDriver();
            }
        }
        catch (Exception ex)
        {
            Context.Log.Warn($"falconer payload: skill hook failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private static void TriggerAnimator(Actor actor, string trigger)
    {
        var animator = actor?.GetElement(0)?.GetComponentInChildren<Animator>();
        if (animator == null)
            return;
        foreach (var param in animator.parameters)
            if (param.name == trigger)
            {
                animator.SetTrigger(trigger);
                return;
            }
    }

    // Launches 3 autonomous PlayerAI mini-drones from a V-formation hover near Falconer onto
    // 3 open tiles inside the target AoE area.
    private void LaunchSwarmHarassment(Actor owner, Tile centerTile)
    {
        var map = TacticalManager.Get()?.GetMap();
        var swarmTemplate = Templates.ById<EntityTemplate>(SwarmDroneEntityId);
        if (map == null || swarmTemplate == null || centerTile == null)
            return;

        var openTiles = new List<Tile>();
        if (!centerTile.IsBlocked() && centerTile.GetEntity() == null)
            openTiles.Add(centerTile);
        var extra = FindOpenAdjacentTiles(map, centerTile, 3 - openTiles.Count);
        foreach (var t in extra)
            if (openTiles.Count < 3 && !openTiles.Exists(x => x.Pointer == t.Pointer))
                openTiles.Add(t);
        if (openTiles.Count == 0)
            return;

        var ownerTile = owner?.GetTile() ?? centerTile;
        var startPos = ownerTile.GetPos() + Vector3.up * 2.0f;
        var centerPos = centerTile.GetPos() + Vector3.up * 1.1f;
        var delta = centerPos - startPos;
        delta.y = 0f;
        var fwd = delta.sqrMagnitude > 0.01f ? delta.normalized : Vector3.forward;
        var right = Vector3.Cross(Vector3.up, fwd).normalized;

        var hoverOffsets = new[]
        {
            -right * 2.4f + Vector3.up * 3.3f,
            fwd * 2.2f + Vector3.up * 4.0f,
            right * 2.4f + Vector3.up * 3.3f,
        };
        var model = Context.Assets.Load<GameObject>(VehicleModels.AssetFor(VehicleModels.FalconerSwarmDrone));

        for (var i = 0; i < openTiles.Count; i++)
        {
            var destTile = openTiles[i];
            var endPos = destTile.GetPos() + Vector3.up * 1.1f;
            var hoverPos = ownerTile.GetPos() + hoverOffsets[i % hoverOffsets.Length];
            var controlPos = Vector3.Lerp(hoverPos, endPos, 0.5f) + Vector3.up * 4.0f;
            GameObject prop = null;
            if (model != null)
            {
                prop = UnityEngine.Object.Instantiate(model, startPos, Quaternion.LookRotation(fwd, Vector3.up));
                prop.name = $"WOMENACE.FalconerSwarmDeploy_{i + 1}";
                prop.transform.localScale = Vector3.one * SwarmDroneScale;
            }

            _swarmDeploys.Add(new ActiveSwarmDeploy
            {
                Prop = prop,
                Template = swarmTemplate,
                TargetTile = destTile,
                StartPos = startPos,
                HoverPos = hoverPos,
                ControlPos = controlPos,
                EndPos = endPos,
                PhaseOffset = i * 2.1f,
                Elapsed = 0f,
            });
        }
        EnsureDriver();
        PlayDroneLaunch(startPos);
        Context.Log.Debug($"falconer payload: swarm harassment dispatched {openTiles.Count} mini-drones into AoE around ({centerTile.GetX()}, {centerTile.GetZ()})");
    }

    private static List<Tile> FindOpenAdjacentTiles(Map map, Tile center, int count)
    {
        var result = new List<Tile>();
        if (map == null || center == null || count <= 0)
            return result;
        int cx = center.GetX();
        int cz = center.GetZ();
        var candidates = new List<(Tile tile, int dist2)>();

        for (var dx = -2; dx <= 2; dx++)
        {
            for (var dz = -2; dz <= 2; dz++)
            {
                if (dx == 0 && dz == 0)
                    continue;
                var dist2 = dx * dx + dz * dz;
                if (dist2 > 5)
                    continue;
                var tile = map.GetTile(cx + dx, cz + dz);
                if (tile == null || tile.IsBlocked() || tile.GetEntity() != null)
                    continue;
                candidates.Add((tile, dist2));
            }
        }
        candidates.Sort((a, b) => a.dist2.CompareTo(b.dist2));

        // Prefer spread-out tiles around the centre rather than clumping on one side.
        foreach (var (tile, _) in candidates)
        {
            if (result.Count >= count)
                break;
            if (result.Count > 0)
            {
                var prev = result[0];
                var sep = (tile.GetX() - prev.GetX()) * (tile.GetX() - prev.GetX())
                    + (tile.GetZ() - prev.GetZ()) * (tile.GetZ() - prev.GetZ());
                if (sep <= 1 && candidates.Count > count)
                    continue;
            }
            result.Add(tile);
        }
        foreach (var (tile, _) in candidates)
        {
            if (result.Count >= count)
                break;
            if (!result.Exists(t => t.Pointer == tile.Pointer))
                result.Add(tile);
        }
        return result;
    }

    private void TickSwarmDeploys(float dt)
    {
        for (var i = _swarmDeploys.Count - 1; i >= 0; i--)
        {
            var d = _swarmDeploys[i];
            d.Elapsed += dt;
            var hover = N(d.HoverPos);
            var end = N(d.EndPos);

            if (d.Elapsed < SwarmDeployHoverDuration)
            {
                var riseT = Math.Clamp(d.Elapsed / 0.28f, 0f, 1f);
                var ease = 1f - (1f - riseT) * (1f - riseT);
                var bob = MathF.Sin(d.Elapsed * 9f + d.PhaseOffset) * 0.12f * riseT;
                var pos = NVector3.Lerp(N(d.StartPos), hover, ease) + NVector3.UnitY * bob;
                PositionProp(d.Prop, pos, end - pos);
                continue;
            }

            var t = Math.Clamp((d.Elapsed - SwarmDeployHoverDuration) / SwarmDeployFlightDuration, 0f, 1f);
            var smooth = t * t * (3f - 2f * t);
            var control = N(d.ControlPos);
            var a = NVector3.Lerp(hover, control, smooth);
            var b = NVector3.Lerp(control, end, smooth);
            PositionProp(d.Prop, NVector3.Lerp(a, b, smooth), b - a);

            if (t >= 1f)
            {
                if (d.Prop != null)
                    UnityEngine.Object.Destroy(d.Prop);
                TrySpawnSwarmUnit(d.Template, d.TargetTile);
                _swarmDeploys.RemoveAt(i);
            }
        }
    }

    private void TrySpawnSwarmUnit(EntityTemplate template, Tile preferredTile)
    {
        try
        {
            var tm = TacticalManager.Get();
            var map = tm?.GetMap();
            if (tm == null || map == null || template == null || preferredTile == null)
                return;

            var tile = preferredTile;
            if (tile.IsBlocked() || tile.GetEntity() != null)
            {
                var fallback = FindOpenAdjacentTiles(map, preferredTile, 1);
                if (fallback.Count == 0)
                    return;
                tile = fallback[0];
            }

            if (!tm.TrySpawnUnit(FactionType.PlayerAI, template, tile, out var unit) || unit == null)
                tm.TrySpawnUnit(FactionType.AlliedLocalForces, template, tile, out unit);

            if (unit != null)
                Context.Log.Debug($"falconer payload: spawned swarm mini-drone on ({tile.GetX()}, {tile.GetZ()}) faction={unit.GetFactionID()}");
            else
                Context.Log.Warn($"falconer payload: failed to spawn swarm mini-drone on ({tile.GetX()}, {tile.GetZ()})");
        }
        catch (Exception ex)
        {
            Context.Log.Warn($"falconer payload: swarm mini-drone spawn failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    // Assembles 3 linked micro-drones in a hovering V-formation near Falconer, then executes a
    // synchronised 3-fold attack along Left-Flank (Side), Right-Flank (Side), and High-Rear (Back).
    private void LaunchSwarmCoordinatedStrike(Actor owner, Skill skill, Tile targetTile)
    {
        var ownerTile = owner?.GetTile() ?? targetTile;
        var startPos = ownerTile.GetPos() + Vector3.up * 2.0f;
        var targetPos = targetTile.GetPos() + Vector3.up * 1.1f;

        var entity = targetTile.GetEntity();
        var targetActor = entity?.TryCast<Actor>();
        var targetStructure = entity?.TryCast<Structure>();

        var delta = targetPos - startPos;
        delta.y = 0f;
        var fwd = delta.sqrMagnitude > 0.01f ? delta.normalized : Vector3.forward;
        var right = Vector3.Cross(Vector3.up, fwd).normalized;
        var mid = Vector3.Lerp(startPos, targetPos, 0.55f);

        var hoverPositions = new[]
        {
            ownerTile.GetPos() - right * 2.6f + Vector3.up * 3.4f,
            ownerTile.GetPos() + right * 2.6f + Vector3.up * 3.4f,
            ownerTile.GetPos() + fwd * 2.4f + Vector3.up * 4.3f,
        };
        var controls = new[]
        {
            mid - right * 8.0f + Vector3.up * 6.0f,
            mid + right * 8.0f + Vector3.up * 6.0f,
            targetPos + fwd * 6.5f + Vector3.up * 10.0f,
        };
        var dirs = new[]
        {
            ArmorDirection.Side,
            ArmorDirection.Side,
            ArmorDirection.Back,
        };

        var model = Context.Assets.Load<GameObject>(VehicleModels.AssetFor(VehicleModels.FalconerSwarmDrone));
        for (var i = 0; i < 3; i++)
        {
            GameObject prop = null;
            if (model != null)
            {
                prop = UnityEngine.Object.Instantiate(model, startPos, Quaternion.LookRotation(fwd, Vector3.up));
                prop.name = $"WOMENACE.FalconerSwarmStrike_{i + 1}";
                prop.transform.localScale = Vector3.one * SwarmDroneScale;
            }

            _swarmStrikes.Add(new ActiveSwarmStrike
            {
                Prop = prop,
                Owner = owner,
                Skill = skill,
                OwnerTile = ownerTile,
                TargetTile = targetTile,
                TargetActor = targetActor,
                TargetStructure = targetStructure,
                StartPos = startPos,
                HoverPos = hoverPositions[i],
                ControlPos = controls[i],
                LastTargetPos = targetPos,
                ArmorDir = dirs[i],
                FlightDuration = SwarmStrikeBaseFlightDuration + SwarmStrikeImpactStagger * i,
                PhaseOffset = i * 2.1f,
                Elapsed = 0f,
            });
        }
        EnsureDriver();
        PlayDroneLaunch(startPos);
        Context.Log.Debug($"falconer payload: coordinated strike assembling 3 drones for consecutive Left->Right->Rear attack at ({targetTile.GetX()}, {targetTile.GetZ()})");
    }

    private void TickSwarmStrikes(float dt)
    {
        for (var i = _swarmStrikes.Count - 1; i >= 0; i--)
        {
            var s = _swarmStrikes[i];
            s.Elapsed += dt;

            if (s.TargetActor != null && s.TargetActor.IsAlive() && s.TargetActor.GetTile() is { } targetTile)
                s.LastTargetPos = Above(targetTile, 1.1f);
            var target = N(s.LastTargetPos);
            var hover = N(s.HoverPos);

            if (s.Elapsed < SwarmStrikeHoverDuration)
            {
                var riseT = Math.Clamp(s.Elapsed / 0.34f, 0f, 1f);
                var ease = 1f - (1f - riseT) * (1f - riseT);
                var bob = MathF.Sin(s.Elapsed * 8.5f + s.PhaseOffset) * 0.14f * riseT;
                var hoverPos = NVector3.Lerp(N(s.StartPos), hover, ease) + NVector3.UnitY * bob;
                PositionProp(s.Prop, hoverPos, target - hoverPos);
                continue;
            }

            var duration = s.FlightDuration > 0.05f ? s.FlightDuration : SwarmStrikeBaseFlightDuration;
            var t = Math.Clamp((s.Elapsed - SwarmStrikeHoverDuration) / duration, 0f, 1f);
            var flightEase = t * t * (2f - t);
            var control = N(s.ControlPos);
            var a = NVector3.Lerp(hover, control, flightEase);
            var b = NVector3.Lerp(control, target, flightEase);
            PositionProp(s.Prop, NVector3.Lerp(a, b, flightEase), b - a);

            if (t >= 1f)
            {
                if (s.Prop != null)
                    UnityEngine.Object.Destroy(s.Prop);
                ResolveSwarmStrikeImpact(s);
                _swarmStrikes.RemoveAt(i);
            }
        }
    }

    private void ResolveSwarmStrikeImpact(ActiveSwarmStrike strike)
    {
        try
        {
            var template = Templates.ById<SkillTemplate>(SwarmStrikeId);
            if (template?.DefaultImpactEffect != null)
            {
                var fx = UnityEngine.Object.Instantiate(template.DefaultImpactEffect, strike.LastTargetPos, Quaternion.identity);
                if (fx != null)
                    UnityEngine.Object.Destroy(fx, 5f);
            }
            PlayWarheadExplosion(strike.LastTargetPos);

            var actor = strike.TargetActor != null && strike.TargetActor.IsAlive()
                ? strike.TargetActor
                : strike.TargetTile?.GetEntity()?.TryCast<Actor>();
            if (actor != null && actor.IsAlive())
            {
                var impactTile = actor.GetTile() ?? strike.TargetTile;
                var elemCount = actor.GetElements()?.Count ?? 1;
                var elementsHit = (byte)Math.Clamp(SwarmStrikeElementsHit, 1, Math.Max(1, elemCount));

                var damageInfo = new DamageInfo();
                if (strike.Skill != null && impactTile != null)
                {
                    try { strike.Skill.FillDamageInfo(damageInfo, strike.OwnerTile ?? impactTile, impactTile, false); }
                    catch (Exception ex) { Report("resolve swarm strike impact", ex); }
                }
                if (damageInfo.Damage <= 0)
                    damageInfo.Damage = SwarmStrikeDamage;
                if (damageInfo.ArmorPenetration <= 0)
                    damageInfo.ArmorPenetration = SwarmStrikeArmorPen;
                if (damageInfo.ArmorDamage <= 0)
                    damageInfo.ArmorDamage = SwarmStrikeArmorDamage;

                damageInfo.TargetTile = impactTile;
                damageInfo.ImpactPoint = strike.LastTargetPos;
                damageInfo.ArmorDirection = strike.ArmorDir;
                damageInfo.ElementsHit = elementsHit;
                damageInfo.DamageVisualizationType = DamageVisualizationType.Bullet;
                damageInfo.IsAbleToPenetrate = true;
                damageInfo.IsAbleToInflictDefects = true;

                actor.OnDamageReceived(strike.Owner, strike.Skill, damageInfo);
                if (actor.IsAlive())
                    actor.ApplySuppression(SwarmStrikeSuppression, true, null, null);
                Context.Log.Debug($"falconer payload: swarm strike hit '{actor.GetTemplate()?.GetID()}' from {strike.ArmorDir} (dmg={damageInfo.Damage}, pen={damageInfo.ArmorPenetration}, elems={elementsHit})");
                return;
            }

            var structure = strike.TargetStructure != null && strike.TargetStructure.IsAlive()
                ? strike.TargetStructure
                : strike.TargetTile?.GetEntity()?.TryCast<Structure>();
            if (structure != null && structure.IsAlive())
            {
                var impactTile = structure.GetTile() ?? strike.TargetTile;
                var damageInfo = new DamageInfo();
                if (strike.Skill != null && impactTile != null)
                {
                    try { strike.Skill.FillDamageInfo(damageInfo, strike.OwnerTile ?? impactTile, impactTile, false); }
                    catch (Exception ex) { Report("resolve swarm strike impact", ex); }
                }
                if (damageInfo.Damage <= 0)
                    damageInfo.Damage = SwarmStrikeDamage;
                if (damageInfo.ArmorPenetration <= 0)
                    damageInfo.ArmorPenetration = SwarmStrikeArmorPen;
                if (damageInfo.ArmorDamage <= 0)
                    damageInfo.ArmorDamage = SwarmStrikeArmorDamage;

                damageInfo.TargetTile = impactTile;
                damageInfo.ImpactPoint = strike.LastTargetPos;
                damageInfo.ArmorDirection = strike.ArmorDir;
                damageInfo.ElementsHit = SwarmStrikeElementsHit;
                damageInfo.DamageVisualizationType = DamageVisualizationType.Bullet;
                damageInfo.IsAbleToPenetrate = true;
                damageInfo.IsAbleToInflictDefects = true;

                structure.OnDamageReceived(strike.Owner, strike.Skill, damageInfo);
                Context.Log.Debug($"falconer payload: swarm strike hit structure '{structure.GetTemplate()?.GetID()}' (dmg={damageInfo.Damage}, pen={damageInfo.ArmorPenetration})");
            }
        }
        catch (Exception ex)
        {
            Context.Log.Warn($"falconer payload: swarm strike impact failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private static bool IsHostile(Actor actor)
    {
        var tm = TacticalManager.Get();
        if (tm == null)
            return false;
        var fid = actor.GetFactionID();
        foreach (var faction in tm.GetFactions())
        {
            if (faction == null || faction.GetIndex() != fid)
                continue;
            if (faction.IsAlliedWithPlayer())
                return false;
            var type = faction.GetFactionType();
            return type != FactionType.Neutral && type != FactionType.Civilian;
        }
        return false;
    }

    private void EnsureDriver()
    {
        if (_driverFailed || _driver != null)
            return;
        try
        {
            if (!_driverRegistered)
            {
                ClassInjector.RegisterTypeInIl2Cpp<FalconerPayloadDriver>();
                _driverRegistered = true;
            }
            _driver = new GameObject("WOMENACE.FalconerPayload");
            UnityEngine.Object.DontDestroyOnLoad(_driver);
            _driver.AddComponent(Il2CppType.Of<FalconerPayloadDriver>());
        }
        catch (Exception ex)
        {
            _driverFailed = true;
            Context.Log.Warn($"falconer payload: driver setup failed: {ex.Message}");
        }
    }

    private static T Arg<T>(PatchInfo info, int index) where T : Il2CppObjectBase
        => (info.Args is { } args && args.Count > index ? args[index] as Il2CppObjectBase : null)?.TryCast<T>();
}

public sealed class FalconerPayloadDriver : MonoBehaviour
{
    public FalconerPayloadDriver(IntPtr pointer) : base(pointer) { }

    public void Update() => FalconerPayloadSystem.Instance?.Tick();
}
