using Il2CppMenace.Tactical.Skills.Effects;
using Jiangyu.Sdk;

namespace WOMENACE.Code;

// Keeps vanilla's ApplySkillToSelf working on a perk after its owner's first mission.
//
// ApplySkillToSelfHandler builds its skill once and caches it with the entity that owned it then.
// A perk's handler lives as long as its leader, so from the second mission of a session the cached
// skill still acts for the previous mission's actor. Skill.Use then aims at that actor's last tile
// and throws in GetImpactPoint on its destroyed transform, before any of the skill's handlers
// apply. A once-per-mission charge is never marked spent that way, and the ability stays usable.
//
// A cached skill whose owner is not the handler's current entity is dropped before the handler
// uses it, and the handler builds a fresh one for the entity it has now.
public sealed class SelfAppliedSkillOwnerSystem : JiangyuSystem
{
    public override void OnInit()
        => Context.Patches.Prefix("Il2CppMenace.Tactical.Skills.Effects.ApplySkillToSelfHandler", "ApplySkill", 0, OnApplySkill);

    private void OnApplySkill(PatchInfo info)
    {
        try
        {
            if (info.Instance is not ApplySkillToSelfHandler handler)
                return;
            var cached = handler.m_SkillInstance;
            var owner = handler.GetEntity();
            if (cached == null || owner == null || cached.m_Owner?.Pointer == owner.Pointer)
                return;
            handler.m_SkillInstance = null;
            Context.Log.Debug($"self-applied skill: rebuilt '{cached.GetTemplate()?.GetID()}' for its owner's new mission");
        }
        catch (Exception ex)
        {
            Context.Log.Warn($"self-applied skill: owner check failed: {ex.GetType().Name}: {ex.Message}");
        }
    }
}
