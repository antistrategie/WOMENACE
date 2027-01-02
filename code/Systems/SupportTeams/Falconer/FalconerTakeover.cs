using Il2CppInterop.Runtime;
using Il2CppMenace.PlayerSettings;
using Il2CppMenace.States;
using Il2CppMenace.Tactical;
using Il2CppMenace.Tactical.AI;
using Il2CppMenace.Tactical.Skills;
using Il2CppMenace.UI;
using Il2CppMenace.UI.Tactical;
using Jiangyu.Sdk;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UIElements;

namespace WOMENACE.Code;

// The screen a Falconer view takes over: the tactical camera, the cursor, the tactical HUD,
// vanilla's key bindings, the fog shading and the drawing of enemies the squad cannot see. The
// camera feed and the FPV flight each hold one, take the screen whole and hand it back whole on
// every way out, so a failure part way through a view never strands the player without a HUD.
//
// Fog is lifted on screen only. Map.SetUseFogOfWar runs the game's visibility pass, which marks
// every enemy as seen and leaves each last known position on its true tile once fog returns, so
// the shading is turned off with TileHighlightPostProcess and hidden enemies are drawn by
// enabling their renderers.
//
// Vanilla's bindings are held off through KeyBinding.IsInputFocused, which every binding check
// reads first, and a view reads the same binds past that gate through VanillaBinds. Vanilla sends
// Back on the key's release, so a view leaves on the release of the Back bind and in LateUpdate,
// after UIManager.Update has read that frame's keys with the gate up.
internal sealed class FalconerTakeover
{
    private const float RevealInterval = 0.5f;

    private static readonly HashSet<IntPtr> HeldOwners = new();
    private static int _turnHolds;

    private readonly IModLog _log;
    private readonly string _name;

    private Actor _viewer;
    private Actor _busyOwner;
    private Skill _busySkill;
    private bool _holdsTurn;
    private TacticalCamera _tacticalCamera;
    private bool _tacticalCamEnabled;
    private Vector3 _camPos;
    private Quaternion _camRot;
    private float _camFov;
    private float _nearClip;
    private float _farClip;
    private bool _occlusion;
    private CursorLockMode _cursorLock;
    private bool _cursorVisible;
    private bool _tooltipGate;
    private bool _markersGate;
    private bool _inputFocus;
    private bool _tileHighlights;
    private float _nextReveal;
    private bool _uiHidden;

    private readonly List<(VisualElement Element, StyleEnum<DisplayStyle> Previous)> _hiddenUi = new();
    private readonly Dictionary<IntPtr, (Actor Enemy, Renderer Renderer, bool Enabled, bool ForceOff)> _revealed = new();

    public FalconerTakeover(IModLog log, string name)
    {
        _log = log;
        _name = name;
    }

    public Camera Camera { get; private set; }
    public bool Held => Camera != null;

    // What the game hears with. It stands still while the tactical camera is off, and the camera
    // places it again in its first frame back.
    public GameObject Listener => _tacticalCamera != null ? _tacticalCamera.GetAudioListenerObject() : null;

    internal static bool AnyHeld => HeldOwners.Count > 0 || _turnHolds > 0;
    internal static bool IsTurnHeldFor(Actor actor) => actor != null && HeldOwners.Contains(actor.Pointer);

    // The far clip the view draws to, never nearer than the tactical camera's own.
    public float FarClip(float wanted) => MathF.Max(_farClip, wanted);

    // Takes the screen for a view seen by viewer. Hands everything back and returns false if any
    // part fails, so the caller spends nothing on a view that never opened. When busyOwner and
    // busySkill are given, marks the skill busy in MENACE until End() so Auto End Turn never
    // ends the squad's turn while the view or flight is still active. A view that belongs to no
    // squad holds the player's turn with holdsTurn instead.
    public bool Begin(Actor viewer, float farClip, Actor busyOwner = null, Skill busySkill = null, bool holdsTurn = false)
    {
        var cam = Camera.main;
        if (cam == null || Held)
            return false;
        try
        {
            Camera = cam;
            _viewer = viewer;
            if (holdsTurn)
            {
                _holdsTurn = true;
                _turnHolds++;
            }
            if (busyOwner != null)
            {
                _busyOwner = busyOwner;
                HeldOwners.Add(busyOwner.Pointer);
            }
            if (busySkill != null)
            {
                _busySkill = busySkill;
                busyOwner?.GetSkills()?.SetBusy(busySkill);
                TacticalManager.Get()?.AddBusySkill(busySkill);
            }
            _tacticalCamera = cam.GetComponent(Il2CppType.Of<TacticalCamera>())?.TryCast<TacticalCamera>()
                ?? UnityEngine.Object.FindObjectOfType(Il2CppType.Of<TacticalCamera>())?.TryCast<TacticalCamera>();
            _camPos = cam.transform.position;
            _camRot = cam.transform.rotation;
            _camFov = cam.fieldOfView;
            _nearClip = cam.nearClipPlane;
            _farClip = cam.farClipPlane;
            _occlusion = cam.useOcclusionCulling;
            if (_tacticalCamera != null)
            {
                _tacticalCamEnabled = _tacticalCamera.enabled;
                _tacticalCamera.enabled = false;
            }
            cam.farClipPlane = FarClip(farClip);
            cam.useOcclusionCulling = false;

            _cursorLock = UnityEngine.Cursor.lockState;
            _cursorVisible = UnityEngine.Cursor.visible;
            UnityEngine.Cursor.lockState = CursorLockMode.None;
            UnityEngine.Cursor.visible = true;

            _inputFocus = KeyBinding.IsInputFocused;
            _tileHighlights = TileHighlightPostProcess.s_Enabled;
            HideTacticalUi();
            KeyBinding.IsInputFocused = true;
            TileHighlightPostProcess.s_Enabled = false;
            RevealHostiles();
            _nextReveal = Time.unscaledTime + RevealInterval;
            return true;
        }
        catch (Exception ex)
        {
            _log.Warn($"{_name}: taking the screen failed: {ex.GetType().Name}: {ex.Message}");
            End();
            return false;
        }
    }

    // Vanilla turns the bindings and the tile shading back on as it goes, and enemies come into
    // and out of the squad's sight while the view is up, so the gates are re-raised each frame.
    public void Reassert()
    {
        if (!Held)
            return;
        if (!KeyBinding.IsInputFocused)
            KeyBinding.IsInputFocused = true;
        if (TileHighlightPostProcess.s_Enabled)
            TileHighlightPostProcess.s_Enabled = false;
        if (Time.unscaledTime >= _nextReveal)
        {
            _nextReveal = Time.unscaledTime + RevealInterval;
            RevealHostiles();
        }
    }

    public void End()
    {
        if (Camera == null && !_uiHidden && _revealed.Count == 0 && _busyOwner == null && _busySkill == null)
            return;
        RestoreHostiles();
        try
        {
            KeyBinding.IsInputFocused = _inputFocus;
            TileHighlightPostProcess.s_Enabled = _tileHighlights;
        }
        catch (Exception ex)
        {
            _log.Warn($"{_name}: restoring input and tile shading failed: {ex.GetType().Name}: {ex.Message}");
        }
        try
        {
            if (Camera != null)
            {
                Camera.transform.SetPositionAndRotation(_camPos, _camRot);
                Camera.fieldOfView = _camFov;
                Camera.nearClipPlane = _nearClip;
                Camera.farClipPlane = _farClip;
                Camera.useOcclusionCulling = _occlusion;
            }
            if (_tacticalCamera != null)
                _tacticalCamera.enabled = _tacticalCamEnabled;
        }
        catch (Exception ex)
        {
            _log.Warn($"{_name}: restoring the camera failed: {ex.GetType().Name}: {ex.Message}");
        }
        UnityEngine.Cursor.lockState = _cursorLock;
        UnityEngine.Cursor.visible = _cursorVisible;
        ShowTacticalUi();
        Camera = null;
        _tacticalCamera = null;
        _viewer = null;
        if (_holdsTurn)
        {
            _holdsTurn = false;
            _turnHolds--;
        }
        var busyOwner = _busyOwner;
        var busySkill = _busySkill;
        _busyOwner = null;
        _busySkill = null;
        if (busyOwner != null)
            HeldOwners.Remove(busyOwner.Pointer);
        if (busySkill != null)
        {
            try { busyOwner?.GetSkills()?.ClearBusy(busySkill); }
            catch (Exception ex) { _log.Warn($"{_name}: clearing busy skill failed: {ex.GetType().Name}: {ex.Message}"); }
            try { TacticalManager.Get()?.RemoveBusySkill(busySkill); }
            catch (Exception ex) { _log.Warn($"{_name}: removing busy skill failed: {ex.GetType().Name}: {ex.Message}"); }
        }
    }

    // Enemies the view may target and draw: hostile to the viewer and not carried inside another
    // entity. Civilians and neutrals are bystanders, and a passenger is reached through the
    // vehicle or building that carries it.
    public static bool IsTarget(Actor viewer, Actor other)
        => other != null && other.IsAlive() && !other.IsContainedWithinAnotherEntity() && Pierce.IsHostileTo(viewer, other);

    // A runtime volume, its profile and the profile's components. The components are
    // HideAndDontSave, so destroying the profile alone leaves them alive.
    public static void DestroyVolume(GameObject holder, Volume volume)
    {
        var profile = volume != null ? volume.sharedProfile : null;
        if (profile != null)
        {
            foreach (var component in profile.components)
                if (component != null)
                    UnityEngine.Object.Destroy(component);
            UnityEngine.Object.Destroy(profile);
        }
        if (holder != null)
            UnityEngine.Object.Destroy(holder);
    }

    public static T AddVolumeComponent<T>(VolumeProfile profile) where T : VolumeComponent
    {
        var component = ScriptableObject.CreateInstance(Il2CppType.Of<T>()).Cast<T>();
        component.hideFlags = HideFlags.HideAndDontSave;
        component.active = true;
        profile.components.Add(component);
        return component;
    }

    private void HideTacticalUi()
    {
        var manager = UIManager.Get();
        var ui = TacticalState.Get()?.GetUI() ?? manager?.GetActiveScreen()?.TryCast<UITactical>();
        manager?.RemoveAllTooltips();
        _markersGate = BaseHUD.s_RenderWorldSpaceMarkers;
        _tooltipGate = TacticalState.s_TooltipsEnabled;
        _hiddenUi.Clear();
        _uiHidden = true;

        // The view's own overlay sits in PermanentLayers, a child of the tactical UI's container.
        // Hiding the container's other children clears every tactical panel and keeps the overlay.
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
                _hiddenUi.Add((child, child.style.display));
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

    private void ShowTacticalUi()
    {
        if (!_uiHidden)
            return;
        _uiHidden = false;
        try
        {
            var manager = UIManager.Get();
            var ui = TacticalState.Get()?.GetUI() ?? manager?.GetActiveScreen()?.TryCast<UITactical>();
            foreach (var (element, previous) in _hiddenUi)
                if (element != null)
                    element.style.display = previous;
            ui?.GetHUD()?.SetVisibility(true);
            var topRight = manager?.GetTopRightElements();
            if (topRight != null)
            {
                topRight.style.display = StyleKeyword.Null;
                manager.RestoreTopRightButtonsVisibility();
            }
            BaseHUD.s_RenderWorldSpaceMarkers = _markersGate;
            TacticalState.s_TooltipsEnabled = _tooltipGate;
        }
        catch (Exception ex)
        {
            _log.Warn($"{_name}: restoring the tactical UI failed: {ex.GetType().Name}: {ex.Message}");
        }
        _hiddenUi.Clear();
    }

    private void RevealHostiles()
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
                if (!IsTarget(_viewer, enemy) || enemy.Is3DModelVisibleToPlayer())
                    continue;
                try
                {
                    Reveal(enemy);
                }
                catch (Exception ex)
                {
                    _log.Warn($"{_name}: drawing a hidden enemy failed: {ex.GetType().Name}: {ex.Message}");
                }
            }
        }
    }

    private void Reveal(Actor enemy)
    {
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
                if (renderer.enabled && !renderer.forceRenderingOff)
                    continue;
                if (!_revealed.ContainsKey(renderer.Pointer))
                    _revealed[renderer.Pointer] = (enemy, renderer, renderer.enabled, renderer.forceRenderingOff);
                renderer.enabled = true;
                renderer.forceRenderingOff = false;
            }
        }
    }

    // An enemy that died or came into the squad's sight while the view was up is left as the game
    // now has it. Every other renderer goes back to how the view found it.
    private void RestoreHostiles()
    {
        foreach (var entry in _revealed.Values)
        {
            try
            {
                if (entry.Renderer == null)
                    continue;
                if (entry.Enemy != null && (!entry.Enemy.IsAlive() || entry.Enemy.Is3DModelVisibleToPlayer()))
                    continue;
                entry.Renderer.enabled = entry.Enabled;
                entry.Renderer.forceRenderingOff = entry.ForceOff;
            }
            catch (Exception ex)
            {
                _log.Warn($"{_name}: hiding a revealed enemy again failed: {ex.GetType().Name}: {ex.Message}");
            }
        }
        _revealed.Clear();
    }
}
