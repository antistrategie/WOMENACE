using Il2CppInterop.Runtime.InteropTypes;
using Il2CppMenace.Tactical;
using Jiangyu.Sdk;
using UnityEngine;

namespace WOMENACE.Code;

// Postfix helpers for Element.GetSpawnpoint(String, ...) and GetSpawnpoints(String, Vector3,
// Vector3, List<Spawnpoint>), for systems that fire a skill from a muzzle of their own.
internal static class SpawnpointRouting
{
    // Whether the lookup asks for a muzzle, named in the call's first argument.
    internal static bool AsksForMuzzle(PatchInfo info)
        => info.Args is { Count: > 0 } args && args[0] is string name
            && name.Contains("muzzle", StringComparison.OrdinalIgnoreCase);

    // Points every spawn point GetSpawnpoints found at the muzzle. The list belongs to the caller
    // and this runs in a postfix, so a Clear would discard spawn points collected before the
    // call, and each entry's Angle and Distance stay meaningful once its Transform points at the
    // muzzle. Spawnpoint is a struct, so the indexer hands back a copy and the retargeted copy is
    // written back.
    internal static void Retarget(PatchInfo info, Transform muzzle)
    {
        var list = (info.Args is { Count: > 3 } args ? args[3] as Il2CppObjectBase : null)
            ?.TryCast<Il2CppSystem.Collections.Generic.List<Spawnpoint>>();
        if (list == null)
            return;
        for (var i = 0; i < list.Count; i++)
        {
            var point = list[i];
            if (point == null)
                continue;
            point.Transform = muzzle;
            list[i] = point;
        }
    }
}
