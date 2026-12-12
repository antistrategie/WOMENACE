using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.Injection;
using Il2CppInterop.Runtime.InteropTypes;
using Il2CppMenace.States;
using Il2CppMenace.Tactical;
using Il2CppMenace.Tactical.Skills;
using Jiangyu.Sdk;
using UnityEngine;
using NQuaternion = System.Numerics.Quaternion;
using NVector3 = System.Numerics.Vector3;

namespace WOMENACE.Code;

// Drives a support team's innate rifle skill (SupportTeams.Team.Rifle).
//
// A support team is a single MENACE Element holding the whole crew and heavy weapon under one
// Animator with AimWithVisualSlot set to EntireModel. Letting vanilla aim or animate the rifle
// skill would spin the entire team (including a deployed tripod weapon) and trigger Layer 0's
// heavy-weapon AimIn/Fire clips. Instead:
// - The rifle skill overrides its aim slot to None, so vanilla's Element.AimAt turns nothing.
//   Element.SetAiming is intercepted for it, so Layer 0 never raises the heavy weapon.
// - Layer 1 ("Rifle", avatar-masked to the rifle member and her rifle prop) plays RifleAim and
//   RifleFire while Layer 0 keeps holding whichever stance (Idle, IdleDeployed, SetUp) the crew
//   is in.
// - While the skill is selected the rifle member turns to the tile under the cursor, which
//   TacticalState tracks for the skill's own aim, and when it is used she turns to the target
//   tile. In LateUpdate (after the Animator poses both layers) she and her rifle prop are
//   anchored to her stance's standing XZ position and rotated about that vertical axis.
// - Element.GetSpawnpoint and GetSpawnpoints send the skill's muzzle and spawn points to a
//   stand-in for the rifle prop's muzzle2. The flash's parts simulate in world space, and Unity
//   updates particles after the Animator and before LateUpdate, so a flash on muzzle2 itself
//   would emit where the Animator leaves the rifle, still facing the team's way. The stand-in
//   sits under the prefab root, where the Animator never moves it, and LateUpdate puts it on
//   muzzle2 once the turn is applied.
public sealed class SupportTeamRifleSystem : JiangyuSystem
{
    private const string RifleLayerName = "Rifle";
    private const string RootBoneName = "Root_M";
    private const string StandInName = "wmgfl_rifle_muzzle";

    private static readonly int AimingParam = Animator.StringToHash("RifleAiming");
    private static readonly int FireParam = Animator.StringToHash("RifleFire");
    private static readonly int AimState = Animator.StringToHash("RifleAim");
    private static readonly int FireState = Animator.StringToHash("RifleFire");
    private static readonly int SpeedParam = Animator.StringToHash("Speed");

    private const float BlendInRate = 3.5f;
    private const float BlendOutRate = 2.8f;
    private const float TurnSmoothTime = 0.16f;
    private const float MaxTurnSpeedDeg = 240f;
    private const float BurstTailSeconds = 0.35f;
    private const float FireHoldSeconds = 0.7f;
    private const float DegToRad = MathF.PI / 180f;

    internal static SupportTeamRifleSystem Instance { get; private set; }

    private readonly Dictionary<IntPtr, RiflePose> _poses = new();
    private readonly List<IntPtr> _done = new();

    // The pose whose muzzle Skill.GetMuzzle is resolving, so the spawn point lookups made inside
    // that call answer with this pose's muzzle without asking which skill is active.
    private RiflePose _resolving;

    private static bool _driverRegistered;
    private GameObject _driver;
    private bool _driverFailed;

    private sealed class RiflePose
    {
        public Element Element;
        public SupportTeams.Team Team;
        public Animator Animator;
        public GameObject Body;
        public int RifleLayer;
        public Transform PrefabRoot;
        public Transform Member;
        public Transform RootM;
        public Transform Prop;
        public Transform Wrist;
        public NVector3 RestGrip;

        // muzzle2 on the rifle's tip and the stand-in the skill fires from, set together.
        public Transform Tip;
        public Transform Muzzle;

        // Standing XZ position in PrefabRoot local space, captured while Layer 1 weight is zero
        // so RifleAim/RifleFire stay planted on whichever stance (Idle, IdleDeployed, SetUp) the
        // rifle member was standing in.
        public NVector3 AnchorLocalXZ;

        public bool Aiming;
        public bool Firing;
        public float HoldUntil;
        public float FireUntil;
        public float NextFireAt;
        public float FireInterval;
        public bool HasTarget;
        public NVector3 TargetWorld;

        public float Weight;
        public float CurrentYaw;
        public float YawVelocity;

        // Keep the turn through Update. LateUpdate removes it only from channels the Animator
        // did not write, using the local values read back after placement.
        public bool Applied;
        public Vector3 PreMemberPos;
        public Quaternion PreMemberRot;
        public NVector3 AppliedMemberPos;
        public NQuaternion AppliedMemberRot;
        public Vector3 PrePropPos;
        public Quaternion PrePropRot;
        public NVector3 AppliedPropPos;
        public NQuaternion AppliedPropRot;
    }

    // A transform's world frame read once, so points and vectors move in and out of its space in
    // System.Numerics rather than through a native call each.
    private readonly struct Frame
    {
        private readonly NVector3 _position;
        private readonly NQuaternion _rotation;
        private readonly NVector3 _scale;

        public Frame(Transform t)
        {
            _position = N(t.position);
            _rotation = N(t.rotation);
            _scale = N(t.lossyScale);
        }

        public NVector3 Forward => NVector3.Transform(NVector3.UnitZ, _rotation);
        public NVector3 ToLocal(NVector3 world) => NVector3.Transform(world - _position, NQuaternion.Conjugate(_rotation)) / _scale;
        public NVector3 ToWorld(NVector3 local) => _position + ToWorldVector(local);
        public NVector3 ToWorldVector(NVector3 local) => NVector3.Transform(local * _scale, _rotation);
    }

    public override void OnInit()
    {
        Instance = this;
        Context.Patches.Prefix("Il2CppMenace.Tactical.Element", "SetAiming", OnSetAiming);
        Context.Patches.Prefix("Il2CppMenace.Tactical.Skills.Skill", "OnUse", 3, OnSkillUseStart);
        Context.Patches.Postfix("Il2CppMenace.Tactical.Skills.Skill", "OnUse", 3, OnSkillUseEnd);
        Context.Patches.Postfix("Il2CppMenace.Tactical.Skills.Skill", "OnAfterUse", 1, OnSkillAfterUse);
        Context.Patches.Prefix("Il2CppMenace.Tactical.Skills.Skill", "GetMuzzle", 7, OnMuzzleEnter);
        Context.Patches.Postfix("Il2CppMenace.Tactical.Skills.Skill", "GetMuzzle", 7, OnMuzzleExit);
        Context.Patches.Postfix("Il2CppMenace.Tactical.Element", "GetSpawnpoint", 3, OnGetSpawnpoint);
        Context.Patches.Postfix("Il2CppMenace.Tactical.Element", "GetSpawnpoints", 4, OnGetSpawnpoints);
    }

    public override void OnSceneLoaded(int buildIndex, string sceneName) => ClearAll();

    public override void OnUnload()
    {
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
        _resolving = null;
        foreach (var pose in _poses.Values)
        {
            Revert(pose, onlyUnchanged: false);
            ResetLayer(pose);
        }
        _poses.Clear();
        _done.Clear();
    }

    private static void ResetLayer(RiflePose pose)
    {
        try
        {
            if (pose.Animator == null)
                return;
            pose.Animator.SetBool(AimingParam, false);
            pose.Animator.SetLayerWeight(pose.RifleLayer, 0f);
        }
        catch { }
    }

    private void EnsureDriver()
    {
        if (_driverFailed || _driver != null)
            return;
        try
        {
            if (!_driverRegistered)
            {
                ClassInjector.RegisterTypeInIl2Cpp<SupportTeamRifleDriver>();
                _driverRegistered = true;
            }
            _driver = new GameObject("WOMENACE.SupportTeamRifle");
            UnityEngine.Object.DontDestroyOnLoad(_driver);
            _driver.AddComponent(Il2CppType.Of<SupportTeamRifleDriver>());
        }
        catch (Exception ex)
        {
            _driverFailed = true;
            Context.Log.Warn($"support team rifle: LateUpdate driver failed: {ex.Message}");
        }
    }

    private static T Arg<T>(PatchInfo info, int index) where T : Il2CppObjectBase
        => (info.Args is { } args && args.Count > index ? args[index] as Il2CppObjectBase : null)?.TryCast<T>();

    // A combat entity keeps its EntityTemplate, which names the team.
    private static bool IsTeamElement(Element element, SupportTeams.Team team)
        => element != null && SupportTeams.Of(element.GetEntity()?.GetTemplate()) == team;

    // The team element a Skill.OnUse or OnAfterUse call is about, when the skill is a team's
    // rifle skill and the acting actor is that team.
    private static Element RifleUser(PatchInfo info, out Skill skill, out SupportTeams.Team team)
    {
        skill = info.Instance as Skill;
        team = SupportTeams.OfRifleSkill(skill);
        if (team == null)
            return null;
        var actor = Arg<Actor>(info, 0);
        return actor != null && SupportTeams.Of(actor.GetTemplate()) == team ? actor.GetFirstElementOrNull() : null;
    }

    // Intercept Element.SetAiming(bool _isAiming, Skill _skill): for a team's rifle skill, route
    // aiming to Layer 1 so Layer 0 never raises the heavy weapon's AimIn clip. When un-aiming or
    // switching to another skill, release Layer 1 (unless a burst is actively firing).
    private void OnSetAiming(PatchInfo info)
    {
        try
        {
            if (info.Instance is not Element element || info.Args is not { Count: > 1 } || info.Args[0] is not bool aiming)
                return;
            if (aiming)
            {
                var team = SupportTeams.OfRifleSkill(Arg<Skill>(info, 1));
                if (team != null && IsTeamElement(element, team))
                {
                    var pose = GetOrCreatePose(element, team);
                    if (pose != null)
                    {
                        pose.Aiming = true;
                        pose.Animator.SetBool(AimingParam, true);
                        EnsureDriver();
                    }
                    info.Skip = true;
                    return;
                }
            }

            if (_poses.TryGetValue(element.Pointer, out var active))
            {
                active.Aiming = false;
                if (!active.Firing)
                    active.Animator?.SetBool(AimingParam, false);
            }
        }
        catch (Exception ex) { Context.Log.Warn($"support team rifle: SetAiming prefix failed: {ex.Message}"); }
    }

    // MENACE plans the entire burst and samples the muzzle inside Skill.OnUse. Bring the rifle
    // member and rifle prop onto the aimed pose right before planning runs so the muzzle sits on
    // the shouldered barrel tip pointed at the target tile.
    private void OnSkillUseStart(PatchInfo info)
    {
        try
        {
            var element = RifleUser(info, out _, out var team);
            if (element == null)
                return;
            var pose = GetOrCreatePose(element, team);
            if (pose == null)
                return;
            EnsureDriver();

            var tile = Arg<Tile>(info, 1);
            if (tile != null)
            {
                pose.HasTarget = true;
                pose.TargetWorld = N(tile.GetPos());
            }
            Revert(pose, onlyUnchanged: true);
            pose.Aiming = true;
            pose.Weight = 1f;
            pose.Animator.SetBool(AimingParam, true);
            pose.Animator.SetLayerWeight(pose.RifleLayer, 1f);
            // Force Layer 1 onto RifleAim immediately so a fast click never samples muzzle2
            // while Layer 1 is still transitioning out of None with the rifle lowered.
            pose.Animator.Play(AimState, pose.RifleLayer, 0f);
            if (pose.HasTarget)
            {
                pose.CurrentYaw = DesiredRelativeYaw(pose, new Frame(pose.PrefabRoot));
                pose.YawVelocity = 0f;
            }
            pose.Animator.Update(0f);
            ApplyPose(pose, new Frame(pose.PrefabRoot), blending: false);
        }
        catch (Exception ex) { Context.Log.Warn($"support team rifle: OnUse prefix failed: {ex.Message}"); }
    }

    private void OnSkillUseEnd(PatchInfo info)
    {
        try
        {
            var element = RifleUser(info, out var skill, out _);
            if (element == null || !_poses.TryGetValue(element.Pointer, out var pose))
                return;

            if (info.Result is false)
            {
                pose.Firing = false;
                return;
            }

            var template = skill.GetTemplate();
            var reps = template != null ? Math.Max(1, (int)template.Repetitions) : 1;
            var delay = template != null ? template.RepetitionDelay : 0.1f;
            var startDelay = template != null ? template.DelayAfterAnimationTrigger : 0f;
            var span = startDelay + (reps - 1) * delay;

            pose.Firing = true;
            pose.FireUntil = Time.time + span;
            pose.HoldUntil = pose.FireUntil + FireHoldSeconds;
            // Match single-shot sustained fire cadence when shots are spaced apart, or re-kick on
            // the fire clip's rhythm for rapid suppressive bursts.
            pose.FireInterval = delay >= 0.35f ? delay : 0.95f;
            pose.NextFireAt = Time.time + pose.FireInterval;
            pose.Animator.SetTrigger(FireParam);
        }
        catch (Exception ex) { Context.Log.Warn($"support team rifle: OnUse postfix failed: {ex.Message}"); }
    }

    private void OnSkillAfterUse(PatchInfo info)
    {
        try
        {
            var element = RifleUser(info, out _, out _);
            if (element == null || !_poses.TryGetValue(element.Pointer, out var pose))
                return;

            pose.Aiming = false;
            pose.HoldUntil = Math.Max(pose.HoldUntil, Time.time + BurstTailSeconds);
        }
        catch (Exception ex) { Context.Log.Warn($"support team rifle: OnAfterUse postfix failed: {ex.Message}"); }
    }

    // Skill.GetMuzzle finds the rifle's muzzle by name through Element.GetSpawnpoint, which
    // OnGetSpawnpoint answers. Marking the pose for the length of the call answers it for this
    // element whichever skill the actor has active.
    private void OnMuzzleEnter(PatchInfo info)
    {
        _resolving = null;
        try
        {
            var team = SupportTeams.OfRifleSkill(info.Instance as Skill);
            if (team == null)
                return;
            var element = Arg<Element>(info, 1);
            if (!IsTeamElement(element, team))
                return;
            var pose = GetOrCreatePose(element, team);
            if (pose?.Muzzle != null)
                _resolving = pose;
        }
        catch { }
    }

    private void OnMuzzleExit(PatchInfo info) => _resolving = null;

    private Transform ActiveRifleMuzzle(PatchInfo info)
    {
        if (!SpawnpointRouting.AsksForMuzzle(info) || info.Instance is not Element element)
            return null;
        if (_resolving is { } resolving && resolving.Element.Pointer == element.Pointer)
            return resolving.Muzzle;
        // Every element's muzzle lookups come through here, so the element's team is read before
        // the active skill.
        var entity = element.GetEntity();
        var team = SupportTeams.Of(entity?.GetTemplate());
        if (team is not { HasRifle: true })
            return null;
        var active = entity.TryCast<Actor>()?.GetActiveSkill();
        if (SupportTeams.OfRifleSkill(active) != team)
            return null;
        return GetOrCreatePose(element, team)?.Muzzle;
    }

    private void OnGetSpawnpoint(PatchInfo info)
    {
        try
        {
            var muzzle = ActiveRifleMuzzle(info);
            if (muzzle != null)
                info.Result = muzzle;
        }
        catch { }
    }

    // The rifle skill fires every shot from its one muzzle.
    private void OnGetSpawnpoints(PatchInfo info)
    {
        try
        {
            var muzzle = ActiveRifleMuzzle(info);
            if (muzzle != null)
                SpawnpointRouting.Retarget(info, muzzle);
        }
        catch { }
    }

    private RiflePose GetOrCreatePose(Element element, SupportTeams.Team team)
    {
        var key = element.Pointer;
        if (_poses.TryGetValue(key, out var existing) && existing.Animator != null && existing.Member != null && existing.Prop != null)
            return existing;

        var animator = element.GetComponentInChildren<Animator>();
        if (animator == null)
            return null;
        var layer = animator.GetLayerIndex(RifleLayerName);
        if (layer < 0)
        {
            Context.Log.Warn($"support team rifle: '{team.Name}' controller has no '{RifleLayerName}' layer");
            return null;
        }

        var root = animator.transform;
        var member = SceneQuery.FindNamed(root, team.Rifle.MemberNode);
        var prop = SceneQuery.FindNamed(root, team.Rifle.PropNode);
        var rootM = SceneQuery.FindNamed(member, RootBoneName);
        var tip = SceneQuery.FindNamed(prop, team.Rifle.MuzzleName);
        if (member == null || prop == null || rootM == null)
        {
            Context.Log.Warn($"support team rifle: '{team.Name}' missing node(s) member={member != null} prop={prop != null} rootM={rootM != null}");
            return null;
        }
        if (tip == null)
            Context.Log.Warn($"support team rifle: '{team.Name}' missing muzzle node '{team.Rifle.MuzzleName}' under '{team.Rifle.PropNode}'");

        var wrist = SceneQuery.FindNamed(member, "Wrist_R");
        var anchor = new Frame(root).ToLocal(N(rootM.position));
        anchor.Y = 0f;

        var pose = new RiflePose
        {
            Element = element,
            Team = team,
            Animator = animator,
            Body = animator.gameObject,
            RifleLayer = layer,
            PrefabRoot = root,
            Member = member,
            RootM = rootM,
            Prop = prop,
            Wrist = wrist,
            RestGrip = wrist != null && tip != null ? new Frame(tip).ToLocal(N(wrist.position)) : default,
            Tip = tip,
            Muzzle = tip != null ? StandIn(root, tip) : null,
            AnchorLocalXZ = anchor,
        };
        _poses[key] = pose;
        return pose;
    }

    // A pose is made afresh each time the rifle is raised, so the stand-in is found again rather
    // than added a second time.
    private static Transform StandIn(Transform root, Transform tip)
    {
        var muzzle = root.Find(StandInName);
        if (muzzle == null)
        {
            muzzle = new GameObject(StandInName).transform;
            muzzle.SetParent(root, false);
        }
        muzzle.SetPositionAndRotation(tip.position, tip.rotation);
        return muzzle;
    }

    internal void TickAll()
    {
        if (_poses.Count == 0)
            return;

        _done.Clear();
        var dt = Time.deltaTime;
        var now = Time.time;
        foreach (var (key, pose) in _poses)
        {
            try
            {
                if (pose.Element == null || pose.Animator == null || pose.Member == null || pose.Prop == null
                    || pose.RootM == null || !pose.Body.activeInHierarchy)
                {
                    Revert(pose, onlyUnchanged: false);
                    _done.Add(key);
                    continue;
                }

                // Read Root_M only after removing any surviving part of the previous turn.
                Revert(pose, onlyUnchanged: true);

                // Abort immediately if the squad starts moving so running never drags an aimed pose.
                if (pose.Animator.GetFloat(SpeedParam) > 0.1f)
                {
                    ResetLayer(pose);
                    _done.Add(key);
                    continue;
                }

                if (pose.Firing)
                {
                    if (now >= pose.HoldUntil)
                    {
                        pose.Firing = false;
                        if (!pose.Aiming)
                            pose.Animator.SetBool(AimingParam, false);
                    }
                    else if (now < pose.FireUntil && now >= pose.NextFireAt)
                    {
                        pose.Animator.CrossFadeInFixedTime(FireState, 0.06f, pose.RifleLayer, 0f);
                        pose.NextFireAt = now + pose.FireInterval;
                    }
                }

                if (pose.Aiming && !pose.Firing)
                    FollowCursor(pose);

                var root = new Frame(pose.PrefabRoot);
                var active = pose.Aiming || pose.Firing;
                var targetWeight = active ? 1f : 0f;
                var targetYaw = active && pose.HasTarget ? DesiredRelativeYaw(pose, root) : 0f;

                // This frame's bones use the previous weight. SetLayerWeight affects the next evaluation.
                var blending = pose.Weight is > 0f and < 1f;
                pose.Weight = MoveTowards(pose.Weight, targetWeight, (active ? BlendInRate : BlendOutRate) * dt);
                pose.CurrentYaw = SmoothDampAngle(pose.CurrentYaw, targetYaw, ref pose.YawVelocity, TurnSmoothTime, MaxTurnSpeedDeg, dt);
                pose.Animator.SetLayerWeight(pose.RifleLayer, pose.Weight);

                if (!active && pose.Weight <= 0.001f && MathF.Abs(pose.CurrentYaw) <= 0.15f)
                {
                    ResetLayer(pose);
                    _done.Add(key);
                    continue;
                }

                ApplyPose(pose, root, blending);
            }
            catch (Exception ex)
            {
                Context.Log.Warn($"support team rifle: LateUpdate tick failed: {ex.Message}");
                Revert(pose, onlyUnchanged: false);
                ResetLayer(pose);
                _done.Add(key);
            }
        }

        foreach (var key in _done)
            _poses.Remove(key);
    }

    // The skill's own aim takes the tile TacticalState.HandleMouseInput puts under the cursor each
    // frame, so reading it here follows the player's target.
    private static void FollowCursor(RiflePose pose)
    {
        var state = TacticalState.Get();
        if (state == null || SupportTeams.OfRifleSkill(state.GetSelectedSkill()) != pose.Team)
            return;
        var tile = state.GetCurrentTile();
        if (tile == null)
            return;
        pose.HasTarget = true;
        pose.TargetWorld = N(tile.GetPos());
    }

    private static float DesiredRelativeYaw(RiflePose pose, Frame root)
    {
        var toTarget = pose.TargetWorld - root.ToWorld(pose.AnchorLocalXZ);
        toTarget.Y = 0f;
        if (toTarget.LengthSquared() < 1e-4f)
            return 0f;
        var fwd = root.Forward;
        fwd.Y = 0f;
        if (fwd.LengthSquared() < 1e-4f)
            return 0f;
        var desired = MathF.Atan2(toTarget.X, toTarget.Z) / DegToRad;
        var baseYaw = MathF.Atan2(fwd.X, fwd.Z) / DegToRad;
        return DeltaAngle(baseYaw, desired);
    }

    // Translates the rifle member and her rifle prop from the Animator's evaluated XZ back onto
    // her stance's standing XZ anchor, pivots both about that vertical axis by CurrentYaw, and
    // puts the stand-in muzzle on the turned muzzle2.
    private static void ApplyPose(RiflePose pose, Frame root, bool blending)
    {
        pose.PreMemberPos = pose.Member.localPosition;
        pose.PreMemberRot = pose.Member.localRotation;
        pose.PrePropPos = pose.Prop.localPosition;
        pose.PrePropRot = pose.Prop.localRotation;

        var evalLocal = root.ToLocal(N(pose.RootM.position));
        evalLocal.Y = 0f;
        var shift = root.ToWorldVector(pose.AnchorLocalXZ - evalLocal);
        var anchor = root.ToWorld(pose.AnchorLocalXZ);
        var turned = MathF.Abs(pose.CurrentYaw) > 0.01f;
        var turn = turned ? NQuaternion.CreateFromAxisAngle(NVector3.UnitY, pose.CurrentYaw * DegToRad) : NQuaternion.Identity;
        // The arm blends through several joints while the prop blends from its own root.
        // The authored holds differ by up to 3.4 cm at the wrist, but halfway through
        // the Idle to RifleAim blend those independent paths separate by 24 cm.
        var propShift = shift;
        if (blending && pose.Wrist != null && pose.Tip != null)
        {
            const float gripSlack = 0.035f;
            var drift = N(pose.Wrist.position) - new Frame(pose.Tip).ToWorld(pose.RestGrip);
            var distance = drift.Length();
            if (distance > gripSlack)
                propShift += drift * (1f - gripSlack / distance);
        }
        Place(pose.Member, shift, anchor, turned, turn);
        Place(pose.Prop, propShift, anchor, turned, turn);
        if (pose.Muzzle is not null)
            pose.Muzzle.SetPositionAndRotation(pose.Tip.position, pose.Tip.rotation);

        pose.AppliedMemberPos = N(pose.Member.localPosition);
        pose.AppliedMemberRot = N(pose.Member.localRotation);
        pose.AppliedPropPos = N(pose.Prop.localPosition);
        pose.AppliedPropRot = N(pose.Prop.localRotation);
        pose.Applied = true;
    }

    // Moves a transform by a world shift, then turns it about a vertical axis through the anchor.
    private static void Place(Transform t, NVector3 shift, NVector3 anchor, bool turned, NQuaternion turn)
    {
        var position = N(t.position) + shift;
        var rotation = N(t.rotation);
        if (turned)
        {
            position = anchor + NVector3.Transform(position - anchor, turn);
            rotation = turn * rotation;
        }
        t.SetPositionAndRotation(U(position), U(rotation));
    }

    // Porcelain's Man clip animates Blanc's armature position, but its rotation is constant
    // across the controller. Unity rewrites the position alone even in SetUp. Testing both
    // together would accumulate the turn on Blanc while her prop follows the animation.
    private static void RestoreChannels(Transform t, Vector3 position, Quaternion rotation,
        NVector3 appliedPosition, NQuaternion appliedRotation, bool onlyUnchanged)
    {
        if (t == null)
            return;
        if (!onlyUnchanged || N(t.localPosition) == appliedPosition)
            t.localPosition = position;
        if (!onlyUnchanged || N(t.localRotation) == appliedRotation)
            t.localRotation = rotation;
    }

    private static void Revert(RiflePose pose, bool onlyUnchanged)
    {
        if (!pose.Applied)
            return;
        pose.Applied = false;
        try
        {
            RestoreChannels(pose.Member, pose.PreMemberPos, pose.PreMemberRot, pose.AppliedMemberPos, pose.AppliedMemberRot, onlyUnchanged);
            RestoreChannels(pose.Prop, pose.PrePropPos, pose.PrePropRot, pose.AppliedPropPos, pose.AppliedPropRot, onlyUnchanged);
        }
        catch { }
    }

    private static float MoveTowards(float current, float target, float maxDelta)
        => MathF.Abs(target - current) <= maxDelta ? target : current + MathF.Sign(target - current) * maxDelta;

    private static float DeltaAngle(float current, float target)
    {
        var delta = (target - current) % 360f;
        if (delta > 180f)
            delta -= 360f;
        else if (delta < -180f)
            delta += 360f;
        return delta;
    }

    // Unity's Mathf.SmoothDampAngle: a critically damped spring towards the target angle, its
    // speed capped, which never overshoots.
    private static float SmoothDampAngle(float current, float target, ref float velocity, float smoothTime, float maxSpeed, float dt)
    {
        if (dt <= 0f)
            return current;
        target = current + DeltaAngle(current, target);
        smoothTime = MathF.Max(0.0001f, smoothTime);
        var omega = 2f / smoothTime;
        var x = omega * dt;
        var decay = 1f / (1f + x + 0.48f * x * x + 0.235f * x * x * x);
        var maxChange = maxSpeed * smoothTime;
        var change = Math.Clamp(current - target, -maxChange, maxChange);
        var goal = target;
        target = current - change;
        var temp = (velocity + omega * change) * dt;
        velocity = (velocity - omega * temp) * decay;
        var output = target + (change + temp) * decay;
        if (goal - current > 0f == output > goal)
        {
            output = goal;
            velocity = 0f;
        }
        // A turn across the wrap can settle at 360 instead of zero and keep the pose alive.
        return DeltaAngle(0f, output);
    }

    private static NVector3 N(Vector3 v) => new(v.x, v.y, v.z);

    private static NQuaternion N(Quaternion q) => new(q.x, q.y, q.z, q.w);

    private static Vector3 U(NVector3 v) => new(v.X, v.Y, v.Z);

    private static Quaternion U(NQuaternion q) => new(q.X, q.Y, q.Z, q.W);
}

public sealed class SupportTeamRifleDriver : MonoBehaviour
{
    public SupportTeamRifleDriver(IntPtr pointer) : base(pointer) { }

    public void LateUpdate()
    {
        try { SupportTeamRifleSystem.Instance?.TickAll(); }
        catch { }
    }
}
