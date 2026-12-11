using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.Injection;
using Il2CppMenace.Tactical;
using Il2CppMenace.Tactical.AI;
using Il2CppMenace.Tactical.Skills;
using Il2CppMenace.Tactical.TileEffects;
using Jiangyu.Sdk;
using UnityEngine;

namespace WOMENACE.Code;

// Team Porcelain's SPARCS Round (active.porcelain_sparcs_round): its shell flies to a point over
// the aimed tile (its Airburst's BurstHeight) and opens into a camera pod, which reveals a disc
// around the tile and marks the enemies on it.
//
// The tile effects. The round lays tile_effect.porcelain_sparcs_reveal over its disc and
// tile_effect.porcelain_sparcs_pod, a reveal that also carries the pod, on the aimed tile. Each
// is tracked from TileEffectHandler.AssignToTile to its OnRemoved. AssignToTile is hooked rather
// than the reveal's own OnAdded, because the game compiles RevealMapTileEffectHandler.OnAdded and
// OnRoundStart to one body, which the loader refuses to patch.
//
// The pod. AirburstSystem flies the launcher's shell to the burst point and drops the round's own
// submunition from there to the tile. The submunition's renderers are destroyed, so nothing is
// seen between the shell and the pod. The pod tile effect's spawned object is the pod
// (porcelain/sparcs/main), kept for its 3 rounds. The prefab carries the hover: its root stands
// on the tile and the pod is a child held at the round's BurstHeight above it, where the shell
// opened. A tile effect stands its object at a random spot inside the tile, so each frame puts
// the root back on the tile's centre and turns the pod on its rotor with a bob.
//
// The reveal. RevealMapTileEffectHandler reveals its tile once, when it is added and at each
// round start (RevealTile: Tile.AddVisibility for the player, the fog texture and the detection
// of the unit on the tile). TacticalManager.RecalculateVisibilityBasedOnVision starts each vision
// update with Map.ClearVisibility and then adds every actor's sight, so a one-off reveal is gone
// at the next update. Each SPARCS reveal tile is revealed again straight after every clear, which
// holds the disc in view for the whole of its 3 rounds.
//
// The mark. When the pod lands, and again at each round start while it stands
// (TileEffectHandler.StartRound), every enemy on the disc takes vanilla's Designated Target, whose
// 2 turns a fresh mark restarts. An enemy is a unit of an AI faction not allied with the player
// and not neutral or civilian, the bystanders Pierce.IsHostileTo leaves out. The disc is the
// round's own (its Airburst's Disc, rounded as the game draws its circles).
public sealed class PorcelainRoundsSystem : JiangyuSystem
{
    private const string SparcsId = "active.porcelain_sparcs_round";
    private const string MarkId = "effect.designated_target";
    private const string RevealId = "tile_effect.porcelain_sparcs_reveal";
    private const string PodId = "tile_effect.porcelain_sparcs_pod";

    private const float PodSpin = 90f;
    private const float BobHeight = 0.15f;

    internal static PorcelainRoundsSystem Instance { get; private set; }

    private readonly List<RevealMapTileEffectHandler> _reveals = new();
    private readonly List<RevealMapTileEffectHandler> _pods = new();
    private GameObject _driver;
    private bool _driverRegistered;
    private bool _driverFailed;
    private bool _podFailed;
    private Airburst _round;

    public override void OnInit()
    {
        Instance = this;
        // ArcProjectile replaces SetTarget without calling the base one, so both are patched, as
        // AirburstSystem patches them.
        foreach (var type in new[] { "Il2CppMenace.Tactical.Projectile", "Il2CppMenace.Tactical.ArcProjectile" })
            Context.Patches.Postfix(type, "SetTarget", OnProjectileTarget);
        Context.Patches.Postfix("Il2CppMenace.Tactical.TileEffects.TileEffectHandler", "AssignToTile", OnEffectAssigned);
        Context.Patches.Postfix("Il2CppMenace.Tactical.TileEffects.TileEffectHandler", "StartRound", OnEffectRoundStart);
        Context.Patches.Postfix("Il2CppMenace.Tactical.TileEffects.RevealMapTileEffectHandler", "OnRemoved", OnRevealRemoved);
        Context.Patches.Postfix("Il2CppMenace.Tactical.Map", "ClearVisibility", OnVisibilityCleared);
    }

    public override void OnSceneLoaded(int buildIndex, string sceneName) => ClearAll();

    public override void OnUnload()
    {
        ClearAll();
        if (_driver != null)
            UnityEngine.Object.Destroy(_driver);
        _driver = null;
        Instance = null;
    }

    private void ClearAll()
    {
        _reveals.Clear();
        _pods.Clear();
        _round = null;
    }

    // The round's Airburst, whose BurstHeight the pod hovers at and whose Disc it marks.
    private Airburst Round() => _round ??= Airburst.Of(Templates.ById<SkillTemplate>(SparcsId));

    // The round's submunition, not the shell AirburstSystem fires with the same skill: its data is
    // the round's own ProjectileData. Its renderers go, so only the shell and then the pod are seen.
    private void OnProjectileTarget(PatchInfo info)
    {
        try
        {
            if (info.Instance is not Projectile projectile)
                return;
            var template = projectile.m_Skill?.GetTemplate()?.TryCast<SkillTemplate>();
            if (template == null || template.GetID() != SparcsId
                || projectile.m_Data == null || template.ProjectileData == null
                || projectile.m_Data.Pointer != template.ProjectileData.Pointer)
                return;
            foreach (var renderer in projectile.GetComponentsInChildren<Renderer>(true))
                UnityEngine.Object.Destroy(renderer);
        }
        catch (Exception ex)
        {
            Context.Log.Warn($"porcelain rounds: hiding the SPARCS submunition failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private static RevealMapTileEffectHandler SparcsEffect(PatchInfo info, out bool pod)
    {
        var handler = (info.Instance as Il2CppSystem.Object)?.TryCast<RevealMapTileEffectHandler>();
        var id = handler?.GetTemplate()?.GetID();
        pod = id == PodId;
        return pod || id == RevealId ? handler : null;
    }

    private void OnEffectAssigned(PatchInfo info)
    {
        try
        {
            if (SparcsEffect(info, out var pod) is not { } handler)
                return;
            if (!_reveals.Exists(h => h.Pointer == handler.Pointer))
                _reveals.Add(handler);
            if (!pod || _pods.Exists(h => h.Pointer == handler.Pointer))
                return;
            _pods.Add(handler);
            EnsureDriver();
            MarkDisc(handler.GetTile());
        }
        catch (Exception ex)
        {
            Context.Log.Warn($"porcelain rounds: tracking a SPARCS effect failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    // Only a pod still tracked and still on its tile marks again: one removed at the end of its
    // last round has left both.
    private void OnEffectRoundStart(PatchInfo info)
    {
        try
        {
            if (SparcsEffect(info, out var pod) is not { } handler || !pod
                || !_pods.Exists(h => h.Pointer == handler.Pointer)
                || handler.GetTile() is not { } tile)
                return;
            MarkDisc(tile);
        }
        catch (Exception ex)
        {
            Context.Log.Warn($"porcelain rounds: SPARCS round start failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private void MarkDisc(Tile centre)
    {
        var tm = TacticalManager.Get();
        var mark = Templates.ById<SkillTemplate>(MarkId);
        if (tm == null || centre == null || mark == null)
            return;
        var reach = Round()?.Disc ?? 0;
        int cx = centre.GetX(), cz = centre.GetZ();
        foreach (var baseFaction in tm.GetFactions())
        {
            var faction = baseFaction?.TryCast<AIFaction>();
            if (faction == null || faction.IsAlliedWithPlayer())
                continue;
            foreach (var actor in faction.GetActors())
            {
                if (actor == null || !actor.IsAlive() || actor.GetTile() is not { } tile)
                    continue;
                var type = actor.GetFaction();
                if (type == FactionType.Neutral || type == FactionType.Civilian)
                    continue;
                int dx = tile.GetX() - cx, dz = tile.GetZ() - cz;
                if (dx * dx + dz * dz > reach * reach + 1)
                    continue;
                // Designated Target does not stack: a second Add refreshes the mark already there
                // and reports a refusal, which is no failure here.
                var held = SkillEffects.FindInstance(actor.GetSkills(), mark) != null;
                SkillEffects.TryAddEffect(actor, mark, held ? null : message => Context.Log.Warn($"porcelain rounds: {message}"));
            }
        }
    }

    internal void Tick()
    {
        if (_pods.Count == 0)
            return;
        var now = Time.time;
        var height = Round()?.BurstHeight ?? 0f;
        for (var i = _pods.Count - 1; i >= 0; i--)
        {
            try
            {
                var handler = _pods[i];
                var root = handler.m_WorldObject?.transform;
                var tile = handler.GetTile();
                if (root == null || tile == null)
                    continue;
                root.position = tile.GetPos();
                if (root.childCount == 0)
                    continue;
                var pod = root.GetChild(0);
                pod.localPosition = new Vector3(0f, height + BobHeight * MathF.Sin(now * MathF.PI), 0f);
                // A turn about the vertical axis, built here rather than through Quaternion.Euler,
                // which is a native call.
                var half = now * PodSpin * MathF.PI / 360f;
                pod.localRotation = new Quaternion(0f, MathF.Sin(half), 0f, MathF.Cos(half));
            }
            catch (Exception ex)
            {
                _pods.RemoveAt(i);
                if (!_podFailed)
                {
                    _podFailed = true;
                    Context.Log.Warn($"porcelain rounds: moving a SPARCS pod failed: {ex.GetType().Name}: {ex.Message}");
                }
            }
        }
    }

    private void OnRevealRemoved(PatchInfo info)
    {
        try
        {
            if (SparcsEffect(info, out _) is not { } handler)
                return;
            _reveals.RemoveAll(h => h.Pointer == handler.Pointer);
            _pods.RemoveAll(h => h.Pointer == handler.Pointer);
        }
        catch (Exception ex)
        {
            Context.Log.Warn($"porcelain rounds: ending a SPARCS effect failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private void OnVisibilityCleared(PatchInfo info)
    {
        if (_reveals.Count == 0)
            return;
        for (var i = _reveals.Count - 1; i >= 0; i--)
        {
            try
            {
                _reveals[i].RevealTile();
            }
            catch
            {
                _reveals.RemoveAt(i);
            }
        }
    }

    private void EnsureDriver()
    {
        if (_driverFailed || _driver != null)
            return;
        try
        {
            if (!_driverRegistered)
            {
                ClassInjector.RegisterTypeInIl2Cpp<PorcelainPodDriver>();
                _driverRegistered = true;
            }
            _driver = new GameObject("WOMENACE.PorcelainPods");
            UnityEngine.Object.DontDestroyOnLoad(_driver);
            _driver.AddComponent(Il2CppType.Of<PorcelainPodDriver>());
        }
        catch (Exception ex)
        {
            _driverFailed = true;
            Context.Log.Warn($"porcelain rounds: pod driver failed: {ex.Message}");
        }
    }
}

public sealed class PorcelainPodDriver : MonoBehaviour
{
    public PorcelainPodDriver(IntPtr pointer) : base(pointer) { }

    public void Update()
    {
        try { PorcelainRoundsSystem.Instance?.Tick(); }
        catch { }
    }
}
