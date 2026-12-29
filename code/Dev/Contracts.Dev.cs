using Il2CppMenace.States;
using Il2CppMenace.Strategy;
using Jiangyu.Game.Strategy;
using Jiangyu.Sdk;

namespace WOMENACE.Code;

// Dev verbs for testing an enemy operation modifier without waiting for a campaign to roll it.
//
//   {"verb":"Contracts.Add","args":["faction.pirates"],"mutate":true}
//   {"verb":"Contracts.Activate","args":["enemy_activity.x"],"mutate":true}   once it is started
//   {"verb":"Contracts.List"}   every available operation's missions and modifiers
//
// The game makes an operation's missions, and rolls its modifiers, only when it is started, so a
// modifier cannot be given to an operation that is still on the map.
//
// Sortie.OpenMission and Sortie.Launch then play one of the operation's missions.
[DevVerb]
public static class Contracts
{
    // Adds an operation against a faction, as vanilla's own cheat panel does. The operation template is
    // only needed when the campaign has none available against that faction yet.
    [MutatingVerb]
    public static object Add(string factionId, string operationId = "")
    {
        var state = StrategyState.Get();
        if (state?.Operations == null)
            return new { error = "no campaign loaded" };
        if (Operations.Current() != null)
            return new { error = "finish or cancel the running operation first" };
        var faction = Templates.ById<FactionTemplate>(factionId);
        if (faction == null)
            return new { error = $"no faction {factionId}" };
        var template = operationId.Length > 0 ? Templates.ById<OperationTemplate>(operationId) : null;
        if (operationId.Length > 0 && template == null)
            return new { error = $"no operation {operationId}" };

        state.SetHasCheatBeenUsed();
        var operation = state.Operations.AddOperation(null, faction, template, true, null);
        if (operation == null)
            return new { error = "the game made no operation, name an operation template" };
        return new { added = Operations.Name(operation), planet = Operations.Planet(operation)?.name };
    }

    // Gives the started operation a modifier. It applies from the current mission on, or with active
    // off sits on that mission as a rolled one would.
    //
    // An operation has no limit on active modifiers, but winning the mission one came from stops it.
    // An active one is therefore given another mission as its origin, and the answer names it.
    [MutatingVerb]
    public static object Activate(string modifierId, bool active = true)
    {
        var operation = Operations.Current();
        if (operation == null)
            return new { error = "start an operation first" };
        var mission = Operations.CurrentMission(operation);
        if (mission == null)
            return new { error = "the operation has no current mission" };
        var modifier = Templates.ById<EnemyActivityTemplate>(modifierId);
        if (modifier == null)
            return new { error = $"no modifier {modifierId}" };

        StrategyState.Get().SetHasCheatBeenUsed();
        // Not both: a mission that also carries it would activate it a second time.
        if (!active)
        {
            mission.SetEnemyActivity(modifier, 1);
            return new { ok = true, modifier = modifier.name, mission = mission.GetTemplate()?.name, active };
        }
        var origin = Origin(operation, mission);
        operation.ActivateOperationAsset(origin, modifier);
        // A mission's units are placed when its preparation screen first opens, and the screen keeps that
        // map when the same mission is opened again. Without one it makes the map anew.
        foreach (var each in Operations.Missions(operation))
            if (each != null)
                each.m_Preview = null;
        return new
        {
            ok = true,
            modifier = modifier.name,
            active,
            stopsWhenWon = origin.GetTemplate()?.name,
            next = "go back to the mission board and open the mission again",
        };
    }

    // The last playable mission that is not the current one, with one that has no modifier of its own first.
    private static Mission Origin(Operation operation, Mission current)
    {
        Mission origin = null;
        foreach (var mission in Operations.Missions(operation))
            if (mission != null && mission.GetIdx() != current.GetIdx() && mission.GetStatus() == MissionStatus.Playable
                && (origin == null || mission.GetEnemyActivity() == null || origin.GetEnemyActivity() != null))
                origin = mission;
        return origin ?? current;
    }

    public static object List()
    {
        var lines = new List<string>();
        var operations = Operations.Available();
        for (var o = 0; o < operations.Count; o++)
        {
            var missions = Operations.Missions(operations[o]);
            for (var m = 0; m < missions.Count; m++)
                lines.Add($"{o}/{m} {operations[o].GetEnemyFaction()?.name} {missions[m]?.GetTemplate()?.name}, "
                    + $"modifier {missions[m]?.GetEnemyActivity()?.name ?? "none"} in {missions[m]?.GetRemainingEnemyActivityCountdown()}");
        }
        return lines;
    }
}
