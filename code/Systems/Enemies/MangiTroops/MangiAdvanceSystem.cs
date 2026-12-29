using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes;
using Il2CppMenace.Tactical;
using Il2CppMenace.Tactical.AI;
using Jiangyu.Game.Tactical;
using Jiangyu.Sdk;
using HarmonyPatcher = HarmonyLib.Harmony;
using JetpackBehavior = Il2CppMenace.Tactical.AI.Behaviors.Jetpack;
using PatchInfo = Jiangyu.Sdk.PatchInfo;
using SprintHandler = Il2CppMenace.Tactical.Skills.Effects.SprintHandler;

namespace WOMENACE.Code;

// Where Mangi troops dash and fly to. Their Sprint and jetpack both run on the game's jetpack AI,
// which lands anywhere within one distance of an opponent and does not care whether that opponent
// is able to shoot back. This picks the tile instead: a dash ends in throwing range of opponents
// who are all suppressed, where no other squad has a good shot at it, and a Spotter flies only to
// get away from an opponent who has come close, to a tile it can shoot from.
//
// The AI thinks on a worker thread, so this keeps no state and touches no Unity object.
public sealed class MangiAdvanceSystem : JiangyuSystem
{
    // Min, Ideal and Max are tiles from the nearest opponent at the landing tile. A move is only
    // wanted while the nearest opponent stands outside HoldMin to HoldMax.
    internal readonly record struct Plan(int Min, int Ideal, int Max, int HoldMin, int HoldMax, bool WantsSuppressed);

    internal static readonly Dictionary<string, Plan> Plans = new()
    {
        // The far end is a tile behind a jeep that has stopped at its own ideal (MangiVanguardSystem).
        ["perk.wmgfl_mangi_sprint"] = new(2, 3, 5, 0, 5, true),
        // An opponent within 5 tiles is close. It lands where MangiSpotterSystem has it stand.
        ["active.wmgfl_mangi_jetpack"] = new(MangiSpotterSystem.Min, 9, MangiSpotterSystem.Max, 6, int.MaxValue, false),
    };

    // A shorter move is walked.
    private const int ShortestMove = 4;

    // The AI never picks a behaviour that scores under about 46% of its best one (Agent.PickBehavior),
    // and a rifle burst scores in the low thousands. With the config's own multiplier this puts a dash
    // at one suppressed opponent at about 6,500 into cover and 3,900 without, over another burst but
    // not over every attack.
    private const float OpeningMult = 10f;

    // A dash that ends without cover from the opponent it closes in on is worth this much of one that
    // ends in cover.
    private const float NoCoverMult = 0.7f;

    // The flight leaves too few action points for a shot, so it has to outscore one.
    private const float EscapeMult = 20f;
    private const float NoShotMult = 0.5f;

    // How far off any opponent but the one a dash closes in on still counts as able to fire on it,
    // and how much. A pinned one does not count. One unsuppressed squad with a clear shot rules the
    // tile out, and a suppressed one leaves the dash at a quarter, which is below most bursts.
    private const int CoveringRange = 10;
    private const float CoveringWeight = 1.25f;
    private const float SuppressedShare = 0.6f;
    private const float InCoverShare = 0.5f;

    // How many tiles further off an opponent out of sight counts, and how far off one still counts
    // as able to fire on a tile.
    private const int UnseenDetour = 8;
    private const int CoverRange = 12;

    // A known opponent. `Visible` is whether anyone on the enemy's side sees it now.
    internal readonly record struct Opponent(Actor Actor, Tile Tile, SuppressionState State, bool Visible);

    // Sprint's check of a target collects the tiles on the way into one list that every Sprint shares.
    // Vanilla only ever asks for the player, one tile at a time. Squads that plan at once would each
    // empty the list under the other, and the check throws.
    private static readonly object SprintTiles = new();
    private HarmonyPatcher _harmony;

    public override void OnInit()
    {
        Context.Patches.Prefix("Il2CppMenace.Tactical.AI.Behaviors.Jetpack", "UseForAttacking", OnUseForAttacking);
        _harmony = new HarmonyPatcher("WOMENACE.MangiAdvanceSystem");
        _harmony.Patch(AccessTools.DeclaredMethod(typeof(SprintHandler), nameof(SprintHandler.OnVerifyTarget))
                ?? throw new MissingMethodException(typeof(SprintHandler).FullName, nameof(SprintHandler.OnVerifyTarget)),
            prefix: new HarmonyMethod(typeof(MangiAdvanceSystem), nameof(EnterSprintCheck)),
            finalizer: new HarmonyMethod(typeof(MangiAdvanceSystem), nameof(LeaveSprintCheck)));
    }

    public override void OnUnload() => _harmony?.UnpatchSelf();

    private static void EnterSprintCheck(out bool __state)
    {
        __state = false;
        Monitor.Enter(SprintTiles, ref __state);
    }

    // A finalizer runs even when the check throws, so the lock is never left taken.
    private static void LeaveSprintCheck(bool __state)
    {
        if (__state)
            Monitor.Exit(SprintTiles);
    }

    private void OnUseForAttacking(PatchInfo info)
    {
        try
        {
            if ((info.Instance as Il2CppObjectBase)?.TryCast<JetpackBehavior>() is not { m_Skill: { } skill } behavior
                || skill.GetTemplate() is not { } template
                || !Plans.TryGetValue(template.GetID(), out var plan)
                || info.Args is not { Count: > 0 }
                || (info.Args[0] as Il2CppObjectBase)?.TryCast<Actor>() is not { } actor)
                return;
            var (tile, score) = Pick(behavior, skill, actor, plan);
            behavior.m_PickedTile = tile;
            // Vanilla weighs the picked score here and once more when it evaluates the behaviour.
            behavior.m_BestScore = score * (template.AIConfig?.TryCast<Il2CppMenace.Tactical.AI.Data.SkillBehavior>()?.ScoreMult ?? 1f);
            // Vanilla's own search would only be thrown away.
            info.Skip = true;
            info.Result = tile != null;
        }
        catch (Exception ex)
        {
            Context.Log.Error($"mangi advance: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private static (Tile Tile, float Score) Pick(JetpackBehavior behavior, Il2CppMenace.Tactical.Skills.Skill skill, Actor actor, Plan plan)
    {
        var from = actor.GetTile();
        var opponents = Seen(actor);
        if (from == null || opponents.Count == 0)
            return default;
        var nearest = opponents.Min(o => Tiles.Distance(from, o.Tile));
        if (nearest >= plan.HoldMin && nearest <= plan.HoldMax)
            return default;

        var spare = actor.GetActionPoints() - skill.GetActionPointCost();
        var canAttackAfter = spare >= JetpackBehavior.GetCheapestAttackAP(actor);

        Tile best = null;
        var bestScore = 0f;
        var reach = skill.GetMaxRange();
        for (var x = from.GetX() - reach; x <= from.GetX() + reach; x++)
            for (var z = from.GetZ() - reach; z <= from.GetZ() + reach; z++)
            {
                if (!Tiles.InBounds(x, z) || Tiles.At(x, z) is not { } tile)
                    continue;
                var moved = Tiles.Distance(from, tile);
                if (moved < ShortestMove || moved > reach || tile.IsIsolated() || !tile.IsValidMovementDestination())
                    continue;
                var score = Score(tile, opponents, plan, canAttackAfter);
                // Sight lines are walked only for a tile that would win without them.
                if (plan.WantsSuppressed && score > bestScore)
                    score *= Covered(tile, opponents);
                else if (score > bestScore && !MangiSpotterSystem.HasShot(tile, opponents.ConvertAll(o => o.Tile)))
                    score *= NoShotMult;
                // The skill's own check walks the path, so it runs only for a tile that would win.
                if (score <= bestScore || !skill.IsUsableOn(tile, null))
                    continue;
                best = tile;
                bestScore = score;
            }
        return (best, bestScore);
    }

    private static float Score(Tile tile, List<Opponent> opponents, Plan plan, bool canAttackAfter)
    {
        var closest = int.MaxValue;
        Tile closestTile = null;
        var near = 0;
        var free = 0;
        foreach (var opponent in opponents)
        {
            var distance = Tiles.Distance(tile, opponent.Tile);
            if (distance < closest)
            {
                closest = distance;
                closestTile = opponent.Tile;
            }
            if (distance > plan.Max)
                continue;
            near++;
            if (opponent.State == SuppressionState.None)
                free++;
        }
        var inCover = closestTile != null && HasCover(tile, closestTile);
        return Rate(plan, closest, near, free, inCover, canAttackAfter);
    }

    internal static float Rate(Plan plan, int closest, int near, int free, bool inCover, bool canAttackAfter)
    {
        if (closest < plan.Min || closest > plan.Max)
            return 0f;
        // Closing in on anyone still free to fire is the walk's business, once nothing is left to shoot at.
        if (plan.WantsSuppressed && free > 0)
            return 0f;
        var score = 90f - 10f * (near - 1) - 12f * Math.Abs(closest - plan.Ideal) + (inCover ? 15f : 0f);
        score *= !plan.WantsSuppressed ? EscapeMult : inCover ? OpeningMult : OpeningMult * NoCoverMult;
        // Both pay off even when the squad has already fired this turn. By its next one suppressed
        // opponents have recovered, and close ones have fired.
        if (!canAttackAfter)
            score *= 0.6f;
        return Math.Max(0f, score);
    }

    // The share of a dash's score left by the opponents who can fire on its end, but for the closest,
    // which is the one it closes in on.
    private static float Covered(Tile tile, List<Opponent> opponents)
    {
        var fire = 0f;
        var closest = opponents.MinBy(o => Tiles.Distance(tile, o.Tile));
        foreach (var opponent in opponents)
        {
            if (opponent.Equals(closest) || Tiles.Distance(tile, opponent.Tile) > CoveringRange
                || opponent.State == SuppressionState.PinnedDown || !opponent.Tile.HasLineOfSightTo(tile, Il2CppTactical.LineOfSightFlags.Default))
                continue;
            fire += Fire(opponent.State, HasCover(tile, opponent.Tile));
        }
        return Left(fire);
    }

    // Any cover on that side, from the tile's own edge or from what stands on the next tile.
    internal static bool HasCover(Tile tile, Tile from) =>
        tile.GetCover(tile.GetDirectionTo(from), null, null, true) != CoverType.None;

    internal static float Fire(SuppressionState state, bool inCover) => state == SuppressionState.PinnedDown ? 0f
        : (state == SuppressionState.None ? 1f : SuppressedShare) * (inCover ? InCoverShare : 1f);

    internal static float Left(float fire) => Math.Max(0f, 1f - CoveringWeight * fire);

    // The opponent to fight: the nearest, where one out of sight counts as further off than it is.
    internal static Opponent Front(Tile from, List<Opponent> opponents) =>
        opponents.MinBy(o => Tiles.Distance(from, o.Tile) + (o.Visible ? 0 : UnseenDetour));

    // How well a tile covers from everyone who could fire on it, from 0 to 1. The one it fights counts
    // the most, those out of sight or suppressed count less. The game gives no cover from the next tile.
    internal static float CoverShare(Tile tile, List<Opponent> opponents, Opponent front)
    {
        float covered = 0f, all = 0f;
        foreach (var opponent in opponents)
        {
            var isFront = opponent.Equals(front);
            var distance = Tiles.Distance(tile, opponent.Tile);
            if (!isFront && (opponent.State == SuppressionState.PinnedDown || distance > CoverRange))
                continue;
            var weight = CoverWeight(isFront, opponent.Visible, opponent.State != SuppressionState.None);
            all += weight;
            if (distance > 1)
                covered += weight * CoverWorth((int)tile.GetCover(tile.GetDirectionTo(opponent.Tile), null, null, true));
        }
        return all > 0f ? covered / all : 0f;
    }

    internal static float CoverWeight(bool isFront, bool visible, bool suppressed) =>
        (isFront ? 2f : 1f) * (visible ? 1f : 0.5f) * (suppressed ? 0.5f : 1f);

    // By CoverType: none, light, medium, heavy.
    internal static float CoverWorth(int cover) => cover <= 0 ? 0f : cover == 1 ? 0.6f : cover == 2 ? 0.9f : 1f;

    // The opponents in sight, or with `unseen` every one whose place is known.
    internal static List<Opponent> Seen(Actor actor, bool unseen = false)
    {
        var seen = new List<Opponent>();
        var opponents = actor.m_Agent?.m_Faction?.GetOpponents();
        for (var i = 0; i < (opponents?.Count ?? 0); i++)
        {
            if (opponents[i] is not { } opponent || !opponent.IsKnown())
                continue;
            var visible = opponent.IsCurrentlyVisible();
            if ((unseen || visible) && opponent.Actor?.GetTile() is { } tile)
                seen.Add(new(opponent.Actor, tile, opponent.Actor.GetSuppressionState(), visible));
        }
        return seen;
    }
}
