using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.Injection;
using Il2CppMenace.Items;
using Il2CppMenace.Tactical;
using Il2CppMenace.Tactical.Skills;
using Jiangyu.Sdk;
using UnityEngine;

namespace WOMENACE.Code;

// The Mangi jeep's seats: the crew inside, who are not drawn, and the roof gunner, who turns with
// the vehicle's light weapon.
//
// MountedInfantry hands its points out by element index, so the order of the jeep's points decides
// who sits where: five for the vehicle itself, then the bed from the sixth model on. The points
// inside the cab are named mount_inside, and a body there stands taller than the roof. The
// component is the game's own, which the mod's bundle cannot carry, so it is added when the first
// soldier boards.
//
// The gun is a vanilla light turret. While the vehicle aims, the turret's own Animator turns
// lt_yaw and tilts lt_pitch, and afterwards it holds the last angle. The jeep's slot
// (chassis_mount_02) stands at the hatch centre, so each frame this system moves lt_root round
// the hatch to the side the gun faces, and turns the ring with the gunner on it by the same
// angle. The slot itself stays still, because TargetAimComp measures the aim angle from the
// position and forward of the aim anchor, and a turning anchor would feed back into the aim.
//
// The turret's own base and column are taller than the gunner's place in the hatch allows, so they
// are not drawn, and the gun sits on the post the jeep's ring carries. Every light gun made for the
// carrier is built on the same base and column.
//
// The game mounts the gun through one method, for the roster's preview and for a vehicle in a mission
// alike, and the jeep is followed from then on, with or without a gunner.
//
// It runs in LateUpdate, since the turret's clips write lt_root and lt_yaw every frame.
//
// Any squad can board. A humanoid body (the dolls and every vanilla soldier) takes the gun's grips
// through HumanoidGunner. Any other body turns with the ring in its own idle.
//
// The pilot can take the gun too (JeepGunSystem). A vehicle's crew has no body in a mission, so one
// is made for as long as the pilot stands there.
//
// The enemy's jeep fires with or without its squad, so it has a Mangi gunner of its own from the
// start, a body made the same way. Its squad all sits inside, unseen. Nothing of the game's knows
// of that body, so it is shown and hidden along with the jeep as the player's sight of it changes.
//
// Getting out is in JeepExits.
public sealed class GunnerMountSystem : JiangyuSystem
{
    internal static GunnerMountSystem Instance { get; private set; }

    private const string GunnerPoint = "mount_gunner";
    private const string InsidePoint = "mount_inside";
    private const string BedPoint = "mount_bed";
    // The node of the jeep that carries the humanoid gunner clips' controller.
    private const string ControllerNode = "gunner_controller";
    // The squad vanilla's own pilots are drawn as on foot, for one who names none.
    private const string FallbackSquad = "player_squad.kubra";
    // Every enemy jeep's id starts with this, and the armour carries the body of its gunner.
    private const string EnemyJeep = "enemy.wmgfl_mangi_jeep";
    private const string CrewArmor = "armor.wmgfl_mangi_plating";
    private const string TurretRoot = "lt_root";
    private const string TurretYaw = "lt_yaw";
    private const string TurretPitch = "lt_pitch";
    private const string TurretBase = "turrets_carrier_light_base";
    private const string TurretColumn = "turrets_carrier_light_body";

    // Metres from the hatch centre to the gun, the ORBIT the jeep's ring is modelled to.
    private const float Orbit = 1.0f;

    private static readonly int Aiming = Animator.StringToHash("AimingWithThisSlot");
    private static readonly int Shoot = Animator.StringToHash("Shoot_Single");
    private static readonly int GunAim = Animator.StringToHash("GunAim");
    private static readonly int GunFire = Animator.StringToHash("GunFire");
    private static readonly int GunPitch = Animator.StringToHash("GunPitch");

    private sealed class Mount
    {
        public Transform Ring;
        public Quaternion RingRest;
        public Vector3 RingAxis;
        public Transform Root, Yaw, Pitch;
        public Animator Turret;
        public IntPtr Gunner;
        public Animator Body;
        public HumanoidGunner Humanoid;
        // The body made for the pilot, or for the enemy jeep's own gunner.
        public GameObject Made;
        // For the enemy's gunner: the jeep, one of its renderers, and the renderers that follow it.
        public Element Vehicle;
        public Renderer Seen;
        public bool Shown;
        public readonly List<Renderer> Skins = new();
        public readonly List<Renderer> Stowed = new();
    }

    private readonly Dictionary<IntPtr, Mount> _mounts = new();
    private readonly Dictionary<IntPtr, List<Renderer>> _inside = new();
    private readonly List<IntPtr> _gone = new();
    private static bool _driverRegistered;
    private GameObject _driver;
    private bool _failed;
    private JeepExits _exits;

    public override void OnInit()
    {
        Instance = this;
        _exits = new JeepExits(Context);
        Context.Patches.Postfix("Il2CppMenace.Strategy.ModularVehicleSystem", "VisuallyMountWeapons", OnGunMounted);
        Context.Patches.Prefix("Il2CppMenace.Tactical.Element", "OnEnteredContainer", OnEntering);
        Context.Patches.Postfix("Il2CppMenace.Tactical.Element", "OnEnteredContainer", OnEntered);
        Context.Patches.Prefix("Il2CppMenace.Tactical.Element", "OnLeftContainer", OnLeft);
        Context.Patches.Postfix("Il2CppMenace.Tactical.Element", "OnSpawned", OnSpawned);
        Context.Patches.Postfix("Il2CppMenace.Strategy.ItemsModularVehicle", "SetAnimatorTrigger", OnTurretTrigger);
        Context.Patches.Prefix("Il2CppMenace.Tactical.PathMover", "StartPath", OnStartPath);
    }

    public override void OnSceneLoaded(int buildIndex, string sceneName)
    {
        // A jeep can be made and boarded before the last of its scenes has loaded, so only what was
        // destroyed goes.
        foreach (var (key, mount) in _mounts)
            if (mount.Ring == null)
                _gone.Add(key);
        Forget();
        _failed = false;
        foreach (var (key, hidden) in _inside)
            if (hidden.TrueForAll(renderer => renderer == null))
                _gone.Add(key);
        foreach (var key in _gone)
            _inside.Remove(key);
        _gone.Clear();
        _exits.Forget();
    }

    public override void OnUnload()
    {
        _mounts.Clear();
        _inside.Clear();
        _exits.Clear();
        if (_driver != null)
            UnityEngine.Object.Destroy(_driver);
        _driver = null;
        Instance = null;
    }

    private void OnGunMounted(PatchInfo info)
    {
        try
        {
            if (info.Args[1] is not Transform vehicle || vehicle == null)
                return;
            // The roster passes its whole stage, where the jeep shown before can still stand.
            foreach (var node in vehicle.GetComponentsInChildren<Transform>(true))
            {
                if (node.name != GunnerPoint)
                    continue;
                var mount = MountOf(node.parent);
                // A changed gun leaves its old one destroyed in the slot.
                if (FindTurret(mount))
                    Follow(mount);
                EnsureDriver();
            }
        }
        catch (Exception ex) { Context.Log.Warn($"gunner mount: mounting failed: {ex.Message}"); }
    }

    private Mount MountOf(Transform ring)
    {
        if (!_mounts.TryGetValue(ring.Pointer, out var mount))
        {
            mount = new Mount { Ring = ring, RingRest = ring.localRotation };
            _mounts[ring.Pointer] = mount;
        }
        return mount;
    }

    private void Forget()
    {
        foreach (var key in _gone)
            _mounts.Remove(key);
        _gone.Clear();
    }

    private void OnEntering(PatchInfo info)
    {
        try
        {
            var elements = (info.Args[0] as Il2CppSystem.Object)?.TryCast<Actor>()?.GetElements();
            if (elements == null || elements.Count == 0)
                return;
            var vehicle = elements[0].gameObject;
            if (vehicle.GetComponentInChildren<MountedInfantry>() != null)
                return;
            Transform gunner = null;
            var inside = new List<Transform>();
            var bed = new List<Transform>();
            foreach (var node in vehicle.GetComponentsInChildren<Transform>())
            {
                if (node.name == GunnerPoint)
                    gunner = node;
                else if (node.name.StartsWith(InsidePoint, StringComparison.Ordinal))
                    inside.Add(node);
                else if (node.name.StartsWith(BedPoint, StringComparison.Ordinal))
                    bed.Add(node);
            }
            if (inside.Count == 0)
                return;
            var points = new List<Transform>();
            if (gunner != null)
                points.Add(gunner);
            points.AddRange(inside.OrderBy(p => p.name, StringComparer.Ordinal));
            points.AddRange(bed.OrderBy(p => p.name, StringComparer.Ordinal));
            var seats = vehicle.AddComponent<MountedInfantry>();
            seats.MountAnimationMode = MountAnimationMode.Standing;
            seats.MountPoints = points.ToArray();
        }
        catch (Exception ex) { Context.Log.Warn($"gunner mount: seating failed: {ex.Message}"); }
    }

    private void OnEntered(PatchInfo info)
    {
        if (info.Instance is not Element element)
            return;
        try
        {
            var point = element.transform.parent;
            if (point == null)
                return;
            if (_exits.Board(element, point))
                EnsureDriver();
            var crewed = point.name == GunnerPoint && SeatCrew((info.Args[0] as Il2CppSystem.Object)?.TryCast<Actor>());
            if (crewed || point.name.StartsWith(InsidePoint, StringComparison.Ordinal))
            {
                var hidden = new List<Renderer>();
                Hide(element, hidden, "");
                _inside[element.Pointer] = hidden;
                return;
            }
            if (point.name != GunnerPoint)
                return;
            Seat(MountOf(point.parent), element);
            EnsureDriver();
        }
        catch (Exception ex) { Context.Log.Warn($"gunner mount: boarding failed: {ex.Message}"); }
    }

    private void OnSpawned(PatchInfo info)
    {
        try
        {
            SeatCrew((info.Instance as Element)?.m_Entity?.TryCast<Actor>());
        }
        catch (Exception ex) { Context.Log.Warn($"gunner mount: crewing failed: {ex.Message}"); }
    }

    private void OnLeft(PatchInfo info)
    {
        if (info.Instance is not Element element)
            return;
        try
        {
            if (_inside.Remove(element.Pointer, out var hidden))
                Show(hidden);
            foreach (var mount in _mounts.Values)
                if (mount.Gunner == element.Pointer)
                    Unseat(mount);
            _exits.Leave(element);
            // The pilot can change seats again once the squad is out.
            if (element.m_Entity?.IsPlayer() == true)
                JeepGunSystem.Instance?.Refresh();
        }
        catch (Exception ex) { Context.Log.Warn($"gunner mount: leaving failed: {ex.Message}"); }
    }

    private void OnStartPath(PatchInfo info)
    {
        _exits.OnStartPath(info);
        if (_exits.Busy)
            EnsureDriver();
    }

    private static void Seat(Mount mount, Element element)
    {
        Unseat(mount);
        mount.Gunner = element.Pointer;
        var body = element.GetComponentInChildren<Animator>();
        var clips = body != null && body.isHuman ? Clips(mount.Ring) : null;
        if (clips == null)
            return;
        mount.Humanoid = new HumanoidGunner(body, element.transform, clips);
        mount.Body = body;
        // The hands are on the vehicle's gun, so the body's own guns are put away.
        foreach (var hand in new[] { HumanBodyBones.LeftHand, HumanBodyBones.RightHand })
            Hide(body.GetBoneTransform(hand), mount.Stowed, "");
    }

    internal void SeatPilot(Actor jeep)
    {
        var mount = MountOf(jeep);
        if (mount == null || mount.Made != null)
            return;
        if (!SeatMade(mount, "pilot_at_gun", root => PilotBody(jeep, root)))
            Context.Log.Warn("gunner mount: the pilot has no body to show at the gun");
    }

    // Puts the enemy jeep's own gunner at its gun. False for any other vehicle, and for a jeep whose
    // gunner could not be made, which shows one of its squad there instead.
    private bool SeatCrew(Actor jeep)
    {
        if (jeep?.GetTemplate()?.GetID()?.StartsWith(EnemyJeep, StringComparison.Ordinal) != true)
            return false;
        var elements = jeep.GetElements();
        if (elements == null || elements.Count == 0 || elements[0] == null)
            return false;
        var vehicle = elements[0];
        Transform ring = null;
        foreach (var node in vehicle.GetComponentsInChildren<Transform>(true))
            if (node.name == GunnerPoint)
                ring = node.parent;
        if (ring == null)
            return false;
        var mount = MountOf(ring);
        if (mount.Body != null)
            return mount.Made != null;
        var models = Templates.ById<ArmorTemplate>(CrewArmor)?.MaleModels;
        var prefab = models != null && models.Count > 0 ? models[0] : null;
        if (prefab == null || !SeatMade(mount, "crew_at_gun", root => UnityEngine.Object.Instantiate(prefab, root, false)))
        {
            Context.Log.Warn("gunner mount: the enemy jeep's gunner has no body to show");
            return false;
        }
        mount.Vehicle = vehicle;
        var renderers = vehicle.GetRenderers();
        mount.Seen = renderers != null && renderers.Count > 0 ? renderers[0].GetFirstRenderer() : null;
        mount.Shown = true;
        foreach (var renderer in mount.Made.GetComponentsInChildren<Renderer>(true))
        {
            if (!renderer.enabled)
                continue;
            if (mount.Seen != null)
                renderer.renderingLayerMask = mount.Seen.renderingLayerMask;
            mount.Skins.Add(renderer);
        }
        FollowSight(mount);
        return true;
    }

    private static void FollowSight(Mount mount)
    {
        if (mount.Seen == null || mount.Seen.enabled == mount.Shown)
            return;
        mount.Shown = !mount.Shown;
        foreach (var renderer in mount.Skins)
            if (renderer != null)
                renderer.enabled = mount.Shown;
    }

    // False if there is no humanoid body or the jeep has no clips for one.
    private bool SeatMade(Mount mount, string name, Func<Transform, GameObject> make)
    {
        var clips = Clips(mount.Ring);
        var seat = mount.Ring.Find(GunnerPoint);
        if (clips == null || seat == null)
            return false;
        Unseat(mount);
        // The body stands under a root of its own, as a soldier's does under its element.
        var root = new GameObject(name);
        root.transform.SetParent(seat, false);
        mount.Made = root;
        try
        {
            var made = make(root.transform);
            var body = made != null ? made.GetComponentInChildren<Animator>() : null;
            if (body == null || !body.isHuman)
            {
                Unseat(mount);
                return false;
            }
            foreach (var node in root.GetComponentsInChildren<Transform>(true))
                node.gameObject.layer = seat.gameObject.layer;
            foreach (var collider in root.GetComponentsInChildren<Collider>(true))
                collider.enabled = false;
            foreach (var part in root.GetComponentsInChildren<Rigidbody>(true))
                part.isKinematic = true;
            body.applyRootMotion = false;
            body.fireEvents = false;
            body.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            mount.Humanoid = new HumanoidGunner(body, root.transform, clips);
            mount.Body = body;
            EnsureDriver();
            return true;
        }
        catch
        {
            Unseat(mount);
            throw;
        }
    }

    internal void UnseatPilot(Actor jeep)
    {
        var mount = MountOf(jeep);
        if (mount != null && mount.Made != null)
            Unseat(mount);
    }

    private Mount MountOf(Actor jeep)
    {
        var elements = jeep.GetElements();
        if (elements == null || elements.Count == 0)
            return null;
        var vehicle = elements[0].transform;
        foreach (var mount in _mounts.Values)
            if (mount.Ring != null && mount.Ring.IsChildOf(vehicle))
                return mount;
        return null;
    }

    // A Doll in the outfit she wears, and anyone else in the fatigues their squad starts in.
    private GameObject PilotBody(Actor jeep, Transform root)
    {
        var tag = Affinity.CharacterTag(jeep);
        var asset = Transmog.BodyAssetFor(tag, Transmog.SelectionFor(Context, tag));
        var prefab = asset != null ? Context.Assets.Load<GameObject>(asset) : null;
        if (prefab != null)
        {
            BodyFeet.Repair(prefab, Context.Log.Warn);
            BodySlots.Join(prefab, Context.Log.Warn);
            SpringBoneSystem.Instance?.NoteBodyPrefab(prefab);
            return UnityEngine.Object.Instantiate(prefab, root, false);
        }
        var leader = jeep.TryCast<UnitActor>()?.GetLeader()?.LeaderTemplate;
        var squad = leader?.InfantryUnitTemplate ?? Templates.ById<EntityTemplate>(FallbackSquad);
        if (squad == null)
            return null;
        prefab = EntityVisuals.DetermineArmorPrefab(squad, null, 0, leader?.Gender ?? default, null, leader, new Il2CppMenace.Tools.PseudoRandom(1));
        if (prefab == null)
            return null;
        var body = UnityEngine.Object.Instantiate(prefab, root, false);
        if (leader != null)
            EntityVisuals.StitchHeadToBody(body, 0, leader);
        return body;
    }

    private static RuntimeAnimatorController Clips(Transform ring)
    {
        for (var node = ring.parent; node != null; node = node.parent)
        {
            var carrier = node.Find(ControllerNode);
            if (carrier != null)
                return carrier.GetComponent<Animator>()?.runtimeAnimatorController;
        }
        return null;
    }

    // forceRenderingOff leaves Renderer.enabled to the game, which switches it for its own reasons.
    internal static void Hide(Component body, List<Renderer> hidden, string prefix)
    {
        foreach (var renderer in body.GetComponentsInChildren<Renderer>(true))
        {
            if (renderer.forceRenderingOff || !renderer.name.StartsWith(prefix, StringComparison.Ordinal))
                continue;
            renderer.forceRenderingOff = true;
            hidden.Add(renderer);
        }
    }

    internal static void Show(List<Renderer> hidden)
    {
        foreach (var renderer in hidden)
            if (renderer != null)
                renderer.forceRenderingOff = false;
        hidden.Clear();
    }

    private static void Unseat(Mount mount)
    {
        mount.Humanoid?.Release();
        Show(mount.Stowed);
        if (mount.Made != null)
            UnityEngine.Object.Destroy(mount.Made);
        mount.Made = null;
        mount.Vehicle = null;
        mount.Seen = null;
        mount.Skins.Clear();
        mount.Body = null;
        mount.Humanoid = null;
        mount.Gunner = IntPtr.Zero;
    }

    // Every shot sends the turret its trigger here, so a burst kicks the gunner once a round.
    private void OnTurretTrigger(PatchInfo info)
    {
        if (_mounts.Count == 0 || info.Args[1] is not int hash || hash != Shoot)
            return;
        try
        {
            var actor = (info.Args[0] as Il2CppSystem.Object)?.TryCast<Skill>()?.GetActor();
            var elements = actor?.GetElements();
            if (elements == null || elements.Count == 0)
                return;
            var vehicle = elements[0].transform;
            foreach (var mount in _mounts.Values)
                if (mount.Body != null && mount.Ring != null && mount.Ring.IsChildOf(vehicle))
                    mount.Body.SetTrigger(GunFire);
        }
        catch (Exception ex) { Context.Log.Warn($"gunner mount: fire failed: {ex.Message}"); }
    }

    internal void Tick()
    {
        JeepGunSystem.Instance?.Tick();
        _exits.Tick();
        if (_mounts.Count == 0 || _failed)
            return;
        try
        {
            foreach (var (key, mount) in _mounts)
            {
                if (mount.Ring == null)
                {
                    // The jeep was destroyed, and the game has moved the gun to the slot of the
                    // same name on the wreck, which stands on the ring's post.
                    if (mount.Root != null)
                        mount.Root.localPosition = Vector3.zero;
                    Unseat(mount);
                    _gone.Add(key);
                }
                else
                {
                    if (mount.Vehicle != null)
                    {
                        if (mount.Vehicle.IsAlive())
                            FollowSight(mount);
                        else
                            Unseat(mount);
                    }
                    if (mount.Root != null)
                        Follow(mount);
                }
            }
            Forget();
        }
        catch (Exception ex)
        {
            // Once a frame is too often to repeat a warning, so the first failure stops the system.
            _failed = true;
            Context.Log.Warn($"gunner mount: stopped: {ex.Message}");
        }
    }

    private static bool FindTurret(Mount mount)
    {
        foreach (var node in mount.Ring.parent.GetComponentsInChildren<Transform>(true))
        {
            if (node.name != TurretRoot)
                continue;
            var yaw = node.Find(TurretYaw);
            var pitch = yaw != null ? yaw.Find(TurretPitch) : null;
            if (pitch == null)
                continue;
            foreach (var pedestal in new[] { node.Find(TurretBase), yaw.Find(TurretColumn) })
                if (pedestal != null)
                    Hide(pedestal, new List<Renderer>(), "");
            mount.Yaw = yaw;
            mount.Pitch = pitch;
            mount.Turret = TurretAnimator(node);
            // The ring's own axes are its bone's, so the turret's upright is carried into them.
            mount.RingAxis = mount.Ring.parent.InverseTransformDirection(node.parent.up);
            // Last, since a mount with a root is followed.
            mount.Root = node;
            return true;
        }
        return false;
    }

    // A walk by hand, because the generic GetComponentInParent that takes in inactive objects makes a
    // Cast<T> the runtime rejects.
    private static Animator TurretAnimator(Transform node)
    {
        for (; node != null; node = node.parent)
        {
            var animator = node.GetComponent<Animator>();
            if (animator != null)
                return animator;
        }
        return null;
    }

    private static void Follow(Mount mount)
    {
        var q = mount.Yaw.localRotation;
        var yaw = Math.Atan2(2 * (q.x * q.z + q.w * q.y), 1 - 2 * (q.x * q.x + q.y * q.y));
        mount.Root.localPosition = new Vector3((float)Math.Sin(yaw) * Orbit, 0f, (float)Math.Cos(yaw) * Orbit);
        mount.Ring.localRotation = Quaternion.AngleAxis((float)(yaw * 180 / Math.PI), mount.RingAxis) * mount.RingRest;

        if (mount.Body == null)
            return;
        var p = mount.Pitch.localRotation;
        var up = Math.Asin(Math.Clamp(2 * (p.y * p.z - p.w * p.x), -1, 1)) * 180 / Math.PI;
        mount.Body.SetFloat(GunPitch, (float)up);
        mount.Body.SetBool(GunAim, mount.Turret != null && mount.Turret.GetBool(Aiming));
        mount.Humanoid?.Hold(mount.Root.parent, Orbit, (float)yaw, (float)(up * Math.PI / 180));
    }

    internal void EnsureDriver()
    {
        if (_driver != null)
            return;
        if (!_driverRegistered)
        {
            ClassInjector.RegisterTypeInIl2Cpp<GunnerMountDriver>();
            _driverRegistered = true;
        }
        _driver = new GameObject("WOMENACE.GunnerMount");
        UnityEngine.Object.DontDestroyOnLoad(_driver);
        _driver.AddComponent(Il2CppType.Of<GunnerMountDriver>());
    }
}

public sealed class GunnerMountDriver : MonoBehaviour
{
    public GunnerMountDriver(IntPtr pointer) : base(pointer) { }

    public void LateUpdate() => GunnerMountSystem.Instance?.Tick();
}
