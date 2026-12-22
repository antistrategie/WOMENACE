using System.Runtime.InteropServices;
using Il2CppInterop.Runtime;
using Il2CppMenace.Tactical;
using Il2CppMenace.Tactical.Skills;
using Jiangyu.Sdk;
using UnityEngine;

namespace WOMENACE.Code;

// Shells that burst in the air (Airburst). The first submunition of an airburst skill's
// use also fires the shell from the muzzle to a point above the aimed tile, and every
// submunition starts at that point instead of the muzzle.
//
// BaseProjectileData.CreateProjectile spawns a projectile at its spawn point, gives it its data
// and skill, and asks Projectile.SetTarget for its flight. SetTarget starts the flight from where
// the projectile stands and returns its duration, which CreateProjectile hands back to the skill,
// and the skill lands the hit after it. So SetTarget is where a submunition is moved to the burst
// point, and where its flight time grows by what is left of the shell's, which holds the hit back
// with it. The submunitions are all made while the shell climbs, so they leave the burst together
// and land as far apart as their flights.
// ArcProjectile replaces SetTarget without calling the base one, so both are patched.
// CreateProjectile itself is not patched: Il2CppInterop's trampoline throws for its by-ref
// float, and the projectile is then never made.
//
// A held submunition waits hidden at the burst point. Projectile.Update moves a projectile from
// m_StartTime, so a held one skips its updates until its start. The burst is the skill's
// DefaultImpactEffect, shown at the burst point when the shell gets there.
//
// A round with a Disc lands its submunitions on a filled disc. Skill.GetRandomAoeTile picks each
// one's tile from SkillTemplate.AOETiles, an Odin-serialised bool[,] KDL cannot write, which a
// clone may share with its source, so the round gets a grid of its own. Interop hands the grid
// over as a bare object, so its cells are written straight into the array's data.
public sealed class AirburstSystem : JiangyuSystem
{
    // Submunitions spawn RepetitionDelay apart, so a gap longer than this starts the next use.
    private const float UseGap = 0.75f;

    // An IL2CPP array's elements follow its header: class, monitor, bounds and length.
    private static readonly int ArrayDataOffset = 4 * IntPtr.Size;

    // Airburst skill template pointer -> its round and its shell's projectile data.
    private Dictionary<IntPtr, (Airburst Round, BaseProjectileData Shell)> _rounds;

    // Skill instance pointer -> the burst of its current use.
    private readonly Dictionary<IntPtr, Burst> _bursts = [];

    // Projectile pointer -> the time a held submunition starts falling.
    private readonly Dictionary<IntPtr, float> _held = [];

    // Projectile pointer -> a shell on its way to its burst.
    private readonly Dictionary<IntPtr, Burst> _shells = [];

    private bool _firingShell;

    private sealed class Burst
    {
        public Vector3 Point;
        public float Arrival;
        public float LastShot;
        public GameObject Effect;
    }

    public override void OnInit()
    {
        foreach (var type in new[] { "Il2CppMenace.Tactical.Projectile", "Il2CppMenace.Tactical.ArcProjectile" })
        {
            Context.Patches.Prefix(type, "SetTarget", OnSettingTarget);
            Context.Patches.Postfix(type, "SetTarget", OnTargetSet);
        }
        Context.Patches.Prefix("Il2CppMenace.Tactical.Projectile", "Update", OnProjectileUpdate);
    }

    public override void OnTemplatesApplied()
    {
        _rounds = null;
        Rounds();
    }

    // Projectiles are scene objects and go with the mission's scene.
    public override void OnSceneLoaded(int buildIndex, string sceneName)
    {
        if (Templates.ReadyIn(sceneName))
            Rounds();
        _bursts.Clear();
        _held.Clear();
        _shells.Clear();
    }

    private Dictionary<IntPtr, (Airburst Round, BaseProjectileData Shell)> Rounds()
    {
        if (_rounds != null)
            return _rounds;
        _rounds = [];
        foreach (var skill in Templates.All<SkillTemplate>())
        {
            if (Airburst.Of(skill) is not { } round)
                continue;
            var shell = round.Shell?.ProjectileData;
            if (shell == null)
                Context.Log.Warn($"airburst: '{skill.GetID()}' has no shell to fire");
            _rounds[skill.Pointer] = (round, shell);
            if (round.Disc > 0)
                AssignDisc(skill, round.Disc);
            Context.Log.Debug($"airburst: '{skill.GetID()}' bursts {round.BurstHeight} up, disc {round.Disc}");
        }
        return _rounds;
    }

    // Every tile within reach of the centre, rounded out as the game draws its circles: a tile
    // counts while dx² + dz² <= reach² + 1, so a reach of 3 keeps (3, 1) and drops (3, 2).
    private void AssignDisc(SkillTemplate skill, int reach)
    {
        try
        {
            var size = SkillTemplate.AOE_DIMENSION;
            var centre = size / 2;
            reach = Math.Min(reach, centre);
            var grid = Il2CppSystem.Array.CreateInstance(Il2CppType.Of<bool>(), size, size);
            var cells = grid.Pointer + ArrayDataOffset;
            for (var x = 0; x < size; x++)
                for (var z = 0; z < size; z++)
                {
                    var dx = x - centre;
                    var dz = z - centre;
                    Marshal.WriteByte(cells + x * size + z, (byte)(dx * dx + dz * dz <= reach * reach + 1 ? 1 : 0));
                }
            skill.AOETiles = grid;
        }
        catch (Exception ex)
        {
            Context.Log.Warn($"airburst: setting the disc on '{skill.GetID()}' failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    // The airburst skill a submunition belongs to, or null for any other projectile.
    private Skill AirburstSkill(Projectile projectile, out Airburst round, out BaseProjectileData shell)
    {
        round = null;
        shell = null;
        var skill = projectile?.m_Skill;
        var template = skill?.GetTemplate();
        if (template == null || !Rounds().TryGetValue(template.Pointer, out var entry))
            return null;
        (round, shell) = entry;
        return skill;
    }

    private void OnSettingTarget(PatchInfo info)
    {
        if (_firingShell)
            return;
        try
        {
            if (info.Instance is not Projectile projectile)
                return;
            var skill = AirburstSkill(projectile, out var round, out var shell);
            if (skill == null)
                return;
            var now = Time.time;
            if (!_bursts.TryGetValue(skill.Pointer, out var burst) || now - burst.LastShot > UseGap)
                _bursts[skill.Pointer] = burst = Fire(projectile, skill, round, shell, info.Args?[0] is Vector3 aim ? aim : projectile.transform.position);
            burst.LastShot = now;
            projectile.transform.position = burst.Point;
        }
        catch (Exception ex)
        {
            Context.Log.Warn($"airburst: placing the shot failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    // Starts a burst: the shell leaves the muzzle, where the first submunition was spawned, for
    // the point above the aimed tile.
    private Burst Fire(Projectile first, Skill skill, Airburst round, BaseProjectileData shell, Vector3 aim)
    {
        var ground = skill.GetLastTargetTile()?.GetPos() ?? aim;
        var burst = new Burst
        {
            Point = ground + Vector3.up * round.BurstHeight,
            Effect = skill.GetTemplate()?.TryCast<SkillTemplate>()?.DefaultImpactEffect,
        };
        if (shell == null)
            return burst;
        var shot = new ProjectileParams
        {
            SpawnPoint = first.transform.position,
            ImpactPoint = burst.Point,
            SpawnRotation = first.transform.rotation,
            Skill = skill,
            Repetition = 0,
        };
        var flight = 0f;
        Projectile projectile;
        _firingShell = true;
        try
        {
            projectile = shell.CreateProjectile(shot, ref flight);
        }
        finally
        {
            _firingShell = false;
        }
        burst.Arrival = Time.time + Mathf.Max(0f, flight);
        if (projectile != null)
            _shells[projectile.Pointer] = burst;
        return burst;
    }

    // A submunition of a burst still in the air waits hidden at the burst point until the shell
    // arrives, and its hit waits with it.
    private void OnTargetSet(PatchInfo info)
    {
        if (_firingShell)
            return;
        try
        {
            if (info.Instance is not Projectile projectile || info.Result is not float flight)
                return;
            var skill = AirburstSkill(projectile, out _, out _);
            if (skill == null || !_bursts.TryGetValue(skill.Pointer, out var burst))
                return;
            var wait = burst.Arrival - Time.time;
            if (wait <= 0f)
                return;
            info.Result = flight + wait;
            projectile.m_StartTime += wait;
            projectile.SetMeshAndEmittersVisible(false);
            _held[projectile.Pointer] = projectile.m_StartTime;
        }
        catch (Exception ex)
        {
            Context.Log.Warn($"airburst: holding the shot failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private void OnProjectileUpdate(PatchInfo info)
    {
        if (_held.Count == 0 && _shells.Count == 0)
            return;
        try
        {
            if (info.Instance is not Projectile projectile)
                return;
            var key = projectile.Pointer;
            if (_held.TryGetValue(key, out var start))
            {
                if (Time.time < start)
                {
                    info.Skip = true;
                    return;
                }
                _held.Remove(key);
                projectile.SetMeshAndEmittersVisible(true);
            }
            if (_shells.TryGetValue(key, out var burst) && Time.time >= burst.Arrival)
            {
                _shells.Remove(key);
                if (burst.Effect != null)
                {
                    var effect = UnityEngine.Object.Instantiate(burst.Effect, burst.Point, Quaternion.identity);
                    effect.SetActive(true);
                    UnityEngine.Object.Destroy(effect, 10f);
                }
            }
        }
        catch (Exception ex)
        {
            Context.Log.Warn($"airburst: projectile update failed: {ex.GetType().Name}: {ex.Message}");
        }
    }
}
