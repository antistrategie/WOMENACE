using Il2CppInterop.Runtime;
using Jiangyu.Sdk;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using Object = UnityEngine.Object;

namespace WOMENACE.Code;

// The drone camera's picture: white-hot thermal or the plain daylight one. Both take away depth of
// field and distance fog, so the ground is sharp from the drone's height, and the plain one keeps
// the mission's own exposure and tones, so a night mission is dark without the thermal, and draws
// shadows out to the drone's distance, which the thermal goes without. The numbers are those of the
// Falconer's camera feed (FalconerCameraFeedSystem).
internal sealed class MissileDroneOptics
{
    // From the drone to the far side of a map.
    private const float ShadowDistance = 1000f;
    // How long a change of picture is taken at once, where the eye would otherwise adapt to it.
    private const float SettleSeconds = 0.3f;

    private GameObject _holder;
    private Volume _volume;
    private Tonemapping _tonemapping;
    private Exposure _exposure;
    private ColorAdjustments _colours;
    private Vignette _vignette;
    private FilmGrain _grain;
    private HDShadowSettings _shadows;
    private VolumeParameter[] _thermalExposure = Array.Empty<VolumeParameter>();
    private float _settling;
    private Texture3D _lut;

    internal void Open(IModLog log)
    {
        try
        {
            _holder = new GameObject("WOMENACE.MissileDroneVolume");
            _volume = _holder.AddComponent(Il2CppType.Of<Volume>()).Cast<Volume>();
            _volume.isGlobal = true;
            _volume.priority = 10000f;
            _volume.weight = 1f;
            var profile = ScriptableObject.CreateInstance(Il2CppType.Of<VolumeProfile>()).Cast<VolumeProfile>();
            profile.hideFlags = HideFlags.HideAndDontSave;
            _volume.sharedProfile = profile;

            var fog = FalconerTakeover.AddVolumeComponent<Fog>(profile);
            fog.enabled.Override(false);
            fog.enableVolumetricFog.Override(false);
            FalconerTakeover.AddVolumeComponent<DepthOfField>(profile).focusMode.Override(DepthOfFieldMode.Off);
            _tonemapping = FalconerTakeover.AddVolumeComponent<Tonemapping>(profile);
            _exposure = FalconerTakeover.AddVolumeComponent<Exposure>(profile);
            _exposure.mode.Override(ExposureMode.Automatic);
            _exposure.meteringMode.Override(MeteringMode.Average);
            _exposure.limitMin.Override(-4f);
            _exposure.limitMax.Override(16f);
            _exposure.adaptationSpeedDarkToLight.Override(8f);
            _exposure.adaptationSpeedLightToDark.Override(8f);
            _exposure.compensation.Override(0.9f);
            _thermalExposure = new VolumeParameter[]
            {
                _exposure.mode, _exposure.meteringMode, _exposure.limitMin, _exposure.limitMax,
                _exposure.adaptationSpeedDarkToLight, _exposure.adaptationSpeedLightToDark, _exposure.compensation,
            };
            _shadows = FalconerTakeover.AddVolumeComponent<HDShadowSettings>(profile);
            _shadows.maxShadowDistance.Override(ShadowDistance);
            _colours = FalconerTakeover.AddVolumeComponent<ColorAdjustments>(profile);
            _vignette = FalconerTakeover.AddVolumeComponent<Vignette>(profile);
            _grain = FalconerTakeover.AddVolumeComponent<FilmGrain>(profile);
            if (_lut == null)
                _lut = FalconerCameraFeedSystem.BakeWhiteHotLut();
        }
        catch (Exception ex)
        {
            log.Warn($"missile drone: optics setup failed, the view keeps the mission's picture: {ex.GetType().Name}: {ex.Message}");
            Close();
        }
    }

    internal void Apply(bool thermal)
    {
        if (_grain == null)
            return;
        _tonemapping.active = thermal;
        _shadows.active = !thermal;
        // The plain picture has the mission's own exposure, all but how fast it adapts.
        foreach (var parameter in _thermalExposure)
            parameter.overrideState = thermal;
        _exposure.adaptationMode.Override(AdaptationMode.Fixed);
        _settling = SettleSeconds;
        var mapped = false;
        if (thermal)
        {
            _tonemapping.mode.Override(TonemappingMode.External);
            _tonemapping.lutTexture.Override(_lut);
            _tonemapping.lutContribution.Override(1f);
            mapped = _tonemapping.ValidateLUT();
            if (!mapped)
                _tonemapping.mode.Override(TonemappingMode.ACES);
        }
        _colours.saturation.Override(!thermal ? -8f : mapped ? 0f : -100f);
        _colours.contrast.Override(!thermal ? 6f : mapped ? 8f : 32f);
        _colours.postExposure.Override(!thermal ? 0f : mapped ? 0.1f : 0.65f);
        _vignette.intensity.Override(thermal ? 0.24f : 0.16f);
        _grain.intensity.Override(thermal ? 0.16f : 0.06f);
    }

    internal void Step(float dt)
    {
        if (_settling <= 0f || _exposure == null)
            return;
        _settling -= dt;
        if (_settling <= 0f)
            _exposure.adaptationMode.overrideState = false;
    }

    internal void Close()
    {
        if (_holder != null)
            FalconerTakeover.DestroyVolume(_holder, _volume);
        _holder = null;
        _volume = null;
        _tonemapping = null;
        _exposure = null;
        _thermalExposure = Array.Empty<VolumeParameter>();
        _shadows = null;
        _colours = null;
        _vignette = null;
        _grain = null;
    }

    internal void Unload()
    {
        Close();
        if (_lut != null)
            Object.Destroy(_lut);
        _lut = null;
    }
}
