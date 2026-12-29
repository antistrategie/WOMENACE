using Il2CppMenace.Tactical;
using Jiangyu.Sdk;

namespace WOMENACE.Code;

// Has the Mangi infantry play the game's own soldier controller.
//
// Their prefabs carry a copy of it, and the compile leaves every clip of that copy that has an
// animation event (walks, sprints, bored idles, aiming turns, stuns) empty. An empty state puts the
// hips at ground level while the feet are still held in place, so the body sinks and jitters. The
// copy also misses the game's jetpack, pistol and tripod variants, which are looked up by the
// original (GlobalAnimatorConfig). Player squads name the original on their
// template, but the Rogue Army squad these are cloned from has it on its prefab. KDL cannot set a
// controller.
public sealed class MangiControllerSystem : JiangyuSystem
{
    private const string SourceId = "player_squad.darby";

    private static readonly string[] Units =
    {
        "enemy.wmgfl_mangi_operators", "enemy.wmgfl_mangi_captain", "enemy.wmgfl_mangi_spotter",
    };

    public override void OnTemplatesApplied() => Apply();

    public override void OnSceneLoaded(int buildIndex, string sceneName)
    {
        if (Templates.ReadyIn(sceneName))
            Apply();
    }

    private void Apply()
    {
        try
        {
            var controller = Templates.ById<EntityTemplate>(SourceId)?.OverrideAnimatorController;
            if (controller == null)
            {
                Context.Log.Warn($"mangi: '{SourceId}' names no animator controller, so the infantry keep their prefabs' own");
                return;
            }
            foreach (var id in Units)
                if (Templates.ById<EntityTemplate>(id) is { } unit)
                    unit.OverrideAnimatorController = controller;
        }
        catch (Exception ex)
        {
            Context.Log.Error($"mangi: setting the soldier controller failed: {ex.GetType().Name}: {ex.Message}");
        }
    }
}
