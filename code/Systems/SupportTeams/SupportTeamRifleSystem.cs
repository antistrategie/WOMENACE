using AccessTools = HarmonyLib.AccessTools;
using HarmonyMethod = HarmonyLib.HarmonyMethod;
using HarmonyPatcher = HarmonyLib.Harmony;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.Injection;
using Il2CppInterop.Runtime.InteropTypes;
using Il2CppMenace.Tactical;
using Il2CppMenace.Tactical.Skills;
using Jiangyu.Sdk;
using UnityEngine;

namespace WOMENACE.Code;

// Drives a support team's opt-in innate rifle ability (configured via SupportTeams.Team.Rifle).
//
// A support team is a single MENACE Element holding the whole crew and heavy weapon under one
// Animator with AimWithVisualSlot set to EntireModel. Letting vanilla aim or animate the rifle
// skill would spin the entire team (including a deployed tripod weapon) and trigger Layer 0's
// heavy-weapon AimIn/Fire clips. Instead, for teams whose registry entry carries a RifleMember:
// - Element.SetAiming and both Element.AimAt overloads are intercepted for the team's rifle skill,
//   leaving Layer 0 and the team root untouched while borrowing the target world direction.
// - Layer 1 ("Rifle", avatar-masked to the rifle member and her rifle prop) plays RifleAim and
//   RifleFire while Layer 0 continues holding whichever stance (Idle, IdleDeployed, SetUp) the crew
//   is in.
// - In LateUpdate (after the Animator poses Layer 0 and Layer 1), only the rifle member and her
//   rifle prop are anchored to her stance's standing XZ position and rotated about that vertical
//   axis to face the target. Transforms stay aimed across Update and coroutines (never reverted
//   early), and constant-curve nodes are restored right inside LateUpdate before re-applying.
// - Skill.GetMuzzle, Element.GetSpawnpoint, and Element.GetSpawnpoints route muzzle flashes and
//   projectiles to the rifle prop's muzzle2 transform instead of the heavy weapon's cached m_Muzzle.
public sealed class SupportTeamRifleSystem : JiangyuSystem
{
    private const string RifleLayerName = "Rifle";
    private const string AimingParam = "RifleAiming";
    private const string FireParam = "RifleFire";
    private const string AimStateName = "RifleAim";
    private const string FireStateName = "RifleFire";
    private const string SpeedParam = "Speed";
    private const string RootBoneName = "Root_M";

    private const float BlendInRate = 3.5f;
    private const float BlendOutRate = 2.8f;
    private const float TurnSmoothTime = 0.16f;
    private const float MaxTurnSpeedDeg = 240f;
    private const float BurstTailSeconds = 0.35f;

    internal static SupportTeamRifleSystem Instance { get; private set; }

    private HarmonyPatcher _harmony;
    private readonly Dictionary<IntPtr, RiflePose> _poses = new();
    private readonly List<IntPtr> _done = new();

    private Element _swapElement;
    private GameObject _swapSaved;
    private RiflePose _swapPose;
    private bool _swapActive;

    private static bool _driverRegistered;
    private GameObject _driver;
    private bool _driverFailed;

    private sealed class RiflePose
    {
        public Element Element;
        public SupportTeams.Team Team;
        public Animator Animator;
        public int RifleLayer;
        public Transform PrefabRoot;
        public Transform Member;
        public Transform RootM;
        public Transform Prop;
        public Transform Muzzle;

        // Standing XZ position in PrefabRoot local space, captured while Layer 1 weight is zero
        // so RifleAim/RifleFire stay planted on whichever stance (Idle, IdleDeployed, SetUp) the
        // rifle member was standing in.
        public Vector3 AnchorLocalXZ;

        public bool Aiming;
        public bool Firing;
        public float HoldUntil;
        public float FireUntil;
        public float NextFireAt;
        public float FireInterval;
        public bool HasTarget;
        public Vector3 TargetWorld;

        public float Weight;
        public float CurrentYaw;
        public float YawVelocity;

        // Saved pre-offset and post-offset local transforms for Member and Prop. Unity's runtime
        // Animator skips constant curves (Member's armature object is static across all states).
        // Checking whether the Animator overwrote each transform at the top of LateUpdate restores
        // untouched constant curves without ever reverting Member, Prop, or muzzle2 during Update
        // when delayed burst shots and muzzle flashes spawn.
        public bool Applied;
        public Vector3 PreMemberPos;
        public Quaternion PreMemberRot;
        public Vector3 AppliedMemberPos;
        public Quaternion AppliedMemberRot;
        public Vector3 PrePropPos;
        public Quaternion PrePropRot;
        public Vector3 AppliedPropPos;
        public Quaternion AppliedPropRot;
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

        // Element.AimAt has two 3-parameter overloads (Tile and Vector3), so patch both by exact
        // parameter types through Harmony.
        _harmony = new HarmonyPatcher("WOMENACE.SupportTeamRifleSystem");
        var aimTile = AccessTools.DeclaredMethod(typeof(Element), nameof(Element.AimAt),
                new[] { typeof(Tile), typeof(AimParams), typeof(Skill) })
            ?? throw new MissingMethodException(typeof(Element).FullName, nameof(Element.AimAt));
        var aimPos = AccessTools.DeclaredMethod(typeof(Element), nameof(Element.AimAt),
                new[] { typeof(Vector3), typeof(AimParams), typeof(Skill) })
            ?? throw new MissingMethodException(typeof(Element).FullName, nameof(Element.AimAt));
        _harmony.Patch(aimTile, prefix: new HarmonyMethod(typeof(SupportTeamRifleSystem), nameof(OnAimAtTile)));
        _harmony.Patch(aimPos, prefix: new HarmonyMethod(typeof(SupportTeamRifleSystem), nameof(OnAimAtPosition)));
    }

    public override void OnSceneLoaded(int buildIndex, string sceneName) => ClearAll();

    public override void OnUnload()
    {
        try { _harmony?.UnpatchSelf(); }
        finally
        {
            _harmony = null;
            RestoreSwap();
            ClearAll();
            if (_driver != null)
            {
                UnityEngine.Object.Destroy(_driver);
                _driver = null;
            }
            if (Instance == this)
                Instance = null;
        }
    }

    private void ClearAll()
    {
        RestoreSwap();
        foreach (var pose in _poses.Values)
        {
            ForceRevert(pose);
            ResetLayer(pose);
        }
        _poses.Clear();
        _done.Clear();
    }

    private void RestoreSwap()
    {
        if (!_swapActive)
            return;
        _swapActive = false;
        try
        {
            if (_swapElement != null)
                _swapElement.m_Muzzle = _swapSaved;
        }
        catch { }
        _swapElement = null;
        _swapSaved = null;
        _swapPose = null;
    }

    private static void ResetLayer(RiflePose pose)
    {
        try
        {
            if (pose.Animator == null)
                return;
            pose.Animator.SetBool(AimingParam, false);
            if (pose.RifleLayer >= 0)
                pose.Animator.SetLayerWeight(pose.RifleLayer, 0f);
        }
        catch { }
    }

    private bool EnsureDriver()
    {
        if (_driverFailed)
            return false;
        try
        {
            if (_driver != null)
                return true;
            if (!_driverRegistered)
            {
                ClassInjector.RegisterTypeInIl2Cpp<SupportTeamRifleDriver>();
                _driverRegistered = true;
            }
            _driver = new GameObject("WOMENACE.SupportTeamRifle");
            UnityEngine.Object.DontDestroyOnLoad(_driver);
            _driver.AddComponent(Il2CppType.Of<SupportTeamRifleDriver>());
            return true;
        }
        catch (Exception ex)
        {
            _driverFailed = true;
            Context.Log.Warn($"support team rifle: LateUpdate driver failed: {ex.Message}");
            return false;
        }
    }

    private static SupportTeams.Team MatchRifleSkill(Element element, Skill skill)
    {
        if (element == null || skill == null)
            return null;
        var team = SupportTeams.OfRifleSkill(skill);
        if (team == null || !team.HasRifle)
            return null;
        var entityTeam = SupportTeams.Of(element.GetEntity()?.GetTemplate());
        return entityTeam == team ? team : null;
    }

    private static Element TeamElement(Actor actor, SupportTeams.Team team)
    {
        if (actor == null || team == null)
            return null;
        var entityTeam = SupportTeams.Of(actor.GetTemplate());
        return entityTeam == team ? actor.GetFirstElementOrNull() : null;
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
            var skill = (info.Args[1] as Il2CppObjectBase)?.TryCast<Skill>();
            var team = MatchRifleSkill(element, skill);
            if (aiming && team != null)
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

            if (_poses.TryGetValue(element.Pointer, out var active))
            {
                active.Aiming = false;
                if (!active.Firing)
                    active.Animator?.SetBool(AimingParam, false);
            }
        }
        catch (Exception ex) { Context.Log.Warn($"support team rifle: SetAiming prefix failed: {ex.Message}"); }
    }

    private static bool OnAimAtTile(Element __instance, Tile __0, AimParams __1, Skill __2, ref float __result)
    {
        if (Instance == null || __0 == null)
            return true;
        return Instance.HandleAimAt(__instance, __0.GetPos(), __2, ref __result);
    }

    private static bool OnAimAtPosition(Element __instance, Vector3 __0, AimParams __1, Skill __2, ref float __result)
    {
        if (Instance == null)
            return true;
        return Instance.HandleAimAt(__instance, __0, __2, ref __result);
    }

    // Borrow the target aim direction for the rifle member alone and skip EntireModel rotation so
    // the rest of the crew and heavy weapon stay facing their current direction.
    private bool HandleAimAt(Element element, Vector3 targetWorld, Skill skill, ref float result)
    {
        try
        {
            var team = MatchRifleSkill(element, skill);
            if (team == null)
                return true;
            var pose = GetOrCreatePose(element, team);
            if (pose == null)
                return true;
            pose.HasTarget = true;
            pose.TargetWorld = targetWorld;
            pose.Aiming = true;
            pose.Animator.SetBool(AimingParam, true);
            EnsureDriver();
            result = 0.12f;
            return false;
        }
        catch (Exception ex)
        {
            Context.Log.Warn($"support team rifle: AimAt prefix failed: {ex.Message}");
            return true;
        }
    }

    // MENACE plans the entire burst and samples the muzzle inside Skill.OnUse. Bring the rifle
    // member and rifle prop onto the aimed pose right before planning runs so muzzle2 sits on the
    // shouldered barrel tip pointed at the target tile.
    private void OnSkillUseStart(PatchInfo info)
    {
        try
        {
            var skill = (info.Instance as Il2CppObjectBase)?.TryCast<Skill>();
            var team = SupportTeams.OfRifleSkill(skill);
            if (team == null)
                return;
            var actor = (info.Args is { Count: > 0 } ? info.Args[0] as Il2CppObjectBase : null)?.TryCast<Actor>();
            var tile = (info.Args is { Count: > 1 } ? info.Args[1] as Il2CppObjectBase : null)?.TryCast<Tile>();
            var element = TeamElement(actor, team);
            if (element == null)
                return;
            var pose = GetOrCreatePose(element, team);
            if (pose == null)
                return;
            EnsureDriver();

            if (tile != null)
            {
                pose.HasTarget = true;
                pose.TargetWorld = tile.GetPos();
            }
            RevertIfUnchanged(pose);
            pose.Aiming = true;
            pose.Weight = 1f;
            pose.Animator.SetBool(AimingParam, true);
            pose.Animator.SetLayerWeight(pose.RifleLayer, 1f);
            // Force Layer 1 onto RifleAim immediately so a fast click never samples muzzle2
            // while Layer 1 is still transitioning out of None with the rifle lowered.
            pose.Animator.Play(AimStateName, pose.RifleLayer, 0f);
            if (pose.HasTarget)
            {
                pose.CurrentYaw = DesiredRelativeYaw(pose);
                pose.YawVelocity = 0f;
            }
            pose.Animator.Update(0f);
            ApplyPose(pose);
        }
        catch (Exception ex) { Context.Log.Warn($"support team rifle: OnUse prefix failed: {ex.Message}"); }
    }

    private void OnSkillUseEnd(PatchInfo info)
    {
        try
        {
            var skill = (info.Instance as Il2CppObjectBase)?.TryCast<Skill>();
            var team = SupportTeams.OfRifleSkill(skill);
            if (team == null)
                return;
            var actor = (info.Args is { Count: > 0 } ? info.Args[0] as Il2CppObjectBase : null)?.TryCast<Actor>();
            var element = TeamElement(actor, team);
            if (element == null || !_poses.TryGetValue(element.Pointer, out var pose))
                return;

            if (info.Result is false)
            {
                pose.Firing = false;
                return;
            }

            var template = skill.GetTemplate();
            var reps = template != null ? Mathf.Max(1, template.Repetitions) : 1;
            var delay = template != null ? template.RepetitionDelay : 0.1f;
            var startDelay = template != null ? template.DelayAfterAnimationTrigger : 0f;
            var span = startDelay + Mathf.Max(0, reps - 1) * delay;

            pose.Firing = true;
            pose.FireUntil = Time.time + span;
            pose.HoldUntil = pose.FireUntil + Mathf.Max(BurstTailSeconds, 0.7f);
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
            var skill = (info.Instance as Il2CppObjectBase)?.TryCast<Skill>();
            var team = SupportTeams.OfRifleSkill(skill);
            if (team == null)
                return;
            var actor = (info.Args is { Count: > 0 } ? info.Args[0] as Il2CppObjectBase : null)?.TryCast<Actor>();
            var element = TeamElement(actor, team);
            if (element == null || !_poses.TryGetValue(element.Pointer, out var pose))
                return;

            pose.Aiming = false;
            pose.HoldUntil = Mathf.Max(pose.HoldUntil, Time.time + BurstTailSeconds);
        }
        catch (Exception ex) { Context.Log.Warn($"support team rifle: OnAfterUse postfix failed: {ex.Message}"); }
    }

    // Route Skill.GetMuzzle to the rifle prop's muzzle2 transform instead of the heavy weapon's
    // cached element.m_Muzzle, matching BaySkillSystem so MENACE populates Muzzle natively.
    //
    // Known issue: Skill.GetMuzzle resolves muzzle2 at the exact barrel tip world coordinates and
    // forward vector, but the attached muzzle flash still renders above the rifle member's head
    // in game. Runtime inspection confirmed muzzle2 inherits lossyScale=(100, 100, 100) from the
    // Blender FBX root, so cancelling that parent scale on muzzle2 in BuildSupportTeam (as
    // BuildSummonPrefab does) is the next thing to test.
    private void OnMuzzleEnter(PatchInfo info)
    {
        try
        {
            RestoreSwap();
            var skill = (info.Instance as Il2CppObjectBase)?.TryCast<Skill>();
            var element = (info.Args is { Count: > 1 } ? info.Args[1] as Il2CppObjectBase : null)?.TryCast<Element>();
            var team = MatchRifleSkill(element, skill);
            if (team == null)
                return;
            var pose = GetOrCreatePose(element, team);
            if (pose?.Muzzle == null)
                return;
            _swapElement = element;
            _swapSaved = element.m_Muzzle;
            _swapPose = pose;
            _swapActive = true;
            element.m_Muzzle = pose.Muzzle.gameObject;
        }
        catch
        {
            RestoreSwap();
        }
    }

    private void OnMuzzleExit(PatchInfo info) => RestoreSwap();

    private Transform ActiveRifleMuzzle(PatchInfo info)
    {
        if (info.Args is not { Count: > 0 } args || args[0] is not string name
            || !name.Contains("muzzle", StringComparison.OrdinalIgnoreCase))
            return null;
        var element = (info.Instance as Il2CppObjectBase)?.TryCast<Element>();
        if (element == null)
            return null;
        if (_swapActive && _swapElement != null && _swapElement.Pointer == element.Pointer && _swapPose?.Muzzle != null)
            return _swapPose.Muzzle;
        var actor = (element.GetEntity() as Il2CppObjectBase)?.TryCast<Actor>();
        var active = actor?.GetActiveSkill();
        var team = MatchRifleSkill(element, active);
        if (team == null)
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

    private void OnGetSpawnpoints(PatchInfo info)
    {
        try
        {
            var muzzle = ActiveRifleMuzzle(info);
            if (muzzle == null)
                return;
            var list = (info.Args is { Count: > 3 } args ? args[3] as Il2CppObjectBase : null)
                ?.TryCast<Il2CppSystem.Collections.Generic.List<Spawnpoint>>();
            if (list == null)
                return;
            for (var i = 0; i < list.Count; i++)
            {
                var point = list[i];
                if (point != null)
                    point.Transform = muzzle;
            }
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
        var member = FindDescendant(root, team.Rifle.MemberNode);
        var prop = FindDescendant(root, team.Rifle.PropNode);
        var rootM = member != null ? FindDescendant(member, RootBoneName) : null;
        var muzzle = prop != null ? FindDescendant(prop, team.Rifle.MuzzleName) : null;
        if (member == null || prop == null || rootM == null)
        {
            Context.Log.Warn($"support team rifle: '{team.Name}' missing node(s) member={member != null} prop={prop != null} rootM={rootM != null}");
            return null;
        }
        if (muzzle == null)
            Context.Log.Warn($"support team rifle: '{team.Name}' missing muzzle node '{team.Rifle.MuzzleName}' under '{team.Rifle.PropNode}'");

        var localAnchor = root.InverseTransformPoint(rootM.position);
        localAnchor.y = 0f;

        var pose = new RiflePose
        {
            Element = element,
            Team = team,
            Animator = animator,
            RifleLayer = layer,
            PrefabRoot = root,
            Member = member,
            RootM = rootM,
            Prop = prop,
            Muzzle = muzzle,
            AnchorLocalXZ = localAnchor,
        };
        _poses[key] = pose;
        return pose;
    }

    internal void TickAll()
    {
        if (_poses.Count == 0)
            return;

        _done.Clear();
        var dt = Time.deltaTime;
        foreach (var (key, pose) in _poses)
        {
            try
            {
                if (pose.Element == null || pose.Animator == null || pose.Member == null || pose.Prop == null
                    || pose.RootM == null || !pose.Animator.gameObject.activeInHierarchy)
                {
                    ForceRevert(pose);
                    _done.Add(key);
                    continue;
                }

                // Restore any constant-curve root transform that the Animator skipped this frame
                // before reading Root_M or deciding whether to tear down the pose.
                RevertIfUnchanged(pose);

                // Abort immediately if the squad starts moving so running never drags an aimed pose.
                if (pose.Animator.GetFloat(SpeedParam) > 0.1f)
                {
                    ResetLayer(pose);
                    _done.Add(key);
                    continue;
                }

                if (pose.Firing)
                {
                    if (Time.time >= pose.HoldUntil)
                    {
                        pose.Firing = false;
                        if (!pose.Aiming)
                            pose.Animator.SetBool(AimingParam, false);
                    }
                    else if (Time.time < pose.FireUntil && Time.time >= pose.NextFireAt)
                    {
                        pose.Animator.CrossFadeInFixedTime(FireStateName, 0.06f, pose.RifleLayer, 0f);
                        pose.NextFireAt = Time.time + pose.FireInterval;
                    }
                }

                var active = pose.Aiming || pose.Firing;
                var targetWeight = active ? 1f : 0f;
                var targetYaw = active && pose.HasTarget ? DesiredRelativeYaw(pose) : 0f;

                pose.Weight = Mathf.MoveTowards(pose.Weight, targetWeight, (active ? BlendInRate : BlendOutRate) * dt);
                pose.CurrentYaw = Mathf.SmoothDampAngle(pose.CurrentYaw, targetYaw, ref pose.YawVelocity, TurnSmoothTime, MaxTurnSpeedDeg, dt);
                pose.Animator.SetLayerWeight(pose.RifleLayer, pose.Weight);

                if (!active && pose.Weight <= 0.001f && Mathf.Abs(pose.CurrentYaw) <= 0.15f)
                {
                    ResetLayer(pose);
                    _done.Add(key);
                    continue;
                }

                ApplyPose(pose);
            }
            catch (Exception ex)
            {
                Context.Log.Warn($"support team rifle: LateUpdate tick failed: {ex.Message}");
                ForceRevert(pose);
                ResetLayer(pose);
                _done.Add(key);
            }
        }

        foreach (var key in _done)
            _poses.Remove(key);
    }

    private static float DesiredRelativeYaw(RiflePose pose)
    {
        var anchorWorld = pose.PrefabRoot.TransformPoint(pose.AnchorLocalXZ);
        var toTarget = pose.TargetWorld - anchorWorld;
        toTarget.y = 0f;
        if (toTarget.sqrMagnitude < 1e-4f)
            return 0f;
        var fwd = pose.PrefabRoot.forward;
        fwd.y = 0f;
        if (fwd.sqrMagnitude < 1e-4f)
            return 0f;
        var desired = Mathf.Atan2(toTarget.x, toTarget.z) * Mathf.Rad2Deg;
        var baseYaw = Mathf.Atan2(fwd.x, fwd.z) * Mathf.Rad2Deg;
        return Mathf.DeltaAngle(baseYaw, desired);
    }

    // Translates the rifle member and her rifle prop from the Animator's evaluated XZ back onto
    // her stance's standing XZ anchor, then pivots both about that vertical axis by CurrentYaw.
    private static void ApplyPose(RiflePose pose)
    {
        RevertIfUnchanged(pose);

        pose.PreMemberPos = pose.Member.localPosition;
        pose.PreMemberRot = pose.Member.localRotation;
        pose.PrePropPos = pose.Prop.localPosition;
        pose.PrePropRot = pose.Prop.localRotation;

        var evalLocal = pose.PrefabRoot.InverseTransformPoint(pose.RootM.position);
        evalLocal.y = 0f;
        var shiftLocal = pose.AnchorLocalXZ - evalLocal;
        var shiftWorld = pose.PrefabRoot.TransformVector(shiftLocal);
        pose.Member.position += shiftWorld;
        pose.Prop.position += shiftWorld;

        if (Mathf.Abs(pose.CurrentYaw) > 0.01f)
        {
            var anchorWorld = pose.PrefabRoot.TransformPoint(pose.AnchorLocalXZ);
            pose.Member.RotateAround(anchorWorld, Vector3.up, pose.CurrentYaw);
            pose.Prop.RotateAround(anchorWorld, Vector3.up, pose.CurrentYaw);
        }

        pose.AppliedMemberPos = pose.Member.localPosition;
        pose.AppliedMemberRot = pose.Member.localRotation;
        pose.AppliedPropPos = pose.Prop.localPosition;
        pose.AppliedPropRot = pose.Prop.localRotation;
        pose.Applied = true;
    }

    private static bool SameTransform(Transform t, Vector3 pos, Quaternion rot)
        => (t.localPosition - pos).sqrMagnitude < 1e-8f && Mathf.Abs(Quaternion.Dot(t.localRotation, rot)) > 0.999999f;

    private static void RevertIfUnchanged(RiflePose pose)
    {
        if (!pose.Applied)
            return;
        pose.Applied = false;
        try
        {
            if (pose.Member != null && SameTransform(pose.Member, pose.AppliedMemberPos, pose.AppliedMemberRot))
            {
                pose.Member.localPosition = pose.PreMemberPos;
                pose.Member.localRotation = pose.PreMemberRot;
            }
            if (pose.Prop != null && SameTransform(pose.Prop, pose.AppliedPropPos, pose.AppliedPropRot))
            {
                pose.Prop.localPosition = pose.PrePropPos;
                pose.Prop.localRotation = pose.PrePropRot;
            }
        }
        catch { }
    }

    private static void ForceRevert(RiflePose pose)
    {
        if (!pose.Applied)
            return;
        pose.Applied = false;
        try
        {
            if (pose.Member != null)
            {
                pose.Member.localPosition = pose.PreMemberPos;
                pose.Member.localRotation = pose.PreMemberRot;
            }
            if (pose.Prop != null)
            {
                pose.Prop.localPosition = pose.PrePropPos;
                pose.Prop.localRotation = pose.PrePropRot;
            }
        }
        catch { }
    }

    private static Transform FindDescendant(Transform root, string name)
    {
        if (root == null || string.IsNullOrEmpty(name))
            return null;
        foreach (var t in root.GetComponentsInChildren<Transform>(true))
            if (t.name == name)
                return t;
        return null;
    }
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
