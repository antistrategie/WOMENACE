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
using NVector2 = System.Numerics.Vector2;
using NVector3 = System.Numerics.Vector3;
using Visibility = UnityEngine.UIElements.Visibility;

namespace WOMENACE.Code;

// Manual first-person FPV strike mode for Team Falconer's Direct Strike Drone Box
// (active.falconer_direct_strike_fpv).
//
// Launches from a hover above Corva's raised hand and gives the player FuseSeconds to steer the IR
// strike drone into a target. The screen is held through FalconerTakeover, as the camera feed's is,
// so the fog lifts on screen only and nothing the drone sees is revealed on the map. The skill's
// AP and use are spent once the view is up, so a launch that fails costs nothing. Impact point
// and flight angle set the armour facing struck (Front, Side or Back) and a steep dive onto a
// vehicle hits harder, all through MENACE's own DamageInfo.
public sealed class FalconerFpvStrikeSystem : JiangyuSystem
{
    private const string FpvSkillId = "active.falconer_direct_strike_fpv";
    private const string AutoSkillId = "active.falconer_direct_strike";
    private const string MarkEffectId = "effect.designated_target";

    private const float LaunchHeightAboveTile = 2.8f;
    private const float LaunchForwardOffset = 2.6f;
    private const float FuseSeconds = 10.0f;
    private const float PostImpactHoldSeconds = 0.70f;
    private const int StaticWidth = 192;
    private const int StaticHeight = 108;
    private const float MaxSpeed = 24.0f;
    private const float ThrottlePerNotch = 4f;
    private const float ThrottleAccel = 16.0f;
    private const float ClimbSpeed = 10.0f;
    private const float KeyTurnSpeed = 85.0f;

    // Throttle and turn are vanilla's pan binds, pitch its rotate binds, abort its Back bind. Climb,
    // descend and detonate have no vanilla counterpart, so they are fixed keys, placed by position
    // as vanilla places its own.
    private const Key ClimbKey = Key.Space;
    private const Key DescendKey = Key.C;
    private const Key DescendAltKey = Key.LeftCtrl;
    private const Key DetonateKey = Key.F;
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
    // Wide for the lens, whose bend magnifies the middle of the picture.
    private const float FpvFov = 105.0f;
    private const float FpvNearClip = 0.15f;
    private const float FpvFarClip = 1500.0f;
    private const float DegToRad = MathF.PI / 180f;

    // Fallback direct shaped-charge hit vs near-miss blast numbers (matched to tooltip stats).
    // Steep top-down dives apply vanilla Tankbuster (+25% Damage and +25% Armour Penetration)
    // against vehicles.
    private const int DirectDamage = 100;
    private const int DirectArmourPen = 135;
    private const float TopAttackTankbusterMult = 1.25f;
    private const int DirectArmourDamage = 70;
    private const float DirectSuppression = 30f;

    private const float SplashRadius = 6.0f;
    private const int SplashDamage = 35;
    private const int SplashArmourPen = 45;
    private const int SplashArmourDamage = 20;
    private const float SplashSuppression = 22f;

    // The goggles' display (UI/falconer/fpv.uxml) reads as a fibre-optic flight controller's. Its
    // battery drains with flight time and sags with throttle, its optical link stays clear all the
    // way to impact with no RF fade or static, and the top-right readout tracks the fibre spool
    // paid out along the flight path. None of it touches the flight: the fuse is the timer, with
    // an escalating warning beep as it runs down.
    private const int CellCount = 4;
    private const float CellFullVolts = 4.14f;
    private const float CellEmptyVolts = 3.3f;
    private const float CellDrainPerSecond = 0.045f;
    private const float CellSagPerThrottle = 0.0022f;
    private const float NoiseFrameSeconds = 0.04f;
    private const float FuseWarnSeconds = 3f;
    private const float FuseBeepStartSeconds = 5f;
    private const float ArmedSeconds = 1.4f;
    // The goggles start recording a moment before launch, as a pilot starts the recorder first.
    private const float RecordingLeadSeconds = 3f;
    private const float MarkHalfSizeMetres = 1.4f;
    private const float MinBarWidth = 150f;

    // The display's grid on a 16:9 fibre-optic picture is 1280 by 720. Its horizon line is one
    // short stroke in each of the cells either side of the crosshair, travels three rows at most,
    // and steps by a ninth of a row, the line glyph's resolution.
    private const float FeedWidth = 1280f;
    private const float FeedCentreX = 640f;
    private const float FeedCentreY = 360f;
    private const float GridCellWidth = 32f;
    private static readonly int[] HorizonCells = { -4, -3, -2, 2, 3, 4 };
    private const float HorizonTravel = 135f;
    private const float HorizonStep = 5f;
    // Display units per unit of a view angle's tangent, from the camera's vertical field of view.
    private static readonly float HorizonFocal = FeedCentreY / MathF.Tan(FpvFov * 0.5f * MathF.PI / 180f);

    // A small wide-angle camera's barrel bend, through the renderer's own lens distortion. Its scale
    // keeps the picture's corners inside what the camera drew.
    private const float LensIntensity = 0.75f;
    private const float LensScale = 1.28f;
    // HDRP's PrepareLensDistortionParameters, for a positive intensity.
    private static readonly float LensTheta = MathF.Min(160f, 1.6f * MathF.Max(LensIntensity * 100f, 1f)) * MathF.PI / 180f;
    private static readonly float LensSigma = 2f * MathF.Tan(LensTheta * 0.5f);
    private static readonly NVector2 ScreenMiddle = new(0.5f, 0.5f);

    internal static FalconerFpvStrikeSystem Instance { get; private set; }

    private bool _active;
    private bool _detonated;
    private Actor _owner;
    private Skill _skill;
    // Flight state is kept in System.Numerics, since Unity's vector maths is a native call from mod
    // code, and is handed to Unity only where a transform, raycast or damage call needs it.
    private NVector3 _launchOrigin;
    private NVector3 _pos;
    private float _yaw;
    private float _pitch;
    private float _roll;
    private float _speed;
    private float _verticalSpeed;
    private NVector3 _velocity;
    private float _yawRate;
    private float _pitchRate;
    private float _elapsed;
    private float _impactHoldLeft;
    private bool _viewportDragging;
    private bool _tickErrorLogged;

    private FalconerTakeover _takeover;
    private Camera _camera;
    private SkillTemplate _markTemplate;
    private readonly Dictionary<IntPtr, List<(Renderer Renderer, string Name)>> _hullRenderers = new();

    // HDRP volume applying White-Hot IR optics and disabling DepthOfField and Fog during FPV flight.
    private GameObject _volumeGo;
    private Volume _volume;
    private Texture3D _whotLut;

    private VisualElement _overlay;
    private VisualElement _canvas;
    private VisualElement _feed;
    private VisualElement _osd;
    private VisualElement _goggles;
    private VisualElement _noise;
    private VisualElement _marksLayer;
    private VisualElement _barLeft;
    private VisualElement _barRight;
    private VisualElement _strip;
    private VisualElement _legend;
    private VisualElement _buttons;
    private VisualElement _batteryIcon;
    private VisualElement _homeArrow;
    private VisualElement _timerRow;
    private Label _voltLabel;
    private Label _altLabel;
    private Label _linkLabel;
    private Label _dbmLabel;
    private Label _speedLabel;
    private Label _throttleLabel;
    private Label _homeLabel;
    private Label _timerLabel;
    private Label _warningLabel;
    private Label _recLabel;
    private readonly VisualElement[] _horizon = new VisualElement[HorizonCells.Length];
    private readonly int[] _horizonTop = new int[HorizonCells.Length];
    private readonly List<FalconerHud.CornerBox> _marks = new();
    private float _canvasWidth;
    private float _canvasScale;
    private float _feedLeft;
    private float _batteryShown = -1f;
    private float _wirePaidOut;
    private float _nextBeepAt;
    private bool _noiseShown;
    private Texture2D _staticTex;
    private Color32[] _staticPixels;
    private uint _staticSeed = 0x9E3779B9u;
    private float _nextStaticFrame;
    private GameObject _beepHost;
    private AudioSource _beepSource;
    private AudioClip _beepClip;
    private bool _beepClipFailed;

    private static bool _driverRegistered;
    private GameObject _driver;
    private bool _driverFailed;

    public override void OnInit()
    {
        Instance = this;
        _takeover = new FalconerTakeover(Context.Log, "falconer fpv");
        Context.Patches.Prefix("Il2CppMenace.States.TacticalState", "TrySelectSkill", OnTrySelectSkill);
        // The pause menu opening by any other way (the window losing focus) ends the flight first.
        Context.Patches.Prefix("Il2CppMenace.UI.UIManager", "OpenScreen", OnOpenScreen);
        // Prevent Auto End Turn (or stray turn-end calls) from ending Falconer's turn while an FPV
        // flight or UAV camera feed takeover is still active.
        Context.Patches.Prefix("Il2CppMenace.States.TacticalState", "EndTurn", OnTacticalEndTurn);
        Context.Patches.Prefix("Il2CppMenace.Tactical.Actor", "SetTurnDone", OnActorSetTurnDone);
    }

    private static void OnTacticalEndTurn(PatchInfo info)
    {
        if (FalconerTakeover.AnyHeld)
            info.Skip = true;
    }

    private static void OnActorSetTurnDone(PatchInfo info)
    {
        if (!FalconerTakeover.AnyHeld)
            return;
        if (info.Args is { Count: > 0 } && info.Args[0] is bool done && !done)
            return;
        var actor = (info.Instance as Il2CppObjectBase)?.TryCast<Actor>();
        if (FalconerTakeover.IsTurnHeldFor(actor))
            info.Skip = true;
    }

    public override void OnSceneLoaded(int buildIndex, string sceneName) => Close();

    public override void OnUnload()
    {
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
        if (_beepClip != null)
        {
            UnityEngine.Object.Destroy(_beepClip);
            _beepClip = null;
        }
        if (_beepHost != null)
        {
            UnityEngine.Object.Destroy(_beepHost);
            _beepHost = null;
            _beepSource = null;
        }
        if (_driver != null)
        {
            UnityEngine.Object.Destroy(_driver);
            _driver = null;
        }
        if (Instance == this)
            Instance = null;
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

            if (_active || !skill.IsUsable() || !skill.IsAffordable())
                return;

            var actor = skill.GetEntity()?.TryCast<Actor>() ?? skill.GetActor();
            var tile = actor?.GetTile();
            if (actor == null || !actor.IsAlive() || tile == null || actor.GetSkills()?.IsBusy() == true)
                return;

            TacticalState.Get()?.CancelCurrentAction();
            if (!Launch(actor, skill))
                return;

            // The flight is the skill's use, paid once the view is up. Direct Strike's automatic
            // launch draws on the same pool.
            var apCost = skill.GetActionPointCost();
            if (apCost > 0)
                actor.SetActionPoints(Math.Max(0, actor.GetActionPoints() - apCost));
            skill.SetUses(Math.Max(0, skill.GetUses() - 1));
            AmmoSwapSystem.SyncGroup(skill);
            AmmoSwapSystem.RecordManualUse(actor, skill, tile);
            AmmoSwapSystem.Bar()?.UpdateSkills();
        }
        catch (Exception ex)
        {
            Context.Log.Warn($"falconer fpv: skill launch failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private bool Launch(Actor owner, Skill skill)
    {
        var tile = owner?.GetTile();
        if (tile == null || !_takeover.Begin(owner, FpvFarClip, owner, skill))
            return false;
        try
        {
            EnsureDriver();
            _owner = owner;
            _skill = skill;
            _camera = _takeover.Camera;
            _camera.nearClipPlane = FpvNearClip;
            _camera.farClipPlane = _takeover.FarClip(FpvFarClip);
            _camera.fieldOfView = FpvFov;
            _viewportDragging = false;

            var element = owner.GetElement(0);
            var fwd = element != null ? element.transform.forward : _camera.transform.forward;
            _yaw = fwd.x * fwd.x + fwd.z * fwd.z > 0.000001f ? MathF.Atan2(fwd.x, fwd.z) / DegToRad : _camera.transform.eulerAngles.y;
            if (_yaw < 0f)
                _yaw += 360f;
            var yawRad = _yaw * DegToRad;
            var fwdHoriz = new NVector3(MathF.Sin(yawRad), 0f, MathF.Cos(yawRad));
            // Launch clear ahead of Falconer's tile so the wide-angle camera never frames the crew
            // or grounded drone model below, stopping short if a solid wall sits directly in front.
            var baseOrigin = N(tile.GetPos()) + NVector3.UnitY * LaunchHeightAboveTile;
            var forwardClear = LaunchForwardOffset;
            if (FindSolidWorldHit(U(baseOrigin), U(fwdHoriz), LaunchForwardOffset, out var wallHit, out _))
                forwardClear = MathF.Max(0f, NVector3.Distance(baseOrigin, N(wallHit)) - 0.5f);
            _launchOrigin = baseOrigin + fwdHoriz * forwardClear;
            _pos = _launchOrigin;
            _pitch = -8f;
            _roll = 0f;
            _speed = 0f;
            _verticalSpeed = 0f;
            _velocity = NVector3.Zero;
            _yawRate = 0f;
            _pitchRate = 0f;
            _elapsed = 0f;
            _wirePaidOut = 0f;
            _nextBeepAt = 0f;
            _detonated = false;
            _tickErrorLogged = false;
            _impactHoldLeft = 0f;

            EnsureOpticsVolume();
            BuildOverlay();

            _active = true;
            Sound.Click();
            FalconerPayloadSystem.PlayDroneLaunch(U(_launchOrigin));
            ApplyCameraTransform();
            UpdateOsd();

            Context.Log.Debug($"falconer fpv: launched hover at ({_pos.X:0.0}, {_pos.Y:0.0}, {_pos.Z:0.0}), yaw={_yaw:0}");
            return true;
        }
        catch (Exception ex)
        {
            Context.Log.Warn($"falconer fpv: launch failed: {ex.GetType().Name}: {ex.Message}");
            Close();
            return false;
        }
    }

    private void Close()
    {
        _active = false;
        _detonated = false;
        _viewportDragging = false;
        _owner = null;
        _skill = null;
        if (_overlay != null)
        {
            _overlay.RemoveFromHierarchy();
            _overlay = null;
        }
        _noise = null;
        _marksLayer = null;
        _marks.Clear();
        _canvasWidth = 0f;
        _canvasScale = 0f;
        _batteryShown = -1f;
        _wirePaidOut = 0f;
        _nextBeepAt = 0f;
        _noiseShown = false;
        _hullRenderers.Clear();
        _markTemplate = null;

        if (_volumeGo != null)
        {
            FalconerTakeover.DestroyVolume(_volumeGo, _volume);
            _volumeGo = null;
            _volume = null;
        }

        _takeover?.End();
        _camera = null;
    }

    private void OnOpenScreen(PatchInfo info)
    {
        if (_active && info.Args is { Count: > 0 } && info.Args[0] as string == TitleUIScreen.PREFAB_NAME)
            Close();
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
            _volume.sharedProfile = profile;

            var dof = FalconerTakeover.AddVolumeComponent<DepthOfField>(profile);
            dof.focusMode.Override(DepthOfFieldMode.Off);

            var fog = FalconerTakeover.AddVolumeComponent<Fog>(profile);
            if (fog != null)
            {
                fog.enabled.Override(false);
                fog.enableVolumetricFog.Override(false);
            }

            var tonemapping = FalconerTakeover.AddVolumeComponent<Tonemapping>(profile);
            var exposure = FalconerTakeover.AddVolumeComponent<Exposure>(profile);
            var colorAdjust = FalconerTakeover.AddVolumeComponent<ColorAdjustments>(profile);
            var vignette = FalconerTakeover.AddVolumeComponent<Vignette>(profile);
            var lens = FalconerTakeover.AddVolumeComponent<LensDistortion>(profile);
            if (lens != null)
            {
                lens.intensity.Override(LensIntensity);
                lens.scale.Override(LensScale);
                lens.center.Override(new Vector2(0.5f, 0.5f));
                lens.xMultiplier.Override(1f);
                lens.yMultiplier.Override(1f);
            }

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
        }
        catch (Exception ex)
        {
            Context.Log.Warn($"falconer fpv: IR optics volume setup failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    // A frame that throws ends the flight, so a fault never leaves the screen held.
    internal void Tick()
    {
        if (!_active)
            return;
        try
        {
            Step();
        }
        catch (Exception ex)
        {
            LogTickErrorOnce("frame", ex);
            Close();
        }
    }

    private void Step()
    {
        if (_camera == null)
        {
            Close();
            return;
        }

        _takeover.Reassert();

        var dt = MathF.Min(0.05f, Time.unscaledDeltaTime);

        if (_detonated)
        {
            UpdateSignalLossStatic();
            _impactHoldLeft -= dt;
            if (_impactHoldLeft <= 0f || VanillaBinds.WasReleased(KeyBindPlayerSetting.Back))
                Close();
            return;
        }

        _elapsed += dt;
        if (VanillaBinds.WasReleased(KeyBindPlayerSetting.Back))
        {
            TriggerAbortOrDetonate();
            return;
        }

        if (KeyBinding.WasPressedThisFrame(DetonateKey))
        {
            DetonateAt(U(_pos), U(ComputeForward()), directTarget: null);
            return;
        }

        if (_elapsed >= FuseSeconds)
        {
            DetonateAt(U(_pos), U(ComputeForward()), directTarget: null);
            return;
        }

        UpdateFlightControls(dt);
        try { StepFlightAndCollide(dt); }
        catch (Exception ex) { LogTickErrorOnce("step", ex); }
        ApplyCameraTransform();
        UpdateOsd();
    }

    private void TriggerAbortOrDetonate()
    {
        if (_detonated)
        {
            Close();
            return;
        }
        DetonateAt(U(_pos), U(ComputeForward()), directTarget: null);
    }

    private void UpdateFlightControls(float dt)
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

        yawDelta += VanillaBinds.Axis(KeyBindPlayerSetting.CamPanLeft, KeyBindPlayerSetting.CamPanRight) * KeyTurnSpeed * dt;
        // Rotate Left (E by default) lifts the nose.
        pitchDelta += VanillaBinds.Axis(KeyBindPlayerSetting.CamRotateRight, KeyBindPlayerSetting.CamRotateLeft) * KeyTurnSpeed * 0.75f * dt;

        var throttle = VanillaBinds.Axis(KeyBindPlayerSetting.CamPanDown, KeyBindPlayerSetting.CamPanUp);
        if (throttle > 0f)
            _speed = Math.Clamp(_speed + ThrottleAccel * dt, 0f, MaxSpeed);
        else if (throttle < 0f)
            _speed = Math.Clamp(_speed - ThrottleAccel * 1.25f * dt, 0f, MaxSpeed);

        _verticalSpeed = 0f;
        if (KeyBinding.IsPressed(ClimbKey))
            _verticalSpeed += ClimbSpeed;
        if (KeyBinding.IsPressed(DescendKey) || KeyBinding.IsPressed(DescendAltKey))
            _verticalSpeed -= ClimbSpeed * 0.8f;

        _speed = Math.Clamp(_speed + MouseWheel.Notches() * ThrottlePerNotch, 0f, MaxSpeed);

        var safeDt = MathF.Max(dt, 0.0001f);
        var desiredYawRate = yawDelta / safeDt;
        var desiredPitchRate = pitchDelta / safeDt;
        var rotBlend = 1f - MathF.Exp(-AngularInertia * safeDt);
        _yawRate = Lerp(_yawRate, desiredYawRate, rotBlend);
        _pitchRate = Lerp(_pitchRate, desiredPitchRate, rotBlend);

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
        var right = NVector3.Cross(NVector3.UnitY, fwd);
        if (right.LengthSquared() > 0.0001f)
            right = NVector3.Normalize(right);
        var lateralSlip = NVector3.Dot(_velocity, right);
        var targetRoll = Math.Clamp(-_yawRate * 0.16f - lateralSlip * 1.15f, -26f, 26f);
        _roll = Lerp(_roll, targetRoll, Math.Clamp(dt * 7.5f, 0f, 1f));
    }

    private NVector3 ComputeForward()
    {
        var pitchRad = -_pitch * DegToRad;
        var yawRad = _yaw * DegToRad;
        var q = NQuaternion.CreateFromAxisAngle(NVector3.UnitY, yawRad)
              * NQuaternion.CreateFromAxisAngle(NVector3.UnitX, pitchRad);
        return NVector3.Normalize(NVector3.Transform(NVector3.UnitZ, q));
    }

    private static float Lerp(float a, float b, float t) => a + (b - a) * t;

    private static NVector3 N(Vector3 v) => new(v.x, v.y, v.z);

    private static Vector3 U(NVector3 v) => new(v.X, v.Y, v.Z);

    private void StepFlightAndCollide(float dt)
    {
        var fwd = ComputeForward();
        var desiredVel = fwd * _speed + NVector3.UnitY * _verticalSpeed;

        // Decompose velocity error into nose-aligned thrust vs sideways drift so turning at speed
        // produces realistic quadcopter lateral slide while rotor/air drag bleeds off the slip.
        var fwdSpeedCur = NVector3.Dot(_velocity, fwd);
        var fwdSpeedDes = NVector3.Dot(desiredVel, fwd);
        var fwdComp = fwd * Lerp(fwdSpeedCur, fwdSpeedDes, 1f - MathF.Exp(-ForwardThrustResponse * dt));

        var curOrth = _velocity - fwd * fwdSpeedCur;
        var desOrth = desiredVel - fwd * fwdSpeedDes;
        var curLat = new NVector3(curOrth.X, 0f, curOrth.Z);
        var desLat = new NVector3(desOrth.X, 0f, desOrth.Z);

        var latComp = NVector3.Lerp(curLat, desLat, 1f - MathF.Exp(-LateralDriftDrag * dt));
        var vertComp = Lerp(curOrth.Y, desOrth.Y, 1f - MathF.Exp(-VerticalThrustResponse * dt));

        _velocity = fwdComp + latComp + NVector3.UnitY * vertComp;
        var speedMag = _velocity.Length();
        if (speedMag > 0.01f)
            _velocity *= MathF.Max(0f, 1f - QuadraticAirDrag * speedMag * dt);

        var stepDist = _velocity.Length() * dt;
        if (stepDist <= 0.001f)
            return;

        var dir = NVector3.Normalize(_velocity);
        var nextPos = _pos + _velocity * dt;
        var origin = U(_pos);
        var udir = U(dir);

        // A hostile's hull and solid scenery are both tested along the step, and the nearer one
        // stops the drone, so a target standing behind a wall is never struck through it.
        var boundsHit = FindHostileBoundsHit(origin, udir, stepDist, out var boundsImpactPoint, out var hitMeshInfo);
        var worldHit = FindSolidWorldHit(origin, udir, stepDist, out var worldHitPoint, out var worldHitName);
        if (boundsHit != null && (!worldHit || NVector3.DistanceSquared(N(boundsImpactPoint), _pos) <= NVector3.DistanceSquared(N(worldHitPoint), _pos)))
        {
            _pos = N(boundsImpactPoint);
            Context.Log.Debug($"falconer fpv: mesh hit {hitMeshInfo} at ({boundsImpactPoint.x:0.0},{boundsImpactPoint.y:0.0},{boundsImpactPoint.z:0.0})");
            DetonateAt(boundsImpactPoint, udir, boundsHit);
            return;
        }

        if (worldHit)
        {
            _pos = N(worldHitPoint);
            var hitBuilding = FindOccupiedBuildingAt(worldHitPoint, udir);
            Context.Log.Debug($"falconer fpv: world hit '{worldHitName}' at ({worldHitPoint.x:0.0},{worldHitPoint.y:0.0},{worldHitPoint.z:0.0}) building={hitBuilding != null}");
            if (hitBuilding != null)
                DetonateOnStructure(worldHitPoint, udir, hitBuilding);
            else
                DetonateAt(worldHitPoint, udir, FindActorNear(worldHitPoint, 2.5f));
            return;
        }

        var map = TacticalManager.Get()?.GetMap();
        var groundY = map != null ? map.GetElevation(U(nextPos), false) : _launchOrigin.Y - LaunchHeightAboveTile;
        if (nextPos.Y <= groundY + 0.25f)
        {
            nextPos.Y = groundY + 0.25f;
            _pos = nextPos;
            var ground = U(_pos);
            DetonateAt(ground, udir, FindActorNear(ground, 2.5f));
            return;
        }

        _pos = nextPos;
        _wirePaidOut += stepDist;
    }

    // Solid scenery only: buildings, walls and rocks. Trigger volumes, unit click boxes (hulls are
    // tested separately) and invisible line-of-sight blockers are passed through, and the ray is cast
    // again from beyond them, since Physics.Raycast reports only the first collider it meets.
    private bool FindSolidWorldHit(Vector3 origin, Vector3 dir, float stepDist, out Vector3 hitPoint, out string hitName)
    {
        hitPoint = origin + dir * stepDist;
        hitName = null;
        try
        {
            var from = origin;
            var remaining = stepDist + ProbeRadius;
            for (var pass = 0; pass < 4 && remaining > 0f; pass++)
            {
                if (!Physics.Raycast(new Ray(from, dir), out var h, remaining))
                    return false;
                var col = h.collider;
                if (col != null && !col.isTrigger && col.GetComponentInParent(Il2CppType.Of<Element>()) == null
                    && (col.GetComponent(Il2CppType.Of<MeshRenderer>()) != null || col.GetComponentInChildren(Il2CppType.Of<MeshRenderer>(), false) != null))
                {
                    hitPoint = h.point;
                    hitName = col.gameObject.name;
                    return true;
                }
                remaining -= h.distance + 0.01f;
                from = h.point + dir * 0.01f;
            }
            return false;
        }
        catch (Exception ex)
        {
            LogTickErrorOnce("world hit", ex);
            return false;
        }
    }

    private void LogTickErrorOnce(string stage, Exception ex)
    {
        if (_tickErrorLogged)
            return;
        _tickErrorLogged = true;
        Context.Log.Warn($"falconer fpv: {stage} error: {ex.GetType().Name}: {ex.Message}");
    }

    private Actor FindHostileBoundsHit(Vector3 origin, Vector3 dir, float stepDist, out Vector3 impactPoint, out string hitInfo)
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
                if (!FalconerTakeover.IsTarget(_owner, enemy))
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
                    foreach (var (rend, rName) in HullRenderers(elem))
                    {
                        if (rend == null || !rend.enabled || rend.forceRenderingOff || !rend.gameObject.activeInHierarchy)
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

    // An element's body and hull meshes, found once per flight: the search walks every child, and
    // which meshes an element has does not change in the seconds the drone flies. Particle, trail
    // and sprite renderers and named effect meshes are left out.
    private List<(Renderer Renderer, string Name)> HullRenderers(Element element)
    {
        if (_hullRenderers.TryGetValue(element.Pointer, out var cached))
            return cached;
        var found = new List<(Renderer, string)>();
        var renderers = element.GetComponentsInChildren(Il2CppType.Of<Renderer>(), true);
        for (var r = 0; renderers != null && r < renderers.Length; r++)
        {
            var rend = renderers[r]?.TryCast<Renderer>();
            if (rend == null || rend.TryCast<MeshRenderer>() == null && rend.TryCast<SkinnedMeshRenderer>() == null)
                continue;
            var name = rend.gameObject.name ?? string.Empty;
            if (!IsAuxiliaryMeshName(name))
                found.Add((rend, name));
        }
        _hullRenderers[element.Pointer] = found;
        return found;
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

    private Actor FindActorNear(Vector3 point, float radius)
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
                if (!FalconerTakeover.IsTarget(_owner, enemy))
                    continue;
                var tile = enemy.GetTile();
                if (tile == null)
                    continue;
                var centre = tile.GetPos() + Vector3.up * 1.0f;
                var d2 = (centre - point).sqrMagnitude;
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

    // A hostile squad inside the building takes the hit. A building holding friendly or bystander
    // troops is spared and only the blast reaches outside it. An empty building takes the hit
    // itself. The blast reaches whoever stands beside the wall either way.
    private void DetonateOnStructure(Vector3 point, Vector3 flightDir, Structure structure)
    {
        var occupant = structure.GetContainedEntity()?.TryCast<Actor>();
        if (occupant != null && occupant.IsAlive())
        {
            if (Pierce.IsHostileTo(_owner, occupant))
                Detonate(point, flightDir, occupant, splash: false);
            else
                Detonate(point, flightDir, null, splash: true);
            return;
        }
        if (_detonated)
            return;
        BeginDetonation(point);
        try
        {
            var targetTile = structure.GetTile();
            var info = new DamageInfo();
            if (_skill != null && targetTile != null)
            {
                try { _skill.FillDamageInfo(info, _owner?.GetTile() ?? targetTile, targetTile, false); }
                catch (Exception ex) { LogTickErrorOnce("structure damage info", ex); }
            }
            if (info.Damage <= 0)
                info.Damage = DirectDamage;
            if (info.ArmorPenetration <= 0)
                info.ArmorPenetration = DirectArmourPen;
            if (info.ArmorDamage <= 0)
                info.ArmorDamage = DirectArmourDamage;

            info.TargetTile = targetTile;
            info.ImpactPoint = point;
            info.ArmorDirection = ArmorDirection.Front;
            info.ElementsHit = 3;
            info.DamageVisualizationType = DamageVisualizationType.Bullet;
            info.IsAbleToPenetrate = true;
            info.IsAbleToInflictDefects = true;

            structure.OnDamageReceived(_owner, _skill, info);
            ApplySplash(point, flightDir);
            Context.Log.Debug($"falconer fpv: structure hit '{structure.GetTemplate()?.GetID()}' (dmg={info.Damage}, pen={info.ArmorPenetration})");
        }
        catch (Exception ex)
        {
            Context.Log.Warn($"falconer fpv: structure detonation failed: {ex.GetType().Name}: {ex.Message}");
        }
        ShowSignalLost();
    }

    private void BeginDetonation(Vector3 point)
    {
        _detonated = true;
        _impactHoldLeft = PostImpactHoldSeconds;
        _speed = 0f;
        _velocity = NVector3.Zero;
        var template = _skill?.GetTemplate()?.TryCast<SkillTemplate>();
        if (template?.DefaultImpactEffect != null)
        {
            var fx = UnityEngine.Object.Instantiate(template.DefaultImpactEffect, point, Quaternion.identity);
            if (fx != null)
                UnityEngine.Object.Destroy(fx, 5f);
        }
        FalconerPayloadSystem.PlayWarheadExplosion(point);
    }

    // The drone's picture and display go with it, and the goggles show snow under their own
    // channel and recording counter.
    private void ShowSignalLost()
    {
        if (_overlay == null)
            return;
        if (_osd != null)
            _osd.style.display = DisplayStyle.None;
        if (_marksLayer != null)
            _marksLayer.style.display = DisplayStyle.None;
        if (_strip != null)
            _strip.style.display = DisplayStyle.None;
        if (_goggles != null)
            _goggles.style.display = DisplayStyle.Flex;
        if (_recLabel != null)
            _recLabel.text = $"REC 00:{(int)(_elapsed + RecordingLeadSeconds):00}";
        _nextStaticFrame = 0f;
        UpdateSignalLossStatic();
    }

    private void DetonateAt(Vector3 point, Vector3 flightDir, Actor directTarget)
        => Detonate(point, flightDir, FalconerTakeover.IsTarget(_owner, directTarget) ? directTarget : null, splash: true);

    // Strikes target directly when there is one, else bursts as a near miss when splash is set.
    private void Detonate(Vector3 point, Vector3 flightDir, Actor directTarget, bool splash)
    {
        if (_detonated)
            return;
        BeginDetonation(point);
        try
        {
            if (directTarget != null)
            {
                var targetTile = directTarget.GetTile();
                var armourDir = ComputeArmorDirectionFromFlight(directTarget, flightDir);
                var topAttack = flightDir.y < -0.60f;
                if (topAttack && armourDir == ArmorDirection.Front)
                    armourDir = ArmorDirection.Side;

                var elemCount = directTarget.GetElements()?.Count ?? 1;
                var elementsHit = (byte)Math.Clamp(3, 1, Math.Max(1, elemCount));

                var info = new DamageInfo();
                if (_skill != null && targetTile != null)
                {
                    try { _skill.FillDamageInfo(info, _owner?.GetTile() ?? targetTile, targetTile, false); }
                    catch (Exception ex) { LogTickErrorOnce("direct damage info", ex); }
                }
                if (info.Damage <= 0)
                    info.Damage = DirectDamage;
                if (info.ArmorPenetration <= 0)
                    info.ArmorPenetration = DirectArmourPen;
                if (info.ArmorDamage <= 0)
                    info.ArmorDamage = DirectArmourDamage;

                info.TargetTile = targetTile;
                info.ImpactPoint = point;
                info.ArmorDirection = armourDir;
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
                    directTarget.ApplySuppression(DirectSuppression, true, _owner, _skill);

                Context.Log.Debug($"falconer fpv: direct hit on '{directTarget.GetTemplate()?.GetID()}' ({armourDir}, topAttack={topAttack}, tankbuster={tankbuster}, dmg={info.Damage}, pen={info.ArmorPenetration}, armorDmg={info.ArmorDamage}, elems={elementsHit})");
            }
            else if (splash)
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
        _staticTex.filterMode = FilterMode.Bilinear;
        _staticTex.wrapMode = TextureWrapMode.Clamp;
        _staticPixels = new Color32[StaticWidth * StaticHeight];
    }

    // Monochrome signal-loss static shown only after the fibre link is cut on impact or abort.
    private void UpdateSignalLossStatic()
    {
        if (_noise == null || _staticTex == null || _staticPixels == null)
            return;
        if (!_noiseShown)
        {
            _noiseShown = true;
            _noise.style.display = DisplayStyle.Flex;
        }
        if (Time.unscaledTime < _nextStaticFrame)
            return;
        _nextStaticFrame = Time.unscaledTime + NoiseFrameSeconds;

        var s = _staticSeed;
        // Two horizontal sync-tear bands that shift each frame.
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
                var n = (int)(s & 0xFFu);
                var v = (byte)(inBand ? Math.Min(255, (n >> 1) + 128) : Math.Max(0, n - scanDim));
                _staticPixels[idx++] = new Color32(v, v, v, 255);
            }
        }
        _staticSeed = s;
        _staticTex.SetPixels32(_staticPixels);
        _staticTex.Apply(false, false);
    }

    // Plays an escalating 2D countdown beep as the fuse approaches 0 s, giving audio feedback
    // alongside the blinking timer and FUSE LOW warning.
    private void TickFuseBeep(float rem, float now)
    {
        if (rem > FuseBeepStartSeconds || rem <= 0f || now < _nextBeepAt)
            return;

        float interval;
        float pitch;
        float volume;
        if (rem <= 1.2f)
        {
            interval = 0.18f;
            pitch = 1.32f;
            volume = 0.90f;
        }
        else if (rem <= FuseWarnSeconds)
        {
            interval = 0.40f;
            pitch = 1.15f;
            volume = 0.72f;
        }
        else
        {
            interval = 0.80f;
            pitch = 1.0f;
            volume = 0.55f;
        }
        _nextBeepAt = now + interval;
        PlayFuseBeep(pitch, volume);
    }

    private void PlayFuseBeep(float pitch, float volume)
    {
        try
        {
            if (!_beepClipFailed && _beepClip == null)
            {
                const int sampleRate = 22050;
                const int sampleCount = 1874; // ~85 ms piezo buzzer pip
                const float freq = 1650f;
                var data = new float[sampleCount];
                for (var i = 0; i < sampleCount; i++)
                {
                    var t = i / (float)sampleRate;
                    var env = MathF.Min(1f, MathF.Min(i / 88f, (sampleCount - 1 - i) / 264f));
                    var wave = MathF.Sin(2f * MathF.PI * freq * t)
                        + 0.35f * MathF.Sin(4f * MathF.PI * freq * t)
                        + 0.20f * MathF.Sin(6f * MathF.PI * freq * t);
                    data[i] = (wave / 1.55f) * 0.95f * env;
                }
                _beepClip = AudioClip.Create("FalconerFpvFuseBeep", sampleCount, 1, sampleRate, false);
                _beepClip.SetData(data, 0);
            }
            if (_beepClip != null)
            {
                if (_beepSource == null)
                {
                    _beepHost = new GameObject("WOMENACE.FalconerFpvBeep");
                    UnityEngine.Object.DontDestroyOnLoad(_beepHost);
                    _beepSource = _beepHost.AddComponent<AudioSource>();
                    _beepSource.playOnAwake = false;
                    _beepSource.spatialBlend = 0f;
                }
                _beepSource.pitch = pitch;
                _beepSource.PlayOneShot(_beepClip, volume);
                return;
            }
        }
        catch
        {
            _beepClipFailed = true;
        }
        Sound.Click();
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
                if (!FalconerTakeover.IsTarget(_owner, enemy))
                    continue;
                var tile = enemy.GetTile();
                if (tile == null)
                    continue;
                var centre = tile.GetPos() + Vector3.up * 0.9f;
                if ((centre - point).sqrMagnitude <= r2)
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
                ArmorPenetration = SplashArmourPen,
                ArmorDamage = SplashArmourDamage,
                ElementsHit = elementsHit,
                DamageVisualizationType = DamageVisualizationType.Bullet,
                IsAbleToPenetrate = true,
                IsAbleToInflictDefects = false,
            };
            enemy.OnDamageReceived(_owner, _skill, info);
            if (enemy.IsAlive())
                enemy.ApplySuppression(SplashSuppression, true, _owner, _skill);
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

        _camera.transform.SetPositionAndRotation(U(_pos), new Quaternion(q.X, q.Y, q.Z, q.W));
    }

    private void BuildOverlay()
    {
        var root = FalconerHud.Open(Context, "falconer/fpv", "falconer fpv");
        if (root == null)
            return;
        _overlay = root;
        _canvas = FalconerHud.Find(root, "wm-fpv-canvas");
        _feed = FalconerHud.Find(root, "wm-fpv-feed");
        _osd = FalconerHud.Find(root, "wm-fpv-osd");
        _goggles = FalconerHud.Find(root, "wm-fpv-goggles");
        _noise = FalconerHud.Find(root, "wm-fpv-noise");
        _marksLayer = FalconerHud.Find(root, "wm-fpv-marks");
        _barLeft = FalconerHud.Find(root, "wm-fpv-bar-left");
        _barRight = FalconerHud.Find(root, "wm-fpv-bar-right");
        _strip = FalconerHud.Find(root, "wm-fpv-strip");
        _legend = FalconerHud.Find(root, "wm-fpv-legend");
        _buttons = FalconerHud.Find(root, "wm-fpv-buttons");
        _timerRow = FalconerHud.Find(root, "wm-fpv-timer-row");
        _voltLabel = FalconerHud.Find<Label>(root, "wm-fpv-volt");
        _altLabel = FalconerHud.Find<Label>(root, "wm-fpv-alt");
        _linkLabel = FalconerHud.Find<Label>(root, "wm-fpv-lq");
        _dbmLabel = FalconerHud.Find<Label>(root, "wm-fpv-dbm");
        _speedLabel = FalconerHud.Find<Label>(root, "wm-fpv-speed");
        _throttleLabel = FalconerHud.Find<Label>(root, "wm-fpv-throttle");
        _homeLabel = FalconerHud.Find<Label>(root, "wm-fpv-home");
        _timerLabel = FalconerHud.Find<Label>(root, "wm-fpv-timer");
        _warningLabel = FalconerHud.Find<Label>(root, "wm-fpv-warning");
        _recLabel = FalconerHud.Find<Label>(root, "wm-fpv-rec");
        for (var i = 0; i < _horizon.Length; i++)
        {
            _horizon[i] = FalconerHud.Find(root, $"wm-fpv-ahi-{i}");
            _horizonTop[i] = int.MinValue;
            if (_horizon[i] != null)
                _horizon[i].style.left = FeedCentreX + HorizonCells[i] * GridCellWidth - 11f;
        }

        _batteryIcon = FalconerHud.Find(root, "wm-fpv-battery");
        FalconerOsdIcons.Battery(_batteryIcon, () => _batteryShown);
        FalconerOsdIcons.Altitude(FalconerHud.Find(root, "wm-fpv-altitude"));
        _homeArrow = FalconerHud.Find(root, "wm-fpv-home-arrow");
        FalconerOsdIcons.Arrow(_homeArrow);
        FalconerOsdIcons.Stopwatch(FalconerHud.Find(root, "wm-fpv-stopwatch"));

        // Hidden until the first layout pass has sized it, so it never shows at the wrong size.
        if (_canvas != null)
            _canvas.style.visibility = Visibility.Hidden;
        if (_goggles != null)
            _goggles.style.display = DisplayStyle.None;
        EnsureStaticTexture();
        if (_noise != null)
        {
            _noise.style.backgroundImage = Background.FromTexture2D(_staticTex);
            _noise.style.display = DisplayStyle.None;
        }

        FalconerHud.OnDrag(FalconerHud.Find(root, "wm-fpv-catcher"), dragging => _viewportDragging = dragging);
        // Key names are read when the view opens, so a rebind or another layout shows its own keys.
        var wheel = Locale.Text("WOMENACE::ui/falconer/wheel", "WHEEL");
        var drag = Locale.Text("WOMENACE::ui/falconer/drag", "DRAG");
        FalconerHud.SetText(root, "wm-fpv-keys-turn",
            $"{VanillaBinds.Label(KeyBindPlayerSetting.CamPanLeft, KeyBindPlayerSetting.CamPanRight)} / {drag}");
        FalconerHud.SetText(root, "wm-fpv-keys-nose",
            VanillaBinds.Label(KeyBindPlayerSetting.CamRotateLeft, KeyBindPlayerSetting.CamRotateRight));
        FalconerHud.SetText(root, "wm-fpv-keys-throttle",
            $"{VanillaBinds.Label(KeyBindPlayerSetting.CamPanUp, KeyBindPlayerSetting.CamPanDown)} / {wheel}");
        FalconerHud.SetText(root, "wm-fpv-keys-climb", VanillaBinds.Label(ClimbKey));
        FalconerHud.SetText(root, "wm-fpv-keys-descend", $"{VanillaBinds.Label(DescendKey)} / {VanillaBinds.Label(DescendAltKey)}");
        FalconerHud.SetText(root, "wm-fpv-detonate-key", VanillaBinds.Label(DetonateKey));
        FalconerHud.SetText(root, "wm-fpv-abort-key", VanillaBinds.Label(KeyBindPlayerSetting.Back));
        FalconerHud.OnClick(root, "wm-fpv-detonate", () => DetonateAt(U(_pos), U(ComputeForward()), null));
        FalconerHud.OnClick(root, "wm-fpv-abort", TriggerAbortOrDetonate);
    }

    // The 16:9 fibre-optic picture centred on the canvas. On standard 16:9 screens it fills the
    // viewport and the controls sit along the bottom strip. On ultrawide screens black side bars
    // flank the 16:9 picture and hold the controls when wide enough.
    private void FitCanvas()
    {
        if (!FalconerHud.Fit(_overlay, _canvas, ref _canvasWidth, ref _canvasScale))
            return;
        _feedLeft = (_canvasWidth - FeedWidth) * 0.5f;
        var side = MathF.Max(0f, _feedLeft);
        if (_feed != null)
            _feed.style.left = _feedLeft;
        if (_barLeft != null)
            _barLeft.style.width = side;
        if (_barRight != null)
            _barRight.style.width = side;
        var roomy = side >= MinBarWidth;
        if (_strip != null)
            _strip.style.display = roomy ? DisplayStyle.None : DisplayStyle.Flex;
        FalconerHud.MoveTo(_legend, roomy ? _barLeft : _strip);
        FalconerHud.MoveTo(_buttons, roomy ? _barRight : _strip);
        _legend?.EnableInClassList("wm-fc-inline", !roomy);
        _buttons?.EnableInClassList("wm-fc-inline", !roomy);
        if (_canvas != null)
            _canvas.style.visibility = Visibility.Visible;
    }

    private void UpdateOsd()
    {
        if (_overlay == null)
            return;
        FitCanvas();

        var now = Time.unscaledTime;
        var rem = MathF.Max(0f, FuseSeconds - _elapsed);
        var map = TacticalManager.Get()?.GetMap();
        var groundY = map != null ? map.GetElevation(U(_pos), false) : _launchOrigin.Y - LaunchHeightAboveTile;
        var agl = MathF.Max(0f, _pos.Y - groundY);
        var toHome = _launchOrigin - _pos;
        var range = toHome.Length();
        var throttle = (int)MathF.Round(Math.Clamp(_speed / MaxSpeed, 0f, 1f) * 100f);
        var cell = CellFullVolts - _elapsed * CellDrainPerSecond - throttle * CellSagPerThrottle;

        SetText(_voltLabel, $"{cell * CellCount:0.0}<size=60%>V</size>");
        SetText(_altLabel, $"{agl:0}<size=60%>M</size>");
        SetText(_linkLabel, "<size=60%>OPT</size> OK");
        SetText(_dbmLabel, $"<size=60%>WIRE</size> {_wirePaidOut:0}<size=60%>M</size>");
        SetText(_speedLabel, $"{_velocity.Length() * 3.6f:0}<size=60%>KMH</size>");
        SetText(_throttleLabel, $"<size=60%>THR</size>{throttle}");
        SetText(_homeLabel, $"{range:0}<size=60%>M</size>");
        SetText(_timerLabel, $"00:{rem:00.0}");

        var battery = MathF.Round(Math.Clamp((cell - CellEmptyVolts) / (CellFullVolts - CellEmptyVolts), 0f, 1f) * 10f) / 10f;
        if (battery != _batteryShown)
        {
            _batteryShown = battery;
            _batteryIcon?.MarkDirtyRepaint();
        }
        if (_homeArrow != null && range > 0.5f)
        {
            var bearing = MathF.Atan2(toHome.X, toHome.Z) / DegToRad;
            _homeArrow.style.rotate = new Rotate(new Angle(bearing - _yaw, AngleUnit.Degree));
        }
        if (_timerRow != null)
            _timerRow.style.visibility = rem > FuseWarnSeconds || (int)(now * 4f) % 2 == 0 ? Visibility.Visible : Visibility.Hidden;
        var warning = _elapsed < ArmedSeconds ? "ARMED"
            : rem <= FuseWarnSeconds && (int)(now * 3f) % 2 == 0 ? "FUSE LOW"
            : "";
        SetText(_warningLabel, warning);
        TickFuseBeep(rem, now);

        // The horizon line sits where the true horizon is: below the crosshair with the nose up,
        // tilted against the roll.
        var offset = Math.Clamp(MathF.Tan(_pitch * DegToRad) * HorizonFocal, -HorizonTravel, HorizonTravel);
        var slope = MathF.Tan(_roll * DegToRad);
        for (var i = 0; i < _horizon.Length; i++)
        {
            if (_horizon[i] == null)
                continue;
            var y = FeedCentreY + offset + slope * HorizonCells[i] * GridCellWidth;
            var top = (int)(MathF.Round(y / HorizonStep) * HorizonStep) - 4;
            if (top == _horizonTop[i])
                continue;
            _horizonTop[i] = top;
            _horizon[i].style.top = top;
        }

        UpdateMarkedTargetBoxes();
    }

    private static void SetText(Label label, string text)
    {
        if (label != null)
            label.text = text;
    }

    // Four corner strokes round each target the UAV marked, sized by its distance.
    private void UpdateMarkedTargetBoxes()
    {
        if (_marksLayer == null || _camera == null)
            return;

        var markTemplate = _markTemplate ??= Templates.ById<SkillTemplate>(MarkEffectId);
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
                    var tilePos = tile.GetPos();
                    var screen = _camera.WorldToScreenPoint(new Vector3(tilePos.x, tilePos.y + 1.1f, tilePos.z));
                    if (screen.z <= 0.1f)
                        continue;
                    var size = new NVector2(Screen.width, Screen.height);
                    var shown = ThroughLens(new NVector2(screen.x, screen.y) / size) * size;
                    if (!FalconerHud.ScreenToCanvas(_overlay, _canvasScale, shown.X, shown.Y, out var x, out var y))
                        continue;
                    var half = Math.Clamp(MarkHalfSizeMetres * HorizonFocal / screen.z, 16f, 150f);
                    var box = BorrowMark(used++);
                    box.Place(x - _feedLeft, y, half, half, MathF.Max(8f, half * 0.45f), 7f);
                    box.Show(true);
                }
            }
        }

        for (var i = used; i < _marks.Count; i++)
            _marks[i].Show(false);
    }

    // Where the lens shows a point of the camera's picture, both as fractions of the screen. The
    // renderer samples outwards by tan(radius * theta) / sigma. Its analytic inverse keeps
    // markers aligned even at the edges, where iteration becomes unstable with a strong bend.
    private static NVector2 ThroughLens(NVector2 picture)
    {
        var offset = picture - ScreenMiddle;
        var r = offset.Length();
        var stretch = r < 1e-5f ? LensScale * LensSigma / LensTheta
            : LensScale * MathF.Atan(r * LensSigma) / (r * LensTheta);
        return ScreenMiddle + offset * stretch;
    }

    private FalconerHud.CornerBox BorrowMark(int index)
    {
        while (_marks.Count <= index)
            _marks.Add(new FalconerHud.CornerBox(_marksLayer, "wm-osd-bar"));
        return _marks[index];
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

    public void LateUpdate() => FalconerFpvStrikeSystem.Instance?.Tick();
}
