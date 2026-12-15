using AccessTools = HarmonyLib.AccessTools;
using HarmonyMethod = HarmonyLib.HarmonyMethod;
using HarmonyPatcher = HarmonyLib.Harmony;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.Injection;
using Il2CppInterop.Runtime.InteropTypes;
using Il2CppMenace;
using Il2CppMenace.PlayerSettings;
using Il2CppMenace.States;
using Il2CppMenace.Tactical;
using Il2CppMenace.Tactical.AI;
using Il2CppMenace.Tactical.Skills;
using Il2CppMenace.UI;
using Il2CppMenace.UI.Menu;
using Il2CppMenace.UI.Tactical;
using Jiangyu.Game.Audio;
using Jiangyu.Sdk;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using UnityEngine.UIElements;
using NQuaternion = System.Numerics.Quaternion;
using NVector3 = System.Numerics.Vector3;

namespace WOMENACE.Code;

// Manual first-person FPV strike mode for Team Falconer's Direct Strike Drone Box
// (active.falconer_direct_strike_fpv).
//
// Launches from a hover ~1 m above Corva's raised hand (2.4 m above Falconer's tile), lifts
// visual Fog of War like the high-altitude camera feed while leaving tactical map detection
// untouched on exit, and gives the player 10 seconds to steer the IR strike drone into a target.
// Impact point and flight angle determine directional armour facing (Front, Side, or Back) and
// top-attack penetration bonus through MENACE's native DamageInfo pipeline.
public sealed class FalconerFpvStrikeSystem : JiangyuSystem
{
    private const string FpvSkillId = "active.falconer_direct_strike_fpv";
    private const string AutoSkillId = "active.falconer_direct_strike";
    private const string MarkEffectId = "effect.designated_target";

    private const float LaunchHeightAboveTile = 2.4f;
    private const float FuseSeconds = 10.0f;
    private const float PostImpactHoldSeconds = 0.70f;
    private const int StaticWidth = 192;
    private const int StaticHeight = 108;
    private const float MaxSpeed = 24.0f;
    private const float ThrottleAccel = 16.0f;
    private const float ClimbSpeed = 10.0f;
    private const float KeyTurnSpeed = 85.0f;
    private const float MinPitch = -85.0f;
    private const float MaxPitch = 45.0f;
    // Quadcopter inertia & aerodynamic drag constants (decoupled pointing vs velocity vector).
    private const float ForwardThrustResponse = 6.5f;
    private const float LateralDriftDrag = 2.6f;
    private const float VerticalThrustResponse = 7.0f;
    private const float QuadraticAirDrag = 0.008f;
    private const float TurnSpeedBleed = 0.30f;
    private const float AngularInertia = 18.0f;
    private const float ProbeRadius = 0.28f;
    private const float FpvFov = 78.0f;
    private const float FpvFarClip = 1500.0f;
    private const float DegToRad = MathF.PI / 180f;

    // Fallback direct shaped-charge hit vs near-miss blast numbers (matched to tooltip stats).
    // Steep top-down dives apply vanilla Tankbuster (+25% Damage and +25% Armour Penetration)
    // against vehicles.
    private const int DirectDamage = 100;
    private const int DirectArmorPen = 135;
    private const float TopAttackTankbusterMult = 1.25f;
    private const int DirectArmorDamage = 70;
    private const float DirectSuppression = 30f;

    private const float SplashRadius = 6.0f;
    private const int SplashDamage = 35;
    private const int SplashArmorPen = 45;
    private const int SplashArmorDamage = 20;
    private const float SplashSuppression = 22f;

    private static readonly Color FrameDark = new(18f / 255f, 20f / 255f, 22f / 255f, 0.84f);
    private static readonly Color FrameButton = new(30f / 255f, 34f / 255f, 38f / 255f, 0.94f);
    private static readonly Color DangerBg = new(112f / 255f, 32f / 255f, 32f / 255f, 0.95f);
    private static readonly Color BorderSteel = new(135f / 255f, 152f / 255f, 160f / 255f, 0.85f);
    private static readonly Color OsdCyan = new(138f / 255f, 232f / 255f, 212f / 255f, 0.95f);
    private static readonly Color OsdAmber = new(245f / 255f, 196f / 255f, 88f / 255f, 0.96f);
    private static readonly Color OsdRed = new(240f / 255f, 82f / 255f, 72f / 255f, 0.96f);
    private static readonly Color TextLight = new(235f / 255f, 240f / 255f, 238f / 255f, 0.96f);

    internal static FalconerFpvStrikeSystem Instance { get; private set; }

    private bool _active;
    private bool _detonated;
    private Actor _owner;
    private Skill _skill;
    private Vector3 _launchOrigin;
    private Vector3 _pos;
    private float _yaw;
    private float _pitch;
    private float _roll;
    private float _speed;
    private float _verticalSpeed;
    private Vector3 _velocity;
    private float _yawRate;
    private float _pitchRate;
    private float _elapsed;
    private float _impactHoldLeft;
    private bool _viewportDragging;
    private bool _tickErrorLogged;
    private int _suppressMenuUntilFrame = -1;

    // Saved camera, UI, and input state restored cleanly on exit.
    private Camera _camera;
    private TacticalCamera _tacticalCamera;
    private bool _savedTacticalCamEnabled;
    private Vector3 _savedCamPos;
    private Quaternion _savedCamRot;
    private float _savedCamFov;
    private float _savedFarClip;
    private bool _savedOcclusion;
    private CursorLockMode _savedCursorLock;
    private bool _savedCursorVisible;
    private bool _savedTooltipGate;
    private bool _savedMarkersGate;
    private bool _hasSavedInputFocus;
    private bool _savedInputFocus;
    private bool _hasSavedTilePp;
    private bool _savedTilePpEnabled;
    private bool _hasSavedFow;
    private bool _savedMapUseFow;
    private Map _fowMap;
    private float _nextEnemyRefresh;
    private readonly Dictionary<IntPtr, (Actor Enemy, Renderer Renderer, bool Enabled, bool ForceOff)> _revealedRenderers = new();

    private readonly List<(VisualElement Element, StyleEnum<DisplayStyle> Previous)> _hiddenUiSiblings = new();
    private HarmonyPatcher _harmony;

    // HDRP volume applying White-Hot IR optics and disabling DepthOfField and Fog during FPV flight.
    private GameObject _volumeGo;
    private Volume _volume;
    private Texture3D _whotLut;

    // UI Toolkit FPV goggle OSD.
    private VisualElement _overlay;
    private VisualElement _markersLayer;
    private VisualElement _staticScreen;
    private Texture2D _staticTex;
    private Color32[] _staticPixels;
    private uint _staticSeed = 0x9E3779B9u;
    private float _nextStaticFrame;
    private Label _telemetryLabel;
    private Label _fuseLabel;
    private VisualElement _fuseFill;
    private Label _statusBanner;

    private sealed class TargetBracket
    {
        public VisualElement Box;
        public Label Tag;
    }

    private readonly List<TargetBracket> _markerPool = new();

    private static bool _driverRegistered;
    private GameObject _driver;
    private bool _driverFailed;

    public override void OnInit()
    {
        Instance = this;
        _harmony = new HarmonyPatcher("WOMENACE.FalconerFpvStrike");
        foreach (var methodName in new[] { nameof(KeyBinding.IsPressed), nameof(KeyBinding.IsJustPressed), nameof(KeyBinding.IsJustReleased) })
        {
            var m = AccessTools.DeclaredMethod(typeof(KeyBinding), methodName, Type.EmptyTypes);
            if (m != null)
                _harmony.Patch(m, prefix: new HarmonyMethod(typeof(FalconerFpvStrikeSystem), nameof(BlockKeyBinding)));
        }
        Context.Patches.Prefix("Il2CppMenace.States.TacticalState", "TrySelectSkill", OnTrySelectSkill);
        Context.Patches.Prefix("Il2CppMenace.UI.Tactical.SkillBar", "OnBackKeyUp", OnBackKey);
        Context.Patches.Prefix("Il2CppMenace.UI.UIManager", "OpenScreen", OnOpenScreen);
    }

    public override void OnSceneLoaded(int buildIndex, string sceneName) => Close();

    public override void OnUnload()
    {
        try { _harmony?.UnpatchSelf(); }
        catch { }
        _harmony = null;
        Close();
        if (_whotLut != null)
        {
            UnityEngine.Object.Destroy(_whotLut);
            _whotLut = null;
        }
        if (_staticTex != null)
        {
            UnityEngine.Object.Destroy(_staticTex);
            _staticTex = null;
            _staticPixels = null;
        }
        if (_driver != null)
        {
            UnityEngine.Object.Destroy(_driver);
            _driver = null;
        }
        if (Instance == this)
            Instance = null;
    }

    private static bool BlockKeyBinding(ref bool __result)
    {
        var self = Instance;
        if (self == null || (!self._active && Time.frameCount > self._suppressMenuUntilFrame))
            return true;
        __result = false;
        return false;
    }

    private void OnTrySelectSkill(PatchInfo info)
    {
        try
        {
            var skill = Arg<Skill>(info, 0);
            if (skill?.GetTemplate()?.GetID() != FpvSkillId)
                return;

            info.Skip = true;
            info.Result = false;

            if (_active || !skill.IsUsable())
                return;

            var actor = skill.GetEntity()?.TryCast<Actor>() ?? skill.GetActor();
            if (actor == null || !actor.IsAlive() || actor.GetTile() == null)
                return;

            // Spend AP and one shared Direct Strike use before entering FPV flight.
            var apCost = skill.GetActionPointCost();
            if (apCost > 0)
                actor.SetActionPoints(Math.Max(0, actor.GetActionPoints() - apCost));
            var remaining = Math.Max(0, skill.GetUses() - 1);
            skill.SetUses(remaining);
            SyncSiblingUses(actor, remaining);
            AmmoSwapSystem.Bar()?.UpdateSkills();

            Launch(actor, skill);
        }
        catch (Exception ex)
        {
            Context.Log.Warn($"falconer fpv: skill launch failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private static void SyncSiblingUses(Actor actor, int remaining)
    {
        var all = actor?.GetSkills()?.GetAllSkills();
        for (var i = 0; all != null && i < all.Count; i++)
        {
            var other = all[i]?.TryCast<Skill>();
            if (other?.GetTemplate()?.GetID() == AutoSkillId)
                other.SetUses(remaining);
        }
    }

    private void Launch(Actor owner, Skill skill)
    {
        var cam = Camera.main;
        var tile = owner?.GetTile();
        if (cam == null || tile == null)
            return;

        EnsureDriver();
        _owner = owner;
        _skill = skill;
        _camera = cam;
        _tacticalCamera = cam.GetComponent(Il2CppType.Of<TacticalCamera>())?.TryCast<TacticalCamera>()
            ?? UnityEngine.Object.FindObjectOfType(Il2CppType.Of<TacticalCamera>())?.TryCast<TacticalCamera>();

        _savedCamPos = cam.transform.position;
        _savedCamRot = cam.transform.rotation;
        _savedCamFov = cam.fieldOfView;
        _savedFarClip = cam.farClipPlane;
        _savedOcclusion = cam.useOcclusionCulling;
        if (_tacticalCamera != null)
        {
            _savedTacticalCamEnabled = _tacticalCamera.enabled;
            _tacticalCamera.enabled = false;
        }
        cam.farClipPlane = MathF.Max(_savedFarClip, FpvFarClip);
        cam.useOcclusionCulling = false;

        _savedCursorLock = UnityEngine.Cursor.lockState;
        _savedCursorVisible = UnityEngine.Cursor.visible;
        _viewportDragging = false;
        UnityEngine.Cursor.lockState = CursorLockMode.None;
        UnityEngine.Cursor.visible = true;

        // Spawn hovering ~1 m above Corva's raised hand over Falconer's tile.
        _launchOrigin = tile.GetPos() + Vector3.up * LaunchHeightAboveTile;
        _pos = _launchOrigin;
        var fwd = owner.GetElement(0)?.transform.forward ?? cam.transform.forward;
        fwd.y = 0f;
        _yaw = fwd.sqrMagnitude > 0.001f ? Quaternion.LookRotation(fwd.normalized, Vector3.up).eulerAngles.y : cam.transform.eulerAngles.y;
        _pitch = -8f;
        _roll = 0f;
        _speed = 0f;
        _verticalSpeed = 0f;
        _velocity = Vector3.zero;
        _yawRate = 0f;
        _pitchRate = 0f;
        _elapsed = 0f;
        _detonated = false;
        _tickErrorLogged = false;
        _impactHoldLeft = 0f;

        SetTacticalUiVisible(false);
        if (!_hasSavedInputFocus)
        {
            _savedInputFocus = KeyBinding.IsInputFocused;
            _hasSavedInputFocus = true;
        }
        KeyBinding.IsInputFocused = true;

        EnsureOpticsVolume();
        LiftMapFogOfWar();
        RevealHostileRenderers();
        _nextEnemyRefresh = Time.unscaledTime + 0.5f;
        BuildOverlay();

        _active = true;
        Sound.Click();
        FalconerPayloadSystem.PlayDroneLaunch(_launchOrigin);
        ApplyCameraTransform();
        UpdateOsd();

        Context.Log.Debug($"falconer fpv: launched hover at ({_pos.x:0.0}, {_pos.y:0.0}, {_pos.z:0.0}), yaw={_yaw:0}");
    }

    internal void Close()
    {
        if (!_active && _overlay == null && _volumeGo == null && _hiddenUiSiblings.Count == 0 && !_hasSavedInputFocus)
            return;
        _active = false;
        _detonated = false;
        _viewportDragging = false;
        _owner = null;
        _skill = null;

        try
        {
            if (_overlay != null)
            {
                _overlay.RemoveFromHierarchy();
                _overlay = null;
            }
        }
        catch { _overlay = null; }
        _markersLayer = null;
        _staticScreen = null;
        _markerPool.Clear();

        if (_volumeGo != null)
        {
            if (_volume?.sharedProfile != null)
                UnityEngine.Object.Destroy(_volume.sharedProfile);
            UnityEngine.Object.Destroy(_volumeGo);
            _volumeGo = null;
            _volume = null;
        }

        RestoreHostileRenderers();
        RestoreMapFogOfWar();

        if (_hasSavedInputFocus)
        {
            try { KeyBinding.IsInputFocused = _savedInputFocus; }
            catch { }
            _hasSavedInputFocus = false;
        }

        try
        {
            if (_camera != null)
            {
                _camera.transform.SetPositionAndRotation(_savedCamPos, _savedCamRot);
                _camera.fieldOfView = _savedCamFov;
                _camera.farClipPlane = _savedFarClip;
                _camera.useOcclusionCulling = _savedOcclusion;
            }
            if (_tacticalCamera != null)
                _tacticalCamera.enabled = _savedTacticalCamEnabled;
        }
        catch { }

        UnityEngine.Cursor.lockState = _savedCursorLock;
        UnityEngine.Cursor.visible = _savedCursorVisible;
        SetTacticalUiVisible(true);
        _camera = null;
        _tacticalCamera = null;
    }

    private void OnBackKey(PatchInfo info)
    {
        if (!_active)
            return;
        _suppressMenuUntilFrame = Time.frameCount + 2;
        TriggerAbortOrDetonate();
        info.Skip = true;
        info.Result = true;
    }

    private void OnOpenScreen(PatchInfo info)
    {
        var name = info.Args is { Count: > 0 } ? info.Args[0] as string : null;
        if (name != TitleUIScreen.PREFAB_NAME)
            return;
        if (!_active && Time.frameCount > _suppressMenuUntilFrame)
            return;
        if (_active)
        {
            _suppressMenuUntilFrame = Time.frameCount + 2;
            TriggerAbortOrDetonate();
        }
        info.Skip = true;
        info.Result = null;
    }

    private void SetTacticalUiVisible(bool visible)
    {
        try
        {
            var manager = UIManager.Get();
            var ui = TacticalState.Get()?.GetUI() ?? manager?.GetActiveScreen()?.TryCast<UITactical>();
            if (!visible)
            {
                manager?.RemoveAllTooltips();
                _savedMarkersGate = BaseHUD.s_RenderWorldSpaceMarkers;
                _savedTooltipGate = TacticalState.s_TooltipsEnabled;
                _hiddenUiSiblings.Clear();

                var permanent = manager?.GetPermanentLayersRoot();
                var container = permanent?.parent ?? ui?.GetRootElement();
                if (container != null)
                {
                    var count = container.childCount;
                    for (var i = 0; i < count; i++)
                    {
                        var child = container.ElementAt(i);
                        if (child == null || (permanent != null && child.Pointer == permanent.Pointer) || child.name == "PermanentLayers")
                            continue;
                        _hiddenUiSiblings.Add((child, child.style.display));
                        child.style.display = DisplayStyle.None;
                    }
                }
                ui?.GetHUD()?.SetVisibility(false);
                var topRight = manager?.GetTopRightElements();
                if (topRight != null)
                    topRight.style.display = DisplayStyle.None;
                BaseHUD.s_RenderWorldSpaceMarkers = false;
                TacticalState.s_TooltipsEnabled = false;
            }
            else
            {
                for (var i = 0; i < _hiddenUiSiblings.Count; i++)
                {
                    var entry = _hiddenUiSiblings[i];
                    if (entry.Element != null)
                        entry.Element.style.display = entry.Previous;
                }
                _hiddenUiSiblings.Clear();
                ui?.GetHUD()?.SetVisibility(true);
                var topRight = manager?.GetTopRightElements();
                if (topRight != null)
                {
                    topRight.style.display = StyleKeyword.Null;
                    manager.RestoreTopRightButtonsVisibility();
                }
                BaseHUD.s_RenderWorldSpaceMarkers = _savedMarkersGate;
                TacticalState.s_TooltipsEnabled = _savedTooltipGate;
            }
        }
        catch (Exception ex)
        {
            Context.Log.Warn($"falconer fpv: tactical UI toggle failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private void EnsureOpticsVolume()
    {
        if (_volumeGo != null)
            return;
        try
        {
            _volumeGo = new GameObject("WOMENACE.FalconerFpvVolume");
            UnityEngine.Object.DontDestroyOnLoad(_volumeGo);
            _volume = _volumeGo.AddComponent(Il2CppType.Of<Volume>()).Cast<Volume>();
            _volume.isGlobal = true;
            _volume.priority = 10000f;
            _volume.weight = 1f;

            var profile = ScriptableObject.CreateInstance(Il2CppType.Of<VolumeProfile>()).Cast<VolumeProfile>();
            profile.name = "FalconerFpvProfile";
            profile.hideFlags = HideFlags.HideAndDontSave;

            var dof = FalconerCameraFeedSystem.AddVolumeComponent<DepthOfField>(profile);
            dof.focusMode.Override(DepthOfFieldMode.Off);

            var fog = FalconerCameraFeedSystem.AddVolumeComponent<Fog>(profile);
            if (fog != null)
            {
                fog.enabled.Override(false);
                fog.enableVolumetricFog.Override(false);
            }

            var tonemapping = FalconerCameraFeedSystem.AddVolumeComponent<Tonemapping>(profile);
            var exposure = FalconerCameraFeedSystem.AddVolumeComponent<Exposure>(profile);
            var colorAdjust = FalconerCameraFeedSystem.AddVolumeComponent<ColorAdjustments>(profile);
            var vignette = FalconerCameraFeedSystem.AddVolumeComponent<Vignette>(profile);
            var grain = FalconerCameraFeedSystem.AddVolumeComponent<FilmGrain>(profile);

            if (exposure != null)
            {
                exposure.mode.Override(ExposureMode.Automatic);
                exposure.meteringMode.Override(MeteringMode.Average);
                exposure.limitMin.Override(-4f);
                exposure.limitMax.Override(16f);
                exposure.adaptationSpeedDarkToLight.Override(8f);
                exposure.adaptationSpeedLightToDark.Override(8f);
                exposure.compensation.Override(0.9f);
            }

            if (_whotLut == null)
                _whotLut = FalconerCameraFeedSystem.BakeWhiteHotLut();

            var useLut = _whotLut != null && tonemapping != null;
            if (useLut)
            {
                tonemapping.active = true;
                tonemapping.mode.Override(TonemappingMode.External);
                tonemapping.lutTexture.Override(_whotLut);
                tonemapping.lutContribution.Override(1f);
                useLut = tonemapping.ValidateLUT();
            }
            if (!useLut && tonemapping != null)
            {
                tonemapping.mode.Override(TonemappingMode.ACES);
                tonemapping.lutContribution.Override(0f);
            }

            if (colorAdjust != null)
            {
                colorAdjust.saturation.Override(useLut ? 0f : -100f);
                colorAdjust.contrast.Override(useLut ? 8f : 32f);
                colorAdjust.postExposure.Override(useLut ? 0.1f : 0.65f);
                colorAdjust.colorFilter.Override(Color.white);
            }
            if (vignette != null)
            {
                vignette.intensity.Override(0.24f);
                vignette.color.Override(Color.black);
            }
            if (grain != null)
                grain.intensity.Override(0.16f);

            _volume.sharedProfile = profile;
        }
        catch (Exception ex)
        {
            Context.Log.Warn($"falconer fpv: IR optics volume setup failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    internal void Tick()
    {
        if (!_active)
            return;
        if (_camera == null)
        {
            Close();
            return;
        }

        if (!KeyBinding.IsInputFocused)
            KeyBinding.IsInputFocused = true;
        if (TileHighlightPostProcess.s_Enabled)
            TileHighlightPostProcess.s_Enabled = false;
        if (_hasSavedFow && _fowMap != null && _fowMap.IsUsingFogOfWar())
            _fowMap.SetUseFogOfWar(false);
        if (Time.unscaledTime >= _nextEnemyRefresh)
        {
            _nextEnemyRefresh = Time.unscaledTime + 0.5f;
            RevealHostileRenderers();
        }

        var dt = MathF.Min(0.05f, Time.unscaledDeltaTime);

        if (_detonated)
        {
            UpdateStaticNoise();
            _impactHoldLeft -= dt;
            if (_impactHoldLeft <= 0f)
                Close();
            return;
        }

        _elapsed += dt;
        var kb = Keyboard.current;
        if (kb != null && kb.escapeKey.wasPressedThisFrame)
        {
            _suppressMenuUntilFrame = Time.frameCount + 2;
            TriggerAbortOrDetonate();
            return;
        }

        if (kb != null && kb.fKey.wasPressedThisFrame)
        {
            DetonateAt(_pos, ComputeForward(), directTarget: null);
            return;
        }

        if (_elapsed >= FuseSeconds)
        {
            DetonateAt(_pos, ComputeForward(), directTarget: null);
            return;
        }

        UpdateFlightControls(kb, dt);
        try { StepFlightAndCollide(dt); }
        catch (Exception ex) { LogTickErrorOnce("step", ex); }
        ApplyCameraTransform();
        UpdateOsd();
    }

    private void LiftMapFogOfWar()
    {
        try
        {
            if (!_hasSavedTilePp)
            {
                _savedTilePpEnabled = TileHighlightPostProcess.s_Enabled;
                _hasSavedTilePp = true;
            }
            TileHighlightPostProcess.s_Enabled = false;

            var map = TacticalManager.Get()?.GetMap();
            if (map == null)
                return;
            if (!_hasSavedFow)
            {
                _fowMap = map;
                _savedMapUseFow = map.IsUsingFogOfWar();
                _hasSavedFow = true;
            }
            if (map.IsUsingFogOfWar())
                map.SetUseFogOfWar(false);
        }
        catch { }
    }

    private void RestoreMapFogOfWar()
    {
        if (_hasSavedTilePp)
        {
            try { TileHighlightPostProcess.s_Enabled = _savedTilePpEnabled; }
            catch { }
            _hasSavedTilePp = false;
        }
        if (_hasSavedFow)
        {
            try
            {
                if (_fowMap != null)
                    _fowMap.SetUseFogOfWar(_savedMapUseFow);
            }
            catch { }
            _fowMap = null;
            _hasSavedFow = false;
        }
    }

    private void RevealHostileRenderers()
    {
        try
        {
            var tm = TacticalManager.Get();
            if (tm == null)
                return;
            foreach (var baseFaction in tm.GetFactions())
            {
                var faction = baseFaction?.TryCast<AIFaction>();
                if (faction == null || faction.IsAlliedWithPlayer())
                    continue;
                foreach (var enemy in faction.GetActors())
                {
                    if (enemy == null || !enemy.IsAlive() || enemy.Is3DModelVisibleToPlayer())
                        continue;
                    var elements = enemy.GetElements();
                    for (var i = 0; elements != null && i < elements.Count; i++)
                    {
                        var element = elements[i];
                        if (element == null)
                            continue;
                        var renderers = element.GetComponentsInChildren(Il2CppType.Of<Renderer>(), false);
                        for (var r = 0; renderers != null && r < renderers.Length; r++)
                        {
                            var renderer = renderers[r]?.TryCast<Renderer>();
                            if (renderer == null || !renderer.gameObject.activeInHierarchy)
                                continue;
                            if (renderer.TryCast<MeshRenderer>() == null && renderer.TryCast<SkinnedMeshRenderer>() == null)
                                continue;
                            if (!renderer.enabled || renderer.forceRenderingOff)
                            {
                                if (!_revealedRenderers.ContainsKey(renderer.Pointer))
                                    _revealedRenderers[renderer.Pointer] = (enemy, renderer, renderer.enabled, renderer.forceRenderingOff);
                                renderer.enabled = true;
                                renderer.forceRenderingOff = false;
                            }
                        }
                    }
                }
            }
        }
        catch { }
    }

    private void RestoreHostileRenderers()
    {
        foreach (var entry in _revealedRenderers.Values)
        {
            try
            {
                if (entry.Renderer == null)
                    continue;
                // Never re-hide an enemy that became visible, detected, or destroyed during FPV flight.
                if (entry.Enemy != null && (!entry.Enemy.IsAlive() || entry.Enemy.Is3DModelVisibleToPlayer() || entry.Enemy.IsDetectedByFaction(Config.PLAYER_FACTION)))
                    continue;
                entry.Renderer.enabled = entry.Enabled;
                entry.Renderer.forceRenderingOff = entry.ForceOff;
            }
            catch { }
        }
        _revealedRenderers.Clear();
    }

    private void TriggerAbortOrDetonate()
    {
        if (_detonated)
        {
            Close();
            return;
        }
        DetonateAt(_pos, ComputeForward(), directTarget: null);
    }

    private void UpdateFlightControls(Keyboard kb, float dt)
    {
        float yawDelta = 0f;
        float pitchDelta = 0f;

        var mouse = Mouse.current;
        if (_viewportDragging && mouse != null && !mouse.leftButton.isPressed && !mouse.rightButton.isPressed && !mouse.middleButton.isPressed)
            _viewportDragging = false;

        var dragLook = _viewportDragging || (mouse != null && (mouse.rightButton.isPressed || mouse.middleButton.isPressed));
        if (dragLook && mouse != null)
        {
            var d = mouse.delta.ReadValue();
            yawDelta += d.x * 0.22f;
            pitchDelta += d.y * 0.22f;
        }

        _verticalSpeed = 0f;
        if (kb != null)
        {
            if (kb.dKey.isPressed || kb.rightArrowKey.isPressed) yawDelta += KeyTurnSpeed * dt;
            if (kb.aKey.isPressed || kb.leftArrowKey.isPressed) yawDelta -= KeyTurnSpeed * dt;
            if (kb.upArrowKey.isPressed) pitchDelta += KeyTurnSpeed * 0.75f * dt;
            if (kb.downArrowKey.isPressed) pitchDelta -= KeyTurnSpeed * 0.75f * dt;

            if (kb.wKey.isPressed)
                _speed = Math.Clamp(_speed + ThrottleAccel * dt, 0f, MaxSpeed);
            else if (kb.sKey.isPressed)
                _speed = Math.Clamp(_speed - ThrottleAccel * 1.25f * dt, 0f, MaxSpeed);

            if (kb.spaceKey.isPressed)
                _verticalSpeed += ClimbSpeed;
            if (kb.leftCtrlKey.isPressed || kb.cKey.isPressed)
                _verticalSpeed -= ClimbSpeed * 0.8f;
        }

        var scroll = mouse != null ? mouse.scroll.ReadValue().y : 0f;
        if (scroll > 10f)
            _speed = Math.Clamp(_speed + 4f, 0f, MaxSpeed);
        else if (scroll < -10f)
            _speed = Math.Clamp(_speed - 4f, 0f, MaxSpeed);

        var safeDt = MathF.Max(dt, 0.0001f);
        var desiredYawRate = yawDelta / safeDt;
        var desiredPitchRate = pitchDelta / safeDt;
        var rotBlend = 1f - MathF.Exp(-AngularInertia * safeDt);
        _yawRate = Mathf.Lerp(_yawRate, desiredYawRate, rotBlend);
        _pitchRate = Mathf.Lerp(_pitchRate, desiredPitchRate, rotBlend);

        _yaw = (_yaw + _yawRate * dt) % 360f;
        if (_yaw < 0f)
            _yaw += 360f;
        _pitch = Math.Clamp(_pitch + _pitchRate * dt, MinPitch, MaxPitch);

        // Quadcopter turning drag: bleed a bit of throttle speed during sharp banked turns and
        // roll into both the yaw turn rate and sideways momentum slip.
        var turnSeverity = Math.Clamp(MathF.Abs(_yawRate) / 140f, 0f, 1f);
        if (turnSeverity > 0.05f && _speed > 0.5f)
            _speed = MathF.Max(0f, _speed - _speed * TurnSpeedBleed * turnSeverity * dt);

        var fwd = ComputeForward();
        var right = Vector3.Cross(Vector3.up, fwd);
        if (right.sqrMagnitude > 0.0001f)
            right.Normalize();
        var lateralSlip = Vector3.Dot(_velocity, right);
        var targetRoll = Math.Clamp(-_yawRate * 0.16f - lateralSlip * 1.15f, -26f, 26f);
        _roll = Mathf.Lerp(_roll, targetRoll, Math.Clamp(dt * 7.5f, 0f, 1f));
    }

    private Vector3 ComputeForward()
    {
        var pitchRad = -_pitch * DegToRad;
        var yawRad = _yaw * DegToRad;
        var q = NQuaternion.CreateFromAxisAngle(NVector3.UnitY, yawRad)
              * NQuaternion.CreateFromAxisAngle(NVector3.UnitX, pitchRad);
        var f = NVector3.Transform(NVector3.UnitZ, q);
        return new Vector3(f.X, f.Y, f.Z).normalized;
    }

    private void StepFlightAndCollide(float dt)
    {
        var fwd = ComputeForward();
        var desiredVel = fwd * _speed + Vector3.up * _verticalSpeed;

        // Decompose velocity error into nose-aligned thrust vs sideways drift so turning at speed
        // produces realistic quadcopter lateral slide while rotor/air drag bleeds off the slip.
        var fwdSpeedCur = Vector3.Dot(_velocity, fwd);
        var fwdSpeedDes = Vector3.Dot(desiredVel, fwd);
        var fwdComp = fwd * Mathf.Lerp(fwdSpeedCur, fwdSpeedDes, 1f - MathF.Exp(-ForwardThrustResponse * dt));

        var curOrth = _velocity - fwd * fwdSpeedCur;
        var desOrth = desiredVel - fwd * fwdSpeedDes;
        var curVert = curOrth.y;
        var desVert = desOrth.y;
        var curLat = new Vector3(curOrth.x, 0f, curOrth.z);
        var desLat = new Vector3(desOrth.x, 0f, desOrth.z);

        var latComp = Vector3.Lerp(curLat, desLat, 1f - MathF.Exp(-LateralDriftDrag * dt));
        var vertComp = Mathf.Lerp(curVert, desVert, 1f - MathF.Exp(-VerticalThrustResponse * dt));

        _velocity = fwdComp + latComp + Vector3.up * vertComp;
        var speedMag = _velocity.magnitude;
        if (speedMag > 0.01f)
        {
            var dragFactor = MathF.Max(0f, 1f - QuadraticAirDrag * speedMag * dt);
            _velocity *= dragFactor;
        }

        var vel = _velocity;
        var stepDist = vel.magnitude * dt;
        if (stepDist <= 0.001f)
            return;

        var dir = vel.normalized;
        var nextPos = _pos + vel * dt;

        // 1. Test exact visible 3D hull/body mesh bounds of every living hostile along this step.
        var boundsHit = FindHostileBoundsHit(_pos, dir, stepDist, out var boundsImpactPoint, out var hitMeshInfo);
        if (boundsHit != null)
        {
            _pos = boundsImpactPoint;
            Context.Log.Debug($"falconer fpv: mesh hit {hitMeshInfo} at ({boundsImpactPoint.x:0.0},{boundsImpactPoint.y:0.0},{boundsImpactPoint.z:0.0})");
            DetonateAt(boundsImpactPoint, dir, boundsHit);
            return;
        }

        // 2. Test solid world geometry ONLY (buildings, walls, rocks) using the proven unstripped
        // 3-arg Physics.Raycast. Ignore trigger colliders, ALL Element colliders (handled by #1),
        // and any invisible collider that has no visible MeshRenderer.
        if (FindSolidWorldHit(_pos, dir, stepDist, out var worldHitPoint, out var worldHitName))
        {
            _pos = worldHitPoint;
            var hitBuilding = FindOccupiedBuildingAt(worldHitPoint, dir);
            Context.Log.Debug($"falconer fpv: world hit '{worldHitName}' at ({worldHitPoint.x:0.0},{worldHitPoint.y:0.0},{worldHitPoint.z:0.0}) building={hitBuilding != null}");
            if (hitBuilding != null)
                DetonateOnStructure(worldHitPoint, dir, hitBuilding);
            else
                DetonateAt(worldHitPoint, dir, FindActorNear(worldHitPoint, 2.5f));
            return;
        }

        // 3. Test ground terrain elevation.
        var map = TacticalManager.Get()?.GetMap();
        var groundY = map != null ? map.GetElevation(nextPos, false) : _launchOrigin.y - LaunchHeightAboveTile;
        if (nextPos.y <= groundY + 0.25f)
        {
            nextPos.y = groundY + 0.25f;
            _pos = nextPos;
            DetonateAt(_pos, dir, FindActorNear(_pos, 2.5f));
            return;
        }

        _pos = nextPos;
    }

    private static bool FindSolidWorldHit(Vector3 origin, Vector3 dir, float stepDist, out Vector3 hitPoint, out string hitName)
    {
        hitPoint = origin + dir * stepDist;
        hitName = null;
        try
        {
            var ray = new Ray(origin, dir);
            if (!Physics.Raycast(ray, out var h, stepDist + ProbeRadius))
                return false;
            var col = h.collider;
            if (col == null || col.isTrigger)
                return false;
            // Never collide with any Actor/Element click-box or tall vehicle selection box here.
            if (col.GetComponentInParent(Il2CppType.Of<Element>()) != null)
                return false;
            // Require a visible MeshRenderer on this solid object so invisible LOS/cover/tile
            // blocker boxes in midair cannot detonate the drone.
            var hasVisual = col.GetComponent(Il2CppType.Of<MeshRenderer>()) != null
                || col.GetComponentInChildren(Il2CppType.Of<MeshRenderer>(), false) != null;
            if (!hasVisual)
                return false;
            hitPoint = h.point;
            hitName = col.gameObject.name;
            return true;
        }
        catch (Exception ex)
        {
            Instance?.LogTickErrorOnce("world hit", ex);
            return false;
        }
    }

    internal void LogTickErrorOnce(string stage, Exception ex)
    {
        if (_tickErrorLogged)
            return;
        _tickErrorLogged = true;
        Context.Log.Warn($"falconer fpv: {stage} error: {ex.GetType().Name}: {ex.Message}");
    }

    private static Actor FindHostileBoundsHit(Vector3 origin, Vector3 dir, float stepDist, out Vector3 impactPoint, out string hitInfo)
    {
        impactPoint = origin + dir * stepDist;
        hitInfo = null;
        var tm = TacticalManager.Get();
        if (tm == null)
            return null;

        var ray = new Ray(origin, dir);
        Actor bestActor = null;
        var bestDist = stepDist + ProbeRadius;
        var expand = new Vector3(ProbeRadius * 2f, ProbeRadius * 2f, ProbeRadius * 2f);

        foreach (var baseFaction in tm.GetFactions())
        {
            var faction = baseFaction?.TryCast<AIFaction>();
            if (faction == null || faction.IsAlliedWithPlayer())
                continue;
            foreach (var enemy in faction.GetActors())
            {
                if (enemy == null || !enemy.IsAlive())
                    continue;
                // Passengers riding inside an armoured transport are struck via the transport hull.
                if (enemy.IsContainedWithinAnotherEntity() && !Buildings.IsBuilding(enemy.GetContainerEntity()))
                    continue;
                var tile = enemy.GetTile();
                if (tile == null)
                    continue;
                // Broadphase reject (> 24 m / 3 tiles horizontally from tile centre) so multi-tile
                // bosses, wide vehicles, and airborne targets are always included.
                var tilePos = tile.GetPos();
                var dx = tilePos.x - origin.x;
                var dz = tilePos.z - origin.z;
                if (dx * dx + dz * dz > 576f)
                    continue;

                var elements = enemy.GetElements();
                for (var e = 0; elements != null && e < elements.Count; e++)
                {
                    var elem = elements[e];
                    if (elem == null)
                        continue;
                    var elemPos = elem.transform.position;
                    var renderers = elem.GetComponentsInChildren(Il2CppType.Of<Renderer>(), false);
                    for (var r = 0; renderers != null && r < renderers.Length; r++)
                    {
                        var rend = renderers[r]?.TryCast<Renderer>();
                        if (rend == null || !rend.enabled || rend.forceRenderingOff || !rend.gameObject.activeInHierarchy)
                            continue;
                        // Only collide with actual 3D body/hull meshes, skipping ParticleSystemRenderer,
                        // TrailRenderer, and SpriteRenderer.
                        if (rend.TryCast<MeshRenderer>() == null && rend.TryCast<SkinnedMeshRenderer>() == null)
                            continue;
                        var rName = rend.gameObject.name ?? string.Empty;
                        if (IsAuxiliaryMeshName(rName))
                            continue;
                        var b = rend.bounds;
                        if (b.size.sqrMagnitude < 0.001f)
                            continue;
                        // Reject detached world-origin/skybox FX meshes whose centre is > 10 m
                        // away from this element's transform, without capping real boss/vehicle size.
                        if ((b.center - elemPos).sqrMagnitude > 100f)
                            continue;
                        b.Expand(expand);
                        if (b.Contains(origin))
                        {
                            if (0f < bestDist)
                            {
                                bestDist = 0f;
                                bestActor = enemy;
                                impactPoint = origin;
                                hitInfo = $"'{rName}' size=({b.size.x:0.1},{b.size.y:0.1},{b.size.z:0.1}) distToElem={Vector3.Distance(origin, elemPos):0.1}m";
                            }
                            continue;
                        }
                        if (b.IntersectRay(ray, out var dist) && dist >= 0f && dist <= bestDist)
                        {
                            bestDist = dist;
                            bestActor = enemy;
                            impactPoint = origin + dir * dist;
                            hitInfo = $"'{rName}' size=({b.size.x:0.1},{b.size.y:0.1},{b.size.z:0.1}) distToElem={Vector3.Distance(impactPoint, elemPos):0.1}m";
                        }
                    }
                }
            }
        }
        return bestActor;
    }

    private static bool IsAuxiliaryMeshName(string name)
    {
        if (string.IsNullOrEmpty(name))
            return false;
        return name.IndexOf("shadow", StringComparison.OrdinalIgnoreCase) >= 0
            || name.IndexOf("decal", StringComparison.OrdinalIgnoreCase) >= 0
            || name.IndexOf("muzzle", StringComparison.OrdinalIgnoreCase) >= 0
            || name.IndexOf("beam", StringComparison.OrdinalIgnoreCase) >= 0
            || name.IndexOf("smoke", StringComparison.OrdinalIgnoreCase) >= 0
            || name.IndexOf("cone", StringComparison.OrdinalIgnoreCase) >= 0
            || name.IndexOf("vfx", StringComparison.OrdinalIgnoreCase) >= 0
            || name.IndexOf("glow", StringComparison.OrdinalIgnoreCase) >= 0
            || name.IndexOf("highlight", StringComparison.OrdinalIgnoreCase) >= 0
            || name.IndexOf("outline", StringComparison.OrdinalIgnoreCase) >= 0
            || name.IndexOf("select", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    private static Actor FindActorNear(Vector3 point, float radius)
    {
        var tm = TacticalManager.Get();
        if (tm == null)
            return null;
        Actor best = null;
        var bestDist2 = radius * radius;
        foreach (var baseFaction in tm.GetFactions())
        {
            var faction = baseFaction?.TryCast<AIFaction>();
            if (faction == null || faction.IsAlliedWithPlayer())
                continue;
            foreach (var enemy in faction.GetActors())
            {
                if (enemy == null || !enemy.IsAlive())
                    continue;
                var tile = enemy.GetTile();
                if (tile == null)
                    continue;
                var center = tile.GetPos() + Vector3.up * 1.0f;
                var d2 = (center - point).sqrMagnitude;
                if (d2 < bestDist2)
                {
                    bestDist2 = d2;
                    best = enemy;
                }
            }
        }
        return best;
    }

    private static Structure FindOccupiedBuildingAt(Vector3 point, Vector3 dir)
    {
        var map = TacticalManager.Get()?.GetMap();
        if (map == null)
            return null;
        foreach (var probe in new[] { point, point + dir * 2.0f })
        {
            var tp = map.WorldToTilePos(probe);
            var tile = map.GetTile(tp.x, tp.y);
            var structure = tile?.GetEntity()?.TryCast<Structure>();
            if (structure != null && structure.IsBuilding() && structure.IsAlive())
                return structure;
        }
        return null;
    }

    private void DetonateOnStructure(Vector3 point, Vector3 flightDir, Structure structure)
    {
        if (_detonated)
            return;
        _detonated = true;
        _impactHoldLeft = PostImpactHoldSeconds;
        _speed = 0f;
        _velocity = Vector3.zero;

        try
        {
            var template = Templates.ById<SkillTemplate>(FpvSkillId);
            if (template?.DefaultImpactEffect != null)
            {
                var fx = UnityEngine.Object.Instantiate(template.DefaultImpactEffect, point, Quaternion.identity);
                if (fx != null)
                    UnityEngine.Object.Destroy(fx, 5f);
            }
            FalconerPayloadSystem.PlayWarheadExplosion(point);

            var targetTile = structure.GetTile();
            var info = new DamageInfo();
            if (_skill != null && targetTile != null)
            {
                try { _skill.FillDamageInfo(info, _owner?.GetTile() ?? targetTile, targetTile, false); }
                catch { }
            }
            if (info.Damage <= 0)
                info.Damage = DirectDamage;
            if (info.ArmorPenetration <= 0)
                info.ArmorPenetration = DirectArmorPen;
            if (info.ArmorDamage <= 0)
                info.ArmorDamage = DirectArmorDamage;

            info.TargetTile = targetTile;
            info.ImpactPoint = point;
            info.ArmorDirection = ArmorDirection.Front;
            info.ElementsHit = 3;
            info.DamageVisualizationType = DamageVisualizationType.Bullet;
            info.IsAbleToPenetrate = true;
            info.IsAbleToInflictDefects = true;

            structure.OnDamageReceived(_owner, _skill, info);
            Context.Log.Debug($"falconer fpv: structure hit '{structure.GetTemplate()?.GetID()}' (dmg={info.Damage}, pen={info.ArmorPenetration})");
        }
        catch (Exception ex)
        {
            Context.Log.Warn($"falconer fpv: structure detonation failed: {ex.GetType().Name}: {ex.Message}");
        }

        ShowSignalLost();
    }

    private void ShowSignalLost()
    {
        if (_staticScreen != null)
        {
            _nextStaticFrame = 0f;
            UpdateStaticNoise();
            _staticScreen.style.display = DisplayStyle.Flex;
        }
        if (_statusBanner != null)
        {
            _statusBanner.text = "SIGNAL LOST";
            _statusBanner.style.display = DisplayStyle.Flex;
        }
    }

    private void DetonateAt(Vector3 point, Vector3 flightDir, Actor directTarget)
    {
        if (_detonated)
            return;
        _detonated = true;
        _impactHoldLeft = PostImpactHoldSeconds;
        _speed = 0f;
        _velocity = Vector3.zero;

        try
        {
            var template = Templates.ById<SkillTemplate>(FpvSkillId);
            if (template?.DefaultImpactEffect != null)
            {
                var fx = UnityEngine.Object.Instantiate(template.DefaultImpactEffect, point, Quaternion.identity);
                if (fx != null)
                    UnityEngine.Object.Destroy(fx, 5f);
            }
            FalconerPayloadSystem.PlayWarheadExplosion(point);

            if (directTarget != null && directTarget.IsAlive() && IsHostile(directTarget))
            {
                var targetTile = directTarget.GetTile();
                var armorDir = ComputeArmorDirectionFromFlight(directTarget, flightDir);
                var topAttack = flightDir.y < -0.60f;
                if (topAttack && armorDir == ArmorDirection.Front)
                    armorDir = ArmorDirection.Side;

                var elemCount = directTarget.GetElements()?.Count ?? 1;
                var elementsHit = (byte)Math.Clamp(3, 1, Math.Max(1, elemCount));

                var info = new DamageInfo();
                if (_skill != null && targetTile != null)
                {
                    try { _skill.FillDamageInfo(info, _owner?.GetTile() ?? targetTile, targetTile, false); }
                    catch { }
                }
                if (info.Damage <= 0)
                    info.Damage = DirectDamage;
                if (info.ArmorPenetration <= 0)
                    info.ArmorPenetration = DirectArmorPen;
                if (info.ArmorDamage <= 0)
                    info.ArmorDamage = DirectArmorDamage;

                info.TargetTile = targetTile;
                info.ImpactPoint = point;
                info.ArmorDirection = armorDir;
                var tankbuster = topAttack && directTarget.IsVehicle();
                if (tankbuster)
                {
                    info.Damage = (int)MathF.Round(info.Damage * TopAttackTankbusterMult);
                    info.ArmorPenetration = (int)MathF.Round(info.ArmorPenetration * TopAttackTankbusterMult);
                }
                info.ElementsHit = elementsHit;
                info.DamageVisualizationType = DamageVisualizationType.Bullet;
                info.IsAbleToPenetrate = true;
                info.IsAbleToInflictDefects = true;

                directTarget.OnDamageReceived(_owner, _skill, info);
                if (directTarget.IsAlive())
                    directTarget.ApplySuppression(DirectSuppression, true, null, null);

                Context.Log.Debug($"falconer fpv: direct hit on '{directTarget.GetTemplate()?.GetID()}' ({armorDir}, topAttack={topAttack}, tankbuster={tankbuster}, dmg={info.Damage}, pen={info.ArmorPenetration}, armorDmg={info.ArmorDamage}, elems={elementsHit})");
            }
            else
            {
                ApplySplash(point, flightDir);
            }
        }
        catch (Exception ex)
        {
            Context.Log.Warn($"falconer fpv: detonation failed: {ex.GetType().Name}: {ex.Message}");
        }

        ShowSignalLost();
    }

    private void EnsureStaticTexture()
    {
        if (_staticTex != null)
            return;
        _staticTex = new Texture2D(StaticWidth, StaticHeight, TextureFormat.RGBA32, false);
        _staticTex.name = "FalconerFpvStatic";
        _staticTex.hideFlags = HideFlags.HideAndDontSave;
        _staticTex.filterMode = FilterMode.Point;
        _staticTex.wrapMode = TextureWrapMode.Clamp;
        _staticPixels = new Color32[StaticWidth * StaticHeight];
    }

    private void UpdateStaticNoise()
    {
        if (_staticTex == null || _staticPixels == null || Time.unscaledTime < _nextStaticFrame)
            return;
        _nextStaticFrame = Time.unscaledTime + 0.04f;

        var s = _staticSeed;
        // Two horizontal analog sync-tear bands that shift each frame.
        s ^= s << 13; s ^= s >> 17; s ^= s << 5;
        var bandA = (int)(s % (uint)StaticHeight);
        s ^= s << 13; s ^= s >> 17; s ^= s << 5;
        var bandB = (int)(s % (uint)StaticHeight);

        var idx = 0;
        for (var y = 0; y < StaticHeight; y++)
        {
            var inBand = Math.Abs(y - bandA) <= 2 || Math.Abs(y - bandB) <= 1;
            var scanDim = (y & 1) == 0 ? 18 : 0;
            for (var x = 0; x < StaticWidth; x++)
            {
                s ^= s << 13;
                s ^= s >> 17;
                s ^= s << 5;
                var v = (int)(s & 0xFFu);
                if (inBand)
                    v = Math.Min(255, (v >> 1) + 128);
                else
                    v = Math.Max(0, v - scanDim);
                var b = (byte)v;
                _staticPixels[idx++] = new Color32(b, b, b, 255);
            }
        }
        _staticSeed = s;
        _staticTex.SetPixels32(_staticPixels);
        _staticTex.Apply(false, false);
    }

    private void ApplySplash(Vector3 point, Vector3 flightDir)
    {
        var tm = TacticalManager.Get();
        if (tm == null)
            return;
        var r2 = SplashRadius * SplashRadius;
        // Snapshot targets before applying damage so killing one unit cannot mutate
        // faction.GetActors() while iterating and skip adjacent units in the blast.
        var targets = new List<(Actor Enemy, Tile Tile)>();
        foreach (var baseFaction in tm.GetFactions())
        {
            var faction = baseFaction?.TryCast<AIFaction>();
            if (faction == null || faction.IsAlliedWithPlayer())
                continue;
            foreach (var enemy in faction.GetActors())
            {
                if (enemy == null || !enemy.IsAlive())
                    continue;
                var tile = enemy.GetTile();
                if (tile == null)
                    continue;
                var center = tile.GetPos() + Vector3.up * 0.9f;
                if ((center - point).sqrMagnitude <= r2)
                    targets.Add((enemy, tile));
            }
        }
        foreach (var (enemy, tile) in targets)
        {
            if (enemy == null || !enemy.IsAlive())
                continue;
            var elemCount = enemy.GetElements()?.Count ?? 1;
            var elementsHit = (byte)Math.Clamp(3, 1, Math.Max(1, elemCount));

            var info = new DamageInfo
            {
                TargetTile = tile,
                ImpactPoint = point,
                Damage = SplashDamage,
                ArmorDirection = ComputeArmorDirectionFromFlight(enemy, flightDir),
                ArmorPenetration = SplashArmorPen,
                ArmorDamage = SplashArmorDamage,
                ElementsHit = elementsHit,
                DamageVisualizationType = DamageVisualizationType.Bullet,
                IsAbleToPenetrate = true,
                IsAbleToInflictDefects = false,
            };
            enemy.OnDamageReceived(_owner, _skill, info);
            if (enemy.IsAlive())
                enemy.ApplySuppression(SplashSuppression, true, null, null);
        }
    }

    private static ArmorDirection ComputeArmorDirectionFromFlight(Actor target, Vector3 flightDir)
    {
        var incoming = new Vector2(-flightDir.x, -flightDir.z);
        if (incoming.sqrMagnitude < 1e-4f)
            return ArmorDirection.Side;
        incoming.Normalize();

        // Convert MENACE's 8-way compass Direction (N=0 clockwise to NW=7) into an XZ unit vector.
        var angleRad = (int)target.GetDirection() * (MathF.PI / 4f);
        var facing = new Vector2(MathF.Sin(angleRad), MathF.Cos(angleRad));
        var dot = Vector2.Dot(incoming, facing);
        if (dot >= 0.45f)
            return ArmorDirection.Front;
        if (dot <= -0.45f)
            return ArmorDirection.Back;
        return ArmorDirection.Side;
    }

    private void ApplyCameraTransform()
    {
        var pitchRad = -_pitch * DegToRad;
        var yawRad = _yaw * DegToRad;
        var rollRad = _roll * DegToRad;
        var q = NQuaternion.CreateFromAxisAngle(NVector3.UnitY, yawRad)
              * NQuaternion.CreateFromAxisAngle(NVector3.UnitX, pitchRad)
              * NQuaternion.CreateFromAxisAngle(NVector3.UnitZ, rollRad);

        _camera.transform.SetPositionAndRotation(_pos, new Quaternion(q.X, q.Y, q.Z, q.W));
        _camera.fieldOfView = FpvFov;
        _camera.farClipPlane = MathF.Max(_savedFarClip, FpvFarClip);
        _camera.useOcclusionCulling = false;
    }

    private void BuildOverlay()
    {
        var manager = UIManager.Get();
        var host = manager?.GetLayer(PermanentUILayers.Dialogs) ?? manager?.GetPermanentLayersRoot();
        if (host == null)
            return;

        var root = new VisualElement { name = "wmgfl-falconer-fpv" };
        root.style.position = Position.Absolute;
        root.style.left = 0f;
        root.style.right = 0f;
        root.style.top = 0f;
        root.style.bottom = 0f;
        root.pickingMode = PickingMode.Ignore;

        var catcher = new VisualElement { name = "wmgfl-falconer-fpv-catcher", pickingMode = PickingMode.Position };
        catcher.style.position = Position.Absolute;
        catcher.style.left = 0f;
        catcher.style.right = 0f;
        catcher.style.top = 0f;
        catcher.style.bottom = 0f;
        catcher.RegisterCallback(DelegateSupport.ConvertDelegate<EventCallback<PointerDownEvent>>(
            (Action<PointerDownEvent>)(evt =>
            {
                _viewportDragging = true;
                evt.StopPropagation();
            })));
        catcher.RegisterCallback(DelegateSupport.ConvertDelegate<EventCallback<PointerUpEvent>>(
            (Action<PointerUpEvent>)(evt =>
            {
                _viewportDragging = false;
                evt.StopPropagation();
            })));
        catcher.RegisterCallback(DelegateSupport.ConvertDelegate<EventCallback<PointerLeaveEvent>>(
            (Action<PointerLeaveEvent>)(_ => _viewportDragging = false)));
        root.Add(catcher);

        _markersLayer = new VisualElement { pickingMode = PickingMode.Ignore };
        _markersLayer.style.position = Position.Absolute;
        _markersLayer.style.left = 0f;
        _markersLayer.style.right = 0f;
        _markersLayer.style.top = 0f;
        _markersLayer.style.bottom = 0f;
        root.Add(_markersLayer);

        // Top-left FPV telemetry card.
        var topLeft = MakePanel(24f, null, 20f, null, 280f, null);
        topLeft.style.paddingLeft = 12f;
        topLeft.style.paddingRight = 12f;
        topLeft.style.paddingTop = 8f;
        topLeft.style.paddingBottom = 8f;
        topLeft.Add(MakeLabel("FALCONER FPV-01 // IR STRIKE", 12f, OsdCyan, FontStyle.Bold));
        _telemetryLabel = MakeLabel("SPD 0.0 m/s   ALT 2.4 m   RNG 0 m", 11f, TextLight);
        topLeft.Add(_telemetryLabel);
        root.Add(topLeft);

        // Top-centre fuse countdown bar.
        var fusePanel = MakePanel(null, null, 20f, null, 340f, null);
        fusePanel.style.left = Length.Percent(50f);
        fusePanel.style.marginLeft = -170f;
        fusePanel.style.paddingLeft = 12f;
        fusePanel.style.paddingRight = 12f;
        fusePanel.style.paddingTop = 6f;
        fusePanel.style.paddingBottom = 8f;
        fusePanel.style.alignItems = Align.Center;

        _fuseLabel = MakeLabel("FUSE TIMER : 10.0 s", 13f, OsdAmber, FontStyle.Bold);
        fusePanel.Add(_fuseLabel);

        var track = new VisualElement { pickingMode = PickingMode.Ignore };
        track.style.width = 310f;
        track.style.height = 8f;
        track.style.marginTop = 5f;
        track.style.backgroundColor = new Color(0.12f, 0.14f, 0.15f, 0.95f);
        SetBorder(track, BorderSteel, 1f);

        _fuseFill = new VisualElement { pickingMode = PickingMode.Ignore };
        _fuseFill.style.height = Length.Percent(100f);
        _fuseFill.style.width = Length.Percent(100f);
        _fuseFill.style.backgroundColor = OsdCyan;
        track.Add(_fuseFill);
        fusePanel.Add(track);
        root.Add(fusePanel);

        // Centre FPV flight reticle.
        var reticle = new VisualElement { pickingMode = PickingMode.Ignore };
        reticle.style.position = Position.Absolute;
        reticle.style.left = Length.Percent(50f);
        reticle.style.top = Length.Percent(50f);
        reticle.style.width = 80f;
        reticle.style.height = 80f;
        reticle.style.marginLeft = -40f;
        reticle.style.marginTop = -40f;
        AddLine(reticle, 8f, 39f, 22f, 2f, OsdCyan);
        AddLine(reticle, 50f, 39f, 22f, 2f, OsdCyan);
        AddLine(reticle, 39f, 8f, 2f, 22f, OsdCyan);
        AddLine(reticle, 39f, 50f, 2f, 22f, OsdCyan);
        AddLine(reticle, 38f, 38f, 4f, 4f, OsdAmber);
        root.Add(reticle);

        // Bottom-left hints and bottom-right buttons.
        var hintsPanel = MakePanel(24f, null, null, 20f, 560f, null);
        hintsPanel.style.paddingLeft = 12f;
        hintsPanel.style.paddingRight = 12f;
        hintsPanel.style.paddingTop = 8f;
        hintsPanel.style.paddingBottom = 8f;
        hintsPanel.Add(MakeLabel("DRAG / A,D / ARROWS: STEER   W / S / WHEEL: THROTTLE   SPACE: CLIMB   F: DETONATE   ESC: ABORT", 9.5f, TextLight));
        root.Add(hintsPanel);

        var rightBar = new VisualElement { pickingMode = PickingMode.Ignore };
        rightBar.style.position = Position.Absolute;
        rightBar.style.right = 24f;
        rightBar.style.bottom = 20f;
        rightBar.style.flexDirection = FlexDirection.Row;
        MakeButton(rightBar, "DETONATE [F]", OsdAmber, OsdAmber, FrameButton, () => DetonateAt(_pos, ComputeForward(), null));
        MakeButton(rightBar, "ABORT [ESC]", Color.white, OsdRed, DangerBg, TriggerAbortOrDetonate, bold: true);
        root.Add(rightBar);

        // Full-screen analog RF static snow and SIGNAL LOST banner sit on top of all HUD elements
        // so no flight telemetry, hints, or impact details remain visible once link is lost.
        EnsureStaticTexture();
        _staticScreen = new VisualElement { name = "wmgfl-falconer-fpv-static", pickingMode = PickingMode.Ignore };
        _staticScreen.style.position = Position.Absolute;
        _staticScreen.style.left = 0f;
        _staticScreen.style.right = 0f;
        _staticScreen.style.top = 0f;
        _staticScreen.style.bottom = 0f;
        if (_staticTex != null)
            _staticScreen.style.backgroundImage = Background.FromTexture2D(_staticTex);
        _staticScreen.style.display = DisplayStyle.None;
        root.Add(_staticScreen);

        _statusBanner = MakeLabel("SIGNAL LOST", 20f, OsdRed, FontStyle.Bold);
        _statusBanner.style.position = Position.Absolute;
        _statusBanner.style.left = Length.Percent(50f);
        _statusBanner.style.top = Length.Percent(40f);
        _statusBanner.style.width = 420f;
        _statusBanner.style.marginLeft = -210f;
        _statusBanner.style.unityTextAlign = TextAnchor.MiddleCenter;
        _statusBanner.style.backgroundColor = FrameDark;
        _statusBanner.style.paddingTop = 8f;
        _statusBanner.style.paddingBottom = 8f;
        SetBorder(_statusBanner, OsdRed, 1.5f);
        _statusBanner.style.display = DisplayStyle.None;
        root.Add(_statusBanner);

        host.Add(root);
        _overlay = root;
    }

    private void UpdateOsd()
    {
        if (_overlay == null)
            return;
        var rem = MathF.Max(0f, FuseSeconds - _elapsed);
        var map = TacticalManager.Get()?.GetMap();
        var groundY = map != null ? map.GetElevation(_pos, false) : _launchOrigin.y - LaunchHeightAboveTile;
        var agl = MathF.Max(0f, _pos.y - groundY);
        var rng = Vector3.Distance(_pos, _launchOrigin);

        _telemetryLabel.text = $"SPD {_velocity.magnitude:0.0} m/s   ALT {agl:0.0} m   RNG {rng:0} m";
        _fuseLabel.text = $"FUSE TIMER : {rem:0.0} s";
        var frac = Math.Clamp(rem / FuseSeconds, 0f, 1f);
        _fuseFill.style.width = Length.Percent(frac * 100f);
        var barColour = rem <= 1.5f ? OsdRed : rem <= 3.0f ? OsdAmber : OsdCyan;
        _fuseFill.style.backgroundColor = barColour;
        _fuseLabel.style.color = barColour;

        UpdateMarkedTargetBoxes();
    }

    private void UpdateMarkedTargetBoxes()
    {
        if (_markersLayer == null || _camera == null || _overlay?.panel == null)
            return;

        var markTemplate = Templates.ById<SkillTemplate>(MarkEffectId);
        var used = 0;
        var tm = TacticalManager.Get();
        if (tm != null && markTemplate != null)
        {
            foreach (var baseFaction in tm.GetFactions())
            {
                var faction = baseFaction?.TryCast<AIFaction>();
                if (faction == null || faction.IsAlliedWithPlayer())
                    continue;
                foreach (var enemy in faction.GetActors())
                {
                    if (enemy == null || !enemy.IsAlive())
                        continue;
                    var tile = enemy.GetTile();
                    if (tile == null)
                        continue;
                    if (SkillEffects.FindInstance(enemy.GetSkills(), markTemplate) == null)
                        continue;
                    var world = tile.GetPos() + Vector3.up * 1.1f;
                    var screen = _camera.WorldToScreenPoint(world);
                    if (screen.z <= 0.1f)
                        continue;
                    var uiPos = RuntimePanelUtils.ScreenToPanel(_overlay.panel, new Vector2(screen.x, Screen.height - screen.y));
                    var bracket = BorrowMarker(used++);
                    bracket.Box.style.display = DisplayStyle.Flex;
                    bracket.Box.style.left = uiPos.x - 19f;
                    bracket.Box.style.top = uiPos.y - 19f;
                }
            }
        }

        for (var i = used; i < _markerPool.Count; i++)
            _markerPool[i].Box.style.display = DisplayStyle.None;
    }

    private TargetBracket BorrowMarker(int index)
    {
        while (_markerPool.Count <= index)
        {
            var box = new VisualElement { pickingMode = PickingMode.Ignore };
            box.style.position = Position.Absolute;
            box.style.width = 38f;
            box.style.height = 38f;
            SetBorder(box, OsdRed, 2f);

            var tag = MakeLabel("MARKED", 9f, OsdRed, FontStyle.Bold);
            tag.style.position = Position.Absolute;
            tag.style.left = 0f;
            tag.style.top = -14f;
            box.Add(tag);

            _markersLayer.Add(box);
            _markerPool.Add(new TargetBracket { Box = box, Tag = tag });
        }
        return _markerPool[index];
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
            return !faction.IsAlliedWithPlayer();
        }
        return false;
    }

    private static VisualElement MakePanel(float? left, float? right, float? top, float? bottom, float? width, float? height)
    {
        var panel = new VisualElement { pickingMode = PickingMode.Ignore };
        panel.style.position = Position.Absolute;
        panel.style.backgroundColor = FrameDark;
        SetBorder(panel, BorderSteel, 1f);
        if (left.HasValue) panel.style.left = left.Value;
        if (right.HasValue) panel.style.right = right.Value;
        if (top.HasValue) panel.style.top = top.Value;
        if (bottom.HasValue) panel.style.bottom = bottom.Value;
        if (width.HasValue) panel.style.width = width.Value;
        if (height.HasValue) panel.style.height = height.Value;
        return panel;
    }

    private static Label MakeLabel(string text, float fontSize, Color colour, FontStyle style = FontStyle.Normal)
    {
        var label = new Label(text) { pickingMode = PickingMode.Ignore };
        label.style.fontSize = fontSize;
        label.style.color = colour;
        label.style.unityFontStyleAndWeight = style;
        return label;
    }

    private static void MakeButton(VisualElement parent, string text, Color textColour, Color borderColour, Color bgColour, Action onClick, bool bold = false)
    {
        var btn = new Button(onClick) { focusable = false };
        btn.style.height = 34f;
        btn.style.marginLeft = 8f;
        btn.style.paddingLeft = 12f;
        btn.style.paddingRight = 12f;
        btn.style.justifyContent = Justify.Center;
        btn.style.alignItems = Align.Center;
        btn.style.backgroundColor = bgColour;
        SetBorder(btn, borderColour, 1.2f);
        btn.Add(MakeLabel(text, 11f, textColour, bold ? FontStyle.Bold : FontStyle.Normal));
        parent.Add(btn);
    }

    private static void AddLine(VisualElement parent, float left, float top, float width, float height, Color colour)
    {
        var line = new VisualElement { pickingMode = PickingMode.Ignore };
        line.style.position = Position.Absolute;
        line.style.left = left;
        line.style.top = top;
        line.style.width = width;
        line.style.height = height;
        line.style.backgroundColor = colour;
        parent.Add(line);
    }

    private static void SetBorder(VisualElement element, Color colour, float width)
    {
        element.style.borderLeftWidth = width;
        element.style.borderRightWidth = width;
        element.style.borderTopWidth = width;
        element.style.borderBottomWidth = width;
        element.style.borderLeftColor = colour;
        element.style.borderRightColor = colour;
        element.style.borderTopColor = colour;
        element.style.borderBottomColor = colour;
    }

    private void EnsureDriver()
    {
        if (_driverFailed || _driver != null)
            return;
        try
        {
            if (!_driverRegistered)
            {
                ClassInjector.RegisterTypeInIl2Cpp<FalconerFpvDriver>();
                _driverRegistered = true;
            }
            _driver = new GameObject("WOMENACE.FalconerFpv");
            UnityEngine.Object.DontDestroyOnLoad(_driver);
            _driver.AddComponent(Il2CppType.Of<FalconerFpvDriver>());
        }
        catch (Exception ex)
        {
            _driverFailed = true;
            Context.Log.Warn($"falconer fpv: driver setup failed: {ex.Message}");
        }
    }

    private static T Arg<T>(PatchInfo info, int index) where T : Il2CppObjectBase
        => (info.Args is { } args && args.Count > index ? args[index] as Il2CppObjectBase : null)?.TryCast<T>();
}

public sealed class FalconerFpvDriver : MonoBehaviour
{
    public FalconerFpvDriver(IntPtr pointer) : base(pointer) { }

    public void LateUpdate()
    {
        try { FalconerFpvStrikeSystem.Instance?.Tick(); }
        catch (Exception ex) { FalconerFpvStrikeSystem.Instance?.LogTickErrorOnce("tick", ex); }
    }
}
