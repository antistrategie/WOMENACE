using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.Injection;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppMenace;
using Il2CppMenace.PlayerSettings;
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
using Visibility = UnityEngine.UIElements.Visibility;

namespace WOMENACE.Code;

// Standalone EO/IR/NVG gimbal camera feed for Team Falconer's high-altitude UAV.
//
// The gimbal camera's symbology (UI/falconer/uav.uxml) sits in PermanentUILayers.Dialogs over a
// camera hung under the drone. FalconerTakeover holds the tactical camera, HUD, bindings, fog
// shading and hidden enemies for as long as the feed is open. The feed's own volume takes away depth of
// field and distance fog so the ground stays sharp from altitude.
public sealed class FalconerCameraFeedSystem : JiangyuSystem
{
    private enum OpticsMode { WhiteHot, BlackHot, NightVision, Daylight }

    private static readonly float[] ZoomFovs = { 72f, 42f, 22f, 10f };
    private static readonly string[] FovNames = { "WFOV", "MFOV", "NFOV", "SNFOV" };
    private static readonly string[] OpticsNames = { "IR WHT", "IR BHT", "NVG", "EO" };

    private const float GimbalDrop = 1.6f;
    private const float MinPitch = -88f;
    private const float MaxPitch = -14f;
    private const float DegToRad = MathF.PI / 180f;
    private const float KeyPanSpeed = 62f;
    private const float CameraFeedFarClip = 1500f;

    private const string MarkEffectId = "effect.designated_target";
    private const string NightLightSkillId = "effect.light.night";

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

    // The view (UI/falconer/uav.uxml) draws a gimbal camera's symbology on a canvas 720 tall. The
    // heading tape shows 45 degrees either side at 4 units a degree, and the elevation scale runs
    // from level to straight down over 380 units.
    private const float TapeHalfDegrees = 45f;
    private const float TapeUnitsPerDegree = 4f;
    private const int TapeTicks = 19;
    private const float ElevationLength = 380f;
    private const float CanvasCentreY = 360f;
    private const float MarkHalfSizeMetres = 1.6f;

    internal static FalconerCameraFeedSystem Instance { get; private set; }
    internal static bool IsActive => Instance != null && Instance._active;

    private bool _active;
    private Actor _uav;
    private float _yaw;
    private float _pitch = -48f;
    private int _zoomIndex;
    private OpticsMode _optics = OpticsMode.WhiteHot;
    private float _openedAt;
    private bool _viewportDragging;
    private bool _tickErrorLogged;

    private FalconerTakeover _takeover;

    private const Key OpticsKey = Key.N;
    private const Key MarkKey = Key.F;
    private SkillTemplate _markTemplate;
    private Camera _camera;

    // Standalone HDRP post-process volume used only while the feed is open.
    private GameObject _volumeGo;
    private Volume _volume;
    private Tonemapping _tonemapping;
    private Exposure _exposure;
    private Fog _fog;
    private DepthOfField _dof;
    private ColorAdjustments _colourAdjust;
    private Vignette _vignette;
    private FilmGrain _grain;
    private Texture3D _whotLut;
    private Texture3D _bhotLut;
    private Texture3D _nvgLut;

    private VisualElement _overlay;
    private VisualElement _canvas;
    private VisualElement _marksLayer;
    private VisualElement _elevationCaret;
    private Label _opticsLabel;
    private Label _recLabel;
    private Label _headingLabel;
    private Label _elevationLabel;
    private Label _ownLabel;
    private Label _targetLabel;
    private readonly VisualElement[] _tapeTicks = new VisualElement[TapeTicks];
    private readonly Label[] _tapeLabels = new Label[TapeTicks];
    private FalconerHud.CornerBox _nextFov;
    private readonly List<FalconerHud.CornerBox> _marks = new();
    private float _canvasWidth;
    private float _canvasScale;
    private int _fovShownFor = -1;
    private float _wheel;

    private static bool _driverRegistered;
    private GameObject _driver;
    private bool _driverFailed;

    public override void OnInit()
    {
        Instance = this;
        _takeover = new FalconerTakeover(Context.Log, "falconer camera");
        // The pause menu opening by any other way (the window losing focus) closes the feed first.
        Context.Patches.Prefix("Il2CppMenace.UI.UIManager", "OpenScreen", OnOpenScreen);
    }

    public override void OnSceneLoaded(int buildIndex, string sceneName) => Close();

    public override void OnUnload()
    {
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

    // Opens the feed on uav, or closes it if open. Returns whether the feed opened, so the caller
    // spends the skill's cost only on a feed that is up.
    internal static bool ToggleFor(Actor uav, Actor owner = null, Skill skill = null)
    {
        if (Instance == null || uav == null)
            return false;
        if (Instance._active)
        {
            Instance.Close();
            return false;
        }
        return Instance.Open(uav, owner, skill);
    }

    internal static void CloseIfTarget(Actor uav)
    {
        if (Instance != null && Instance._active && (uav == null || Instance._uav?.Pointer == uav.Pointer))
            Instance.Close();
    }

    private bool Open(Actor uav, Actor owner = null, Skill skill = null)
    {
        if (uav.GetTile() == null || !_takeover.Begin(uav, CameraFeedFarClip, owner, skill))
            return false;
        try
        {
            EnsureDriver();
            _uav = uav;
            _camera = _takeover.Camera;
            _viewportDragging = false;
            _tickErrorLogged = false;
            _yaw = _camera.transform.eulerAngles.y;
            _pitch = -48f;
            _zoomIndex = 0;
            _wheel = 0f;
            _openedAt = Time.unscaledTime;
            _camera.farClipPlane = _takeover.FarClip(CameraFeedFarClip);

            EnsureOpticsVolume();
            ApplyOpticsMode();
            BuildOverlay();

            _active = true;
            Sound.Click();
            ApplyGimbalTransform();
            UpdateHudOverlay();
            return true;
        }
        catch (Exception ex)
        {
            Context.Log.Warn($"falconer camera: opening the feed failed: {ex.GetType().Name}: {ex.Message}");
            Close();
            return false;
        }
    }

    internal void Close()
    {
        _active = false;
        _viewportDragging = false;
        _uav = null;
        if (_overlay != null)
        {
            _overlay.RemoveFromHierarchy();
            _overlay = null;
        }
        _marksLayer = null;
        _marks.Clear();
        _nextFov = null;
        _canvasWidth = 0f;
        _canvasScale = 0f;
        _fovShownFor = -1;
        _markTemplate = null;

        if (_volumeGo != null)
        {
            FalconerTakeover.DestroyVolume(_volumeGo, _volume);
            _volumeGo = null;
            _volume = null;
            _tonemapping = null;
            _exposure = null;
            _fog = null;
            _dof = null;
            _colourAdjust = null;
            _vignette = null;
            _grain = null;
        }

        _takeover?.End();
        _camera = null;
    }

    private void OnOpenScreen(PatchInfo info)
    {
        if (_active && info.Args is { Count: > 0 } && info.Args[0] as string == TitleUIScreen.PREFAB_NAME)
            Close();
    }

    // A frame that throws closes the feed, so a fault never leaves the screen held.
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
            if (!_tickErrorLogged)
            {
                _tickErrorLogged = true;
                Context.Log.Warn($"falconer camera: feed frame failed, closing: {ex.GetType().Name}: {ex.Message}");
            }
            Close();
        }
    }

    private void Step()
    {
        if (_uav == null || !_uav.IsAlive() || _uav.GetTile() == null || !FalconerUavSystem.IsAloft(_uav) || _camera == null)
        {
            Close();
            return;
        }

        _takeover.Reassert();

        // Pan, zoom and exit are vanilla's camera and Back binds. Optics and mark have no vanilla
        // counterpart, so they are fixed keys, placed by position as vanilla places its own.
        if (VanillaBinds.WasReleased(KeyBindPlayerSetting.Back))
        {
            Close();
            return;
        }
        if (KeyBinding.WasPressedThisFrame(OpticsKey))
            CycleOptics();
        if (VanillaBinds.WasPressed(KeyBindPlayerSetting.CamZoomIn))
            StepZoom(1);
        else if (VanillaBinds.WasPressed(KeyBindPlayerSetting.CamZoomOut))
            StepZoom(-1);
        if (KeyBinding.WasPressedThisFrame(MarkKey))
            TryMarkCenterTarget();

        // A notch is a zoom step. A wheel that reports parts of a notch, as a touchpad does, steps
        // once its parts add up to one.
        _wheel += MouseWheel.Notches();
        if (MathF.Abs(_wheel) >= 1f)
        {
            StepZoom(_wheel > 0f ? 1 : -1);
            _wheel = 0f;
        }

        ReadLookInput();
        ApplyGimbalTransform();
        UpdateHudOverlay();
    }

    private void ReadLookInput()
    {
        float dx = 0f;
        float dy = 0f;
        var mouse = Mouse.current;
        if (_viewportDragging && mouse != null && !mouse.leftButton.isPressed && !mouse.rightButton.isPressed && !mouse.middleButton.isPressed)
            _viewportDragging = false;

        var dragLook = _viewportDragging || (mouse != null && (mouse.rightButton.isPressed || mouse.middleButton.isPressed));
        if (dragLook && mouse != null)
        {
            var d = mouse.delta.ReadValue();
            dx = d.x;
            dy = d.y;
        }

        var fovScale = ZoomFovs[_zoomIndex] / ZoomFovs[0];
        var sens = 0.16f * MathF.Max(0.22f, fovScale);
        _yaw = (_yaw + dx * sens) % 360f;
        _pitch = Math.Clamp(_pitch + dy * sens, MinPitch, MaxPitch);

        var keyYaw = VanillaBinds.Axis(KeyBindPlayerSetting.CamPanLeft, KeyBindPlayerSetting.CamPanRight);
        var keyPitch = VanillaBinds.Axis(KeyBindPlayerSetting.CamPanDown, KeyBindPlayerSetting.CamPanUp);
        if (keyYaw != 0f || keyPitch != 0f)
        {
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

            _volume.sharedProfile = profile;
            _tonemapping = FalconerTakeover.AddVolumeComponent<Tonemapping>(profile);
            _exposure = FalconerTakeover.AddVolumeComponent<Exposure>(profile);
            _fog = FalconerTakeover.AddVolumeComponent<Fog>(profile);
            _dof = FalconerTakeover.AddVolumeComponent<DepthOfField>(profile);
            _colourAdjust = FalconerTakeover.AddVolumeComponent<ColorAdjustments>(profile);
            _vignette = FalconerTakeover.AddVolumeComponent<Vignette>(profile);
            _grain = FalconerTakeover.AddVolumeComponent<FilmGrain>(profile);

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

            EnsureLuts();
        }
        catch (Exception ex)
        {
            Context.Log.Warn($"falconer camera: optics volume setup failed: {ex.GetType().Name}: {ex.Message}");
        }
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

    // A volume that failed to build keeps the plain camera.
    private bool ApplyOpticsMode()
    {
        if (_colourAdjust == null || _vignette == null || _grain == null)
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
            // EO inherits the mission's own tonemapping and exposure so night battles stay dark.
            _tonemapping.active = _optics != OpticsMode.Daylight;
            _tonemapping.mode.Override(TonemappingMode.ACES);
            _tonemapping.lutContribution.Override(0f);
        }

        if (_exposure != null)
            _exposure.active = _optics != OpticsMode.Daylight;

        switch (_optics)
        {
            case OpticsMode.WhiteHot:
                if (_exposure != null) _exposure.compensation.Override(0.9f);
                _colourAdjust.saturation.Override(useLut ? 0f : -100f);
                _colourAdjust.contrast.Override(useLut ? 8f : 32f);
                _colourAdjust.postExposure.Override(useLut ? 0.1f : 0.65f);
                _colourAdjust.colorFilter.Override(Color.white);
                _vignette.intensity.Override(0.24f);
                _vignette.color.Override(Color.black);
                _grain.intensity.Override(0.16f);
                break;

            case OpticsMode.BlackHot:
                if (_exposure != null) _exposure.compensation.Override(0.9f);
                _colourAdjust.saturation.Override(useLut ? 0f : -100f);
                _colourAdjust.contrast.Override(useLut ? 8f : -45f);
                _colourAdjust.postExposure.Override(useLut ? 0.1f : 0.55f);
                _colourAdjust.colorFilter.Override(Color.white);
                _vignette.intensity.Override(0.26f);
                _vignette.color.Override(new Color(0.06f, 0.07f, 0.08f, 1f));
                _grain.intensity.Override(0.16f);
                break;

            case OpticsMode.NightVision:
                if (_exposure != null) _exposure.compensation.Override(1.65f);
                _colourAdjust.saturation.Override(useLut ? 0f : -35f);
                _colourAdjust.contrast.Override(useLut ? 6f : 18f);
                _colourAdjust.postExposure.Override(useLut ? 0.25f : 0.9f);
                _colourAdjust.colorFilter.Override(useLut ? Color.white : new Color(0.45f, 1.0f, 0.55f, 1f));
                _vignette.intensity.Override(0.36f);
                _vignette.color.Override(Color.black);
                _grain.intensity.Override(0.26f);
                break;

            case OpticsMode.Daylight:
                if (IsNightMission())
                {
                    // Vanilla night lighting stays bright for tactical play, so dim EO slightly at
                    // night to keep visible-light optics dark while IR and NVG modes earn their keep.
                    _colourAdjust.saturation.Override(-28f);
                    _colourAdjust.contrast.Override(12f);
                    _colourAdjust.postExposure.Override(-1.6f);
                    _colourAdjust.colorFilter.Override(new Color(0.76f, 0.84f, 0.96f, 1f));
                    _vignette.intensity.Override(0.30f);
                    _vignette.color.Override(Color.black);
                    _grain.intensity.Override(0.16f);
                }
                else
                {
                    _colourAdjust.saturation.Override(-8f);
                    _colourAdjust.contrast.Override(6f);
                    _colourAdjust.postExposure.Override(0f);
                    _colourAdjust.colorFilter.Override(Color.white);
                    _vignette.intensity.Override(0.16f);
                    _vignette.color.Override(Color.black);
                    _grain.intensity.Override(0.06f);
                }
                break;
        }
        return useLut;
    }

    internal static bool IsNightMission()
    {
        try
        {
            var light = TacticalManager.Get()?.GetMission()?.GetLightConditionTemplate();
            if (light == null)
                return false;
            if (light.SkillToApply?.GetID() == NightLightSkillId)
                return true;
            var name = light.name;
            return name != null && name.IndexOf("night", StringComparison.OrdinalIgnoreCase) >= 0;
        }
        catch
        {
            return false;
        }
    }

    private void BuildOverlay()
    {
        var root = FalconerHud.Open(Context, "falconer/uav", "falconer camera");
        if (root == null)
            return;
        _overlay = root;
        _canvas = FalconerHud.Find(root, "wm-uav-canvas");
        _marksLayer = FalconerHud.Find(root, "wm-uav-marks");
        _elevationCaret = FalconerHud.Find(root, "wm-uav-elevation-caret");
        _opticsLabel = FalconerHud.Find<Label>(root, "wm-uav-optics");
        _recLabel = FalconerHud.Find<Label>(root, "wm-uav-rec");
        _headingLabel = FalconerHud.Find<Label>(root, "wm-uav-heading");
        _elevationLabel = FalconerHud.Find<Label>(root, "wm-uav-elevation-value");
        _ownLabel = FalconerHud.Find<Label>(root, "wm-uav-own");
        _targetLabel = FalconerHud.Find<Label>(root, "wm-uav-target");

        var tape = FalconerHud.Find(root, "wm-uav-tape");
        if (tape != null)
        {
            for (var i = 0; i < TapeTicks; i++)
            {
                var tick = new VisualElement { pickingMode = PickingMode.Ignore };
                tick.AddToClassList("wm-uav-line");
                tick.style.width = 2f;
                tape.Add(tick);
                _tapeTicks[i] = tick;
                var label = new Label { pickingMode = PickingMode.Ignore };
                label.AddToClassList("wm-uav-text");
                label.AddToClassList("wm-uav-small");
                label.AddToClassList("wm-uav-centre");
                label.style.width = 40f;
                label.style.top = 18f;
                tape.Add(label);
                _tapeLabels[i] = label;
            }
        }
        // Ten degrees a tick from level to straight down, every third one long.
        var elevation = FalconerHud.Find(root, "wm-uav-elevation");
        if (elevation != null)
        {
            for (var i = 0; i <= 9; i++)
            {
                var major = i % 3 == 0;
                var tick = new VisualElement { pickingMode = PickingMode.Ignore };
                tick.AddToClassList("wm-uav-line");
                tick.style.left = major ? -13f : -7f;
                tick.style.top = i * ElevationLength / 9f - 1f;
                tick.style.width = major ? 13f : 7f;
                tick.style.height = 2f;
                elevation.Add(tick);
            }
        }
        var reticle = FalconerHud.Find(root, "wm-uav-reticle");
        if (reticle != null)
            _nextFov = new FalconerHud.CornerBox(reticle, "wm-uav-line");

        // Hidden until the first layout pass has sized it, so it never shows at the wrong size.
        if (_canvas != null)
            _canvas.style.visibility = Visibility.Hidden;

        FalconerHud.OnDrag(FalconerHud.Find(root, "wm-uav-catcher"), dragging => _viewportDragging = dragging);
        // Key names are read when the feed opens, so a rebind or another layout shows its own keys.
        var wheel = Locale.Text("WOMENACE::ui/falconer/wheel", "WHEEL");
        var drag = Locale.Text("WOMENACE::ui/falconer/drag", "DRAG");
        FalconerHud.SetText(root, "wm-uav-keys-pan", $"{VanillaBinds.PanLabel()} / {drag}");
        FalconerHud.SetText(root, "wm-uav-keys-zoom", wheel);
        FalconerHud.SetText(root, "wm-uav-mark-key", VanillaBinds.Label(MarkKey));
        FalconerHud.SetText(root, "wm-uav-optics-key", VanillaBinds.Label(OpticsKey));
        FalconerHud.SetText(root, "wm-uav-zoom-out-key", VanillaBinds.Label(KeyBindPlayerSetting.CamZoomOut));
        FalconerHud.SetText(root, "wm-uav-zoom-in-key", VanillaBinds.Label(KeyBindPlayerSetting.CamZoomIn));
        FalconerHud.SetText(root, "wm-uav-exit-key", VanillaBinds.Label(KeyBindPlayerSetting.Back));
        FalconerHud.OnClick(root, "wm-uav-mark", TryMarkCenterTarget);
        FalconerHud.OnClick(root, "wm-uav-optics-button", CycleOptics);
        FalconerHud.OnClick(root, "wm-uav-zoom-out", () => StepZoom(-1));
        FalconerHud.OnClick(root, "wm-uav-zoom-in", () => StepZoom(1));
        FalconerHud.OnClick(root, "wm-uav-exit", Close);
    }

    private void UpdateHudOverlay()
    {
        if (_overlay == null)
            return;
        var resized = FalconerHud.Fit(_overlay, _canvas, ref _canvasWidth, ref _canvasScale);
        if (resized && _canvas != null)
            _canvas.style.visibility = Visibility.Visible;

        var alt = FalconerUavSystem.CurrentAltitude(_uav);
        var tile = _uav.GetTile();
        var elapsed = TimeSpan.FromSeconds(Math.Max(0, Time.unscaledTime - _openedAt));
        var fov = ZoomFovs[_zoomIndex];

        SetText(_opticsLabel, $"{OpticsNames[(int)_optics]}\n{FovNames[_zoomIndex]} {fov:0}°");
        SetText(_recLabel, $"REC {elapsed:hh\\:mm\\:ss}");

        var heading = (_yaw % 360f + 360f) % 360f;
        SetText(_headingLabel, $"{(int)MathF.Round(heading) % 360:000}");
        var first = MathF.Ceiling((heading - TapeHalfDegrees) / 5f) * 5f;
        for (var i = 0; i < TapeTicks; i++)
        {
            var tick = _tapeTicks[i];
            var label = _tapeLabels[i];
            if (tick == null || label == null)
                continue;
            var deg = first + i * 5f;
            var shown = deg <= heading + TapeHalfDegrees;
            tick.style.display = shown ? DisplayStyle.Flex : DisplayStyle.None;
            label.style.display = shown ? DisplayStyle.Flex : DisplayStyle.None;
            if (!shown)
                continue;
            var x = (deg - heading) * TapeUnitsPerDegree;
            var n = ((int)deg % 360 + 360) % 360;
            var major = n % 30 == 0;
            tick.style.left = x - 1f;
            tick.style.top = major ? 40f : 46f;
            tick.style.height = major ? 12f : 6f;
            label.style.left = x - 20f;
            label.text = !major ? "" : n switch
            {
                0 => "N",
                90 => "E",
                180 => "S",
                270 => "W",
                _ => (n / 10).ToString(),
            };
        }

        var elevationY = Math.Clamp(-_pitch, 0f, 90f) / 90f * ElevationLength;
        if (_elevationCaret != null)
            _elevationCaret.style.top = elevationY - 3.5f;
        if (_elevationLabel != null)
        {
            _elevationLabel.style.top = elevationY - 9f;
            _elevationLabel.text = $"{(int)MathF.Round(_pitch)}";
        }

        // Corners showing what the next zoom step will frame.
        if (_nextFov != null && (resized || _fovShownFor != _zoomIndex))
        {
            _fovShownFor = _zoomIndex;
            var hasNext = _zoomIndex + 1 < ZoomFovs.Length;
            _nextFov.Show(hasNext);
            if (hasNext)
            {
                var ratio = MathF.Tan(ZoomFovs[_zoomIndex + 1] * 0.5f * DegToRad) / MathF.Tan(fov * 0.5f * DegToRad);
                _nextFov.Place(0f, 0f, _canvasWidth * 0.5f * ratio, CanvasCentreY * ratio, 20f, 2f);
            }
        }

        var uavPos = tile.GetPos();
        var slant = ComputeSlantAndTarget(uavPos.y, out var targetGridText);
        SetText(_ownLabel, $"UAV {tile.GetX():00}·{tile.GetZ():00}\nALT {alt:0} M AGL");
        SetText(_targetLabel, $"TGT {targetGridText}  SLANT {slant:0.0} M\nMARKS {FalconerUavSystem.MarksRemaining}/{FalconerUavSystem.MaxMarks}");

        UpdateHostileMarkers(fov);
    }

    private static void SetText(Label label, string text)
    {
        if (label != null)
            label.text = text;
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
        var hitPoint = new Vector3(origin.x + dir.x * dist, origin.y + dir.y * dist, origin.z + dir.z * dist);
        var map = TacticalManager.Get()?.GetMap();
        if (map != null)
        {
            var tp = map.WorldToTilePos(hitPoint);
            gridText = $"{tp.x:00}·{tp.y:00}";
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
                var tilePos = tile.GetPos();
                var screen = _camera.WorldToScreenPoint(new Vector3(tilePos.x, tilePos.y + 1.1f, tilePos.z));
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

    // Four corner strokes round each target the UAV marked, sized by its distance and the zoom.
    private void UpdateHostileMarkers(float fov)
    {
        if (_marksLayer == null || _camera == null)
            return;

        var markTemplate = _markTemplate ??= Templates.ById<SkillTemplate>(MarkEffectId);
        var focal = CanvasCentreY / MathF.Tan(fov * 0.5f * DegToRad);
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
                    if (tile == null || SkillEffects.FindInstance(enemy.GetSkills(), markTemplate) == null)
                        continue;
                    var tilePos = tile.GetPos();
                    if (!FalconerHud.ToCanvas(_camera, _overlay, _canvasScale, new Vector3(tilePos.x, tilePos.y + 1.1f, tilePos.z), out var x, out var y, out var depth))
                        continue;
                    var half = Math.Clamp(MarkHalfSizeMetres * focal / depth, 14f, 160f);
                    var halfHeight = half * 0.75f;
                    var box = BorrowMark(used++);
                    box.Place(x, y, half, halfHeight, MathF.Max(6f, halfHeight * 0.45f), 2f);
                    box.Show(true);
                }
            }
        }

        for (var i = used; i < _marks.Count; i++)
            _marks[i].Show(false);
    }

    private FalconerHud.CornerBox BorrowMark(int index)
    {
        while (_marks.Count <= index)
            _marks.Add(new FalconerHud.CornerBox(_marksLayer, "wm-uav-line"));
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

    public void LateUpdate() => FalconerCameraFeedSystem.Instance?.Tick();
}
