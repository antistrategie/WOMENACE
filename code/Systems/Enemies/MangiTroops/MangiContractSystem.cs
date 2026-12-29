using Il2CppMenace.Strategy;
using Il2CppMenace.Tactical;
using Jiangyu.Game;
using Jiangyu.Sdk;
using UnityEngine;
using PseudoRandom = Il2CppMenace.Tools.PseudoRandom;

namespace WOMENACE.Code;

// Makes the army that hires Mangi pay for them. The game adds a modifier's units for free, and its
// own way to charge for them is a percentage, which takes too little from a small army and too much
// from a large one. Here the price of the hired squads and their jeeps comes off the points the
// host's starting army is bought with. Reinforcements keep their full strength.
//
// It also has them start together. The game puts each of a modifier's units in an area of its own
// choice, which scatters them over the map. Here it places the first jeep, and the rest go around it.
public sealed class MangiContractSystem : JiangyuSystem
{
    // Every Mangi contract's id starts with this.
    private const string ContractPrefix = "enemy_activity.wmgfl_mangi_";

    // What the host always keeps of its points, for the missions with very small armies.
    private const float HostKeeps = 0.4f;

    // The squads start in squares of this many tiles, up to so many squares from the first jeep's own,
    // and no nearer than this to where the player deploys.
    private const int GroupArea = 5;
    private const int GroupReach = 3;
    private const int KeepFromPlayer = 6;

    private readonly Dictionary<FactionType, float> _owed = new();
    // The contract's units, with the counts to give back once the game has placed the first of them.
    private readonly List<(AddAuxiliaryUnitsToMissionsEffect Hired, Vector2Int Count)> _held = new();
    private bool _buying;

    public override void OnInit()
    {
        // The game buys the armies first and adds the modifiers' units after them, all in this method.
        Context.Patches.Prefix("Il2CppMenace.Strategy.Missions.MissionTemplate", "CreateInitialAiUnits", OnCreateUnits);
        Context.Patches.Postfix("Il2CppMenace.Strategy.Missions.MissionTemplate", "CreateInitialAiUnits", OnUnitsCreated);
        Context.Patches.Prefix("Il2CppMenace.Strategy.Army", "CreateArmy", OnCreateArmy);
    }

    private void OnCreateUnits(PatchInfo info)
    {
        _owed.Clear();
        GiveBack();
        try
        {
            var assets = ((info.Args is { Count: > 2 } ? info.Args[2] : null) as Operation)?.GetActiveOperationAssets();
            for (var i = 0; assets != null && i < assets.Count; i++)
            {
                var contract = assets[i]?.GetTemplate();
                if (contract?.GetID()?.StartsWith(ContractPrefix, StringComparison.Ordinal) != true)
                    continue;
                foreach (var effect in contract.Effects)
                    if (effect?.TryCast<AddAuxiliaryUnitsToMissionsEffect>() is { } hired)
                    {
                        _owed[hired.Faction] = _owed.GetValueOrDefault(hired.Faction) + Price(hired);
                        _held.Add((hired, hired.Count));
                    }
            }
            for (var i = 0; i < _held.Count; i++)
                _held[i].Hired.Count = i == 0 ? new Vector2Int(1, 1) : new Vector2Int(0, 0);
        }
        catch (Exception ex)
        {
            _owed.Clear();
            GiveBack();
            Context.Log.Error($"mangi contract: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private void OnUnitsCreated(PatchInfo info)
    {
        _owed.Clear();
        var contract = _held.ToArray();
        GiveBack();
        if (contract.Length == 0)
            return;
        try
        {
            if (info.Args is { Count: > 1 } args && args[0] is MissionPreviewResult preview && args[1] is Mission mission)
                PlaceRest(preview, mission, contract);
        }
        catch (Exception ex) { Context.Log.Error($"mangi contract: placing the squads: {ex.GetType().Name}: {ex.Message}"); }
    }

    private void GiveBack()
    {
        foreach (var (hired, count) in _held)
            hired.Count = count;
        _held.Clear();
    }

    private void PlaceRest(MissionPreviewResult preview, Mission mission, (AddAuxiliaryUnitsToMissionsEffect Hired, Vector2Int Count)[] contract)
    {
        // The same squads in the same places each time the mission is loaded.
        var random = new PseudoRandom(unchecked(mission.GetSeed() ^ 0x4D414E47));
        var bounds = mission.GetBounds();
        var jeeps = Jeeps(preview, bounds, contract);
        if (jeeps.Count > 1)
        {
            Context.Log.Warn($"mangi contract: the game placed {jeeps.Count} squads itself, so none are added");
            return;
        }
        Vector2Int? first = jeeps.Count == 1 ? jeeps[0] : null;
        var areas = first is { } at ? AreasAround(preview, bounds, at, random) : new List<RectInt>();
        int placed = first == null ? 0 : 1, scattered = 0;
        for (var i = 0; i < contract.Length; i++)
        {
            var hired = contract[i].Hired;
            var left = random.Range(contract[i].Count) - (i == 0 && first != null ? 1 : 0);
            for (; left > 0; left--)
            {
                var unit = hired.PossibleTemplates[random.Next(hired.PossibleTemplates.Length)];
                var area = areas.FindIndex(a => Place(preview, mission, unit, hired.Faction, a, random));
                if (area >= 0)
                    areas.RemoveAt(area);
                else if (Place(preview, mission, unit, hired.Faction, bounds, random))
                    scattered++;
                else
                    continue;
                placed++;
            }
        }
        Context.Log.Info($"mangi contract: {placed} squads start around {(first is { } p ? $"({p.x}, {p.y})" : "nowhere")}, {scattered} of them elsewhere");
    }

    private static bool Place(MissionPreviewResult preview, Mission mission, EntityTemplate unit, FactionType faction, RectInt area, PseudoRandom random)
    {
        var areas = new Il2CppSystem.Collections.Generic.List<RectInt>();
        areas.Add(area);
        return mission.TryCreateInitialAiUnit(unit, faction, areas.Cast<Il2CppSystem.Collections.Generic.IList<RectInt>>(),
            ActorSpawnAreaSettings.None, preview, random, out _, null, null);
    }

    // The jeeps the game has just placed, read off the map it placed them on.
    private static List<Vector2Int> Jeeps(MissionPreviewResult preview, RectInt bounds, (AddAuxiliaryUnitsToMissionsEffect Hired, Vector2Int Count)[] contract)
    {
        var ids = new HashSet<string>();
        foreach (var (hired, _) in contract)
            foreach (var unit in hired.PossibleTemplates)
                if (unit != null)
                    ids.Add(unit.GetID());
        var jeeps = new List<Vector2Int>();
        for (var x = bounds.xMin; x < bounds.xMax; x++)
            for (var z = bounds.yMin; z < bounds.yMax; z++)
                if (preview.Tiles.GetTile(x, z)?.GetEntity() is { } unit && ids.Contains(unit.GetID()))
                    jeeps.Add(new Vector2Int(x, z));
        return jeeps;
    }

    // Squares around the first jeep's own, the nearest first and equally near ones in random order.
    private static List<RectInt> AreasAround(MissionPreviewResult preview, RectInt bounds, Vector2Int at, PseudoRandom random)
    {
        var player = new List<RectInt>();
        for (var i = 0; i < (preview.DeploymentZones?.Count ?? 0); i++)
            player.Add(preview.DeploymentZones[i]);
        var left = Math.Clamp(at.x - GroupArea / 2, bounds.xMin, bounds.xMax - GroupArea);
        var top = Math.Clamp(at.y - GroupArea / 2, bounds.yMin, bounds.yMax - GroupArea);
        var areas = new List<(RectInt Area, int Order)>();
        for (var x = -GroupReach; x <= GroupReach; x++)
            for (var z = -GroupReach; z <= GroupReach; z++)
            {
                int l = left + x * GroupArea, t = top + z * GroupArea;
                if ((x != 0 || z != 0) && l >= bounds.xMin && t >= bounds.yMin && l + GroupArea <= bounds.xMax && t + GroupArea <= bounds.yMax
                    && player.TrueForAll(p => Clear(l, t, p)))
                    areas.Add((new RectInt(l, t, GroupArea, GroupArea), (x * x + z * z) * 100 + random.Next(100)));
            }
        return areas.OrderBy(a => a.Order).Select(a => a.Area).ToList();
    }

    private static bool Clear(int left, int top, RectInt zone) =>
        left + GroupArea + KeepFromPlayer <= zone.xMin || left >= zone.xMax + KeepFromPlayer
        || top + GroupArea + KeepFromPlayer <= zone.yMin || top >= zone.yMax + KeepFromPlayer;

    // The units are picked after the army is bought, so a random squad costs its average.
    private static float Price(AddAuxiliaryUnitsToMissionsEffect hired)
    {
        var units = hired.PossibleTemplates;
        if (units == null || units.Length == 0)
            return 0f;
        var sum = 0f;
        foreach (var unit in units)
            if (unit != null)
                sum += unit.ArmyPointCost + (unit.ContainedEntityOnSpawn?.ArmyPointCost ?? 0);
        return sum / units.Length * (hired.Count.x + hired.Count.y) / 2f;
    }

    private void OnCreateArmy(PatchInfo info)
    {
        if (_buying || _owed.Count == 0 || info.Args is not { Count: > 4 } args)
            return;
        if (args[0] is not Mission mission || args[2] is not ArmyTemplate army || args[3] is not int budget || args[4] is not int progress)
            return;
        if (!_owed.Remove(army.FactionType, out var price))
            return;
        var left = Math.Max((int)MathF.Round(budget - price), (int)MathF.Ceiling(budget * HostKeeps));
        if (left >= budget)
            return;
        _buying = true;
        try
        {
            var bought = Army.CreateArmy(mission, args[1] as Il2CppMenace.Tools.PseudoRandom, army, left, progress);
            info.Result = bought;
            info.Skip = true;
            Context.Log.Info($"mangi contract: {army.FactionType} owes {price:0} of {budget} points, its army is bought with {left}");
        }
        catch (Exception ex) { Context.Log.Error($"mangi contract: {ex.GetType().Name}: {ex.Message}"); }
        finally { _buying = false; }
    }
}
