using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.Injection;
using Il2CppInterop.Runtime.InteropTypes;
using Il2CppMenace.OffmapAbilities;
using Il2CppMenace.PlayerSettings;
using Il2CppMenace.States;
using Il2CppMenace.Tactical;
using Il2CppMenace.Tactical.AI;
using Il2CppMenace.Tactical.Skills;
using Il2CppMenace.UI.Menu;
using Jiangyu.Game.Audio;
using Jiangyu.Game.Ui;
using Jiangyu.Sdk;
using UnityEngine;
using UnityEngine.InputSystem;
using NVector2 = System.Numerics.Vector2;
using NVector3 = System.Numerics.Vector3;
using Object = UnityEngine.Object;

namespace WOMENACE.Code;

// The Missile Drone's own view, opened by its ability once the drone is over the battlefield. The
// drone flies one wide circle round the whole map, as a Reaper or a gunship does, and the player
// never steers it: the mouse turns its camera, which stays on the ground it was left on as the
// drone flies round. The player fires in one of two ways. A guided missile plays GFL2's
// launch and is then watched from the drone as it flies to the point aimed at. A manual one is
// flown from its own camera. Both end in the same strike, which is vanilla's guided missile. The
// view takes the screen over and hands it back as the Falconer's views do, through FalconerTakeover.
//
// Closing the view without firing spends nothing, and the drone stays as long as it would have.
// Vanilla's rocket is only drawn when the view cannot open and vanilla's own targeting runs.
public sealed partial class MissileDroneViewSystem : JiangyuSystem
{
    private enum Phase { Closed, Aim, Cutscene, Guided, Manual, Watch }

    private const string AbilityId = "offmap_ability.wmgfl_missile_drone";
    private const string MissilePath = "missile_drone/missile";
    private const string Text = "WOMENACE::ui/missile_drone/";

    private const Key FireKey = Key.F;
    private const Key ModeKey = Key.G;
    private const Key OpticsKey = Key.N;
    private const Key BoostKey = Key.Space;

    // Some 250, 140, 80 and 40 metres of ground from the drone's distance.
    private static readonly float[] ZoomFovs = { 14f, 8f, 4.5f, 2.4f };
    private const int FirstZoom = 1;
    private const float ManualFov = 62f;
    private const float BoostFov = 14f;
    private const float NarrowestSteer = 0.3f;
    // GFL2's own for the launch. Vanilla leaves the tactical camera's at some metres, by its height
    // over the ground, which would cut into what a missile flies past.
    private const float NearClip = 0.3f;
    private const float FarClip = 1500f;

    // The drone's circle, round the middle of the map.
    private const float DroneDistance = 500f;
    internal const float DroneHeight = 500f;
    // Once round in two minutes.
    private const float OrbitDegreesPerSecond = 3f;
    // The ground the camera rests on rises and falls in steps, which it follows smoothly.
    private const float GroundResponse = 9f;
    private const float LowestPitch = -15f;
    // Of the picture's height, in a second.
    private const float KeyTurnSpeed = 0.7f;
    private const float MouseSteerPixels = 9f;
    // The click that opened the view is not one that fires, nor is the jump of a cursor being held.
    private const float MouseSettleSeconds = 0.25f;

    // Some three and a half seconds from the drone to the ground.
    private const float GuidedStartSpeed = 45f;
    private const float GuidedAcceleration = 90f;
    private const float BelowCamera = 3.2f;
    // Vanilla's blasts keep their full volume for 50 metres and its deaths for 30, and both fade
    // with the distance from there, so from here they are heard at a third and a fifth of it.
    private const float ListenDistance = 150f;
    private const float LaunchVolume = 0.5f;
    private const float WatchSeconds = 2.6f;
    private const float WatchLimitSeconds = 12f;
    private const float UnitRefreshSeconds = 0.5f;
    // The strike reaches two tiles from its middle one.
    private const int BlastTiles = 2;
    private const float DegToRad = MathF.PI / 180f;

    // GFL2's launch sound: the missile let go with a clank, then its rocket. It runs with the cutscene
    // from its start, and its clank was moved 0.07 seconds forward to where the missile is seen to
    // fall. Where the missile is already on its way when the player first sees it, only the rocket is
    // heard.
    private static readonly int SoundBank = SoundIds.FromName("wmgfl_missile_drone_sfx");
    private static readonly Il2CppStem.ID LaunchSound = new(SoundBank, SoundIds.FromName("launch"));
    private static readonly Il2CppStem.ID MotorSound = new(SoundBank, SoundIds.FromName("motor"));
    // The missile coming in, which runs for this long up to the blast that the strike itself plays.
    private static readonly Il2CppStem.ID FlyInSound = new(SoundBank, SoundIds.FromName("fly_in"));
    private const float FlyInSeconds = 2.24f;
    // The game loads the sounds its own templates name ahead of a mission. It knows nothing of
    // these, and would start to load each only as it is played, so it would be heard late.
    private static readonly Il2CppStem.ID[] OwnSounds = { LaunchSound, MotorSound, FlyInSound };

    private static MissileDroneViewSystem _instance;
    private static bool _driverRegistered;
    private GameObject _driver;

    private FalconerTakeover _takeover;
    private readonly MissileDroneOptics _optics = new();
    private readonly MissileDroneHud _hud = new();
    private readonly LaunchCutscene _cutscene = new();

    private Phase _phase;
    private float _phaseTime;
    private OffmapAbilityInstance _ability;
    private BaseProjectileData _rocket;
    private Actor _viewer;
    private Camera _camera;
    private Map _map;
    private GameObject _missile;
    private MissileFlight _flight;
    // Half the height of the picture at the point aimed at, in metres, as a manual missile is fired.
    private float _pictured;
    private float _boostFov;
    private bool _boostReady;

    // What the player chose last stays chosen for the next call.
    private bool _guided = true;
    private bool _thermal = true;
    private int _zoom;
    private float _wheel;
    private bool _struck;
    private Il2CppStem.SoundInstance _launch;
    private bool _soundsHeld;
    private bool _flyInHeard;
    private Il2CppStem.SoundInstance _flyIn;

    private NVector3 _aim;
    private NVector3 _watched;
    private NVector3 _centre;
    private float _ground;
    private NVector3 _drone;
    private GameObject _ear;
    private float _heading;
    private float _orbit;
    private NVector3 _missilePosition;
    private float _missileSpeed;

    private readonly List<(Actor Actor, bool Friend)> _units = new();
    private float _nextUnits;

    public override void OnInit()
    {
        _instance = this;
        _takeover = new FalconerTakeover(Context.Log, "missile drone");
        // Its only caller is the ability's button.
        Context.Patches.Prefix("Il2CppMenace.States.TacticalState", "SelectOffmapAbility", OnSelectAbility);
        // The pause menu opening by any other way (the window losing focus) closes the view first.
        Context.Patches.Prefix("Il2CppMenace.UI.UIManager", "OpenScreen", OnOpenScreen);
    }

    public override void OnSceneLoaded(int buildIndex, string sceneName) => Close();

    public override void OnUnload()
    {
        Close();
        _optics.Unload();
        if (_driver != null)
            Object.Destroy(_driver);
        _driver = null;
        if (_instance == this)
            _instance = null;
    }

    private void OnSelectAbility(PatchInfo info)
    {
        try
        {
            var ability = (info.Args is { Count: > 0 } ? info.Args[0] as Il2CppObjectBase : null)?.TryCast<OffmapAbilityInstance>();
            if (ability?.Template?.name != AbilityId)
                return;
            if (_phase != Phase.Closed)
            {
                info.Skip = true;
                return;
            }
            // The checks vanilla's method makes first. On any other answer it runs as it would.
            var pending = TacticalManager.Get()?.GetDelayedOffmapAbilities()?.GetDelayedOffmapAbility(ability.InstanceId);
            if (pending == null || pending.GetCurrentState() != DelayedOffmapAbilityState.Available
                || TacticalManager.IsSkillBusy() || !TacticalManager.IsMissionRunning())
                return;
            TacticalState.Get()?.CancelCurrentAction();
            if (Open(ability))
                info.Skip = true;
            else
                ShowRocket(ability, true);
        }
        catch (Exception ex)
        {
            Context.Log.Warn($"missile drone: opening the view failed: {ex.GetType().Name}: {ex.Message}");
            Close();
        }
    }

    private void OnOpenScreen(PatchInfo info)
    {
        if (_phase == Phase.Closed || info.Args is not { Count: > 0 } || info.Args[0] as string != TitleUIScreen.PREFAB_NAME)
            return;
        Abandon();
    }

    private bool Open(OffmapAbilityInstance ability)
    {
        var manager = TacticalManager.Get();
        _map = manager?.GetMap();
        var faction = manager?.GetPlayerFaction();
        _viewer = manager?.GetActiveActor() ?? Actors(faction).FirstOrDefault();
        if (_map == null || _viewer == null || !_takeover.Begin(_viewer, FarClip, holdsTurn: true))
            return false;
        try
        {
            EnsureDriver();
            _ability = ability;
            _camera = _takeover.Camera;
            // The takeover puts the tactical camera's own back.
            _camera.nearClipPlane = NearClip;
            _zoom = FirstZoom;
            _wheel = 0f;
            _struck = false;
            _nextUnits = 0f;
            _ear = _takeover.Listener;
            HoldSounds(true);
            if (!_hud.Open(Context, FireKey, ModeKey, OpticsKey))
            {
                Close();
                return false;
            }
            AimWhereTheCameraLooked();
            _optics.Open(Context.Log);
            _optics.Apply(_thermal);
            _cutscene.Prepare(Context, _map.GetCenterWorldPos(), FalconerCameraFeedSystem.IsNightMission());
            _missile = MakeMissile();
            Enter(Phase.Aim);
            Sound.Click();
            PlaceDrone(0f, snap: true);
            DrawHud();
            return true;
        }
        catch (Exception ex)
        {
            Context.Log.Warn($"missile drone: opening the view failed: {ex.GetType().Name}: {ex.Message}");
            Close();
            return false;
        }
    }

    private void Close()
    {
        _phase = Phase.Closed;
        _hud.Close();
        _optics.Close();
        _cutscene.Clear();
        if (_missile != null)
            Object.Destroy(_missile);
        _missile = null;
        _flight = null;
        _units.Clear();
        _takeover?.End();
        _ear = null;
        _camera = null;
        _viewer = null;
        _map = null;
        _ability = null;
        HoldSounds(false);
    }

    private void Leave()
    {
        if (_phase != Phase.Aim)
            return;
        Sound.RightClick();
        Close();
    }

    // Out of the view at once. A missile already on its way lands now: a guided one where it was
    // aimed, a manual one below where it is.
    private void Abandon()
    {
        try
        {
            if (!_struck && _phase is (Phase.Cutscene or Phase.Guided))
                Strike(_watched);
            else if (!_struck && _phase == Phase.Manual)
                Strike(_flight.Position);
        }
        catch (Exception ex)
        {
            Context.Log.Warn($"missile drone: the strike failed as the view closed: {ex.GetType().Name}: {ex.Message}");
        }
        Close();
    }

    private void Enter(Phase phase)
    {
        _phase = phase;
        _phaseTime = 0f;
        _hud.ShowControls(phase == Phase.Aim);
        _hud.SetWarning(0);
        _hud.SetHint(phase == Phase.Manual
            ? $"{Locale.Text(Text + "steer", "STEER")} {VanillaBinds.PanLabel()} / {Locale.Text(Text + "mouse", "MOUSE")}    "
                + $"{Locale.Text(Text + "boost", "BOOST")} {VanillaBinds.Label(BoostKey)}"
            : "");
        _hud.SetState(_guided, _thermal, _ability.RemainingUses);
    }

    // A frame that throws leaves the view, so a fault never leaves the screen held.
    internal static void Tick()
    {
        var view = _instance;
        if (view == null || view._phase == Phase.Closed)
            return;
        try
        {
            view.Step(MathF.Min(Time.unscaledDeltaTime, 0.05f));
        }
        catch (Exception ex)
        {
            view.Context.Log.Warn($"missile drone: a frame of the view failed, closing it: {ex.GetType().Name}: {ex.Message}");
            view.Abandon();
        }
    }

    private void Step(float dt)
    {
        // The mission is being taken down, and there is nothing left to strike.
        if (_camera == null)
        {
            Close();
            return;
        }
        _takeover.Reassert();
        _optics.Step(dt);
        // The mouse turns the camera or the missile throughout, and the view has nothing to click.
        if (UnityEngine.Cursor.lockState != CursorLockMode.Locked)
        {
            UnityEngine.Cursor.lockState = CursorLockMode.Locked;
            UnityEngine.Cursor.visible = false;
        }
        _phaseTime += dt;
        switch (_phase)
        {
            case Phase.Aim:
                StepAim(dt);
                break;
            case Phase.Cutscene:
                // Any of the keys that fire or leave skips to the missile's flight.
                var skip = _phaseTime > 0.2f && (KeyBinding.WasPressedThisFrame(FireKey) || VanillaBinds.WasReleased(KeyBindPlayerSetting.Back));
                LogLaunchTiming();
                if (skip || !_cutscene.Step(_camera, dt, LaunchHeard()))
                    BeginGuided();
                return;
            case Phase.Guided:
                StepGuided(dt);
                break;
            case Phase.Manual:
                StepManual(dt);
                break;
            case Phase.Watch:
                PlaceDrone(dt);
                if (_phaseTime >= WatchLimitSeconds || (_phaseTime >= WatchSeconds && !TacticalManager.IsSkillBusy()))
                {
                    Close();
                    return;
                }
                break;
        }
        if (_phase != Phase.Closed)
            DrawHud();
    }

    private void StepAim(float dt)
    {
        if (VanillaBinds.WasReleased(KeyBindPlayerSetting.Back))
        {
            Leave();
            return;
        }
        if (KeyBinding.WasPressedThisFrame(ModeKey))
            ToggleMode();
        if (KeyBinding.WasPressedThisFrame(OpticsKey))
            ToggleOptics();
        ReadZoom();
        TurnCamera(dt);
        PlaceDrone(dt);
        var clicked = _phaseTime > MouseSettleSeconds && Mouse.current is { } mouse && mouse.leftButton.wasPressedThisFrame;
        if (clicked || KeyBinding.WasPressedThisFrame(FireKey))
            Fire();
    }

    private void ToggleMode()
    {
        if (_phase != Phase.Aim)
            return;
        _guided = !_guided;
        Sound.Click();
        _hud.SetState(_guided, _thermal, _ability.RemainingUses);
    }

    private void ToggleOptics()
    {
        if (_phase != Phase.Aim)
            return;
        _thermal = !_thermal;
        _optics.Apply(_thermal);
        Sound.Click();
        _hud.SetState(_guided, _thermal, _ability.RemainingUses);
    }

    private void Fire()
    {
        if (_phase != Phase.Aim)
            return;
        // The ability's voice line for firing, which vanilla plays as a strike is ordered. The
        // template leaves it empty, as it does the two that vanilla plays itself as the drone is
        // called and as it arrives.
        var line = _ability.Template.SoundOnUse;
        if (line.IsValid())
            PlayHere(line, 1f);
        _watched = _aim;
        _flyInHeard = false;
        if (!_guided)
        {
            RefreshUnits();
            _flight = new MissileFlight(_map, _drone, _aim, _units.Select(unit => Place(unit.Actor)));
            _pictured = NVector3.Distance(_drone, _aim) * MathF.Tan(ZoomFovs[_zoom] * 0.5f * DegToRad);
            _boostFov = 0f;
            _boostReady = false;
            _camera.fieldOfView = FlightFov();
            Enter(Phase.Manual);
            PlayLaunch(MotorSound);
            _flight.Place(_camera.transform);
        }
        else if (_cutscene.Ready)
        {
            _hud.Show(false);
            _optics.Apply(false);
            Enter(Phase.Cutscene);
            PlayLaunch(LaunchSound);
            _cutscene.Begin(_camera, _launch == null ? 0f : SoundDelay);
        }
        else
            BeginGuided();
    }

    // A sound waits in the engine's buffers before it is heard, a tenth of a second in all.
    private static float SoundDelay => RhythmAudio.GuessedLatency() / 1000f;

    private float? LaunchHeard()
    {
        if (_launch?.Sound?.id != LaunchSound.ItemId || !_launch.Playing)
            return null;
        return _launch.m_Source.time - SoundDelay;
    }

    // A dev build writes how far the launch sound was from the picture.
    partial void LogLaunchTiming();

    private void BeginGuided()
    {
        // A cutscene that was skipped, or that there was none of, has not come to the rocket yet.
        if (_phase != Phase.Cutscene || !_cutscene.MotorLit)
        {
            Stop(ref _launch, LaunchSound);
            PlayLaunch(MotorSound);
        }
        _cutscene.End();
        _hud.Show(true);
        _optics.Apply(_thermal);
        PlaceDrone(0f, snap: true);
        // From under the drone's camera, so it is seen to leave the drone and fall away ahead.
        _missilePosition = _drone - NVector3.UnitY * BelowCamera;
        _missileSpeed = GuidedStartSpeed;
        PlaceMissile();
        if (_missile != null)
            _missile.SetActive(true);
        Enter(Phase.Guided);
    }

    // A sound played without a place starts at the corner of the map, and fades with the way from
    // there, so one that belongs to the view is played where the player listens.
    private Il2CppStem.SoundInstance PlayHere(Il2CppStem.ID sound, float volume)
    {
        var playing = Il2CppStem.SoundManager.GetSoundInstance(sound);
        if (_ear != null)
            playing?.Play3D(_ear.transform.position, volume, 1f);
        else
            playing?.Play(volume, 1f);
        return playing;
    }

    // Each hold is counted, and a sound that is playing has one of its own, so closing the view does
    // not cut it off.
    private void HoldSounds(bool hold)
    {
        if (_soundsHeld == hold)
            return;
        _soundsHeld = hold;
        foreach (var sound in OwnSounds)
        {
            if (hold)
                Il2CppStem.SoundManager.PreloadSound(sound);
            else
                Il2CppStem.SoundManager.ReleaseSound(sound);
        }
    }

    private void PlayLaunch(Il2CppStem.ID sound) => _launch = PlayHere(sound, LaunchVolume);

    // Heard from where the missile is to land, as the blast is.
    private void PlayFlyIn()
    {
        _flyInHeard = true;
        _flyIn = Il2CppStem.SoundManager.GetSoundInstance(FlyInSound);
        _flyIn?.Play3D(new Vector3(_watched.X, _watched.Y, _watched.Z));
    }

    // Stem uses a finished instance again for other sounds.
    private static void Stop(ref Il2CppStem.SoundInstance playing, Il2CppStem.ID sound)
    {
        if (playing?.Sound?.id == sound.ItemId && playing.Playing)
            playing.Stop();
        playing = null;
    }

    private void StepGuided(float dt)
    {
        ReadZoom();
        PlaceDrone(dt);
        _missileSpeed += GuidedAcceleration * dt;
        var way = _watched - _missilePosition;
        var step = _missileSpeed * dt;
        // It covers this much in the time the sound runs, at the speed it is still gaining.
        if (!_flyInHeard && way.Length() <= (_missileSpeed + 0.5f * GuidedAcceleration * FlyInSeconds) * FlyInSeconds)
            PlayFlyIn();
        if (way.Length() > step)
        {
            _missilePosition += NVector3.Normalize(way) * step;
            PlaceMissile();
            return;
        }
        if (_missile != null)
            _missile.SetActive(false);
        Strike(_watched);
        Enter(Phase.Watch);
    }

    private void StepManual(float dt)
    {
        var mouse = Mouse.current;
        var moved = mouse != null ? mouse.delta.ReadValue() : default;
        var steer = new NVector2(
            Math.Clamp(VanillaBinds.Axis(KeyBindPlayerSetting.CamPanLeft, KeyBindPlayerSetting.CamPanRight) + moved.x / MouseSteerPixels, -1f, 1f),
            Math.Clamp(VanillaBinds.Axis(KeyBindPlayerSetting.CamPanDown, KeyBindPlayerSetting.CamPanUp) + moved.y / MouseSteerPixels, -1f, 1f));
        var held = KeyBinding.IsPressed(BoostKey) || (mouse != null && mouse.leftButton.isPressed);
        // The click that fired is not one that boosts until it has been let go.
        _boostReady |= !held;
        var boost = held && _boostReady;
        var fov = FlightFov();
        var hit = _flight.Step(dt, steer, boost, MathF.Max(NarrowestSteer, fov / ManualFov), out var impact);
        _flight.Place(_camera.transform);
        Listen(_watched);
        _boostFov += ((boost ? BoostFov : 0f) - _boostFov) * (1f - MathF.Exp(-8f * dt));
        _camera.fieldOfView = fov + _boostFov;
        if (!hit)
        {
            if (!_flyInHeard && _flight.LandsWithin(FlyInSeconds))
                PlayFlyIn();
            return;
        }
        _watched = impact;
        _aim = impact;
        Strike(impact);
        Enter(Phase.Watch);
        PlaceDrone(0f, snap: true);
    }

    // The missile's camera opens on the very picture the drone's had, at any zoom, and widens as the
    // ground comes nearer, so nothing jumps away as the player takes the missile over.
    private float FlightFov()
    {
        var left = MathF.Max(1f, MissileFlight.StartDistance - _flight.Travelled);
        return MathF.Min(ManualFov, 2f * MathF.Atan(_pictured / left) / DegToRad);
    }

    // What vanilla does when the player picks a tile for the ability (OffmapAbilityAction.UseOrSchedule),
    // with the strike landing at once and no rocket of its own, since the missile has already flown.
    private void Strike(NVector3 at)
    {
        _struck = true;
        // A missile that lands sooner than it was going to, by a boost or as the view closes, cuts
        // the sound of it coming in short.
        Stop(ref _flyIn, FlyInSound);
        var manager = TacticalManager.Get();
        var bounds = _map.PlayableAreaBounds;
        var tilePosition = _map.WorldToTilePos(new Vector3(
            Math.Clamp(at.X, bounds.xMin + 0.5f, bounds.xMax - 0.5f), at.Y, Math.Clamp(at.Z, bounds.yMin + 0.5f, bounds.yMax - 0.5f)));
        var tile = _map.GetTile(tilePosition.x, tilePosition.y);
        var skill = new OffmapAbilityAction(_ability).GetSkill();
        if (manager == null || tile == null || skill == null)
        {
            Context.Log.Warn("missile drone: the missile has no tile to strike, no use is spent");
            return;
        }
        ShowRocket(_ability, false);
        const UsageParameter landed = UsageParameter.IgnoreUsabilityCheck | UsageParameter.Free | UsageParameter.InstantResolve;
        if (!skill.Use(tile, landed))
        {
            Context.Log.Warn("missile drone: the strike was refused, no use is spent");
            return;
        }
        manager.GetDelayedOffmapAbilities().ResetAvailableState(_ability.InstanceId);
        manager.InvokeOnOffmapAbilityUsed(_ability, tile);
    }

    // The strike's projectile is a field of the mod's own skill template. It is left off after a
    // strike and comes back only when vanilla's targeting takes over, since the skill may still be
    // resolving as the view closes.
    private void ShowRocket(OffmapAbilityInstance ability, bool shown)
    {
        var template = ability.SkillTemplate;
        if (template == null)
            return;
        _rocket ??= template.ProjectileData;
        template.ProjectileData = shown ? _rocket : null;
    }

    public override void OnTemplatesApplied() => _rocket = null;

    // GFL2's missile, or vanilla's rocket where the mod's own is missing.
    private GameObject MakeMissile()
    {
        var prefab = Context.Assets.Load<GameObject>(MissilePath);
        if (prefab == null)
        {
            Context.Log.Warn($"missile drone: '{MissilePath}' is not in the mod bundles, vanilla's rocket flies instead");
            _rocket ??= _ability.SkillTemplate?.ProjectileData;
            prefab = _rocket?.Prefab;
        }
        if (prefab == null)
            return null;
        var missile = Object.Instantiate(prefab);
        missile.SetActive(false);
        return missile;
    }

    private void PlaceMissile()
    {
        if (_missile == null)
            return;
        var (yaw, pitch) = Facing(_watched - _missilePosition);
        var rotation = MissileFlight.Rotation(yaw, pitch);
        _missile.transform.SetPositionAndRotation(new Vector3(_missilePosition.X, _missilePosition.Y, _missilePosition.Z),
            new Quaternion(rotation.X, rotation.Y, rotation.Z, rotation.W));
    }

    // The view opens on what the tactical camera was looking at, from the same side.
    private void AimWhereTheCameraLooked()
    {
        var transform = _camera.transform;
        var eye = transform.position;
        var look = transform.forward;
        var ground = _map.GetElevation(eye, false);
        var reach = look.y < -0.05f ? (ground - eye.y) / look.y : 40f;
        _aim = OnMap(new NVector3(eye.x + look.x * reach, 0f, eye.z + look.z * reach));
        _watched = _aim;
        _orbit = transform.eulerAngles.y + 180f;
        var bounds = _map.PlayableAreaBounds;
        _centre = OnMap(new NVector3((bounds.xMin + bounds.xMax) * 0.5f, 0f, (bounds.yMin + bounds.yMax) * 0.5f));
    }

    private NVector3 OnMap(NVector3 at)
    {
        var bounds = _map.PlayableAreaBounds;
        at.X = Math.Clamp(at.X, bounds.xMin + 1f, bounds.xMax - 1f);
        at.Z = Math.Clamp(at.Z, bounds.yMin + 1f, bounds.yMax - 1f);
        at.Y = _map.GetElevation(new Vector3(at.X, 0f, at.Z), false);
        return at;
    }

    private void ReadZoom()
    {
        _wheel += MouseWheel.Notches();
        var step = VanillaBinds.WasPressed(KeyBindPlayerSetting.CamZoomIn) ? 1 : VanillaBinds.WasPressed(KeyBindPlayerSetting.CamZoomOut) ? -1 : 0;
        if (MathF.Abs(_wheel) >= 1f)
        {
            step = _wheel > 0f ? 1 : -1;
            _wheel = 0f;
        }
        var zoom = Math.Clamp(_zoom + step, 0, ZoomFovs.Length - 1);
        if (zoom == _zoom)
            return;
        _zoom = zoom;
        Sound.Click();
    }

    // The mouse and the keys turn the camera where the drone carries it. A pixel of the mouse is a
    // pixel of the picture at every zoom.
    private void TurnCamera(float dt)
    {
        var fov = ZoomFovs[_zoom];
        var right = VanillaBinds.Axis(KeyBindPlayerSetting.CamPanLeft, KeyBindPlayerSetting.CamPanRight) * KeyTurnSpeed * fov * dt;
        var up = VanillaBinds.Axis(KeyBindPlayerSetting.CamPanDown, KeyBindPlayerSetting.CamPanUp) * KeyTurnSpeed * fov * dt;
        if (_phaseTime > MouseSettleSeconds && Mouse.current is { } mouse)
        {
            var moved = mouse.delta.ReadValue();
            right += moved.x * fov / Screen.height;
            up += moved.y * fov / Screen.height;
        }
        if (right == 0f && up == 0f)
            return;
        var (yaw, pitch) = Facing(_aim - _drone);
        yaw += right / MathF.Max(0.1f, MathF.Cos(pitch * DegToRad));
        pitch = Math.Clamp(pitch + up, -89f, LowestPitch);
        var reach = (_drone.Y - _aim.Y) / MathF.Tan(-pitch * DegToRad);
        _aim = OnMap(new NVector3(_drone.X + MathF.Sin(yaw * DegToRad) * reach, 0f, _drone.Z + MathF.Cos(yaw * DegToRad) * reach));
    }

    private void PlaceDrone(float dt, bool snap = false)
    {
        _orbit = (_orbit + OrbitDegreesPerSecond * dt) % 360f;
        _drone = _centre + new NVector3(MathF.Sin(_orbit * DegToRad) * DroneDistance, DroneHeight, MathF.Cos(_orbit * DegToRad) * DroneDistance);
        var target = _phase == Phase.Aim || _phase == Phase.Closed ? _aim : _watched;
        _ground = snap ? target.Y : _ground + (target.Y - _ground) * (1f - MathF.Exp(-GroundResponse * dt));
        var (yaw, pitch) = Facing(target with { Y = _ground } - _drone);
        _heading = (yaw % 360f + 360f) % 360f;
        var rotation = MissileFlight.Rotation(yaw, pitch);
        _camera.transform.SetPositionAndRotation(new Vector3(_drone.X, _drone.Y, _drone.Z),
            new Quaternion(rotation.X, rotation.Y, rotation.Z, rotation.W));
        _camera.fieldOfView = ZoomFovs[_zoom];
        Listen(target);
    }

    // The battlefield is heard from some way towards the drone, as something far off, since from the
    // drone itself it could not be heard at all. The tactical camera puts its listener back as it
    // takes the screen again.
    private void Listen(NVector3 at)
    {
        if (_ear == null)
            return;
        var ear = at + NVector3.Normalize(_drone - at) * ListenDistance;
        _ear.transform.position = new Vector3(ear.X, ear.Y, ear.Z);
    }

    private static (float Yaw, float Pitch) Facing(NVector3 way)
        => (MathF.Atan2(way.X, way.Z) / DegToRad, MathF.Atan2(way.Y, MathF.Sqrt(way.X * way.X + way.Z * way.Z)) / DegToRad);

    private void DrawHud()
    {
        _hud.Fit();
        if (Time.unscaledTime >= _nextUnits)
            RefreshUnits();
        var manual = _phase == Phase.Manual;
        var over = manual ? _flight.Position : _phase == Phase.Aim ? _aim : _watched;
        var tile = _map.WorldToTilePos(new Vector3(over.X, over.Y, over.Z));
        _hud.SetReadings(manual ? _flight.Heading : _heading,
            $"{tile.x:00}·{tile.y:00}",
            manual ? _flight.Altitude : _drone.Y - _ground,
            manual ? $"{_flight.Speed:0} M/S" : $"{ZoomFovs[0] / ZoomFovs[_zoom]:0.0}X",
            _zoom / (ZoomFovs.Length - 1f));

        var endangered = 0;
        _hud.BeginMarks();
        foreach (var (actor, friend) in _units)
        {
            if (!actor.IsAlive() || actor.GetTile() is not { } under)
                continue;
            _hud.Mark(_camera, Place(actor), friend, hold: !friend);
            if (friend && Math.Abs(under.GetX() - tile.x) <= BlastTiles && Math.Abs(under.GetZ() - tile.y) <= BlastTiles)
                endangered++;
        }
        _hud.EndMarks();
        if (_phase is Phase.Aim or Phase.Manual)
            _hud.SetWarning(endangered);
    }

    // Everyone the strike can hit: the enemies, and in the other colour whoever is not one.
    private void RefreshUnits()
    {
        _nextUnits = Time.unscaledTime + UnitRefreshSeconds;
        _units.Clear();
        var manager = TacticalManager.Get();
        if (manager == null)
            return;
        foreach (var faction in manager.GetFactions())
            foreach (var actor in Actors(faction))
            {
                if (!actor.IsAlive() || actor.IsContainedWithinAnotherEntity() || actor.GetTile() == null)
                    continue;
                _units.Add((actor, !FalconerTakeover.IsTarget(_viewer, actor)));
            }
    }

    private static IEnumerable<Actor> Actors(BaseFaction faction)
    {
        var actors = faction?.GetActors();
        if (actors == null)
            yield break;
        foreach (var actor in actors)
            if (actor != null)
                yield return actor;
    }

    private static NVector3 Place(Actor actor)
    {
        var at = actor.GetTile()?.GetPos() ?? default;
        return new NVector3(at.x, at.y, at.z);
    }

    private void EnsureDriver()
    {
        if (_driver != null)
            return;
        if (!_driverRegistered)
        {
            ClassInjector.RegisterTypeInIl2Cpp<MissileDroneDriver>();
            _driverRegistered = true;
        }
        _driver = new GameObject("WOMENACE.MissileDrone");
        Object.DontDestroyOnLoad(_driver);
        _driver.AddComponent(Il2CppType.Of<MissileDroneDriver>());
    }
}

public sealed class MissileDroneDriver : MonoBehaviour
{
    public MissileDroneDriver(IntPtr pointer) : base(pointer) { }

    public void LateUpdate() => MissileDroneViewSystem.Tick();
}
