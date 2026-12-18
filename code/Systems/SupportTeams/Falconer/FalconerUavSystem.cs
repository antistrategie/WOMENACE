using AccessTools = HarmonyLib.AccessTools;
using HarmonyMethod = HarmonyLib.HarmonyMethod;
using HarmonyPatcher = HarmonyLib.Harmony;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.Injection;
using Il2CppInterop.Runtime.InteropTypes;
using Il2CppMenace;
using Il2CppMenace.Tactical;
using Il2CppMenace.Tactical.Skills;
using Il2CppMenace.UI.Tactical;
using Il2CppStem;
using Jiangyu.Sdk;
using UnityEngine;

namespace WOMENACE.Code;

// Observer, Falconer's starting perk, and the runtime driver for its two-mode UAV summon.
//
// Mode 1 hovers at normal skybot height and moves across the map like vanilla's recon drone.
// Mode 2 sends the drone straight up to high altitude (AloftHeight) and locks ground movement
// while aloft so the operator can review the live gimbal camera feed and manually mark up to
// MaxMarksPerTurn visible targets per round without adding map detection.
[JiangyuType("FalconerOverwatch")]
public sealed partial class FalconerOverwatch : SkillEventHandlerTemplate
{
    public EntityTemplate Uav;
    public SkillTemplate Deploy;
    public SkillTemplate FirstDeploy;
    public SkillTemplate Spent;
    public int MaxMarksPerTurn = 1;

    public override SkillEventHandler Create() => new FalconerOverwatchHandler
    {
        Uav = Uav,
        Deploy = Deploy,
        FirstDeploy = FirstDeploy,
        Spent = Spent,
        MaxMarksPerTurn = MaxMarksPerTurn,
    };
}

[JiangyuType("FalconerOverwatchHandler")]
public sealed partial class FalconerOverwatchHandler : SkillEventHandler
{
    public EntityTemplate Uav;
    public SkillTemplate Deploy;
    public SkillTemplate FirstDeploy;
    public SkillTemplate Spent;
    public int MaxMarksPerTurn = 1;

    public override void OnMissionStarted()
    {
        FalconerUavSystem.EnsurePrefab(Deploy);
        FalconerUavSystem.Configure(Uav, MaxMarksPerTurn);
        FalconerUavSystem.ResetMarks(MaxMarksPerTurn);
    }

    public override void OnRoundStart() => FalconerUavSystem.ResetMarks(MaxMarksPerTurn);

    public override void OnAnySkillUsed(Skill _skill)
    {
        try
        {
            if (Deploy == null || _skill?.GetTemplate()?.Pointer != Deploy.Pointer)
                return;
            var owner = GetActor();
            var skills = owner?.GetSkills();
            if (skills == null)
                return;
            var marker = SkillEffects.FindInstance(skills, FirstDeploy) == null ? FirstDeploy : Spent;
            SkillEffects.TryAddEffect(owner, marker, message => Log.Warn($"falconer uav: {message}"));
            FalconerUavSystem.NotifyUavDeployed();
        }
        catch (Exception ex)
        {
            Log.Warn($"falconer uav: deploy count failed: {ex.GetType().Name}: {ex.Message}");
        }
    }
}

public sealed class FalconerUavSystem : JiangyuSystem
{
    private const string FalconDeployId = "active.deploy_recon_skybot";
    private const string UavEntityId = "player_falconer_uav";
    private const string DeploySkillId = "active.falconer_deploy_uav";
    private const string MoveSkillId = "active.falconer_uav_command_move";
    private const string HighAltSkillId = "active.falconer_uav_high_altitude";
    private const string CameraSkillId = "active.falconer_uav_camera_feed";

    private const string MarkEffectId = "effect.designated_target";

    internal const float HoverHeight = 2.2f;
    internal const float AloftHeight = 55.0f;
    private const float ClimbSpeed = 28.0f;
    private const float HudLiftMax = 7.5f;
    private const float BeaconMarkerHeight = 6.8f;

    // Unity's Euler(45, 0, 45), which stands the pip's cube on a corner.
    private static readonly System.Numerics.Quaternion PipTilt =
        System.Numerics.Quaternion.CreateFromAxisAngle(System.Numerics.Vector3.UnitX, MathF.PI / 4f)
        * System.Numerics.Quaternion.CreateFromAxisAngle(System.Numerics.Vector3.UnitZ, MathF.PI / 4f);

    internal static FalconerUavSystem Instance { get; private set; }

    private sealed class UavState
    {
        public Actor Actor;
        public Transform Visual;
        public bool Aloft;
        public float CurrentHeight = HoverHeight;
        public float TargetHeight = HoverHeight;
        public GameObject BeaconRoot;
        public Transform Tether;
        public Transform Pip;
        public float PipAngle;
        public Material BeaconMaterial;
    }

    private readonly Dictionary<IntPtr, UavState> _uavs = new();
    private HarmonyPatcher _harmony;
    private EntityTemplate _uavTemplate;
    private int _maxMarks = 1;
    private int _marksLeft = 1;
    private float _spawnRefreshUntil = -1f;
    private IntPtr _moveSkill;
    private IntPtr _highAltSkill;
    private IntPtr _cameraSkill;
    // The UAV's entity template, for when Observer has not handed it over yet (Configure).
    private IntPtr _uavEntity;
    private readonly HashSet<string> _reported = new();

    // The deployed drone's actor appears a moment after the skill resolves, and the bar redraws
    // once it does. The wait for it gives up after this long.
    private const float SpawnRefreshSeconds = 3f;

    private static bool _driverRegistered;
    private GameObject _driver;
    private bool _driverFailed;

    public override void OnInit()
    {
        Instance = this;
        _harmony = new HarmonyPatcher("WOMENACE.FalconerUavSystem");
        _harmony.Patch(AccessTools.DeclaredMethod(typeof(Skill), nameof(Skill.IsHidden))
                ?? throw new MissingMethodException(typeof(Skill).FullName, nameof(Skill.IsHidden)),
            postfix: new HarmonyMethod(typeof(FalconerUavSystem), nameof(OnSkillIsHidden)));
        Context.Patches.Postfix("Il2CppMenace.UI.Tactical.UnitHUD", "GetWorldPos", 0, OnUnitHudWorldPos);
        Context.Patches.Postfix("Il2CppMenace.Tactical.Skills.Skill", "IsUsable", 0, OnSkillIsUsable);
        Context.Patches.Prefix("Il2CppMenace.States.TacticalState", "TrySelectSkill", OnTrySelectSkill);
        Context.Patches.Postfix("Il2CppMenace.Tactical.TacticalManager", "InvokeOnDeath", OnEntityDied);
    }

    public override void OnTemplatesApplied()
    {
        _uavTemplate = null;
        _moveSkill = _highAltSkill = _cameraSkill = _uavEntity = IntPtr.Zero;
    }

    private void ReportOnce(string what, Exception ex)
    {
        if (_reported.Add(what))
            Context.Log.Warn($"falconer uav: {what} failed: {ex.GetType().Name}: {ex.Message}");
    }

    internal static void Report(string what, Exception ex) => Instance?.ReportOnce(what, ex);

    // IsHidden and IsUsable run for every skill on every bar redraw, so the drone skills are
    // recognised by template pointer and no ID string is marshalled.
    private enum DroneSkill { None, Move, HighAltitude, Camera }

    private DroneSkill KindOf(Skill skill)
    {
        if (_cameraSkill == IntPtr.Zero)
        {
            _moveSkill = Templates.ById<SkillTemplate>(MoveSkillId)?.Pointer ?? IntPtr.Zero;
            _highAltSkill = Templates.ById<SkillTemplate>(HighAltSkillId)?.Pointer ?? IntPtr.Zero;
            _cameraSkill = Templates.ById<SkillTemplate>(CameraSkillId)?.Pointer ?? IntPtr.Zero;
        }
        var template = skill?.GetTemplate();
        if (template == null)
            return DroneSkill.None;
        var ptr = template.Pointer;
        return ptr == _cameraSkill ? DroneSkill.Camera
            : ptr == _highAltSkill ? DroneSkill.HighAltitude
            : ptr == _moveSkill ? DroneSkill.Move
            : DroneSkill.None;
    }

    public override void OnSceneLoaded(int buildIndex, string sceneName) => ClearAll();

    public override void OnUnload()
    {
        try { _harmony?.UnpatchSelf(); }
        catch (Exception ex) { Report("on unload", ex); }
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

    private void ClearAll()
    {
        foreach (var state in _uavs.Values)
            DestroyBeacon(state);
        _uavs.Clear();
        _spawnRefreshUntil = -1f;
        _marksLeft = _maxMarks;
    }

    internal static void Configure(EntityTemplate uav, int maxMarks)
    {
        if (Instance == null)
            return;
        if (uav != null)
            Instance._uavTemplate = uav;
        if (maxMarks > 0)
            Instance._maxMarks = maxMarks;
    }

    internal static void ResetMarks(int maxMarks = 0)
    {
        if (Instance == null)
            return;
        if (maxMarks > 0)
            Instance._maxMarks = maxMarks;
        Instance._marksLeft = Instance._maxMarks;
    }

    internal static void NotifyUavDeployed()
    {
        if (Instance == null)
            return;
        Instance._spawnRefreshUntil = Time.unscaledTime + SpawnRefreshSeconds;
        Instance.EnsureDriver();
    }

    internal static int MarksRemaining => Instance?._marksLeft ?? 0;
    internal static int MaxMarks => Instance?._maxMarks ?? 1;

    internal static bool TryMarkTarget(Actor target)
    {
        if (Instance == null || target == null || !target.IsAlive() || Instance._marksLeft <= 0)
            return false;
        var mark = Templates.ById<SkillTemplate>(MarkEffectId, message => Instance.Context.Log.Warn($"falconer uav: {message}"));
        var skills = target.GetSkills();
        if (mark == null || skills == null || SkillEffects.FindInstance(skills, mark) != null)
            return false;
        if (!SkillEffects.TryAddEffect(target, mark, message => Instance.Context.Log.Warn($"falconer uav: {message}")))
            return false;
        Instance._marksLeft--;
        return true;
    }

    internal static void EnsurePrefab(SkillTemplate deploy)
    {
        if (Instance != null)
            SummonLaunch.Apply(deploy, VehicleModels.FalconerUav, Instance.Context);
    }

    internal static bool IsAloft(Actor actor)
        => actor != null && Instance != null && Instance._uavs.TryGetValue(actor.Pointer, out var state) && state.Aloft;

    internal static Actor FindAloftUav()
    {
        if (Instance == null)
            return null;
        foreach (var state in Instance._uavs.Values)
            if (state.Aloft && state.Actor != null && state.Actor.IsAlive() && state.Actor.GetTile() != null)
                return state.Actor;
        return null;
    }

    private Actor FindLiveUav()
    {
        var tm = TacticalManager.Get();
        if (tm == null)
            return null;
        foreach (var faction in tm.GetFactions())
        {
            if (faction == null || (faction.GetIndex() != Config.PLAYER_FACTION && !faction.IsAlliedWithPlayer()))
                continue;
            foreach (var actor in faction.GetActors())
                if (actor != null && actor.IsAlive() && actor.GetTile() != null && IsFalconerUav(actor))
                    return actor;
        }
        return null;
    }

    internal static float CurrentAltitude(Actor actor)
        => actor != null && Instance != null && Instance._uavs.TryGetValue(actor.Pointer, out var state)
            ? state.CurrentHeight
            : AloftHeight;

    private static void OnSkillIsHidden(Skill __instance, ref bool __result)
    {
        var self = Instance;
        if (__result || self == null || __instance == null)
            return;
        try
        {
            var kind = self.KindOf(__instance);
            if (kind == DroneSkill.HighAltitude)
                __result = self.FindLiveUav() == null;
            else if (kind == DroneSkill.Camera)
                __result = FindAloftUav() == null;
        }
        catch (Exception ex) { Report("on skill is hidden", ex); }
    }

    private void OnUnitHudWorldPos(PatchInfo info)
    {
        try
        {
            if (info.Result is not Vector3 pos)
                return;
            var hud = (info.Instance as Il2CppObjectBase)?.TryCast<UnitHUD>();
            var actor = hud?.GetActor();
            if (actor == null || !_uavs.TryGetValue(actor.Pointer, out var state))
                return;
            var lift = MathF.Max(0f, state.CurrentHeight - HoverHeight);
            if (lift <= 0.05f)
                return;
            pos.y += MathF.Min(HudLiftMax, lift * 0.14f);
            info.Result = pos;
        }
        catch (Exception ex) { Report("on unit hud world pos", ex); }
    }

    private void OnSkillIsUsable(PatchInfo info)
    {
        try
        {
            if (info.Result is not true)
                return;
            var kind = KindOf((info.Instance as Il2CppObjectBase)?.TryCast<Skill>());
            if (kind == DroneSkill.Move && FindAloftUav() != null
                || kind == DroneSkill.HighAltitude && FindLiveUav() == null
                || kind == DroneSkill.Camera && FindAloftUav() == null)
                info.Result = false;
        }
        catch (Exception ex) { Report("on skill is usable", ex); }
    }

    private void OnTrySelectSkill(PatchInfo info)
    {
        try
        {
            var skill = Arg<Skill>(info, 0);
            var kind = KindOf(skill);
            if (kind == DroneSkill.HighAltitude)
            {
                info.Skip = true;
                info.Result = false;
                var uav = FindLiveUav();
                if (uav == null || !skill.IsUsable())
                    return;
                var owner = skill.GetEntity()?.TryCast<Actor>() ?? skill.GetActor();
                var apCost = skill.GetActionPointCost();
                if (apCost > 0)
                {
                    if (owner == null || owner.GetActionPoints() < apCost)
                        return;
                    owner.SetActionPoints(Math.Max(0, owner.GetActionPoints() - apCost), false);
                }
                ToggleHighAltitude(uav);
                AmmoSwapSystem.Bar()?.UpdateSkills();
                return;
            }

            if (kind == DroneSkill.Camera)
            {
                info.Skip = true;
                info.Result = false;
                var uav = FindAloftUav();
                if (uav == null)
                    return;
                if (FalconerCameraFeedSystem.IsActive)
                {
                    FalconerCameraFeedSystem.ToggleFor(uav);
                    return;
                }
                if (!skill.IsUsable())
                    return;
                var owner = skill.GetEntity()?.TryCast<Actor>() ?? skill.GetActor();
                var apCost = skill.GetActionPointCost();
                if (apCost > 0 && (owner == null || owner.GetActionPoints() < apCost))
                    return;
                if (!FalconerCameraFeedSystem.ToggleFor(uav, owner, skill))
                    return;
                if (apCost > 0)
                {
                    owner.SetActionPoints(Math.Max(0, owner.GetActionPoints() - apCost), false);
                    AmmoSwapSystem.Bar()?.UpdateSkills();
                }
            }
        }
        catch (Exception ex)
        {
            Context.Log.Warn($"falconer uav: skill select failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    // Asked for every unit on the player's side on each bar redraw (FindLiveUav), so the template
    // is matched by pointer alone and no ID string is marshalled.
    private bool IsFalconerUav(Actor actor)
    {
        var template = actor?.GetTemplate();
        if (template == null)
            return false;
        if (_uavTemplate != null && template.Pointer == _uavTemplate.Pointer)
            return true;
        if (_uavEntity == IntPtr.Zero)
            _uavEntity = Templates.ById<EntityTemplate>(UavEntityId)?.Pointer ?? IntPtr.Zero;
        return _uavEntity != IntPtr.Zero && template.Pointer == _uavEntity;
    }

    private void ToggleHighAltitude(Actor actor)
    {
        if (!_uavs.TryGetValue(actor.Pointer, out var state))
        {
            state = new UavState { Actor = actor, Visual = FindVisual(actor) };
            _uavs[actor.Pointer] = state;
        }
        else if (state.Visual == null)
            state.Visual = FindVisual(actor);

        state.Aloft = !state.Aloft;
        state.TargetHeight = state.Aloft ? AloftHeight : HoverHeight;
        EnsureDriver();
        if (state.Aloft)
            EnsureBeacon(state);
        else
            FalconerCameraFeedSystem.CloseIfTarget(actor);
        Context.Log.Debug($"falconer uav: high altitude {(state.Aloft ? "engaged" : "disengaged")}");
    }

    private static void EnsureBeacon(UavState state)
    {
        if (state.BeaconRoot != null)
            return;
        var tile = state.Actor?.GetTile();
        if (tile == null)
            return;
        try
        {
            var ground = tile.GetPos();

            var root = new GameObject("WOMENACE.FalconerAloftBeacon");
            root.transform.position = ground;

            var shader = Shader.Find("HDRP/Unlit") ?? Shader.Find("Sprites/Default");
            var mat = shader != null ? new Material(shader) : null;
            if (mat != null)
            {
                var cyan = new Color(0.42f, 0.90f, 0.85f, 0.80f);
                mat.color = cyan;
                if (mat.HasProperty("_UnlitColor"))
                    mat.SetColor("_UnlitColor", cyan);
            }

            // Ground footprint ring built from primitive cubes (LineRenderer is stripped in IL2CPP).
            const int ringSegments = 16;
            const float radius = 0.92f;
            var segLen = 2f * MathF.PI * radius / ringSegments * 0.88f;
            for (var i = 0; i < ringSegments; i++)
            {
                var angle = i * (MathF.PI * 2f / ringSegments);
                var seg = MakeBeaconPrimitive(PrimitiveType.Cube, $"Ring_{i}", root.transform, mat);
                seg.transform.localPosition = new Vector3(MathF.Cos(angle) * radius, 0.14f, MathF.Sin(angle) * radius);
                seg.transform.localRotation = Quaternion.Euler(0f, -angle * (180f / MathF.PI), 0f);
                seg.transform.localScale = new Vector3(0.06f, 0.04f, segLen);
            }

            // Vertical tether cylinder rising from ground footprint up to the airborne UAV.
            var tetherGo = MakeBeaconPrimitive(PrimitiveType.Cylinder, "Tether", root.transform, mat);
            var halfH = MathF.Max(0.5f, state.CurrentHeight * 0.5f);
            tetherGo.transform.localPosition = new Vector3(0f, halfH, 0f);
            tetherGo.transform.localScale = new Vector3(0.055f, halfH, 0.055f);

            // Elevated diamond pip at mid-camera height so the airborne status reads at a glance.
            var pipGo = MakeBeaconPrimitive(PrimitiveType.Cube, "AloftPip", root.transform, mat);
            pipGo.transform.localPosition = new Vector3(0f, BeaconMarkerHeight, 0f);
            pipGo.transform.localScale = new Vector3(0.34f, 0.34f, 0.34f);
            pipGo.transform.localRotation = new Quaternion(PipTilt.X, PipTilt.Y, PipTilt.Z, PipTilt.W);

            state.BeaconRoot = root;
            state.Tether = tetherGo.transform;
            state.Pip = pipGo.transform;
            state.BeaconMaterial = mat;
        }
        catch (Exception ex)
        {
            Instance?.Context.Log.Warn($"falconer uav: beacon setup failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private static GameObject MakeBeaconPrimitive(PrimitiveType type, string name, Transform parent, Material mat)
    {
        var go = GameObject.CreatePrimitive(type);
        go.name = name;
        var col = go.GetComponent<Collider>();
        if (col != null)
            UnityEngine.Object.Destroy(col);
        go.transform.SetParent(parent, false);
        var renderer = go.GetComponent<Renderer>();
        if (renderer != null)
        {
            if (mat != null)
                renderer.sharedMaterial = mat;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;
        }
        return go;
    }

    private static void DestroyBeacon(UavState state)
    {
        if (state == null)
            return;
        if (state.BeaconRoot != null)
            UnityEngine.Object.Destroy(state.BeaconRoot);
        if (state.BeaconMaterial != null)
            UnityEngine.Object.Destroy(state.BeaconMaterial);
        state.BeaconRoot = null;
        state.Tether = null;
        state.Pip = null;
        state.BeaconMaterial = null;
    }

    private static Transform FindVisual(Actor actor)
    {
        var element = actor?.GetElement(0);
        if (element == null)
            return null;
        var root = element.transform;
        var model = SceneQuery.FindNamed(root, "model");
        if (model != null)
            return model;
        return root.childCount > 0 ? root.GetChild(0) : null;
    }

    private void OnEntityDied(PatchInfo info)
    {
        try
        {
            var actor = Arg<Actor>(info, 0);
            if (actor == null)
                return;
            if (_uavs.TryGetValue(actor.Pointer, out var state))
            {
                DestroyBeacon(state);
                _uavs.Remove(actor.Pointer);
                FalconerCameraFeedSystem.CloseIfTarget(actor);
                AmmoSwapSystem.Bar()?.UpdateSkills();
            }
            else if (IsFalconerUav(actor))
            {
                FalconerCameraFeedSystem.CloseIfTarget(actor);
                AmmoSwapSystem.Bar()?.UpdateSkills();
            }
        }
        catch (Exception ex) { Report("on entity died", ex); }
    }

    internal void Tick()
    {
        if (_spawnRefreshUntil >= 0f && (FindLiveUav() != null || Time.unscaledTime > _spawnRefreshUntil))
        {
            _spawnRefreshUntil = -1f;
            AmmoSwapSystem.Bar()?.UpdateSkills();
        }

        if (_uavs.Count == 0)
            return;
        var dt = Time.deltaTime;
        foreach (var state in _uavs.Values)
        {
            if (state.Actor == null || !state.Actor.IsAlive() || state.Visual == null)
                continue;
            if (MathF.Abs(state.CurrentHeight - state.TargetHeight) > 0.01f)
            {
                var step = ClimbSpeed * dt;
                state.CurrentHeight = MathF.Abs(state.TargetHeight - state.CurrentHeight) <= step
                    ? state.TargetHeight
                    : state.CurrentHeight + MathF.Sign(state.TargetHeight - state.CurrentHeight) * step;
                var pos = state.Visual.localPosition;
                pos.y = state.CurrentHeight;
                state.Visual.localPosition = pos;
            }

            if (state.BeaconRoot != null)
            {
                var tile = state.Actor.GetTile();
                if (tile != null)
                    state.BeaconRoot.transform.position = tile.GetPos();
                if (state.Tether != null)
                {
                    var halfH = MathF.Max(0.5f, state.CurrentHeight * 0.5f);
                    state.Tether.localPosition = new Vector3(0f, halfH, 0f);
                    state.Tether.localScale = new Vector3(0.055f, halfH, 0.055f);
                }
                if (state.Pip != null)
                {
                    // The diamond spins about world up, its turn composed in System.Numerics so no
                    // Unity maths runs per frame.
                    state.PipAngle = (state.PipAngle + 70f * dt) % 360f;
                    var q = System.Numerics.Quaternion.CreateFromAxisAngle(System.Numerics.Vector3.UnitY, state.PipAngle * (MathF.PI / 180f)) * PipTilt;
                    state.Pip.rotation = new Quaternion(q.X, q.Y, q.Z, q.W);
                }
                if (!state.Aloft && state.CurrentHeight <= HoverHeight + 0.15f)
                    DestroyBeacon(state);
            }
        }
    }

    private void EnsureDriver()
    {
        if (_driverFailed || _driver != null)
            return;
        try
        {
            if (!_driverRegistered)
            {
                ClassInjector.RegisterTypeInIl2Cpp<FalconerUavDriver>();
                _driverRegistered = true;
            }
            _driver = new GameObject("WOMENACE.FalconerUav");
            UnityEngine.Object.DontDestroyOnLoad(_driver);
            _driver.AddComponent(Il2CppType.Of<FalconerUavDriver>());
        }
        catch (Exception ex)
        {
            _driverFailed = true;
            Context.Log.Warn($"falconer uav: driver setup failed: {ex.Message}");
        }
    }

    private static T Arg<T>(PatchInfo info, int index) where T : Il2CppObjectBase
        => (info.Args is { } args && args.Count > index ? args[index] as Il2CppObjectBase : null)?.TryCast<T>();
}

public sealed class FalconerUavDriver : MonoBehaviour
{
    public FalconerUavDriver(IntPtr pointer) : base(pointer) { }

    public void Update()
    {
        try { FalconerUavSystem.Instance?.Tick(); }
        catch (Exception ex) { FalconerUavSystem.Report("frame", ex); }
    }
}
