using Il2CppMenace.Tactical;
using Il2CppMenace.Tactical.TileEffects;
using Jiangyu.Sdk;
using UnityEngine;

namespace WOMENACE.Code;

// Team Fabric's White Phosphorus tile (tile_effect.fabric_white_phosphorus) is vanilla's smoke
// grenade cloud, which blocks line of sight. A tile effect spawns one prefab, so the smoke is the
// template's own and this system stands vanilla's tile fire (tile_effect.fire's prefab) on the
// same tile, for as long as the effect stays there.
//
// TileEffectHandler.AssignToTile places an effect on its tile and RemoveFromTile takes it off
// again, for every kind of tile effect, so both are patched on the base class and filtered by
// template. The fire stops emitting when the effect goes and is destroyed once its last
// particles are out, as vanilla destroys a tile effect's own object after
// ObjectOrEffectDestroyDelay.
public sealed class FabricWhitePhosphorusSystem : JiangyuSystem
{
    private const string WhitePhosphorusId = "tile_effect.fabric_white_phosphorus";
    private const string FireId = "tile_effect.fire";

    // Handler pointer -> the fire standing on its tile.
    private readonly Dictionary<IntPtr, GameObject> _fires = [];

    public override void OnInit()
    {
        Context.Patches.Postfix("Il2CppMenace.Tactical.TileEffects.TileEffectHandler", "AssignToTile", OnAssigned);
        Context.Patches.Prefix("Il2CppMenace.Tactical.TileEffects.TileEffectHandler", "RemoveFromTile", OnRemoving);
    }

    // The fires are scene objects and go with the mission's scene.
    public override void OnSceneLoaded(int buildIndex, string sceneName) => _fires.Clear();

    private void OnAssigned(PatchInfo info)
    {
        try
        {
            if (info.Instance is not TileEffectHandler handler || _fires.ContainsKey(handler.Pointer))
                return;
            var template = handler.GetTemplate();
            var wp = Templates.ById<TileEffectTemplate>(WhitePhosphorusId);
            if (template == null || wp == null || template.Pointer != wp.Pointer)
                return;
            var prefab = Templates.ById<TileEffectTemplate>(FireId)?.SpawnObjectOrEffect;
            var tile = handler.GetTile();
            if (prefab == null || tile == null)
                return;
            var turn = Quaternion.Euler(0f, UnityEngine.Random.Range(0f, 360f), 0f);
            var fire = UnityEngine.Object.Instantiate(prefab, tile.GetPos(), turn);
            fire.SetActive(true);
            _fires[handler.Pointer] = fire;
        }
        catch (Exception ex)
        {
            Context.Log.Warn($"white phosphorus: adding the fire failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private void OnRemoving(PatchInfo info)
    {
        try
        {
            if (info.Instance is not TileEffectHandler handler || !_fires.Remove(handler.Pointer, out var fire) || fire == null)
                return;
            var delay = Templates.ById<TileEffectTemplate>(FireId)?.ObjectOrEffectDestroyDelay ?? 0f;
            var systems = fire.GetComponentsInChildren<ParticleSystem>();
            for (var i = 0; i < systems.Length; i++)
                systems[i].Stop(false, ParticleSystemStopBehavior.StopEmitting);
            UnityEngine.Object.Destroy(fire, delay);
        }
        catch (Exception ex)
        {
            Context.Log.Warn($"white phosphorus: removing the fire failed: {ex.GetType().Name}: {ex.Message}");
        }
    }
}
