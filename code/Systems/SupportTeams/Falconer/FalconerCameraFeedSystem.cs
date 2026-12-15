using AccessTools = HarmonyLib.AccessTools;
using HarmonyMethod = HarmonyLib.HarmonyMethod;
using HarmonyPatcher = HarmonyLib.Harmony;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.Injection;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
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

// Standalone EO/IR/NVG gimbal camera feed for Team Falconer's high-altitude UAV.
//
// Mounts a full-screen ground control station (GCS) terminal HUD over PermanentUILayers.Dialogs.
// Because PermanentLayers is a child of TacticalUI(Clone)-container, hiding TacticalUI's direct
// siblings other than PermanentLayers clears every tactical panel while keeping our Dialogs HUD
// visible. Postfixing UIManager.IsDialogOpen to return true while active blocks normal tactical
// hotkeys from firing underneath. Visual fog of war, depth of field, distance fog, far-clipping,
// occlusion culling, and hostile renderers are lifted purely visually while open, leaving map
// detection untouched once the feed closes.
public sealed class FalconerCameraFeedSystem : JiangyuSystem
{
    private enum OpticsMode { WhiteHot, BlackHot, NightVision, Daylight }

    private static readonly float[] ZoomFovs = { 72f, 42f, 22f, 10f };
    private static readonly string[] ZoomLabels = { "1.0x WIDE (72 deg)", "1.7x MED (42 deg)", "3.3x NARROW (22 deg)", "7.2x TELE (10 deg)" };
    private static readonly string[] OpticsLabels = { "IR // WHITE-HOT", "IR // BLACK-HOT", "NVG // GREEN", "EO // DAYLIGHT" };

    private const float GimbalDrop = 1.6f;
    private const float MinPitch = -88f;
    private const float MaxPitch = -14f;
    private const float DegToRad = MathF.PI / 180f;
    private const float KeyPanSpeed = 62f;
    private const float CameraFeedFarClip = 1500f;

    private const string MarkEffectId = "effect.designated_target";

    // LogC LUT constants matching Thermal Vision HDRP calibration.
    private const int LutSize = 32;
    private const float LogCA = 5.555556f;
    private const float LogCB = 0.047996f;
    private const float LogCC = 0.244161f;
    private const float LogCD = 0.386036f;

    private static readonly float[] WhiteHotStops = { 0f, 12, 14, 15, 0.55f, 92, 95, 96, 1f, 255, 255, 255 };
    private static readonly float[] BlackHotStops = { 0f, 245, 248, 250, 0.50f, 165, 168, 170, 1f, 6, 8, 10 };
    private static readonly float[] NightVisionStops =
    {
        0.00f, 0, 10, 2,
        0.20f, 2, 34, 8,
        0.45f, 8, 86, 26,
        0.65f, 32, 148, 62,
        0.84f, 110, 212, 128,
        1.00f, 232, 255, 232,
    };

    private static readonly Color FrameDark = new(18f / 255f, 22f / 255f, 20f / 255f, 0.84f);
    private static readonly Color FrameButton = new(28f / 255f, 35f / 255f, 32f / 255f, 0.94f);
    private static readonly Color ExitBg = new(102f / 255f, 32f / 255f, 32f / 255f, 0.95f);
    private static readonly Color BorderOlive = new(118f / 255f, 145f / 255f, 118f / 255f, 0.85f);
    private static readonly Color ReticleCyan = new(138f / 255f, 232f / 255f, 212f / 255f, 0.94f);
    private static readonly Color ReticleAmber = new(245f / 255f, 196f / 255f, 88f / 255f, 0.96f);
    private static readonly Color HostileRed = new(236f / 255f, 86f / 255f, 72f / 255f, 0.94f);
    private static readonly Color TextLight = new(232f / 255f, 238f / 255f, 235f / 255f, 0.96f);

    internal static FalconerCameraFeedSystem Instance { get; private set; }
    internal static bool IsActive => Instance != null && Instance._active;

    private bool _active;
    private Actor _uav;
    private float _yaw;
    private float _pitch = -48f;
    private int _zoomIndex;
    private OpticsMode _optics = OpticsMode.WhiteHot;
    private float _openedAt;
    private float _nextEnemyRefresh;
    private int _suppressMenuUntilFrame = -1;
    private bool _viewportDragging;

    // Saved camera, UI, fog, and enemy renderer states restored cleanly on exit.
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
    private Map _fowMap;
    private bool _hasSavedFow;
    private bool _savedMapUseFow;
    private bool _hasSavedTilePp;
    private bool _savedTilePpEnabled;

    private readonly List<(VisualElement Element, StyleEnum<DisplayStyle> Previous)> _hiddenUiSiblings = new();
    private readonly Dictionary<IntPtr, (Actor Enemy, Renderer Renderer, bool Enabled, bool ForceOff)> _revealedRenderers = new();
    private HarmonyPatcher _harmony;
    private bool _hasSavedInputFocus;
    private bool _savedInputFocus;

    // Standalone HDRP post-process volume used only while the feed is open.
    private GameObject _volumeGo;
    private Volume _volume;
    private Tonemapping _tonemapping;
    private Exposure _exposure;
    private Fog _fog;
    private DepthOfField _dof;
    private ColorAdjustments _colorAdjust;
    private Vignette _vignette;
    private FilmGrain _grain;
    private Texture3D _whotLut;
    private Texture3D _bhotLut;
    private Texture3D _nvgLut;

    // UI Toolkit GCS laptop overlay and dynamic hostile target brackets.
    private VisualElement _overlay;
    private Label _opticsStatusLabel;
    private Label _zoomStatusLabel;
    private Label _recStatusLabel;
    private Label _compassStripLabel;
    private Label _headingBoxLabel;
    private Label _altReadoutLabel;
    private Label _pitchReadoutLabel;
    private VisualElement _pitchCaret;
    private Label _lrfLabel;
    private Label _gridLabel;
    private Label _marksStatusLabel;
    private Label _markButtonLabel;
    private Label _opticsButtonLabel;
    private Label _zoomButtonLabel;
    private VisualElement _markersLayer;
    private readonly List<TargetBracket> _markerPool = new();

    private sealed class TargetBracket
    {
        public VisualElement Box;
        public Label Tag;
    }

    private static bool _driverRegistered;
    private GameObject _driver;
    private bool _driverFailed;

    public override void OnInit()
    {
        Instance = this;
        _harmony = new HarmonyPatcher("WOMENACE.FalconerCameraFeed");
        foreach (var methodName in new[] { nameof(KeyBinding.IsPressed), nameof(KeyBinding.IsJustPressed), nameof(KeyBinding.IsJustReleased) })
        {
            var m = AccessTools.DeclaredMethod(typeof(KeyBinding), methodName, Type.EmptyTypes);
            if (m != null)
                _harmony.Patch(m, prefix: new HarmonyMethod(typeof(FalconerCameraFeedSystem), nameof(BlockKeyBinding)));
        }
        Context.Patches.Prefix("Il2CppMenace.UI.Tactical.SkillBar", "OnBackKeyUp", OnBackKey);
        Context.Patches.Prefix("Il2CppMenace.UI.UIManager", "OpenScreen", OnOpenScreen);
        Context.Patches.Postfix("Il2CppMenace.UI.UIManager", "IsDialogOpen", 0, OnIsDialogOpen);
    }

    private static bool BlockKeyBinding(ref bool __result)
    {
        var self = Instance;
        if (self == null || (!self._active && Time.frameCount > self._suppressMenuUntilFrame))
            return true;
        __result = false;
        return false;
    }

    public override void OnSceneLoaded(int buildIndex, string sceneName) => Close();

    public override void OnUnload()
    {
        try { _harmony?.UnpatchSelf(); }
        catch { }
        _harmony = null;
        Close();
        DestroyLuts();
        if (_driver != null)
        {
            UnityEngine.Object.Destroy(_driver);
            _driver = null;
        }
        if (Instance == this)
            Instance = null;
    }

    internal static void ToggleFor(Actor uav)
    {
        if (Instance == null || uav == null)
            return;
        if (Instance._active)
            Instance.Close();
        else
            Instance.Open(uav);
    }

    internal static void CloseIfTarget(Actor uav)
    {
        if (Instance != null && Instance._active && (uav == null || Instance._uav?.Pointer == uav.Pointer))
            Instance.Close();
    }

    private void Open(Actor uav)
    {
        var cam = Camera.main;
        if (cam == null || uav.GetTile() == null)
            return;

        EnsureDriver();
        _uav = uav;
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
        cam.farClipPlane = MathF.Max(_savedFarClip, CameraFeedFarClip);
        cam.useOcclusionCulling = false;

        _savedCursorLock = UnityEngine.Cursor.lockState;
        _savedCursorVisible = UnityEngine.Cursor.visible;
        _viewportDragging = false;
        UnityEngine.Cursor.lockState = CursorLockMode.None;
        UnityEngine.Cursor.visible = true;

        _yaw = cam.transform.eulerAngles.y;
        _pitch = -48f;
        _zoomIndex = 0;
        _openedAt = Time.unscaledTime;
        _nextEnemyRefresh = 0f;

        SetTacticalUiVisible(false);
        if (!_hasSavedInputFocus)
        {
            _savedInputFocus = KeyBinding.IsInputFocused;
            _hasSavedInputFocus = true;
        }
        KeyBinding.IsInputFocused = true;
        LiftMapFogOfWar();
        RevealHostileRenderers();
        EnsureOpticsVolume();
        var lutValid = ApplyOpticsMode();
        BuildOverlay();

        _active = true;
        Sound.Click();
        ApplyGimbalTransform();
        UpdateHudOverlay();

        Context.Log.Debug($"falconer camera: opened (overlay={_overlay != null}, siblingsHidden={_hiddenUiSiblings.Count}, revealedRenderers={_revealedRenderers.Count}, volume={_volume != null}, lut={lutValid}, farClip={cam.farClipPlane}, occlusion={cam.useOcclusionCulling})");
    }

    internal void Close()
    {
        if (!_active && _overlay == null && _volumeGo == null && !_hasSavedFow && !_hasSavedTilePp && !_hasSavedInputFocus && _hiddenUiSiblings.Count == 0 && _revealedRenderers.Count == 0)
            return;
        _active = false;
        _viewportDragging = false;
        _uav = null;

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
        _markerPool.Clear();

        RestoreHostileRenderers();
        RestoreMapFogOfWar();
        if (_hasSavedInputFocus)
        {
            try { KeyBinding.IsInputFocused = _savedInputFocus; }
            catch { }
            _hasSavedInputFocus = false;
        }

        if (_volumeGo != null)
        {
            if (_volume?.sharedProfile != null)
                UnityEngine.Object.Destroy(_volume.sharedProfile);
            UnityEngine.Object.Destroy(_volumeGo);
            _volumeGo = null;
            _volume = null;
            _tonemapping = null;
            _exposure = null;
            _fog = null;
            _dof = null;
            _colorAdjust = null;
            _vignette = null;
            _grain = null;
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

    private void OnIsDialogOpen(PatchInfo info)
    {
        if (_active)
            info.Result = true;
    }

    private void OnBackKey(PatchInfo info)
    {
        if (!_active)
            return;
        _suppressMenuUntilFrame = Time.frameCount + 2;
        Close();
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
            Close();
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

                // PermanentLayers (which hosts Dialogs and our GCS HUD) sits directly inside
                // TacticalUI(Clone)-container. Walking permanent.parent guarantees we hide every
                // tactical sibling panel (HUDContainer, TopLeftContainer, TopRightContainer,
                // ActivePanel, etc.) while keeping PermanentLayers and our overlay visible.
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
            Context.Log.Warn($"falconer camera: tactical UI toggle failed: {ex.GetType().Name}: {ex.Message}");
        }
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

    // Visually unhide hostile 3D meshes while the drone feed is open without modifying tactical
    // detection or fog visibility on the map.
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
                // Never re-hide an enemy that became visible, detected, or destroyed while the feed was open.
                if (entry.Enemy != null && (!entry.Enemy.IsAlive() || entry.Enemy.Is3DModelVisibleToPlayer() || entry.Enemy.IsDetectedByFaction(Config.PLAYER_FACTION)))
                    continue;
                entry.Renderer.enabled = entry.Enabled;
                entry.Renderer.forceRenderingOff = entry.ForceOff;
            }
            catch { }
        }
        _revealedRenderers.Clear();
    }

    internal void Tick()
    {
        if (!_active)
            return;
        if (_uav == null || !_uav.IsAlive() || _uav.GetTile() == null || !FalconerUavSystem.IsAloft(_uav) || _camera == null)
        {
            Close();
            return;
        }

        // Re-assert visual FOW suppression, input focus lock, and enemy renderer visibility.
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

        var kb = Keyboard.current;
        if (kb != null)
        {
            if (kb.escapeKey.wasPressedThisFrame)
            {
                _suppressMenuUntilFrame = Time.frameCount + 2;
                Close();
                return;
            }
            if (kb.nKey.wasPressedThisFrame)
                CycleOptics();
            if (kb.eKey.wasPressedThisFrame)
                StepZoom(1);
            else if (kb.qKey.wasPressedThisFrame)
                StepZoom(-1);
            if (kb.fKey.wasPressedThisFrame)
                TryMarkCenterTarget();
        }

        var scroll = Mouse.current != null ? Mouse.current.scroll.ReadValue().y : 0f;
        if (scroll > 10f)
            StepZoom(1);
        else if (scroll < -10f)
            StepZoom(-1);

        ReadLookInput(kb);
        ApplyGimbalTransform();
        UpdateHudOverlay();
    }

    private void ReadLookInput(Keyboard kb)
    {
        float dx = 0f;
        float dy = 0f;
        var mouse = Mouse.current;
        if (_viewportDragging && mouse != null && !mouse.leftButton.isPressed && !mouse.rightButton.isPressed && !mouse.middleButton.isPressed)
            _viewportDragging = false;

        var dragLook = _viewportDragging || (mouse != null && (mouse.rightButton.isPressed || mouse.middleButton.isPressed));
        if (dragLook)
        {
            if (mouse != null)
            {
                var d = mouse.delta.ReadValue();
                dx = d.x;
                dy = d.y;
            }
            else
            {
                dx = Input.GetAxisRaw("Mouse X") * 12f;
                dy = Input.GetAxisRaw("Mouse Y") * 12f;
            }
        }

        var fovScale = ZoomFovs[_zoomIndex] / ZoomFovs[0];
        var sens = 0.16f * MathF.Max(0.22f, fovScale);
        _yaw = (_yaw + dx * sens) % 360f;
        _pitch = Math.Clamp(_pitch + dy * sens, MinPitch, MaxPitch);

        if (kb != null)
        {
            float keyYaw = 0f;
            float keyPitch = 0f;
            if (kb.dKey.isPressed || kb.rightArrowKey.isPressed) keyYaw += 1f;
            if (kb.aKey.isPressed || kb.leftArrowKey.isPressed) keyYaw -= 1f;
            if (kb.wKey.isPressed || kb.upArrowKey.isPressed) keyPitch += 1f;
            if (kb.sKey.isPressed || kb.downArrowKey.isPressed) keyPitch -= 1f;
            var keySens = KeyPanSpeed * MathF.Max(0.25f, fovScale) * Time.unscaledDeltaTime;
            _yaw = (_yaw + keyYaw * keySens) % 360f;
            _pitch = Math.Clamp(_pitch + keyPitch * keySens, MinPitch, MaxPitch);
        }

        if (_yaw < 0f)
            _yaw += 360f;
    }

    private void ApplyGimbalTransform()
    {
        var tilePos = _uav.GetTile().GetPos();
        var alt = FalconerUavSystem.CurrentAltitude(_uav);
        var eye = new NVector3(tilePos.x, tilePos.y + MathF.Max(6f, alt - GimbalDrop), tilePos.z);

        var pitchRad = -_pitch * DegToRad;
        var yawRad = _yaw * DegToRad;
        var q = NQuaternion.CreateFromAxisAngle(NVector3.UnitY, yawRad)
              * NQuaternion.CreateFromAxisAngle(NVector3.UnitX, pitchRad);

        _camera.transform.SetPositionAndRotation(new Vector3(eye.X, eye.Y, eye.Z), new Quaternion(q.X, q.Y, q.Z, q.W));
        _camera.fieldOfView = ZoomFovs[_zoomIndex];
        _camera.farClipPlane = MathF.Max(_savedFarClip, CameraFeedFarClip);
        _camera.useOcclusionCulling = false;
    }

    private void CycleOptics()
    {
        _optics = (OpticsMode)(((int)_optics + 1) % 4);
        ApplyOpticsMode();
        Sound.Click();
    }

    private void StepZoom(int delta)
    {
        var next = Math.Clamp(_zoomIndex + delta, 0, ZoomFovs.Length - 1);
        if (next == _zoomIndex)
            return;
        _zoomIndex = next;
        Sound.Click();
    }

    private void EnsureOpticsVolume()
    {
        if (_volumeGo != null)
            return;

        try
        {
            _volumeGo = new GameObject("WOMENACE.FalconerCameraVolume");
            UnityEngine.Object.DontDestroyOnLoad(_volumeGo);
            _volume = _volumeGo.AddComponent(Il2CppType.Of<Volume>()).Cast<Volume>();
            _volume.isGlobal = true;
            _volume.priority = 10000f;
            _volume.weight = 1f;

            var profile = ScriptableObject.CreateInstance(Il2CppType.Of<VolumeProfile>()).Cast<VolumeProfile>();
            profile.name = "FalconerCameraProfile";
            profile.hideFlags = HideFlags.HideAndDontSave;

            _tonemapping = AddVolumeComponent<Tonemapping>(profile);
            _exposure = AddVolumeComponent<Exposure>(profile);
            _fog = AddVolumeComponent<Fog>(profile);
            _dof = AddVolumeComponent<DepthOfField>(profile);
            _colorAdjust = AddVolumeComponent<ColorAdjustments>(profile);
            _vignette = AddVolumeComponent<Vignette>(profile);
            _grain = AddVolumeComponent<FilmGrain>(profile);

            if (_fog != null)
            {
                _fog.enabled.Override(false);
                _fog.enableVolumetricFog.Override(false);
            }

            if (_dof != null)
                _dof.focusMode.Override(DepthOfFieldMode.Off);

            if (_exposure != null)
            {
                _exposure.mode.Override(ExposureMode.Automatic);
                _exposure.meteringMode.Override(MeteringMode.Average);
                _exposure.limitMin.Override(-4f);
                _exposure.limitMax.Override(16f);
                _exposure.adaptationSpeedDarkToLight.Override(8f);
                _exposure.adaptationSpeedLightToDark.Override(8f);
            }

            _volume.sharedProfile = profile;
            EnsureLuts();
        }
        catch (Exception ex)
        {
            Context.Log.Warn($"falconer camera: optics volume setup failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    internal static T AddVolumeComponent<T>(VolumeProfile profile) where T : VolumeComponent
    {
        var comp = ScriptableObject.CreateInstance(Il2CppType.Of<T>()).Cast<T>();
        comp.hideFlags = HideFlags.HideAndDontSave;
        comp.active = true;
        profile.components.Add(comp);
        return comp;
    }

    internal static Texture3D BakeWhiteHotLut() => BakeLutTexture(WhiteHotStops, 0.004f, 1.5f, 0.58f);

    private void EnsureLuts()
    {
        if (_whotLut == null)
            _whotLut = BakeLutTexture(WhiteHotStops, 0.004f, 1.5f, 0.58f);
        if (_bhotLut == null)
            _bhotLut = BakeLutTexture(BlackHotStops, 0.004f, 1.5f, 0.58f);
        if (_nvgLut == null)
            _nvgLut = BakeLutTexture(NightVisionStops, 0.003f, 1.3f, 0.56f);
    }

    private void DestroyLuts()
    {
        if (_whotLut != null) { UnityEngine.Object.Destroy(_whotLut); _whotLut = null; }
        if (_bhotLut != null) { UnityEngine.Object.Destroy(_bhotLut); _bhotLut = null; }
        if (_nvgLut != null) { UnityEngine.Object.Destroy(_nvgLut); _nvgLut = null; }
    }

    private static Texture3D BakeLutTexture(float[] stops, float coldFloor, float envCeil, float envTop)
    {
        const float hotCeil = 28f;
        var axis = new float[LutSize];
        for (var i = 0; i < LutSize; i++)
            axis[i] = LogCToLinear(i / (float)(LutSize - 1));

        var colors = new Il2CppStructArray<Color>(LutSize * LutSize * LutSize);
        var o = 0;
        for (var z = 0; z < LutSize; z++)
            for (var y = 0; y < LutSize; y++)
                for (var x = 0; x < LutSize; x++)
                {
                    var lum = axis[x] * 0.2126f + axis[y] * 0.7152f + axis[z] * 0.0722f;
                    var t = TransferLum(lum, coldFloor, envCeil, envTop, hotCeil);
                    SampleStops(stops, t, out var r, out var g, out var b);
                    colors[o++] = new Color(SrgbToLinear(r), SrgbToLinear(g), SrgbToLinear(b), 1f);
                }

        var tex = new Texture3D(LutSize, LutSize, LutSize, TextureFormat.RGBAHalf, false);
        tex.name = "FalconerOpticsLut";
        tex.hideFlags = HideFlags.HideAndDontSave;
        tex.wrapMode = TextureWrapMode.Clamp;
        tex.filterMode = FilterMode.Bilinear;
        tex.SetPixels(colors, 0);
        tex.Apply(false, false);
        return tex;
    }

    private static float LogCToLinear(float x)
    {
        var v = (MathF.Pow(10f, (x - LogCD) / LogCC) - LogCB) / LogCA;
        return v < 0f ? 0f : v;
    }

    private static float SrgbToLinear(float c)
        => c <= 0.04045f ? c / 12.92f : MathF.Pow((c + 0.055f) / 1.055f, 2.4f);

    private static float TransferLum(float lum, float coldFloor, float envCeil, float envTop, float hotCeil)
    {
        if (lum <= coldFloor)
            return 0f;
        if (lum <= envCeil)
        {
            var a = MathF.Log2(lum / coldFloor) / MathF.Log2(envCeil / coldFloor);
            return Math.Clamp(a, 0f, 1f) * envTop;
        }
        var b = MathF.Log2(lum / envCeil) / MathF.Log2(hotCeil / envCeil);
        return envTop + Math.Clamp(b, 0f, 1f) * (1f - envTop);
    }

    private static void SampleStops(float[] stops, float t, out float r, out float g, out float b)
    {
        var n = stops.Length / 4;
        if (t <= stops[0])
        {
            r = stops[1] / 255f; g = stops[2] / 255f; b = stops[3] / 255f;
            return;
        }
        for (var i = 1; i < n; i++)
        {
            var t1 = stops[i * 4];
            if (t > t1)
                continue;
            var t0 = stops[(i - 1) * 4];
            var k = (t - t0) / MathF.Max(1e-5f, t1 - t0);
            r = (stops[(i - 1) * 4 + 1] + (stops[i * 4 + 1] - stops[(i - 1) * 4 + 1]) * k) / 255f;
            g = (stops[(i - 1) * 4 + 2] + (stops[i * 4 + 2] - stops[(i - 1) * 4 + 2]) * k) / 255f;
            b = (stops[(i - 1) * 4 + 3] + (stops[i * 4 + 3] - stops[(i - 1) * 4 + 3]) * k) / 255f;
            return;
        }
        var last = (n - 1) * 4;
        r = stops[last + 1] / 255f; g = stops[last + 2] / 255f; b = stops[last + 3] / 255f;
    }

    private bool ApplyOpticsMode()
    {
        if (_colorAdjust == null)
            return false;

        Texture3D lut = _optics switch
        {
            OpticsMode.WhiteHot => _whotLut,
            OpticsMode.BlackHot => _bhotLut,
            OpticsMode.NightVision => _nvgLut,
            _ => null,
        };

        bool useLut = lut != null && _tonemapping != null;
        if (useLut)
        {
            _tonemapping.active = true;
            _tonemapping.mode.Override(TonemappingMode.External);
            _tonemapping.lutTexture.Override(lut);
            _tonemapping.lutContribution.Override(1f);
            useLut = _tonemapping.ValidateLUT();
        }

        if (!useLut && _tonemapping != null)
        {
            _tonemapping.mode.Override(TonemappingMode.ACES);
            _tonemapping.lutContribution.Override(0f);
        }

        switch (_optics)
        {
            case OpticsMode.WhiteHot:
                if (_exposure != null) _exposure.compensation.Override(0.9f);
                _colorAdjust.saturation.Override(useLut ? 0f : -100f);
                _colorAdjust.contrast.Override(useLut ? 8f : 32f);
                _colorAdjust.postExposure.Override(useLut ? 0.1f : 0.65f);
                _colorAdjust.colorFilter.Override(Color.white);
                _vignette.intensity.Override(0.24f);
                _vignette.color.Override(Color.black);
                _grain.intensity.Override(0.16f);
                break;

            case OpticsMode.BlackHot:
                if (_exposure != null) _exposure.compensation.Override(0.9f);
                _colorAdjust.saturation.Override(useLut ? 0f : -100f);
                _colorAdjust.contrast.Override(useLut ? 8f : -45f);
                _colorAdjust.postExposure.Override(useLut ? 0.1f : 0.55f);
                _colorAdjust.colorFilter.Override(Color.white);
                _vignette.intensity.Override(0.26f);
                _vignette.color.Override(new Color(0.06f, 0.07f, 0.08f, 1f));
                _grain.intensity.Override(0.16f);
                break;

            case OpticsMode.NightVision:
                if (_exposure != null) _exposure.compensation.Override(1.65f);
                _colorAdjust.saturation.Override(useLut ? 0f : -35f);
                _colorAdjust.contrast.Override(useLut ? 6f : 18f);
                _colorAdjust.postExposure.Override(useLut ? 0.25f : 0.9f);
                _colorAdjust.colorFilter.Override(useLut ? Color.white : new Color(0.45f, 1.0f, 0.55f, 1f));
                _vignette.intensity.Override(0.36f);
                _vignette.color.Override(Color.black);
                _grain.intensity.Override(0.26f);
                break;

            case OpticsMode.Daylight:
                if (_exposure != null) _exposure.compensation.Override(0.35f);
                _colorAdjust.saturation.Override(-8f);
                _colorAdjust.contrast.Override(10f);
                _colorAdjust.postExposure.Override(0.1f);
                _colorAdjust.colorFilter.Override(new Color(0.95f, 0.99f, 0.97f, 1f));
                _vignette.intensity.Override(0.16f);
                _vignette.color.Override(Color.black);
                _grain.intensity.Override(0.08f);
                break;
        }
        return useLut;
    }

    private void BuildOverlay()
    {
        var manager = UIManager.Get();
        var host = manager?.GetLayer(PermanentUILayers.Dialogs) ?? manager?.GetPermanentLayersRoot();
        if (host == null)
            return;

        var root = new VisualElement { name = "wmgfl-falconer-gcs" };
        root.style.position = Position.Absolute;
        root.style.left = 0f;
        root.style.right = 0f;
        root.style.top = 0f;
        root.style.bottom = 0f;
        root.pickingMode = PickingMode.Ignore;

        var catcher = new VisualElement { name = "wmgfl-falconer-gcs-catcher", pickingMode = PickingMode.Position };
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

        AddCornerBrackets(root);
        BuildTopLeftTelemetry(root);
        BuildCompassStrip(root);
        BuildRightAltitudeTape(root);
        BuildCenterReticle(root);
        BuildBottomPanels(root);

        host.Add(root);
        _overlay = root;
    }

    private static void AddCornerBrackets(VisualElement root)
    {
        AddCorner(root, left: 16f, top: 16f, bwLeft: 2f, bwTop: 2f);
        AddCorner(root, right: 16f, top: 16f, bwRight: 2f, bwTop: 2f);
        AddCorner(root, left: 16f, bottom: 16f, bwLeft: 2f, bwBottom: 2f);
        AddCorner(root, right: 16f, bottom: 16f, bwRight: 2f, bwBottom: 2f);
    }

    private static void AddCorner(VisualElement root, float? left = null, float? right = null,
        float? top = null, float? bottom = null, float bwLeft = 0f, float bwRight = 0f, float bwTop = 0f, float bwBottom = 0f)
    {
        var corner = new VisualElement { pickingMode = PickingMode.Ignore };
        corner.style.position = Position.Absolute;
        corner.style.width = 28f;
        corner.style.height = 28f;
        if (left.HasValue) corner.style.left = left.Value;
        if (right.HasValue) corner.style.right = right.Value;
        if (top.HasValue) corner.style.top = top.Value;
        if (bottom.HasValue) corner.style.bottom = bottom.Value;
        corner.style.borderLeftWidth = bwLeft;
        corner.style.borderRightWidth = bwRight;
        corner.style.borderTopWidth = bwTop;
        corner.style.borderBottomWidth = bwBottom;
        corner.style.borderLeftColor = BorderOlive;
        corner.style.borderRightColor = BorderOlive;
        corner.style.borderTopColor = BorderOlive;
        corner.style.borderBottomColor = BorderOlive;
        root.Add(corner);
    }

    private void BuildTopLeftTelemetry(VisualElement root)
    {
        var card = MakePanel(28f, null, 24f, null, 260f, null);
        card.style.paddingLeft = 12f;
        card.style.paddingRight = 12f;
        card.style.paddingTop = 8f;
        card.style.paddingBottom = 8f;

        var title = MakeLabel("FALCONER GCS // UAV-01", 13f, ReticleCyan, FontStyle.Bold);
        _opticsStatusLabel = MakeLabel("OPTICS : IR // WHITE-HOT", 11f, TextLight);
        _zoomStatusLabel = MakeLabel("ZOOM   : 1.0x WIDE (72 deg)", 11f, TextLight);
        _recStatusLabel = MakeLabel("REC 00:00:00   LINK 98% OK", 11f, ReticleAmber);

        card.Add(title);
        card.Add(_opticsStatusLabel);
        card.Add(_zoomStatusLabel);
        card.Add(_recStatusLabel);
        root.Add(card);
    }

    private void BuildCompassStrip(VisualElement root)
    {
        var holder = new VisualElement { pickingMode = PickingMode.Ignore };
        holder.style.position = Position.Absolute;
        holder.style.top = 24f;
        holder.style.left = Length.Percent(50f);
        holder.style.width = 460f;
        holder.style.marginLeft = -230f;
        holder.style.alignItems = Align.Center;

        var bar = new VisualElement { pickingMode = PickingMode.Ignore };
        bar.style.width = 460f;
        bar.style.height = 38f;
        bar.style.backgroundColor = FrameDark;
        bar.style.alignItems = Align.Center;
        bar.style.justifyContent = Justify.Center;
        SetBorder(bar, BorderOlive, 1f);

        _compassStripLabel = MakeLabel("W   300   330   N   030   060   E", 12f, ReticleCyan, FontStyle.Bold);
        _compassStripLabel.style.unityTextAlign = TextAnchor.MiddleCenter;
        bar.Add(_compassStripLabel);

        var caret = new VisualElement { pickingMode = PickingMode.Ignore };
        caret.style.position = Position.Absolute;
        caret.style.bottom = 1f;
        caret.style.left = Length.Percent(50f);
        caret.style.marginLeft = -3f;
        caret.style.width = 6f;
        caret.style.height = 6f;
        caret.style.backgroundColor = ReticleAmber;
        bar.Add(caret);
        holder.Add(bar);

        var hdgBox = new VisualElement { pickingMode = PickingMode.Ignore };
        hdgBox.style.marginTop = 4f;
        hdgBox.style.paddingLeft = 10f;
        hdgBox.style.paddingRight = 10f;
        hdgBox.style.height = 22f;
        hdgBox.style.backgroundColor = FrameDark;
        hdgBox.style.justifyContent = Justify.Center;
        SetBorder(hdgBox, ReticleAmber, 1f);

        _headingBoxLabel = MakeLabel("HDG 000 deg", 11f, ReticleAmber, FontStyle.Bold);
        hdgBox.Add(_headingBoxLabel);
        holder.Add(hdgBox);

        root.Add(holder);
    }

    private void BuildRightAltitudeTape(VisualElement root)
    {
        var panel = MakePanel(null, 28f, null, null, 118f, null);
        panel.style.top = Length.Percent(50f);
        panel.style.marginTop = -140f;
        panel.style.paddingLeft = 10f;
        panel.style.paddingRight = 10f;
        panel.style.paddingTop = 10f;
        panel.style.paddingBottom = 10f;

        panel.Add(MakeLabel("ALT AGL", 10f, BorderOlive));
        _altReadoutLabel = MakeLabel("55.0 m", 15f, ReticleCyan, FontStyle.Bold);
        _altReadoutLabel.style.marginBottom = 8f;
        panel.Add(_altReadoutLabel);

        panel.Add(MakeLabel("GIMBAL", 10f, BorderOlive));
        _pitchReadoutLabel = MakeLabel("-48 deg", 14f, ReticleAmber, FontStyle.Bold);
        _pitchReadoutLabel.style.marginBottom = 8f;
        panel.Add(_pitchReadoutLabel);

        var ladder = new VisualElement { pickingMode = PickingMode.Ignore };
        ladder.style.height = 140f;
        ladder.style.width = 96f;
        ladder.style.borderLeftWidth = 1f;
        ladder.style.borderLeftColor = BorderOlive;
        ladder.style.paddingLeft = 12f;
        ladder.style.justifyContent = Justify.SpaceBetween;
        foreach (var mark in new[] { "-15 deg", "-35 deg", "-55 deg", "-70 deg", "-88 deg" })
            ladder.Add(MakeLabel(mark, 10f, TextLight));

        _pitchCaret = new VisualElement { pickingMode = PickingMode.Ignore };
        _pitchCaret.style.position = Position.Absolute;
        _pitchCaret.style.left = -2f;
        _pitchCaret.style.top = 70f;
        _pitchCaret.style.width = 10f;
        _pitchCaret.style.height = 4f;
        _pitchCaret.style.backgroundColor = ReticleAmber;
        ladder.Add(_pitchCaret);
        panel.Add(ladder);

        root.Add(panel);
    }

    private void BuildCenterReticle(VisualElement root)
    {
        var reticle = new VisualElement { pickingMode = PickingMode.Ignore };
        reticle.style.position = Position.Absolute;
        reticle.style.left = Length.Percent(50f);
        reticle.style.top = Length.Percent(50f);
        reticle.style.width = 120f;
        reticle.style.height = 120f;
        reticle.style.marginLeft = -60f;
        reticle.style.marginTop = -60f;

        AddLine(reticle, 24f, 59f, 22f, 2f, ReticleCyan);
        AddLine(reticle, 74f, 59f, 22f, 2f, ReticleCyan);
        AddLine(reticle, 59f, 24f, 2f, 22f, ReticleCyan);
        AddLine(reticle, 59f, 74f, 2f, 22f, ReticleCyan);
        AddLine(reticle, 59f, 59f, 2f, 2f, ReticleAmber);

        AddBracketArm(reticle, 0f, 0f, 16f, 2f, ReticleCyan);
        AddBracketArm(reticle, 0f, 0f, 2f, 16f, ReticleCyan);
        AddBracketArm(reticle, 104f, 0f, 16f, 2f, ReticleCyan);
        AddBracketArm(reticle, 118f, 0f, 2f, 16f, ReticleCyan);
        AddBracketArm(reticle, 0f, 118f, 16f, 2f, ReticleCyan);
        AddBracketArm(reticle, 0f, 104f, 2f, 16f, ReticleCyan);
        AddBracketArm(reticle, 104f, 118f, 16f, 2f, ReticleCyan);
        AddBracketArm(reticle, 118f, 104f, 2f, 16f, ReticleCyan);

        var lrfBox = new VisualElement { pickingMode = PickingMode.Ignore };
        lrfBox.style.position = Position.Absolute;
        lrfBox.style.left = 108f;
        lrfBox.style.top = 92f;
        lrfBox.style.paddingLeft = 8f;
        lrfBox.style.paddingRight = 8f;
        lrfBox.style.height = 22f;
        lrfBox.style.backgroundColor = FrameDark;
        lrfBox.style.justifyContent = Justify.Center;
        SetBorder(lrfBox, ReticleCyan, 1f);

        _lrfLabel = MakeLabel("LRF 74.0 m", 11f, ReticleAmber, FontStyle.Bold);
        lrfBox.Add(_lrfLabel);
        reticle.Add(lrfBox);

        root.Add(reticle);
    }

    private void BuildBottomPanels(VisualElement root)
    {
        var leftPanel = MakePanel(28f, null, null, 24f, 470f, null);
        leftPanel.style.paddingLeft = 12f;
        leftPanel.style.paddingRight = 12f;
        leftPanel.style.paddingTop = 8f;
        leftPanel.style.paddingBottom = 8f;

        _gridLabel = MakeLabel("UAV GRID : (0,0)   TGT GRID : (0,0)", 11f, TextLight);
        _marksStatusLabel = MakeLabel("TARGET MARKS REMAINING : 1 / 1", 12f, ReticleAmber, FontStyle.Bold);
        var hints = MakeLabel("DRAG / WASD: PAN   WHEEL / Q / E: ZOOM   N: OPTICS   F: MARK   ESC: EXIT", 9f, BorderOlive);
        leftPanel.Add(_gridLabel);
        leftPanel.Add(_marksStatusLabel);
        leftPanel.Add(hints);
        root.Add(leftPanel);

        var rightBar = new VisualElement { pickingMode = PickingMode.Ignore };
        rightBar.style.position = Position.Absolute;
        rightBar.style.right = 28f;
        rightBar.style.bottom = 24f;
        rightBar.style.flexDirection = FlexDirection.Row;
        rightBar.style.alignItems = Align.Center;

        _markButtonLabel = MakeControlButton(rightBar, "MARK [F]", ReticleCyan, BorderOlive, FrameButton, TryMarkCenterTarget);
        _opticsButtonLabel = MakeControlButton(rightBar, "OPTICS [N]", ReticleCyan, BorderOlive, FrameButton, CycleOptics);
        MakeControlButton(rightBar, "ZOOM - [Q]", TextLight, BorderOlive, FrameButton, () => StepZoom(-1));
        _zoomButtonLabel = MakeControlButton(rightBar, "ZOOM + [E]", TextLight, BorderOlive, FrameButton, () => StepZoom(1));
        MakeControlButton(rightBar, "EXIT FEED [ESC]", Color.white, HostileRed, ExitBg, Close, bold: true);

        root.Add(rightBar);
    }

    private void UpdateHudOverlay()
    {
        if (_overlay == null)
            return;
        var alt = FalconerUavSystem.CurrentAltitude(_uav);
        var tile = _uav.GetTile();
        var elapsed = TimeSpan.FromSeconds(Math.Max(0, Time.unscaledTime - _openedAt));

        _opticsStatusLabel.text = $"OPTICS : {OpticsLabels[(int)_optics]}";
        _zoomStatusLabel.text = $"ZOOM   : {ZoomLabels[_zoomIndex]}";
        _recStatusLabel.text = $"REC {elapsed:hh\\:mm\\:ss}   LINK 98% OK";

        _compassStripLabel.text = FormatCompassTape(_yaw);
        _headingBoxLabel.text = $"HDG {Mathf.RoundToInt(_yaw) % 360:000} deg";

        _altReadoutLabel.text = $"{alt:0.0} m";
        _pitchReadoutLabel.text = $"{Mathf.RoundToInt(_pitch):+0;-0;0} deg";
        var pitchT = Math.Clamp((_pitch - MaxPitch) / (MinPitch - MaxPitch), 0f, 1f);
        _pitchCaret.style.top = 4f + pitchT * 128f;

        var uavPos = tile.GetPos();
        var slant = ComputeSlantAndTarget(uavPos.y, out var targetGridText);
        _lrfLabel.text = $"LRF {slant:0.0} m";
        _gridLabel.text = $"UAV GRID : ({tile.GetX()}, {tile.GetZ()})   TGT GRID : {targetGridText}";
        _marksStatusLabel.text = $"TARGET MARKS REMAINING : {FalconerUavSystem.MarksRemaining} / {FalconerUavSystem.MaxMarks}";
        _markButtonLabel.text = $"MARK {FalconerUavSystem.MarksRemaining}/{FalconerUavSystem.MaxMarks} [F]";
        _opticsButtonLabel.text = $"OPTICS: {OpticsLabels[(int)_optics].Split('/')[0].Trim()} [N]";
        _zoomButtonLabel.text = $"{ZoomLabels[_zoomIndex].Split(' ')[0]} + [E]";

        UpdateHostileMarkers();
    }

    private static string FormatCompassTape(float yawDeg)
    {
        var center = Mathf.RoundToInt(yawDeg / 15f) * 15;
        var parts = new string[7];
        for (var i = -3; i <= 3; i++)
        {
            var deg = ((center + i * 15) % 360 + 360) % 360;
            parts[i + 3] = deg switch
            {
                0 => "N",
                45 => "NE",
                90 => "E",
                135 => "SE",
                180 => "S",
                225 => "SW",
                270 => "W",
                315 => "NW",
                _ => $"{deg:000}",
            };
        }
        return string.Join("    ", parts);
    }

    private float ComputeSlantAndTarget(float groundY, out string gridText)
    {
        gridText = "--";
        if (_camera == null)
            return 0f;
        var origin = _camera.transform.position;
        var dir = _camera.transform.forward;
        if (dir.y >= -0.02f)
            return 999f;

        var dist = (groundY - origin.y) / dir.y;
        dist = Math.Clamp(dist, 5f, 999f);
        var hitPoint = origin + dir * dist;
        var map = TacticalManager.Get()?.GetMap();
        if (map != null)
        {
            var tp = map.WorldToTilePos(hitPoint);
            gridText = $"({tp.x}, {tp.y})";
        }
        return dist;
    }

    private void TryMarkCenterTarget()
    {
        if (_camera == null || FalconerUavSystem.MarksRemaining <= 0)
        {
            Sound.RightClick();
            return;
        }
        var tm = TacticalManager.Get();
        if (tm == null)
            return;

        Actor best = null;
        var bestDist2 = 84f * 84f;
        var cx = Screen.width * 0.5f;
        var cy = Screen.height * 0.5f;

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
                var screen = _camera.WorldToScreenPoint(tile.GetPos() + Vector3.up * 1.1f);
                if (screen.z <= 0.1f)
                    continue;
                var dx = screen.x - cx;
                var dy = screen.y - cy;
                var dist2 = dx * dx + dy * dy;
                if (dist2 < bestDist2)
                {
                    bestDist2 = dist2;
                    best = enemy;
                }
            }
        }

        if (FalconerUavSystem.TryMarkTarget(best))
            Sound.Click();
        else
            Sound.RightClick();
    }

    private void UpdateHostileMarkers()
    {
        if (_markersLayer == null || _camera == null || _overlay?.panel == null)
            return;

        var markTemplate = Templates.ById<SkillTemplate>(MarkEffectId);
        var used = 0;
        var tm = TacticalManager.Get();
        if (tm != null)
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
                    var marked = markTemplate != null && SkillEffects.FindInstance(enemy.GetSkills(), markTemplate) != null;
                    if (!marked)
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
            SetBorder(box, HostileRed, 2f);

            var tag = MakeLabel("MARKED", 9f, HostileRed, FontStyle.Bold);
            tag.style.position = Position.Absolute;
            tag.style.left = 0f;
            tag.style.top = -14f;
            box.Add(tag);

            _markersLayer.Add(box);
            _markerPool.Add(new TargetBracket { Box = box, Tag = tag });
        }
        return _markerPool[index];
    }

    private static VisualElement MakePanel(float? left, float? right, float? top, float? bottom, float? width, float? height)
    {
        var panel = new VisualElement { pickingMode = PickingMode.Ignore };
        panel.style.position = Position.Absolute;
        panel.style.backgroundColor = FrameDark;
        SetBorder(panel, BorderOlive, 1f);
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

    private static Label MakeControlButton(VisualElement parent, string initialText, Color textColour, Color borderColour, Color bgColour, Action onClick, bool bold = false)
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

        var label = MakeLabel(initialText, 11f, textColour, bold ? FontStyle.Bold : FontStyle.Normal);
        btn.Add(label);
        parent.Add(btn);
        return label;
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

    private static void AddBracketArm(VisualElement parent, float left, float top, float width, float height, Color colour)
        => AddLine(parent, left, top, width, height, colour);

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
                ClassInjector.RegisterTypeInIl2Cpp<FalconerCameraDriver>();
                _driverRegistered = true;
            }
            _driver = new GameObject("WOMENACE.FalconerCamera");
            UnityEngine.Object.DontDestroyOnLoad(_driver);
            _driver.AddComponent(Il2CppType.Of<FalconerCameraDriver>());
        }
        catch (Exception ex)
        {
            _driverFailed = true;
            Context.Log.Warn($"falconer camera: driver setup failed: {ex.Message}");
        }
    }
}

public sealed class FalconerCameraDriver : MonoBehaviour
{
    public FalconerCameraDriver(IntPtr pointer) : base(pointer) { }

    public void LateUpdate()
    {
        try { FalconerCameraFeedSystem.Instance?.Tick(); }
        catch { }
    }
}
