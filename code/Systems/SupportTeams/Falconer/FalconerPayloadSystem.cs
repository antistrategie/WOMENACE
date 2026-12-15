using AccessTools = HarmonyLib.AccessTools;
using HarmonyMethod = HarmonyLib.HarmonyMethod;
using HarmonyPatcher = HarmonyLib.Harmony;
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
// - Mine Dispenser (active.falconer_mine_dispenser): dispatches a coaxial drone across a player-
//   chosen 5x3 corridor, dropping 5 anti-personnel mine canisters before climbing out.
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
    private const string MineDispenserId = "active.falconer_mine_dispenser";
    private const string ApMineEffectId = "tile_effect.ap_mine";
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
    private const float MineDroneScale = 1.0f;
    private const float SwarmDroneScale = 1.0f;
    private const float SwarmDeployHoverDuration = 0.55f;
    private const float SwarmDeployFlightDuration = 0.85f;
    private const float SwarmStrikeHoverDuration = 0.90f;
    private const float SwarmStrikeBaseFlightDuration = 1.05f;
    private const float SwarmStrikeImpactStagger = 0.24f;
    private const float MineCruiseHeight = 5.4f;
    private const float MineTransitSpeed = 28.0f;
    private const float MineDropSpeed = 18.0f;
    private const float MineExitDuration = 0.65f;
    private const float MineFallDuration = 0.14f;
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

    private sealed class ActiveMineRun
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

    private sealed class FallingMine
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
    private readonly List<ActiveMineRun> _mineRuns = new();
    private readonly List<FallingMine> _fallingMines = new();
    private readonly List<ActiveSwarmDeploy> _swarmDeploys = new();
    private readonly List<ActiveSwarmStrike> _swarmStrikes = new();
    private HarmonyPatcher _harmony;
    private Actor _lastLoiterOwner;
    private Skill _lastLoiterSkill;
    private IntPtr _loiterPrefabAppliedFor;
    private bool _pendingLoiterScan;
    private int _lastRoundSeen = -1;

    private static bool _driverRegistered;
    private GameObject _driver;
    private bool _driverFailed;

    public override void OnInit()
    {
        Instance = this;
        _harmony = new HarmonyPatcher("WOMENACE.FalconerPayloadSystem");
        var aiProcess = AccessTools.Method(typeof(AIFaction), "Process");
        if (aiProcess != null)
            _harmony.Patch(aiProcess, prefix: new HarmonyMethod(typeof(FalconerPayloadSystem), nameof(PauseAiDuringDive)));
        foreach (var type in new[] { "Il2CppMenace.Tactical.Projectile", "Il2CppMenace.Tactical.ArcProjectile" })
            Context.Patches.Postfix(type, "SetTarget", OnProjectileTarget);
        Context.Patches.Postfix("Il2CppMenace.Tactical.Skills.Skill", "OnMissionStarted", 0, OnSkillMissionStarted);
        Context.Patches.Postfix("Il2CppMenace.Tactical.Skills.Skill", "OnRoundStart", 0, OnRoundStart);
        Context.Patches.Prefix("Il2CppMenace.Tactical.Skills.Skill", "GetMuzzle", 7, OnSkillGetMuzzlePre);
        Context.Patches.Prefix("Il2CppMenace.Tactical.Skills.Skill", "Use", 2, OnSkillUsePre);
        Context.Patches.Postfix("Il2CppMenace.Tactical.Skills.Skill", "OnUse", 3, OnSkillUsed);
        Context.Patches.Postfix("Il2CppMenace.Tactical.TacticalManager", "InvokeOnMovement", OnMovementStep);
        Context.Patches.Postfix("Il2CppMenace.Tactical.TacticalManager", "InvokeOnTurnEnd", OnTurnEnd);
        Context.Patches.Postfix("Il2CppMenace.Tactical.Entity", "Die", OnEntityDied);
        Context.Patches.Prefix("Il2CppMenace.Tactical.Map", "UpdateVisibilityForActor", 1, OnMapUpdateVisibilityForActor);
        Context.Patches.Prefix("Il2CppMenace.Tactical.Map", "UpdateVisibility", 4, OnMapUpdateVisibility);
    }

    // Prevents player_falconer_loiter_drone from revealing even its own tile or a 1-tile ring
    // so enemy AI is never deterred from entering the 3-tile ambush zone.
    private void OnMapUpdateVisibilityForActor(PatchInfo info)
    {
        try
        {
            if (Arg<Actor>(info, 0)?.GetTemplate()?.GetID() == LoiterEntityId)
                info.Skip = true;
        }
        catch { }
    }

    private void OnMapUpdateVisibility(PatchInfo info)
    {
        try
        {
            if (Arg<Actor>(info, 3)?.GetTemplate()?.GetID() == LoiterEntityId)
                info.Skip = true;
        }
        catch { }
    }

    public override void OnTemplatesApplied() => _loiterPrefabAppliedFor = IntPtr.Zero;

    public override void OnSceneLoaded(int buildIndex, string sceneName) => ClearAll();

    public override void OnUnload()
    {
        try { _harmony?.UnpatchSelf(); }
        catch { }
        _harmony = null;
        ClearAll();
        if (_driver != null)
        {
            UnityEngine.Object.Destroy(_driver);
            _driver = null;
        }
        if (Instance == this)
            Instance = null;
    }

    // Hijacks AI turn priority while a loitering drone is diving so the target cannot fire or act
    // before the ambush strike resolves.
    private static bool PauseAiDuringDive() => !(Instance != null && Instance._dives.Count > 0);

    private void ClearAll()
    {
        foreach (var w in _loiters)
            DestroyRing(w);
        _loiters.Clear();
        foreach (var d in _dives)
            if (d.Prop != null)
                UnityEngine.Object.Destroy(d.Prop);
        _dives.Clear();
        foreach (var m in _mineRuns)
            if (m.Prop != null)
                UnityEngine.Object.Destroy(m.Prop);
        _mineRuns.Clear();
        foreach (var f in _fallingMines)
        {
            if (f.Prop != null)
                UnityEngine.Object.Destroy(f.Prop);
            if (f.Material != null)
                UnityEngine.Object.Destroy(f.Material);
        }
        _fallingMines.Clear();
        foreach (var s in _swarmDeploys)
            if (s.Prop != null)
                UnityEngine.Object.Destroy(s.Prop);
        _swarmDeploys.Clear();
        foreach (var s in _swarmStrikes)
            if (s.Prop != null)
                UnityEngine.Object.Destroy(s.Prop);
        _swarmStrikes.Clear();
        _lastLoiterOwner = null;
        _lastLoiterSkill = null;
        _pendingLoiterScan = false;
        _lastRoundSeen = -1;
    }

    private void OnSkillMissionStarted(PatchInfo info)
    {
        try
        {
            var skill = (info.Instance as Il2CppObjectBase)?.TryCast<Skill>();
            var id = skill?.GetTemplate()?.GetID();
            if (id == LoiterSkillId || id == DirectStrikeId)
                ApplyDroneLaunchPrefabs();
        }
        catch { }
    }

    // Shares the loitering drone's skybot-speed ProjectileData (with Falconer's UAV prefab) onto
    // Direct Strike so launched drones fly at uniform drone speed, and swaps Direct Strike's
    // inherited grenade impact SFX for shaped-charge warhead explosions.
    private void ApplyDroneLaunchPrefabs()
    {
        var loiter = Templates.ById<SkillTemplate>(LoiterSkillId);
        if (loiter == null || loiter.Pointer == _loiterPrefabAppliedFor)
            return;
        _loiterPrefabAppliedFor = loiter.Pointer;
        var projectile = loiter.ProjectileData;
        var falcon = Templates.ById<SkillTemplate>(FalconDeployId);
        if (projectile != null && falcon?.ProjectileData?.Pointer == projectile.Pointer)
            return;
        var model = Context.Assets.Load<GameObject>(VehicleModels.AssetFor(VehicleModels.FalconerLoiterDrone));
        if (projectile == null || model == null)
            return;
        projectile.Prefab = model;

        var direct = Templates.ById<SkillTemplate>(DirectStrikeId);
        if (direct != null)
        {
            direct.ProjectileData = projectile;
            var explosionId = ResolveWarheadExplosionId();
            direct.DefaultSoundOnImpact = explosionId;
            var surfaces = direct.ImpactOnSurface;
            for (var i = 0; surfaces != null && i < surfaces.Count; i++)
                if (surfaces[i] != null)
                    surfaces[i].SoundOnImpact = explosionId;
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
        catch { }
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
        catch { }
        return new Il2CppStem.ID(-1583282670, 1762003860);
    }

    internal static void PlayWarheadExplosion(Vector3 pos)
    {
        try
        {
            var instance = SoundManager.GetSoundInstance(ResolveWarheadExplosionId());
            instance?.Play3D(pos);
        }
        catch { }
    }

    internal static void PlayDroneLaunch(Vector3 pos)
    {
        try
        {
            var instance = SoundManager.GetSoundInstance(ResolveDroneLaunchId());
            instance?.Play3D(pos);
        }
        catch { }
    }

    // Replace the grenade shell mesh, trails, and smoke particles on Direct Strike and
    // Loitering Ambush projectiles with a spinning coaxial Falconer UAV.
    private void OnProjectileTarget(PatchInfo info)
    {
        try
        {
            var projectile = (info.Instance as Il2CppObjectBase)?.TryCast<Projectile>();
            if (projectile == null)
                return;
            var template = projectile.m_Skill?.GetTemplate()?.TryCast<SkillTemplate>();
            var id = template?.GetID();
            if (id != DirectStrikeId && id != LoiterSkillId && id != MineDispenserId)
                return;

            var renderers = projectile.GetComponentsInChildren(Il2CppType.Of<Renderer>(), true);
            for (var i = 0; renderers != null && i < renderers.Length; i++)
            {
                var r = renderers[i]?.TryCast<Renderer>();
                if (r != null)
                    r.enabled = false;
            }
            var trails = projectile.GetComponentsInChildren(Il2CppType.Of<TrailRenderer>(), true);
            for (var i = 0; trails != null && i < trails.Length; i++)
            {
                var tr = trails[i]?.TryCast<TrailRenderer>();
                if (tr != null)
                {
                    tr.Clear();
                    tr.enabled = false;
                }
            }
            var particles = projectile.GetComponentsInChildren(Il2CppType.Of<ParticleSystem>(), true);
            for (var i = 0; particles != null && i < particles.Length; i++)
            {
                var ps = particles[i]?.TryCast<ParticleSystem>();
                if (ps != null)
                    ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            }

            // Mine Dispenser drives its own coaxial flyover prop in ActiveMineRun.
            if (id == MineDispenserId)
                return;

            var model = Context.Assets.Load<GameObject>(VehicleModels.AssetFor(VehicleModels.FalconerUav));
            if (model == null)
                return;

            var visual = UnityEngine.Object.Instantiate(model, projectile.transform);
            visual.name = id == DirectStrikeId ? "DirectStrikeDroneProjectile" : "LoiterDroneProjectile";
            visual.transform.localPosition = Vector3.zero;
            visual.transform.localRotation = Quaternion.identity;
            var scale = id == DirectStrikeId ? DirectDroneScale : WaiterPropScale;
            visual.transform.localScale = Vector3.one * scale;
        }
        catch (Exception ex)
        {
            Context.Log.Warn($"falconer payload: projectile drone visual failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private void OnRoundStart(PatchInfo info)
    {
        if (_loiters.Count == 0)
            return;
        var tm = TacticalManager.Get();
        var round = tm != null ? tm.GetRound() : -1;
        if (round >= 0 && round == _lastRoundSeen)
            return;
        _lastRoundSeen = round;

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
    }

    private void OnEntityDied(PatchInfo info)
    {
        if (_loiters.Count == 0)
            return;
        try
        {
            var entity = (info.Instance as Il2CppObjectBase)?.TryCast<Entity>();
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
        catch { }
    }

    private void ScanForNewLoiterDrones()
    {
        var tm = TacticalManager.Get();
        if (tm == null)
            return;
        foreach (var faction in tm.GetFactions())
        {
            if (faction == null || (faction.GetIndex() != Config.PLAYER_FACTION && !faction.IsAlliedWithPlayer()))
                continue;
            foreach (var actor in faction.GetActors())
            {
                if (actor == null || !actor.IsAlive() || actor.GetTile() == null)
                    continue;
                if (actor.GetTemplate()?.GetID() != LoiterEntityId)
                    continue;
                if (_loiters.Exists(w => w.Actor != null && w.Actor.Pointer == actor.Pointer))
                    continue;

                var tile = actor.GetTile();
                var waiter = new WaiterDrone
                {
                    Actor = actor,
                    ZoneTile = tile,
                    Owner = _lastLoiterOwner,
                    Skill = _lastLoiterSkill,
                    RoundsLeft = LoiterLifetimeRounds,
                };
                BuildAmbushRing(waiter, tile);
                _loiters.Add(waiter);
                _pendingLoiterScan = false;
                Context.Log.Debug($"falconer payload: loitering drone deployed on ({tile.GetX()}, {tile.GetZ()})");
            }
        }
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

            var edgeIdx = 0;
            foreach (var (tx, tz) in inside)
            {
                var tile = map.GetTile(tx, tz);
                if (tile == null)
                    continue;
                var tp = tile.GetPos();

                // Check each of the 4 cardinal edges and draw a red bar wherever the neighbour is outside.
                if (!inside.Contains((tx + 1, tz)))
                    AddGridEdge(root.transform, mat, map, new Vector3(tp.x + half, tp.y, tp.z), 0.08f, tileStep + 0.06f, edgeIdx++);
                if (!inside.Contains((tx - 1, tz)))
                    AddGridEdge(root.transform, mat, map, new Vector3(tp.x - half, tp.y, tp.z), 0.08f, tileStep + 0.06f, edgeIdx++);
                if (!inside.Contains((tx, tz + 1)))
                    AddGridEdge(root.transform, mat, map, new Vector3(tp.x, tp.y, tp.z + half), tileStep + 0.06f, 0.08f, edgeIdx++);
                if (!inside.Contains((tx, tz - 1)))
                    AddGridEdge(root.transform, mat, map, new Vector3(tp.x, tp.y, tp.z - half), tileStep + 0.06f, 0.08f, edgeIdx++);
            }

            waiter.RingRoot = root;
            waiter.RingMaterial = mat;
        }
        catch (Exception ex)
        {
            Context.Log.Warn($"falconer payload: ambush grid border setup failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private static void AddGridEdge(Transform parent, Material mat, Map map, Vector3 worldPt, float scaleX, float scaleZ, int index)
    {
        var elev = map.GetElevation(worldPt, false);
        var seg = GameObject.CreatePrimitive(PrimitiveType.Cube);
        seg.name = $"AmbushEdge_{index}";
        var col = seg.GetComponent<Collider>();
        if (col != null)
            UnityEngine.Object.Destroy(col);
        seg.transform.SetParent(parent, false);
        seg.transform.position = new Vector3(worldPt.x, elev + 0.14f, worldPt.z);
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
        catch { }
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
        catch { }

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
        catch { }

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
        catch { }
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
        catch { }
    }

    internal void Tick()
    {
        if (_pendingLoiterScan)
            ScanForNewLoiterDrones();

        var dt = Time.deltaTime;
        TickDives(dt);
        TickMineRuns(dt);
        TickFallingMines(dt);
        TickSwarmDeploys(dt);
        TickSwarmStrikes(dt);
    }

    private const int MineDropCount = 5;
    private const int MineCorridorLength = 5;

    // Ensures player_falconer_swarm_drone elements carry a child "muzzle" transform before
    // Skill.GetMuzzle queries it, avoiding missing-muzzle error spam on the coaxial UAV prefab.
    private void OnSkillGetMuzzlePre(PatchInfo info)
    {
        try
        {
            var elem = Arg<Element>(info, 1);
            if (elem == null)
                return;
            var actor = Arg<Actor>(info, 0);
            if (actor?.GetTemplate()?.GetID() != SwarmDroneEntityId)
                return;
            if (FindChildRecursive(elem.transform, "muzzle") != null)
                return;
            var muzzle = new GameObject("muzzle");
            muzzle.transform.SetParent(elem.transform, false);
            muzzle.transform.localPosition = new Vector3(0f, 1.0f, 0.35f);
            muzzle.transform.localRotation = Quaternion.identity;
        }
        catch { }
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

    // Captures SelectedTiles[0] (start) and SelectedTiles[1] (direction/end) on Skill.Use BEFORE
    // the engine clears SelectedTiles, and intercepts Swarm: Harassment and Swarm: Coordinated
    // Strike to drive 3-drone formation hover and synchronised flight cleanly.
    private void OnSkillUsePre(PatchInfo info)
    {
        try
        {
            var skill = (info.Instance as Il2CppObjectBase)?.TryCast<Skill>();
            var id = skill?.GetTemplate()?.GetID();
            if (id == MineDispenserId)
            {
                var actor = skill.GetEntity()?.TryCast<Actor>() ?? skill.GetActor();
                Tile startTile = null;
                Tile dirTile = null;
                var selected = skill.SelectedTiles;
                if (selected != null && selected.Count > 0)
                {
                    startTile = selected[0];
                    if (selected.Count >= 2)
                        dirTile = selected[1];
                }
                startTile ??= Arg<Tile>(info, 0);
                if (startTile != null)
                    LaunchMineDispenserRun(actor, skill, startTile, dirTile);
                return;
            }

            if (id == SwarmHarassId || id == SwarmStrikeId)
            {
                var targetTile = Arg<Tile>(info, 0);
                if (targetTile == null || !skill.IsUsable())
                    return;
                var actor = skill.GetEntity()?.TryCast<Actor>() ?? skill.GetActor();
                if (actor == null || !actor.IsAlive())
                    return;

                info.Skip = true;
                info.Result = true;

                var apCost = skill.GetActionPointCost();
                if (apCost > 0)
                    actor.SetActionPoints(Math.Max(0, actor.GetActionPoints() - apCost), false);
                var remaining = Math.Max(0, skill.GetUses() - 1);
                skill.SetUses(remaining);
                SyncSiblingSwarmUses(actor, remaining);
                try { Il2CppMenace.States.TacticalState.Get()?.CancelCurrentAction(); }
                catch { }
                AmmoSwapSystem.Bar()?.UpdateSkills();

                TriggerAnimator(actor, id == SwarmHarassId ? "SwarmDeploy" : "SwarmAttack");
                try { skill.TriggerDisplayText(actor); }
                catch { }
                if (id == SwarmHarassId)
                    LaunchSwarmHarassment(actor, targetTile);
                else
                    LaunchSwarmCoordinatedStrike(actor, skill, targetTile);
            }
        }
        catch (Exception ex)
        {
            Context.Log.Warn($"falconer payload: Skill.Use hook failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private void LaunchMineDispenserRun(Actor owner, Skill skill, Tile startTile, Tile dirTile)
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
        // Perpendicular unit vector in grid space for the 3-wide corridor (-1, 0, +1).
        var px = -uz;
        var pz = ux;

        var mineTemplate = Templates.ById<TileEffectTemplate>(ApMineEffectId);
        var spine = new List<Tile>();
        var candidates = new List<Tile>();
        var seen = new HashSet<IntPtr>();

        for (var step = 0; step < MineCorridorLength; step++)
        {
            var cx = sx + (int)MathF.Round(ux * step);
            var cz = sz + (int)MathF.Round(uz * step);
            var centerTile = map.GetTile(cx, cz);
            if (centerTile != null && !spine.Exists(t => t.Pointer == centerTile.Pointer))
                spine.Add(centerTile);

            for (var lat = -1; lat <= 1; lat++)
            {
                var tx = cx + (int)MathF.Round(px * lat);
                var tz = cz + (int)MathF.Round(pz * lat);
                var tile = map.GetTile(tx, tz);
                if (tile == null || !seen.Add(tile.Pointer))
                    continue;
                if (!tile.IsBlocked() && !HasMine(tile, mineTemplate))
                    candidates.Add(tile);
            }
        }

        var originPos = startTile.GetPos();
        var firstGround = spine.Count > 0 ? spine[0].GetPos() : originPos;
        var lastGround = spine.Count > 0 ? spine[^1].GetPos() : originPos + new Vector3(ux, 0f, uz) * ((MineCorridorLength - 1) * 2f);
        var passDir = lastGround - firstGround;
        passDir.y = 0f;
        var fwd = passDir.sqrMagnitude > 0.01f ? passDir.normalized : new Vector3(ux, 0f, uz).normalized;

        var dropTiles = PickMineDrops(candidates, firstGround, fwd);
        if (dropTiles.Count == 0 && !startTile.IsBlocked() && !HasMine(startTile, mineTemplate))
            dropTiles.Add(startTile);

        var startPos = ownerTile.GetPos() + Vector3.up * 2.4f;
        var lineStart = firstGround + Vector3.up * MineCruiseHeight;
        var lineEnd = lastGround + Vector3.up * MineCruiseHeight;
        var entryPos = lineStart - fwd * 1.6f;

        GameObject prop = null;
        var model = Context.Assets.Load<GameObject>(VehicleModels.AssetFor(VehicleModels.FalconerUav));
        if (model != null)
        {
            prop = UnityEngine.Object.Instantiate(model, startPos, Quaternion.LookRotation(fwd, Vector3.up));
            prop.name = "WOMENACE.FalconerMineDispenserDrone";
            prop.transform.localScale = Vector3.one * MineDroneScale;
        }

        var transitDist = Vector3.Distance(startPos, entryPos);
        _mineRuns.Add(new ActiveMineRun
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
            PhaseDuration = MathF.Max(0.22f, transitDist / MineTransitSpeed),
        });
        EnsureDriver();
        Context.Log.Debug($"falconer payload: mine dispenser launched along straight 5x3 corridor ({dropTiles.Count} mines) from ({sx}, {sz}) toward ({(dirTile != null ? dirTile.GetX() : FallbackCoord(sx, ux))}, {(dirTile != null ? dirTile.GetZ() : FallbackCoord(sz, uz))})");
    }

    private static int FallbackCoord(int origin, float unit) => origin + (int)MathF.Round(unit * (MineCorridorLength - 1));

    private static List<Tile> PickMineDrops(List<Tile> candidates, Vector3 origin, Vector3 fwd)
    {
        if (candidates.Count <= MineDropCount)
        {
            candidates.Sort((a, b) => Vector3.Dot(a.GetPos() - origin, fwd).CompareTo(Vector3.Dot(b.GetPos() - origin, fwd)));
            return candidates;
        }
        for (var i = candidates.Count - 1; i > 0; i--)
        {
            var j = UnityEngine.Random.Range(0, i + 1);
            (candidates[i], candidates[j]) = (candidates[j], candidates[i]);
        }
        var picked = candidates.GetRange(0, MineDropCount);
        picked.Sort((a, b) => Vector3.Dot(a.GetPos() - origin, fwd).CompareTo(Vector3.Dot(b.GetPos() - origin, fwd)));
        return picked;
    }

    private static bool HasMine(Tile tile, TileEffectTemplate mineTemplate)
    {
        if (tile == null || mineTemplate == null)
            return false;
        var existing = tile.GetEffects();
        for (var i = 0; existing != null && i < existing.Count; i++)
            if (existing[i]?.GetTemplate()?.Pointer == mineTemplate.Pointer)
                return true;
        return false;
    }

    private void TickMineRuns(float dt)
    {
        for (var i = _mineRuns.Count - 1; i >= 0; i--)
        {
            var run = _mineRuns[i];
            run.PhaseElapsed += dt;

            if (run.Phase == 0)
            {
                var t = Math.Clamp(run.PhaseElapsed / run.PhaseDuration, 0f, 1f);
                var smooth = t * t * (3f - 2f * t);
                var pos = Vector3.Lerp(run.StartPos, run.EntryPos, smooth);
                pos.y += MathF.Sin(t * MathF.PI) * 1.4f;
                var look = run.EntryPos - pos;
                if (look.sqrMagnitude < 0.04f)
                    look = run.ForwardDir;
                PositionProp(run.Prop, pos, look);

                if (t >= 1f)
                {
                    run.Phase = 1;
                    run.PhaseElapsed = 0f;
                    var passDist = Vector3.Distance(run.EntryPos, run.LineEnd + run.ForwardDir * 1.2f);
                    run.PhaseDuration = MathF.Max(0.28f, passDist / MineDropSpeed);
                }
            }
            else if (run.Phase == 1)
            {
                var t = Math.Clamp(run.PhaseElapsed / run.PhaseDuration, 0f, 1f);
                var passEnd = run.LineEnd + run.ForwardDir * 1.2f;
                var pos = Vector3.Lerp(run.EntryPos, passEnd, t);
                PositionProp(run.Prop, pos, run.ForwardDir);

                var count = run.DropTiles.Count;
                while (run.NextDropIndex < count)
                {
                    var triggerT = count == 1 ? 0.5f : 0.12f + 0.76f * (run.NextDropIndex / (float)(count - 1));
                    if (t < triggerT)
                        break;
                    var dropTile = run.DropTiles[run.NextDropIndex++];
                    SpawnFallingMine(pos - Vector3.up * 0.35f, dropTile);
                    if (!run.Announced)
                    {
                        run.Announced = true;
                        try { run.Skill?.TriggerDisplayText(run.Owner); }
                        catch { }
                    }
                }

                if (t >= 1f)
                {
                    run.Phase = 2;
                    run.PhaseElapsed = 0f;
                    run.PhaseDuration = MineExitDuration;
                    run.ExitStartPos = passEnd;
                }
            }
            else
            {
                var t = Math.Clamp(run.PhaseElapsed / run.PhaseDuration, 0f, 1f);
                var climb = t * t;
                var pos = run.ExitStartPos + run.ForwardDir * (t * 18f) + Vector3.up * (climb * 24f);
                var look = run.ForwardDir + Vector3.up * (0.35f + 0.9f * t);
                PositionProp(run.Prop, pos, look);

                if (t >= 1f)
                {
                    if (run.Prop != null)
                        UnityEngine.Object.Destroy(run.Prop);
                    _mineRuns.RemoveAt(i);
                }
            }
        }
    }

    private static void PositionProp(GameObject prop, Vector3 pos, Vector3 lookDir)
    {
        if (prop == null)
            return;
        prop.transform.position = pos;
        if (lookDir.sqrMagnitude > 0.001f)
            prop.transform.rotation = Quaternion.LookRotation(lookDir.normalized, Vector3.up);
    }

    private void SpawnFallingMine(Vector3 startPos, Tile tile)
    {
        if (tile == null)
            return;
        GameObject prop = null;
        Material mat = null;
        try
        {
            prop = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            prop.name = "WOMENACE.FalconerMineCanister";
            var col = prop.GetComponent<Collider>();
            if (col != null)
                UnityEngine.Object.Destroy(col);
            prop.transform.position = startPos;
            prop.transform.localScale = new Vector3(0.28f, 0.07f, 0.28f);

            var shader = Shader.Find("HDRP/Unlit") ?? Shader.Find("Sprites/Default");
            if (shader != null)
            {
                mat = new Material(shader);
                var olive = new Color(0.24f, 0.30f, 0.22f, 1f);
                mat.color = olive;
                if (mat.HasProperty("_UnlitColor"))
                    mat.SetColor("_UnlitColor", olive);
            }
            var r = prop.GetComponent<Renderer>();
            if (r != null && mat != null)
                r.sharedMaterial = mat;
        }
        catch { }

        _fallingMines.Add(new FallingMine
        {
            Prop = prop,
            Material = mat,
            TargetTile = tile,
            StartPos = startPos,
            EndPos = tile.GetPos() + Vector3.up * 0.08f,
            Elapsed = 0f,
        });
    }

    private void TickFallingMines(float dt)
    {
        for (var i = _fallingMines.Count - 1; i >= 0; i--)
        {
            var m = _fallingMines[i];
            m.Elapsed += dt;
            var t = Math.Clamp(m.Elapsed / MineFallDuration, 0f, 1f);
            if (m.Prop != null)
                m.Prop.transform.position = Vector3.Lerp(m.StartPos, m.EndPos, t * t);

            if (t >= 1f)
            {
                PlaceApMineOnTile(m.TargetTile);
                if (m.Prop != null)
                    UnityEngine.Object.Destroy(m.Prop);
                if (m.Material != null)
                    UnityEngine.Object.Destroy(m.Material);
                _fallingMines.RemoveAt(i);
            }
        }
    }

    private void PlaceApMineOnTile(Tile tile)
    {
        if (tile == null)
            return;
        try
        {
            if (tile.IsBlocked())
                return;
            var mineTemplate = Templates.ById<TileEffectTemplate>(ApMineEffectId);
            if (mineTemplate == null)
                return;
            var existing = tile.GetEffects();
            for (var i = 0; existing != null && i < existing.Count; i++)
                if (existing[i]?.GetTemplate()?.Pointer == mineTemplate.Pointer)
                    return;
            if (mineTemplate.Create(0f) is { } effect)
                tile.AddEffect(effect);
        }
        catch (Exception ex)
        {
            Context.Log.Warn($"falconer payload: placing AP mine failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private void TickDives(float dt)
    {
        for (var i = _dives.Count - 1; i >= 0; i--)
        {
            var dive = _dives[i];
            dive.Elapsed += dt;

            if (dive.Target != null && dive.Target.IsAlive() && dive.Target.GetTile() != null)
                dive.LastTargetPos = dive.Target.GetTile().GetPos() + Vector3.up * 1.0f;

            var apexPos = dive.StartPos + Vector3.up * ApexHeight;
            Vector3 currentPos;
            Vector3 lookTarget;

            if (dive.Elapsed < TakeOffDuration)
            {
                var t = Math.Clamp(dive.Elapsed / TakeOffDuration, 0f, 1f);
                var ease = 1f - (1f - t) * (1f - t);
                currentPos = Vector3.Lerp(dive.StartPos, apexPos, ease);
                lookTarget = new Vector3(dive.LastTargetPos.x, currentPos.y, dive.LastTargetPos.z);
            }
            else if (dive.Elapsed < TakeOffDuration + DiveDuration)
            {
                var t = Math.Clamp((dive.Elapsed - TakeOffDuration) / DiveDuration, 0f, 1f);
                var ease = t * t;
                var mid = Vector3.Lerp(apexPos, dive.LastTargetPos, 0.45f) + Vector3.up * 1.6f;
                var a = Vector3.Lerp(apexPos, mid, ease);
                var b = Vector3.Lerp(mid, dive.LastTargetPos, ease);
                currentPos = Vector3.Lerp(a, b, ease);
                lookTarget = dive.LastTargetPos;
            }
            else
            {
                ResolveDiveImpact(dive);
                if (dive.Prop != null)
                    UnityEngine.Object.Destroy(dive.Prop);
                _dives.RemoveAt(i);
                continue;
            }

            if (dive.Prop != null)
            {
                dive.Prop.transform.position = currentPos;
                var dir = lookTarget - currentPos;
                if (dir.sqrMagnitude > 0.001f)
                    dive.Prop.transform.rotation = Quaternion.LookRotation(dir.normalized, Vector3.up);
            }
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
            var id = skill?.GetTemplate()?.GetID();
            var actor = skill?.GetEntity()?.TryCast<Actor>() ?? skill?.GetActor() ?? Arg<Actor>(info, 0);

            if (id == LoiterSkillId)
            {
                _lastLoiterOwner = actor;
                _lastLoiterSkill = skill;
                _pendingLoiterScan = true;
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

    private static void SyncSiblingSwarmUses(Actor actor, int remaining)
    {
        var all = actor?.GetSkills()?.GetAllSkills();
        for (var i = 0; all != null && i < all.Count; i++)
        {
            var other = all[i]?.TryCast<Skill>();
            var otherId = other?.GetTemplate()?.GetID();
            if (other != null && (otherId == SwarmHarassId || otherId == SwarmStrikeId))
                other.SetUses(remaining);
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

            if (d.Elapsed < SwarmDeployHoverDuration)
            {
                var riseT = Math.Clamp(d.Elapsed / 0.28f, 0f, 1f);
                var ease = 1f - (1f - riseT) * (1f - riseT);
                var bob = MathF.Sin(d.Elapsed * 9f + d.PhaseOffset) * 0.12f * riseT;
                var pos = Vector3.Lerp(d.StartPos, d.HoverPos, ease) + Vector3.up * bob;
                PositionProp(d.Prop, pos, d.EndPos - pos);
                continue;
            }

            var t = Math.Clamp((d.Elapsed - SwarmDeployHoverDuration) / SwarmDeployFlightDuration, 0f, 1f);
            var smooth = t * t * (3f - 2f * t);
            var a = Vector3.Lerp(d.HoverPos, d.ControlPos, smooth);
            var b = Vector3.Lerp(d.ControlPos, d.EndPos, smooth);
            var flightPos = Vector3.Lerp(a, b, smooth);
            PositionProp(d.Prop, flightPos, b - a);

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

            if (s.TargetActor != null && s.TargetActor.IsAlive() && s.TargetActor.GetTile() != null)
                s.LastTargetPos = s.TargetActor.GetTile().GetPos() + Vector3.up * 1.1f;

            if (s.Elapsed < SwarmStrikeHoverDuration)
            {
                var riseT = Math.Clamp(s.Elapsed / 0.34f, 0f, 1f);
                var ease = 1f - (1f - riseT) * (1f - riseT);
                var bob = MathF.Sin(s.Elapsed * 8.5f + s.PhaseOffset) * 0.14f * riseT;
                var hoverPos = Vector3.Lerp(s.StartPos, s.HoverPos, ease) + Vector3.up * bob;
                PositionProp(s.Prop, hoverPos, s.LastTargetPos - hoverPos);
                continue;
            }

            var duration = s.FlightDuration > 0.05f ? s.FlightDuration : SwarmStrikeBaseFlightDuration;
            var t = Math.Clamp((s.Elapsed - SwarmStrikeHoverDuration) / duration, 0f, 1f);
            var flightEase = t * t * (2f - t);
            var a = Vector3.Lerp(s.HoverPos, s.ControlPos, flightEase);
            var b = Vector3.Lerp(s.ControlPos, s.LastTargetPos, flightEase);
            var pos = Vector3.Lerp(a, b, flightEase);
            PositionProp(s.Prop, pos, b - a);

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
                    catch { }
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
                    catch { }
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

    public void Update()
    {
        try { FalconerPayloadSystem.Instance?.Tick(); }
        catch { }
    }
}
