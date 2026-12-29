using System.Diagnostics;
using System.Reflection;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes;
using Il2CppMenace.Tactical;
using Il2CppMenace.Tactical.AI;
using Jiangyu.Sdk;
using PatchInfo = Jiangyu.Sdk.PatchInfo;

namespace WOMENACE.Code;

// Dev builds only: how long the enemy factions take to plan, and how much of it is the Mangi's own rules.
// A line goes to the log for each faction's round, and AiTimers.Report adds up the mission so far.
//
//   {"verb":"AiTimers.Report"}
//
// The game plans several units at once on worker threads, so the wait is the time in which at least one
// unit was planning, and the work is every unit's own time added up. The rules' time is theirs alone. What
// the loader spends on calling them is part of the plan's.
public sealed class AiTimersSystem : JiangyuSystem
{
    // An agent with nothing to plan returns at once, and is not counted as a plan.
    private const double LeastPlanMs = 0.2;

    private sealed class Tally
    {
        public string Faction = "?";
        public int Rounds = 1, Plans;
        public long Wait, Work, Longest, Rules, WorstWait;
        public readonly HashSet<IntPtr> Units = [];
        public readonly Dictionary<string, (int Calls, long Ticks)> ByRule = new();
        public readonly Dictionary<string, (int Calls, long Ticks)> ByUnit = new();
        public readonly Dictionary<string, (int Calls, long Ticks)> ByStep = new();
    }

    private static readonly (Type System, string[] Hooks)[] Rules =
    [
        (typeof(MangiDropOffSystem), ["OnTilesScored", "OnUnloadScored", "OnUnloadRated", "OnAttackScored"]),
        (typeof(MangiVanguardSystem), ["OnPickMult", "OnTilesScored", "OnAttackScored", "OnMoveScored"]),
        (typeof(MangiProfileSystem), ["OnTilesScored", "OnAttackScored", "OnMoveScored"]),
        (typeof(MangiSpotterSystem), ["OnTilesScored"]),
        (typeof(MangiSmokeSystem), ["OnAssistScored"]),
        (typeof(MangiAdvanceSystem), ["OnUseForAttacking"]),
    ];

    private static AiTimersSystem _instance;
    private readonly object _lock = new();
    private readonly Dictionary<IntPtr, Tally> _round = new();
    private readonly Dictionary<string, Tally> _mission = new();
    private HarmonyLib.Harmony _harmony;
    private int _roundNumber, _planning;
    private long _busySince;

    // A plan runs from start to end on one thread, and so do the rules it calls.
    [ThreadStatic] private static long _planStart;
    [ThreadStatic] private static Dictionary<string, (int Calls, long Ticks)> _planRules;
    [ThreadStatic] private static Dictionary<string, (int Calls, long Ticks)> _planSteps;
    [ThreadStatic] private static long _stepStart;

    public override void OnInit()
    {
        _instance = this;
        Context.Patches.Prefix("Il2CppMenace.Tactical.AI.Agent", "Evaluate", OnPlan);
        Context.Patches.Postfix("Il2CppMenace.Tactical.AI.Agent", "Evaluate", OnPlanned);

        // A plan's steps: each behaviour first collects its targets and tiles, then is scored.
        foreach (var step in new[] { "Collect", "Evaluate" })
        {
            Context.Patches.Prefix("Il2CppMenace.Tactical.AI.Behavior", step, 1, OnStep);
            Context.Patches.Postfix("Il2CppMenace.Tactical.AI.Behavior", step, 1, info => OnStepDone(info, step));
        }

        // The rules are the mod's own methods, which the loader's patches cannot reach.
        _harmony = new HarmonyLib.Harmony("wmgfl.aitimers");
        var before = new HarmonyMethod(typeof(AiTimersSystem).GetMethod(nameof(BeforeRule), BindingFlags.Static | BindingFlags.NonPublic));
        var after = new HarmonyMethod(typeof(AiTimersSystem).GetMethod(nameof(AfterRule), BindingFlags.Static | BindingFlags.NonPublic));
        foreach (var (system, hooks) in Rules)
            foreach (var hook in hooks)
            {
                var method = system.GetMethod(hook, BindingFlags.Instance | BindingFlags.NonPublic);
                if (method == null)
                    Context.Log.Warn($"ai timers: {system.Name}.{hook} is gone, so it is not timed");
                else
                    _harmony.Patch(method, before, after);
            }
    }

    public override void OnUnload()
    {
        _harmony?.UnpatchSelf();
        _instance = null;
    }

    public override void OnSceneLoaded(int buildIndex, string sceneName)
    {
        lock (_lock)
        {
            EndRound();
            _mission.Clear();
            _roundNumber = 0;
            _planning = 0;
        }
    }

    private static void BeforeRule(out long __state) => __state = Stopwatch.GetTimestamp();

    private static void AfterRule(object __instance, long __state)
    {
        // The turn order is also asked for outside a plan, for a sliver of the time.
        if (_planRules == null || _planStart == 0)
            return;
        var name = __instance.GetType().Name;
        var (calls, ticks) = _planRules.GetValueOrDefault(name);
        _planRules[name] = (calls + 1, ticks + Stopwatch.GetTimestamp() - __state);
    }

    private static void OnStep(PatchInfo info) => _stepStart = Stopwatch.GetTimestamp();

    private static void OnStepDone(PatchInfo info, string step)
    {
        if (_planSteps == null || _planStart == 0 || info.Instance is not Il2CppObjectBase behavior)
            return;
        var took = Stopwatch.GetTimestamp() - _stepStart;
        var skill = behavior.TryCast<SkillBehavior>()?.m_Skill?.GetID();
        Add(_planSteps, $"{(behavior as Il2CppSystem.Object)?.GetIl2CppType()?.Name}.{step} {skill}".TrimEnd(), 1, took);
    }

    private static void Add(Dictionary<string, (int Calls, long Ticks)> into, string name, int calls, long ticks)
    {
        var (c, t) = into.GetValueOrDefault(name);
        into[name] = (c + calls, t + ticks);
    }

    private static void AddAll(Dictionary<string, (int Calls, long Ticks)> into, Dictionary<string, (int Calls, long Ticks)> from)
    {
        foreach (var (name, (calls, ticks)) in from)
            Add(into, name, calls, ticks);
    }

    private void OnPlan(PatchInfo info)
    {
        var round = TacticalManager.Get()?.GetRound() ?? 0;
        (_planRules ??= new()).Clear();
        (_planSteps ??= new()).Clear();
        lock (_lock)
        {
            if (round != _roundNumber)
            {
                EndRound();
                _roundNumber = round;
            }
            _planStart = Stopwatch.GetTimestamp();
            if (_planning++ == 0)
                _busySince = _planStart;
        }
    }

    private void OnPlanned(PatchInfo info)
    {
        if (_planStart == 0)
            return;
        var agent = info.Instance as Agent;
        var faction = agent?.GetFaction();
        lock (_lock)
        {
            var now = Stopwatch.GetTimestamp();
            var took = now - _planStart;
            _planStart = 0;
            _planning = Math.Max(0, _planning - 1);
            if (faction == null)
                return;
            if (!_round.TryGetValue(faction.Pointer, out var tally))
                _round[faction.Pointer] = tally = new Tally { Faction = faction.GetTemplate()?.name ?? faction.GetFactionType().ToString() };
            if (_planning == 0)
            {
                tally.Wait += now - _busySince;
                tally.WorstWait = Math.Max(tally.WorstWait, now - _busySince);
            }
            tally.Work += took;
            if (Ms(took) < LeastPlanMs)
                return;
            tally.Plans++;
            tally.Longest = Math.Max(tally.Longest, took);
            tally.Units.Add(agent.Pointer);
            Add(tally.ByUnit, agent.m_Actor?.GetTemplate()?.GetID() ?? "?", 1, took);
            AddAll(tally.ByStep, _planSteps);
            AddAll(tally.ByRule, _planRules);
            tally.Rules += _planRules.Values.Sum(r => r.Ticks);
        }
    }

    // Logs the round that is over and adds it to the mission. Called under the lock.
    private void EndRound()
    {
        foreach (var tally in _round.Values)
        {
            if (tally.Plans == 0)
                continue;
            Context.Log.Info($"ai timers: round {_roundNumber}, {Line(tally)}");
            if (!_mission.TryGetValue(tally.Faction, out var total))
            {
                _mission[tally.Faction] = tally;
                continue;
            }
            total.Rounds++;
            total.Plans += tally.Plans;
            total.Wait += tally.Wait;
            total.Work += tally.Work;
            total.Rules += tally.Rules;
            total.Longest = Math.Max(total.Longest, tally.Longest);
            total.WorstWait = Math.Max(total.WorstWait, tally.WorstWait);
            total.Units.UnionWith(tally.Units);
            AddAll(total.ByRule, tally.ByRule);
            AddAll(total.ByUnit, tally.ByUnit);
            AddAll(total.ByStep, tally.ByStep);
        }
        _round.Clear();
    }

    internal static List<string> MissionReport()
    {
        if (_instance == null)
            return ["the timers are not running"];
        lock (_instance._lock)
            return
            [
                .. _instance._mission.Values.Select(t => $"finished rounds: {Line(t)}"),
                .. _instance._round.Values.Where(t => t.Plans > 0).Select(t => $"this round: {Line(t)}"),
            ];
    }

    private static string Line(Tally t) =>
        $"{t.Faction}: {t.Units.Count} units, {t.Plans} plans in {t.Rounds} round(s), "
        + $"wait {Ms(t.Wait):F0} ms (longest {Ms(t.WorstWait):F0}), work {Ms(t.Work):F0} ms, "
        + $"plan {Ms(t.Work) / Math.Max(1, t.Plans):F1} ms on average (longest {Ms(t.Longest):F0}), Mangi rules {Ms(t.Rules):F1} ms"
        + Top(", rules: ", t.ByRule, 5) + Top(", units: ", t.ByUnit, 8) + Top(", steps: ", t.ByStep, 12);

    // The dearest entries, each with its time in all and on average.
    private static string Top(string title, Dictionary<string, (int Calls, long Ticks)> of, int most) => title
        + string.Join("; ", of.OrderByDescending(r => r.Value.Ticks).Take(most)
            .Select(r => $"{r.Key} {Ms(r.Value.Ticks):F0} ms ({r.Value.Calls} x {Ms(r.Value.Ticks) / Math.Max(1, r.Value.Calls):F1})"));

    private static double Ms(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;
}

[DevVerb]
public static class AiTimers
{
    public static List<string> Report() => AiTimersSystem.MissionReport();
}
