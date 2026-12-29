using System.Collections.Concurrent;
using Il2CppInterop.Runtime.InteropTypes;
using Il2CppMenace.Tactical;
using Il2CppMenace.Tactical.AI;
using Il2CppMenace.Tactical.AI.Data;
using Il2CppMenace.Tactical.Skills;
using Jiangyu.Game.Tactical;
using Jiangyu.Sdk;
using AttackBehavior = Il2CppMenace.Tactical.AI.Behaviors.Attack;
using MoveBehavior = Il2CppMenace.Tactical.AI.Behaviors.Move;

namespace WOMENACE.Code;

// Has an emptied Mangi jeep fight with the squads on foot. It acts before the squads near it, and does
// one of two things by the state of the opponent it faces.
//
// Hold: the opponent is free to fire back and in the gun's reach, and a squad is near. The jeep stays
// where it is and fires for as long as its action points last, which is two bursts. The squads fire
// too, and have cover behind it. After two rounds on one spot it leads on regardless.
//
// Lead: in any other case it fires one burst, or none when it cannot see the opponent, as through the
// Captain's smoke (MangiSmokeSystem). Then it drives towards a tile between that opponent and a squad,
// and never away from the opponent: 2 tiles beside a squad, so that the squad can keep pace and still
// fire, or 3 without one beside it, never far from the nearest squad. The squad acts next and moves up
// behind it (MangiProfileSystem). Both a second burst and a drive are more than one turn pays for.
//
// Where neither fits, vanilla's AI picks what the jeep does.
//
// The AI scores tiles and behaviours on worker threads, so what is kept between them is concurrent
// and no Unity object is touched.
public sealed class MangiVanguardSystem : JiangyuSystem
{
    private static readonly HashSet<string> Jeeps = new()
    {
        VehicleModels.MangiJeepEnemy, VehicleModels.MangiJeepOperators, VehicleModels.MangiJeepCaptain, VehicleModels.MangiJeepSpotter,
    };

    // The Spotter keeps its distance and follows no jeep.
    private static readonly HashSet<string> Squads = new() { "enemy.wmgfl_mangi_operators", "enemy.wmgfl_mangi_captain" };

    // How near a squad has to be to a jeep for the two to work together, and an opponent to the jeep.
    private const int PairRange = 12;
    private const int TargetRange = 14;
    // A jeep damaged below this keeps its distance.
    private const float LeastHitpoints = 0.4f;

    // The unit with the highest score acts next. A squad gives way to the jeep, and is sent after it.
    private const float JeepFirstMult = 1.5f;
    private const float SquadWaitsMult = 0.25f;
    private const float SquadFollowsMult = 1.5f;
    private const float SmokeFirstMult = 3f;

    // How far the jeep drives in a turn, alone and with a squad this near, and how far from the nearest
    // squad it may end up.
    private const int StepMax = 3;
    private const int StepWithSquad = 2;
    private const int BesideRange = 2;
    private const int Leash = 5;
    private const float RuledOut = -10000f;

    // Tiles between the jeep's last stop and the opponent. The tile behind the ideal stop is still
    // within what a squad dashes to.
    private const int StopMin = 3;
    private const int StopIdeal = 4;
    // How far off an opponent still counts as able to hit the jeep where it stops, and what each one
    // leaves of the stop's worth. The least is over nothing, or a jeep facing many would never lead.
    private const int DangerRange = 10;
    private const float FreeOpponentMult = 0.7f;
    private const float SuppressedOpponentMult = 0.85f;
    private const float LeastSafety = 0.2f;

    // How far off an opponent still is in the roof gun's reach, and how many rounds in a row a jeep fires
    // from one spot before it leads on.
    private const int GunRange = 10;
    private const int HoldRounds = 2;
    // What a burst at the opponent it faces scores, and driving on at most while there is one to fire.
    // Vanilla rates the gun anywhere from nothing to a few hundred, below most drives. The AI never
    // picks what scores under half of its best.
    private const int BurstScore = 8000;
    private const int DriveAfterFire = 400;

    // The round each jeep last fired and last led in, by the actor's pointer. A unit plans its turn
    // before Actor.OnTurnStart runs for it, so clearing these there would leave that plan with last
    // turn's.
    private readonly ConcurrentDictionary<IntPtr, int> _fired = new();
    private static readonly ConcurrentDictionary<IntPtr, int> _leads = new();
    // Where it stood when its turn began, or when it unloaded, and how far it drives from there.
    private static readonly ConcurrentDictionary<IntPtr, (int Round, int X, int Z, int Step)> _starts = new();
    // The opponent each jeep faces, whether it has a burst for it, and whether it holds.
    private readonly ConcurrentDictionary<IntPtr, (int Round, int X, int Z, bool CanFire, bool Holds)> _targets = new();
    // Where each jeep stood when the round began, and in how many rounds before that it fired from there.
    private readonly ConcurrentDictionary<IntPtr, (int Round, int X, int Z, int Count)> _stood = new();
    // Tiles a jeep wanted and could not drive to in one go from where it stood, by its pointer and place.
    private readonly ConcurrentDictionary<(IntPtr Jeep, int FromX, int FromZ, int X, int Z), bool> _cutShort = new();

    // The map last gone over. Two threads may both fill it in, with the same tiles.
    private sealed class KeptMap(IntPtr map, Tile[,] tiles)
    {
        internal readonly IntPtr Map = map;
        internal readonly Tile[,] Tiles = tiles;
    }

    private static volatile KeptMap _map;

    public override void OnInit()
    {
        Context.Patches.Postfix("Il2CppMenace.Tactical.AI.Agent", "GetScoreMultForPickingThisAgent", OnPickMult);
        Context.Patches.Postfix("Il2CppMenace.Tactical.AI.Agent", "PostProcessTileScores", OnTilesScored);
        // The base class has a second OnEvaluate with two parameters.
        Context.Patches.Postfix("Il2CppMenace.Tactical.AI.Behaviors.Attack", "OnEvaluate", 1, OnAttackScored);
        Context.Patches.Postfix("Il2CppMenace.Tactical.AI.Behaviors.Move", "OnEvaluate", 1, OnMoveScored);
        Context.Patches.Postfix("Il2CppMenace.Tactical.Actor", "OnSkillUsed", OnSkillUsed);
    }

    public override void OnSceneLoaded(int buildIndex, string sceneName)
    {
        _fired.Clear();
        _leads.Clear();
        _starts.Clear();
        _targets.Clear();
        _stood.Clear();
        _cutShort.Clear();
        _map = null;
    }

    private static int Round() => TacticalManager.Get()?.GetRound() ?? 0;

    private static bool IsNow(ConcurrentDictionary<IntPtr, int> rounds, IntPtr actor) => rounds.TryGetValue(actor, out var round) && round == Round();

    // Whether a jeep has driven off this turn, from where it stood or where it unloaded.
    private static bool HasDriven(Actor jeep, Tile at) =>
        _starts.TryGetValue(jeep.Pointer, out var start) && start.Round == Round() && (start.X != at.GetX() || start.Z != at.GetZ());

    private void OnSkillUsed(PatchInfo info) => Try("shot", () =>
    {
        if ((info.Instance as Il2CppObjectBase)?.TryCast<Actor>() is { } actor && IsJeep(actor)
            && info.Args is { Count: > 0 } && (info.Args[0] as Il2CppObjectBase)?.TryCast<Skill>()?.GetTemplate() is { IsAttack: true })
            _fired[actor.Pointer] = Round();
    });

    private void OnPickMult(PatchInfo info) => Try("turn order", () =>
    {
        if (info.Result is not float mult || (info.Instance as Il2CppObjectBase)?.TryCast<Agent>() is not { m_Actor: { } actor } agent)
            return;
        if (MangiSmokeSystem.Opens(actor))
            info.Result = mult * SmokeFirstMult;
        else if (IsJeep(actor))
        {
            if (CanLead(actor) && Nearest(actor, agent, Squads) != null)
                info.Result = mult * JeepFirstMult;
        }
        else if (IsSquad(actor) && !actor.IsContainedWithinAnotherEntity() && Nearest(actor, agent, Jeeps) is { } jeep && CanLead(jeep))
            info.Result = mult * (jeep.IsTurnDone() ? SquadFollowsMult : SquadWaitsMult);
    });

    private void OnTilesScored(PatchInfo info) => Try("advance", () =>
    {
        if ((info.Instance as Il2CppObjectBase)?.TryCast<Agent>() is not { m_Actor: { } jeep } agent)
            return;
        if (!IsJeep(jeep) || !CanLead(jeep))
            return;
        var from = jeep.GetTile();
        if (from == null || agent.GetTiles() is not { } tiles || Nearest(jeep, agent, Squads)?.GetTile() is not { } squad)
            return;
        // It plans again for every unit that acts before it, and may have lost its way on by then.
        if (!HasDriven(jeep, from))
            _leads.TryRemove(jeep.Pointer, out _);
        _targets.TryRemove(jeep.Pointer, out _);
        var stood = Stood(jeep, from);
        var opponents = MangiAdvanceSystem.Seen(jeep, unseen: true);
        var target = opponents.Count == 0 ? default : MangiAdvanceSystem.Front(from, opponents);
        var now = opponents.Count == 0 ? int.MaxValue : Tiles.Distance(from, target.Tile);
        var leads = now <= TargetRange;
        var step = Limit(jeep, from, squad, tiles, leads ? target.Tile : null, now, out var steps);
        if (!leads)
            return;
        var fired = IsNow(_fired, jeep.Pointer);
        var canFire = target.Visible && CanFire(jeep, target.Tile);
        // A first burst that suppresses the opponent ends the hold, and what is left goes on the drive.
        var holds = !HasDriven(jeep, from) && (canFire || (fired && target.Visible))
            && Holds(target.State == SuppressionState.None, now, Tiles.Distance(from, squad), stood);
        _targets[jeep.Pointer] = (Round(), target.Tile.GetX(), target.Tile.GetZ(), canFire && (holds || !fired), holds);
        if (holds)
            return;

        var stops = new List<(TileScore Score, float Rate)>();
        var highest = 0f;
        foreach (var (tile, score) in steps)
        {
            highest = Math.Max(highest, Math.Abs(score.GetScore()));
            var distance = Tiles.Distance(tile, target.Tile);
            var rate = Rate(distance, now, Tiles.Distance(squad, tile) + distance - Tiles.Distance(squad, target.Tile), step);
            if (rate > 0f && tile.IsEmpty())
                stops.Add((score, rate * Safety(tile, opponents, target)));
        }
        if (stops.Count == 0)
            return;
        _leads[jeep.Pointer] = Round();
        foreach (var (score, rate) in stops)
            score.UtilityScore += (highest + 50f) * rate;
    });

    internal static bool Holds(bool isFree, int toTarget, int toSquad, int stood) =>
        isFree && toTarget <= GunRange && toSquad <= Leash && stood < HoldRounds;

    // How many rounds in a row before this one the jeep has fired from where it began this one.
    private int Stood(Actor jeep, Tile at)
    {
        var round = Round();
        var had = _stood.TryGetValue(jeep.Pointer, out var last);
        if (had && last.Round == round)
            return last.Count;
        var again = had && last.Round == round - 1 && last.X == at.GetX() && last.Z == at.GetZ()
            && _fired.TryGetValue(jeep.Pointer, out var shot) && shot == round - 1;
        _stood[jeep.Pointer] = last = (round, at.GetX(), at.GetZ(), again ? last.Count + 1 : 0);
        return last.Count;
    }

    // The tile of the jeep that has just moved up ahead of a squad, for the squad to follow, or null.
    internal static Tile LedTo(Actor squad, Agent agent) =>
        Nearest(squad, agent, Jeeps) is { } jeep && jeep.IsTurnDone() && IsNow(_leads, jeep.Pointer)
            && jeep.GetTile() is { } front && HasDriven(jeep, front) ? front : null;

    // Rules out every tile past a turn's step or out of the squad's reach, and with an opponent to lead
    // at those further from it than now or right beside it. Where the AI wanted one of these most, the
    // steps towards it take over what it was worth, so the jeep gets there in stages, unless that is
    // back from the opponent.
    //
    // It goes over the whole map. The AI would pick any tile left out, however far off and poor. That is
    // the dearest part of the Mangi rules, so the map's tiles are kept, and a tile out of reach is only
    // rated when it could beat the best one so far.
    private int Limit(Actor jeep, Tile from, Tile squad, Il2CppSystem.Collections.Generic.Dictionary<Tile, TileScore> tiles,
        Tile target, int now, out List<(Tile Tile, TileScore Score)> steps)
    {
        steps = new();
        int fromX = from.GetX(), fromZ = from.GetZ(), squadX = squad.GetX(), squadZ = squad.GetZ();
        if (!HasDriven(jeep, from))
            _starts[jeep.Pointer] = (Round(), fromX, fromZ, Distance(fromX, fromZ, squadX, squadZ) <= BesideRange ? StepWithSquad : StepMax);
        var start = _starts[jeep.Pointer];
        var leash = Math.Max(Leash, Distance(fromX, fromZ, squadX, squadZ));
        float bestStep = float.MinValue, bestFar = float.MinValue;
        (int X, int Z) wanted = default;
        int targetX = target?.GetX() ?? 0, targetZ = target?.GetZ() ?? 0;
        var map = MapTiles();
        for (var x = 0; x < map.GetLength(0); x++)
            for (var z = 0; z < map.GetLength(1); z++)
            {
                if (map[x, z] is not { } tile || !tiles.TryGetValue(tile, out var score) || score == null)
                    continue;
                if ((x == fromX && z == fromZ) || (InStep(Distance(start.X, start.Z, x, z), start.Step, Distance(squadX, squadZ, x, z), leash)
                    && (target == null || IsForward(Distance(targetX, targetZ, x, z), now))
                    && !_cutShort.ContainsKey((jeep.Pointer, fromX, fromZ, x, z))))
                {
                    steps.Add((tile, score));
                    bestStep = Math.Max(bestStep, score.GetScore());
                    continue;
                }
                // The score is these two less what the distance costs.
                if (score.SafetyScore + score.UtilityScore > bestFar && score.GetScore() is var worth && worth > bestFar)
                {
                    bestFar = worth;
                    wanted = (x, z);
                }
                score.UtilityScore = 0f;
                score.SafetyScore = RuledOut;
            }
        if (bestFar <= bestStep || (target != null && Distance(wanted.X, wanted.Z, targetX, targetZ) > now))
            return start.Step;
        var gap = Distance(fromX, fromZ, wanted.X, wanted.Z);
        foreach (var (tile, score) in steps)
            score.UtilityScore += (bestFar - bestStep + 1f) * Math.Clamp((gap - Distance(tile.GetX(), tile.GetZ(), wanted.X, wanted.Z)) / (float)start.Step, 0f, 1f);
        return start.Step;
    }

    // Every tile of the mission's map. They stay the same objects for as long as the map does.
    private static Tile[,] MapTiles()
    {
        var map = TacticalManager.Get()?.GetMap()?.Pointer ?? IntPtr.Zero;
        if (_map is { } kept && kept.Map == map && map != IntPtr.Zero)
            return kept.Tiles;
        int width = 0, depth = 0;
        while (Tiles.InBounds(width, 0))
            width++;
        while (Tiles.InBounds(0, depth))
            depth++;
        var tiles = new Tile[width, depth];
        for (var x = 0; x < width; x++)
            for (var z = 0; z < depth; z++)
                tiles[x, z] = Tiles.At(x, z);
        _map = new(map, tiles);
        return tiles;
    }

    internal static bool IsForward(int distance, int now) => distance <= now && distance >= StopMin;

    internal static bool InStep(int driven, int step, int toSquad, int leash) => driven <= step && toSquad <= leash;

    // The game's own distance between tiles: straight, rounded down.
    internal static int Distance(int x, int z, int toX, int toZ) => (int)MathF.Sqrt((x - toX) * (x - toX) + (z - toZ) * (z - toZ));

    // One burst a turn for a jeep that leads on. Those it has go to the opponent it faces.
    private void OnAttackScored(PatchInfo info) => Try("burst", () =>
    {
        if (info.Result is not int score || info.Args is not { Count: > 0 } || info.Args[0] is not Il2CppObjectBase actor
            || !_targets.TryGetValue(actor.Pointer, out var target) || target.Round != Round())
            return;
        if (IsNow(_leads, actor.Pointer) && IsNow(_fired, actor.Pointer))
            info.Result = 0;
        else if (target.CanFire && actor.TryCast<Actor>() is { } jeep && Tiles.At(target.X, target.Z) is { } at
            && (info.Instance as Il2CppObjectBase)?.TryCast<AttackBehavior>() is { m_Skill: { } gun } behavior
            && gun.IsUsable() && gun.IsAffordable() && gun.IsUsableOn(at, null) && (score > 0 || IsLineClear(jeep, at)))
        {
            behavior.m_TargetTile = at;
            info.Result = BurstScore;
        }
    });

    // Vanilla may have rated a shot at nothing because one of its own stands in the way.
    private static bool IsLineClear(Actor jeep, Tile target)
    {
        var units = jeep.m_Agent?.m_Faction?.GetActors();
        if (jeep.GetTile() is not { } from)
            return false;
        for (var i = 0; i < (units?.Count ?? 0); i++)
            if (units[i] is { } unit && unit.Pointer != jeep.Pointer && unit.IsAlive() && !unit.IsContainedWithinAnotherEntity()
                && unit.GetTile() is { } at && Tiles.Distance(at, from) + Tiles.Distance(at, target) <= Tiles.Distance(from, target) + 1
                && MangiSmokeSystem.Cuts(at.GetX(), at.GetZ(), from.GetX(), from.GetZ(), target.GetX(), target.GetZ()))
                return false;
        return true;
    }

    // Has the burst go before the drive, keeps a jeep that holds from spending what two bursts leave on a
    // last step out of place, and drops a drive that is cut short off its way. Turning costs a
    // vehicle action points, so one can end beside or behind where the jeep stood.
    private void OnMoveScored(PatchInfo info) => Try("drive", () =>
    {
        if (info.Result is not int score || score <= 0 || info.Args is not { Count: > 0 } || info.Args[0] is not Il2CppObjectBase actor
            || !_targets.TryGetValue(actor.Pointer, out var target) || target.Round != Round()
            || (info.Instance as Il2CppObjectBase)?.TryCast<MoveBehavior>()?.GetTargetTile() is not { Tile: { } stop } goal
            || actor.TryCast<Actor>()?.GetTile() is not { } from)
            return;
        var end = goal.UltimateTile ?? stop;
        if (end.Pointer != stop.Pointer
            && Distance(stop.GetX(), stop.GetZ(), target.X, target.Z) >= Distance(from.GetX(), from.GetZ(), target.X, target.Z))
        {
            _cutShort[(actor.Pointer, from.GetX(), from.GetZ(), end.GetX(), end.GetZ())] = true;
            info.Result = 0;
        }
        else if (target.CanFire)
            info.Result = Math.Min(score, DriveAfterFire);
        else if (target.Holds)
            info.Result = 0;
    });

    // What a stop is worth by its place alone. The best one is as near the ideal as this turn's step
    // gets, and each has to be nearer than now by all but one tile of the step. `detour` is how many
    // tiles longer the squad's way to the opponent is through it, so 0 is right between the two.
    internal static float Rate(int distance, int now, int detour, int step)
    {
        if (now <= StopIdeal || distance < StopMin || distance > now - (step - 1))
            return 0f;
        return (distance == Math.Max(StopIdeal, now - step) ? 1f : 0.7f) * Math.Max(0.2f, 1f - 0.2f * detour);
    }

    // A stop is worth less for every other opponent who can fire on it.
    private static float Safety(Tile tile, List<MangiAdvanceSystem.Opponent> opponents, MangiAdvanceSystem.Opponent target)
    {
        var left = 1f;
        foreach (var opponent in opponents)
        {
            if (opponent.Equals(target) || opponent.State == SuppressionState.PinnedDown || Tiles.Distance(tile, opponent.Tile) > DangerRange
                || !opponent.Tile.HasLineOfSightTo(tile, Il2CppTactical.LineOfSightFlags.Default))
                continue;
            left *= opponent.State == SuppressionState.None ? FreeOpponentMult : SuppressedOpponentMult;
        }
        return Math.Max(LeastSafety, left);
    }

    private static bool CanFire(Actor jeep, Tile target)
    {
        var attacks = jeep.GetAllAttacks();
        for (var i = 0; i < (attacks?.Count ?? 0); i++)
            if (attacks[i] is { } gun && gun.IsUsable() && gun.IsAffordable() && gun.IsUsableOn(target, null))
                return true;
        return false;
    }

    private static bool CanLead(Actor jeep) =>
        jeep.IsAlive() && !jeep.IsContainingAnotherEntity() && jeep.GetHitpointsPct() >= LeastHitpoints;

    // The nearest unit of the given kinds on the same side, out in the open and in range to pair with.
    private static Actor Nearest(Actor actor, Agent agent, HashSet<string> ids)
    {
        var from = actor.GetTile();
        var units = agent.m_Faction?.GetActors();
        Actor nearest = null;
        var closest = PairRange + 1;
        for (var i = 0; from != null && i < (units?.Count ?? 0); i++)
        {
            if (units[i] is not { } unit || !ids.Contains(IdOf(unit)) || !unit.IsAlive() || unit.IsContainedWithinAnotherEntity()
                || unit.IsContainingAnotherEntity() || unit.GetTile() is not { } tile)
                continue;
            var distance = Tiles.Distance(from, tile);
            if (distance >= closest)
                continue;
            closest = distance;
            nearest = unit;
        }
        return nearest;
    }

    internal static bool IsJeep(Actor actor) => Jeeps.Contains(IdOf(actor));

    internal static bool IsSquad(Actor actor) => Squads.Contains(IdOf(actor));

    private static string IdOf(Actor actor) => actor.GetTemplate()?.GetID() ?? "";

    private void Try(string what, Action act)
    {
        try { act(); }
        catch (Exception ex) { Context.Log.Error($"mangi vanguard: {what}: {ex.GetType().Name}: {ex.Message}"); }
    }
}
