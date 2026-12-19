using UnityEngine;
using MenaceFootprints = Il2CppMenace.Tactical.Footprints;

namespace WOMENACE.Code;

// Gives a Doll body's footprints the feet Jiangyu's humanoid mirror could not find, once per
// body prefab, as it loads.
//
// The mirror copies the reference soldier's footprints onto the body and finds each foot by its
// path below the root. A PMX rig that keeps its waist-cancel bones (腰キャンセル) has one more
// level between the hips and each leg, so the path misses and that foot is left null.
// Footprints.SpawnFootprints reads the foot on every step without a null check, so the unit
// throws once a step. Each such rig still has one bone named for each foot. Every Doll body
// mirrors from rmc_default_female_soldier_2, whose feet are left then right.
internal static class BodyFeet
{
    private static readonly string[] ReferenceFeet = { "Foot_L", "Foot_R" };

    internal static void Repair(GameObject body, Action<string> warn)
    {
        var feet = body != null ? body.GetComponent<MenaceFootprints>()?.m_Foots : null;
        if (feet == null)
            return;
        for (var i = 0; i < feet.Length && i < ReferenceFeet.Length; i++)
        {
            var foot = feet[i];
            if (foot == null || foot.Transform != null)
                continue;
            var bone = FindUnique(body.transform, ReferenceFeet[i]);
            if (bone != null)
                foot.Transform = bone;
            else
                warn($"transmog: body '{body.name}' has no single '{ReferenceFeet[i]}' bone, so its footprints throw on every step");
        }
    }

    // The only transform under root with this name, or null when there is none or more than one.
    private static Transform FindUnique(Transform root, string name)
    {
        Transform found = null;
        foreach (var candidate in root.GetComponentsInChildren<Transform>(true))
        {
            if (candidate.name != name)
                continue;
            if (found != null)
                return null;
            found = candidate;
        }
        return found;
    }
}
