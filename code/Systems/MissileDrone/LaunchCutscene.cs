using Il2CppInterop.Runtime;
using Jiangyu.Sdk;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using Object = UnityEngine.Object;

namespace WOMENACE.Code;

// GFL2's launch of the Seeker Missile, played far above the map with a sky, lights and an exposure
// of its own, so it looks the same whatever the mission's light is. A night mission gets moonlight.
// The exposure is that of a bright day, against which a mission's own sun or moon counts for next
// to nothing. The set is made when the view opens and stands switched off, so firing does not wait
// for it to load.
internal sealed class LaunchCutscene
{
    private const string PrefabPath = "missile_drone/launch";
    private const float Height = 600f;
    // How fast the clouds fall behind the drone, which GFL2's own clip holds in place.
    private const float CloudSpeed = 14f;
    // As the missile darts off, which is where the rocket catches in GFL2's launch sound.
    private const float MotorSeconds = 1.43f;
    private const float FixedExposure = 14f;
    // The picture is brought to the sound by this share of the way a frame, as the sound's place is
    // only known by the block. Further off than Apart it goes there at once, or waits for it.
    private const float Pull = 0.15f;
    private const float Apart = 0.08f;
    // The longest it waits in all, for a sound that never starts.
    private const float LongestWait = 0.6f;
    // The lights stand well off, so their light is even over the drone and the falling missile.
    private const float LightDistance = 60f;
    private const float LightRange = 400f;

    // Where each light shines from, and its lux by day and by night.
    private static readonly (Vector3 From, float Day, float Night)[] Lights =
    {
        (new Vector3(0.5f, 0.75f, 0.6f), 95000f, 60000f),
        (new Vector3(-0.7f, -0.35f, 0.6f), 60000f, 22000f),
        (new Vector3(-0.5f, 0.5f, -0.8f), 60000f, 50000f),
        // By day the haze below lights the sides of the drone that the others leave dark.
        (new Vector3(0.7f, -0.8f, 0.3f), 45000f, 0f),
    };
    // White, because a warm light turns the drone's brown paint the colour of rust.
    private static readonly Color DayLight = Color.white;
    private static readonly Color NightLight = new(0.62f, 0.76f, 1f);
    private static readonly Color NightSky = new(0.30f, 0.36f, 0.48f, 1f);

    private GameObject _set;
    private Gfl2Cutscene _cutscene;
    private GameObject _picture;
    private Volume _volume;
    private Transform _clouds;
    // Where the picture is, which is below zero while the sound is on its way to the speakers.
    private float _clock;
    private float _waited;

    internal bool Ready => _set != null;
    internal float Time => MathF.Max(0f, _clock);
    internal bool MotorLit => _clock >= MotorSeconds;

    internal void Prepare(ModContext context, Vector3 above, bool night)
    {
        try
        {
            var prefab = context.Assets.Load<GameObject>(PrefabPath);
            if (prefab == null)
            {
                context.Log.Warn($"missile drone: '{PrefabPath}' is not in the mod bundles, the launch plays without its cutscene");
                return;
            }
            _set = Object.Instantiate(prefab, above + new Vector3(0f, Height, 0f), Quaternion.identity);
            _set.SetActive(false);
            _cutscene = new Gfl2Cutscene(_set);
            _clouds = _set.transform.Find("clouds");
            foreach (var (from, day, dark) in Lights)
                AddLight(from, night ? dark : day, night ? NightLight : DayLight);
            MakePicture();
            if (night)
                Darken();
        }
        catch (Exception ex)
        {
            context.Log.Warn($"missile drone: the launch cutscene is left out: {ex.GetType().Name}: {ex.Message}");
            Clear();
        }
    }

    // Delay is how long the sound that was started with it takes to be heard.
    internal void Begin(Camera camera, float delay)
    {
        _clock = -delay;
        _waited = 0f;
        _set.SetActive(true);
        _picture.SetActive(true);
        Pose(camera);
    }

    // False once it has played to its end. Heard is where the sound is as the player hears it, or null
    // when none plays. The picture follows it, so the clank is heard as the missile is let go whatever
    // the sound had to wait for and however long a frame took.
    internal bool Step(Camera camera, float dt, float? heard)
    {
        var next = _clock + dt;
        if (heard is { } sound && _waited < LongestWait)
        {
            var behind = sound - next;
            if (behind > Apart)
                next = sound;
            else if (behind > -Apart)
                next = MathF.Max(_clock, next + behind * Pull);
            else
            {
                next = _clock;
                _waited += dt;
            }
        }
        _clock = next;
        if (_clock >= _cutscene.Length)
            return false;
        Pose(camera);
        return true;
    }

    internal void End()
    {
        if (_set != null)
            _set.SetActive(false);
        if (_picture != null)
            _picture.SetActive(false);
    }

    internal void Clear()
    {
        if (_set != null)
            Object.Destroy(_set);
        if (_picture != null)
            FalconerTakeover.DestroyVolume(_picture, _volume);
        _set = null;
        _picture = null;
        _volume = null;
        _clouds = null;
        _cutscene = null;
    }

    private void Pose(Camera camera)
    {
        _cutscene.Show(Time, camera);
        if (_clouds != null)
            _clouds.localPosition = new Vector3(0f, 0f, CloudSpeed * Time);
    }

    private void AddLight(Vector3 from, float lux, Color colour)
    {
        var holder = new GameObject("light");
        holder.transform.SetParent(_set.transform, false);
        holder.transform.localPosition = from.normalized * LightDistance;
        var light = holder.AddComponent(Il2CppType.Of<Light>()).Cast<Light>();
        light.type = LightType.Point;
        light.shadows = LightShadows.None;
        light.renderingLayerMask = -1;
        light.color = colour;
        light.range = LightRange;
        light.lightUnit = LightUnit.Candela;
        light.intensity = lux * LightDistance * LightDistance;
        holder.AddComponent(Il2CppType.Of<HDAdditionalLightData>()).Cast<HDAdditionalLightData>().affectsVolumetric = false;
    }

    // Above the drone camera's own volume, which stays up underneath.
    private void MakePicture()
    {
        _picture = new GameObject("WOMENACE.MissileDroneLaunchVolume");
        _picture.SetActive(false);
        _volume = _picture.AddComponent(Il2CppType.Of<Volume>()).Cast<Volume>();
        _volume.isGlobal = true;
        _volume.priority = 10001f;
        var profile = ScriptableObject.CreateInstance(Il2CppType.Of<VolumeProfile>()).Cast<VolumeProfile>();
        profile.hideFlags = HideFlags.HideAndDontSave;
        _volume.sharedProfile = profile;
        var exposure = FalconerTakeover.AddVolumeComponent<Exposure>(profile);
        exposure.mode.Override(ExposureMode.Fixed);
        exposure.fixedExposure.Override(FixedExposure);
        exposure.compensation.Override(0f);
        FalconerTakeover.AddVolumeComponent<Tonemapping>(profile).mode.Override(TonemappingMode.ACES);
        var colours = FalconerTakeover.AddVolumeComponent<ColorAdjustments>(profile);
        colours.postExposure.Override(0f);
        colours.contrast.Override(0f);
        colours.saturation.Override(0f);
        colours.colorFilter.Override(Color.white);
    }

    // The sky is drawn at its own brightness whatever the mission's light is.
    private void Darken()
    {
        var block = new MaterialPropertyBlock();
        block.SetColor("_MainColor", NightSky);
        foreach (var name in new[] { "sky", "clouds" })
        {
            var renderer = _set.transform.Find(name)?.GetComponent(Il2CppType.Of<MeshRenderer>())?.TryCast<MeshRenderer>();
            if (renderer != null)
                renderer.SetPropertyBlock(block);
        }
    }
}
