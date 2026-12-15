using Il2CppMenace.Tactical.Skills;
using Jiangyu.Sdk;
using UnityEngine;

namespace WOMENACE.Code;

// A deploy skill throws its summon onto the tile as an arc projectile, and the projectile's prefab
// lives in the skill's Odin-serialised ProjectileData, which KDL cannot reach. A deploy cloned from
// the Falcon skybot's inherits the skybot there, so without this the skybot flies out and the summon
// appears on landing. The summon's own body is set the first time a mission starts with the skill,
// so its bundle stays unloaded until someone fields it.
internal static class SummonLaunch
{
    private const string FalconDeploy = "active.deploy_recon_skybot";

    private static readonly HashSet<IntPtr> Done = new();

    // Whether the deploy now throws the summon's body. A missing projectile or model is tried
    // again at the next mission.
    internal static bool Apply(SkillTemplate deploy, string vehicleModel, ModContext context)
    {
        if (deploy == null)
            return false;
        if (Done.Contains(deploy.Pointer))
            return true;
        var projectile = deploy.ProjectileData;
        // Writing into a projectile the vanilla Falcon deploy also holds would throw this summon
        // from every Falcon for the rest of the session.
        var falcon = Templates.ById<SkillTemplate>(FalconDeploy, message => context.Log.Warn($"summon launch: {message}"));
        if (projectile != null && falcon?.ProjectileData?.Pointer == projectile.Pointer)
        {
            context.Log.Warn($"summon launch: '{deploy.GetID()}' shares its projectile with '{FalconDeploy}', left as the skybot");
            return false;
        }
        var model = context.Assets.Load<GameObject>(VehicleModels.AssetFor(vehicleModel));
        if (projectile == null || model == null)
        {
            context.Log.Warn($"summon launch: '{deploy.GetID()}' not set (projectile={projectile != null}, model={model != null})");
            return false;
        }
        projectile.Prefab = model;
        Done.Add(deploy.Pointer);
        return true;
    }
}
