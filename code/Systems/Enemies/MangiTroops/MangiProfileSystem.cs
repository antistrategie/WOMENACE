using System.Collections.Concurrent;
using Il2CppInterop.Runtime.InteropTypes;
using Il2CppMenace.Tactical;
using Il2CppMenace.Tactical.AI;
using Il2CppMenace.Tactical.AI.Data;
using Jiangyu.Game.Tactical;
using Jiangyu.Sdk;
using HoundBehavior = Il2CppMenace.Tactical.AI.Behaviors.SpawnHovermine;
using MoveBehavior = Il2CppMenace.Tactical.AI.Behaviors.Move;
using SuppressBehavior = Il2CppMenace.Tactical.AI.Behaviors.InflictSuppression;

namespace WOMENACE.Code;

// Has each Mangi squad on foot fight by one of three profiles, picked from its own place in the battle.
// Suppress holds a spot in rifle range and fires while opponents are free to fire back. Assault closes
// in on one who is suppressed, and always goes along when a jeep has just led on, to a tile behind it
// (MangiVanguardSystem). So one squad's fire on an opponent sends the squads that act after it in.
//
// An opponent who has fired and hidden again stays known for one more round. No rifle can be aimed there,
// and a squad on a good tile would pass its turn, so it sends its hound. Hunt then walks to a tile that
// brings the opponent into sight, if this turn's walk reaches one, or goes along behind a jeep as Assault
// does. Otherwise the turn is vanilla's: some Dolls stay hidden from two tiles off, and a squad that
// closes in on one alone only gets shot. An opponent who was never seen is not known, and draws nobody.
//
// The game keeps one set of AI settings (RoleData) for all units of a kind, and they plan at the same
// time, so a profile cannot change those. It weighs the squad's own tile and behaviour scores instead.
//
// The AI scores tiles and behaviours on worker threads, so what is kept between them is concurrent
// and no Unity object is touched.
public sealed class MangiProfileSystem : JiangyuSystem
{
    internal enum Profile { Assault, Suppress, Hunt, Vanilla }

    // What the last pick is worth over the other, so that a squad does not change its mind every round.
    private const float KeepBonus = 0.2f;
    // A squad hurt below this is left to vanilla's AI, which knows to hold back.
    private const float LeastHitpoints = 0.4f;
    // How near an opponent counts as able to fire on the squad, and a jeep as one to go in behind.
    private const int NearRange = 10;
    // Tiles further off than this are not looked at.
    private const int Reach = 7;

    // Tiles from the opponent. The rifle reaches 8.
    private const int SuppressMin = 5;
    private const int SuppressMax = 8;
    private const int AssaultMin = 3;
    private const int HuntMin = 2;
    // What a tile in rifle range is worth against staying put.
    private const float ShiftMult = 0.75f;

    // What is left of a tile's worth without any cover, and without a line of sight to the opponent.
    private const float AssaultNoCoverMult = 0.3f;
    private const float SuppressNoCoverMult = 0.2f;
    private const float SuppressNoSightMult = 0.2f;
    private const float HuntNoCoverMult = 0.5f;
    // How much the profile's own wishes count against vanilla's scores.
    private const float PullMult = 1.5f;
    // What a tile is worth that the walk to leaves too few action points to fire from, and one the
    // squad finds it cannot get to this turn.
    private const float NoShotMult = 0.5f;
    private const float CutShortMult = 0.4f;
    // How much more cover than its own tile a stop on the way needs to be worth walking to.
    private const float LeastCoverGain = 0.2f;

    // How near a jeep that has led on a squad moves up to, and what a tile there is worth. It is over
    // the most any other tile gets, so that the squad follows.
    private const int FollowRange = 2;
    private const float FollowWorth = 1.6f;

    private const string Burst = "active.fire_koleda_ak12";
    private const int BurstCost = 40;
    private const int StanceCost = 10;

    // Each squad has one hound. It goes to the opponent it is sent after by itself, so the squad only has
    // to be about this near, and one hound there already is enough.
    private const string Hound = "active.wmgfl_mangi_deploy_hound";
    private const string HoundUnit = "enemy.wmgfl_mangi_hound";
    private const int HoundRange = 8;
    private const int HoundNear = 6;
    private const int HoundScore = 20000;

    private const float AssaultMoveMult = 1.3f;
    private const float SuppressMoveMult = 0.8f;
    private const float SuppressFireMult = 1.5f;
    private const float SuppressAttackMult = 1.1f;
    // The game caps a behaviour's score at 21,474.
    private const int MostScore = 21000;

    // Each squad's profile and the round it was picked in, by the actor's pointer.
    private readonly ConcurrentDictionary<IntPtr, (Profile Profile, int Round)> _picks = new();
    // Tiles a squad wanted and could not reach in one walk from where it stood, by its pointer and place.
    private readonly ConcurrentDictionary<(IntPtr Squad, int FromX, int FromZ, int X, int Z), bool> _cutShort = new();

    public override void OnInit()
    {
        Context.Patches.Postfix("Il2CppMenace.Tactical.AI.Agent", "PostProcessTileScores", OnTilesScored);
        // The base class has a second OnEvaluate with two parameters.
        Context.Patches.Postfix("Il2CppMenace.Tactical.AI.Behaviors.Attack", "OnEvaluate", 1, OnAttackScored);
        Context.Patches.Postfix("Il2CppMenace.Tactical.AI.Behaviors.Move", "OnEvaluate", 1, OnMoveScored);
    }

    public override void OnSceneLoaded(int buildIndex, string sceneName)
    {
        _picks.Clear();
        _cutShort.Clear();
    }

    private void OnTilesScored(PatchInfo info) => Try("tiles", () =>
    {
        if ((info.Instance as Il2CppObjectBase)?.TryCast<Agent>() is not { m_Actor: { } squad } agent || !MangiVanguardSystem.IsSquad(squad))
            return;
        var opponents = MangiAdvanceSystem.Seen(squad, unseen: true);
        if (!squad.IsAlive() || squad.IsContainedWithinAnotherEntity() || squad.GetHitpointsPct() < LeastHitpoints || opponents.Count == 0
            || squad.GetTile() is not { } from || agent.GetTiles() is not { } tiles)
        {
            _picks.TryRemove(squad.Pointer, out _);
            return;
        }
        var target = MangiAdvanceSystem.Front(from, opponents);
        var now = Tiles.Distance(from, target.Tile);
        var front = MangiVanguardSystem.LedTo(squad, agent);
        var profile = Pick(squad, agent, from, opponents, target, now, front != null);
        var jeepOff = front == null ? 0 : Tiles.Distance(front, target.Tile);
        var tileCost = squad.GetTemplate()?.MovementType?.GetMovementCostForTileType((int)SurfaceType.Earth, squad) ?? 0;
        // Getting up is part of the walk, and going prone again part of the burst at its end.
        var walk = squad.GetActionPoints() - (squad.GetStance() == ActorStance.Deployed ? StanceCost : 0);
        var shotLeft = walk - CostOf(squad, Burst) - StanceCost;

        var stops = new List<(Tile Tile, TileScore Score, float Worth)>();
        var highest = 0f;
        for (var x = from.GetX() - Reach; x <= from.GetX() + Reach; x++)
            for (var z = from.GetZ() - Reach; z <= from.GetZ() + Reach; z++)
            {
                if (!Tiles.InBounds(x, z) || Tiles.At(x, z) is not { } tile || !tiles.TryGetValue(tile, out var score) || score == null)
                    continue;
                highest = Math.Max(highest, Math.Abs(score.GetScore()));
                var here = x == from.GetX() && z == from.GetZ();
                // Only a tile this walk gets to. The game walks towards one further off and stops in
                // the open wherever the action points run out.
                var cost = WalkCost(from.GetX(), from.GetZ(), x, z, tileCost);
                if (!here && (cost > walk || _cutShort.ContainsKey((squad.Pointer, from.GetX(), from.GetZ(), x, z))))
                    continue;
                if (!here && !tile.IsEmpty())
                    continue;
                var distance = Tiles.Distance(tile, target.Tile);
                var follows = profile != Profile.Suppress && front != null && Behind(Tiles.Distance(front, tile), distance, jeepOff);
                var worth = follows ? FollowWorth : Worth(profile, distance, now, here);
                if (worth > 0f && (follows || profile != Profile.Hunt || Spots(squad, target, tile)))
                    stops.Add((tile, score, shotLeft >= 0 && cost > shotLeft ? worth * NoShotMult : worth));
            }
        if (profile == Profile.Hunt && stops.Count == 0)
            _picks[squad.Pointer] = (Profile.Vanilla, TacticalManager.Get()?.GetRound() ?? 0);
        foreach (var (tile, score, worth) in stops)
            score.UtilityScore += (highest + 50f) * PullMult * worth * Fit(profile, tile, opponents, target);
    });

    // The profile for this turn. Units plan again after every action, so until the squad's turn comes
    // the pick follows the battle. Once it acts it keeps to what it set out to do.
    private Profile Pick(Actor squad, Agent agent, Tile from, List<MangiAdvanceSystem.Opponent> opponents,
        MangiAdvanceSystem.Opponent target, int now, bool led)
    {
        var manager = TacticalManager.Get();
        var round = manager?.GetRound() ?? 0;
        var had = _picks.TryGetValue(squad.Pointer, out var last);
        // Once the hunt has brought the opponent into sight, the squad goes on by another profile.
        if (!target.Visible && now <= NearRange)
        {
            _picks[squad.Pointer] = (Profile.Hunt, round);
            return Profile.Hunt;
        }
        if (had && last.Profile is Profile.Assault or Profile.Suppress && last.Round == round && manager?.GetActiveActor()?.Pointer == squad.Pointer)
            return last.Profile;
        var free = opponents.Count(o => o.State == SuppressionState.None && Tiles.Distance(from, o.Tile) <= NearRange);
        var (assault, suppress) = Rate(target.State != SuppressionState.None, IsJeepAhead(agent, from, target.Tile, now), free);
        if (had && last.Profile == Profile.Assault)
            assault += KeepBonus;
        else if (had && last.Profile == Profile.Suppress)
            suppress += KeepBonus;
        var profile = led || assault >= suppress ? Profile.Assault : Profile.Suppress;
        _picks[squad.Pointer] = (profile, round);
        return profile;
    }

    // `free` is how many opponents near the squad are not suppressed.
    internal static (float Assault, float Suppress) Rate(bool targetSuppressed, bool jeepAhead, int free) =>
        (0.2f + (targetSuppressed ? 1f : 0f) + (jeepAhead ? 0.4f : 0f) - 0.25f * Math.Max(0, free - 1),
         Math.Min(1.2f, 0.4f + 0.25f * free));

    // What a tile is worth by its distance to the opponent alone, from 0 to 1. `now` is the squad's own.
    internal static float Worth(Profile profile, int distance, int now, bool here)
    {
        // Where it stands has not shown it the opponent, so that is worth nothing. Any other tile has to
        // bring the opponent into sight, so being nearer is worth no more.
        if (profile == Profile.Hunt)
            return here || distance < HuntMin || distance > NearRange ? 0f : distance > SuppressMax ? NoShotMult : 1f;
        if (profile == Profile.Assault)
            return now <= AssaultMin ? (here ? 1f : 0f)
                : distance < AssaultMin || distance >= now ? 0f : Math.Min(1f, 0.4f + 0.2f * (now - distance));
        // Where it stands is always worth keeping in range, or a squad that has just closed in on a
        // suppressed opponent would walk back out once that one recovers.
        if (distance > SuppressMax)
            return 0f;
        return here ? 1f : distance < Math.Min(SuppressMin, now) ? 0f : ShiftMult;
    }

    // Within reach of the jeep and no nearer to the opponent than it.
    internal static bool Behind(int toJeep, int toTarget, int jeepToTarget) => toJeep <= FollowRange && toTarget >= jeepToTarget;

    // What the straight walk to a tile costs. The game charges half as much again for a diagonal step.
    internal static int WalkCost(int x, int z, int toX, int toZ, int tileCost)
    {
        int dx = Math.Abs(toX - x), dz = Math.Abs(toZ - z), diagonal = Math.Min(dx, dz);
        return diagonal * (tileCost * 3 / 2) + (Math.Max(dx, dz) - diagonal) * tileCost;
    }

    private static int CostOf(Actor squad, string id)
    {
        var attacks = squad.GetAllAttacks();
        for (var i = 0; i < (attacks?.Count ?? 0); i++)
            if (attacks[i] is { } skill && skill.GetTemplate()?.GetID() == id)
                return skill.GetActionPointCost();
        return BurstCost;
    }

    private static float Fit(Profile profile, Tile tile, List<MangiAdvanceSystem.Opponent> opponents, MangiAdvanceSystem.Opponent target)
    {
        var cover = MangiAdvanceSystem.CoverShare(tile, opponents, target);
        if (profile == Profile.Assault)
            return Blend(AssaultNoCoverMult, cover);
        if (profile == Profile.Hunt)
            return Blend(HuntNoCoverMult, cover);
        return Blend(SuppressNoCoverMult, cover)
            * (tile.HasLineOfSightTo(target.Tile, Il2CppTactical.LineOfSightFlags.Default) ? 1f : SuppressNoSightMult);
    }

    // Whether the squad would see the opponent from this tile. The game's own check, with the squad's
    // vision and the opponent's concealment in it.
    private static bool Spots(Actor squad, MangiAdvanceSystem.Opponent target, Tile from) =>
        squad.HasLineOfSightTo(target.Actor, from, target.Tile);

    internal static float Blend(float least, float share) => least + (1f - least) * share;

    // An emptied jeep between the squad and the opponent, near enough to follow.
    private static bool IsJeepAhead(Agent agent, Tile from, Tile target, int now)
    {
        var units = agent.m_Faction?.GetActors();
        for (var i = 0; i < (units?.Count ?? 0); i++)
            if (units[i] is { } unit && MangiVanguardSystem.IsJeep(unit) && unit.IsAlive() && !unit.IsContainingAnotherEntity()
                && unit.GetTile() is { } tile && Tiles.Distance(from, tile) <= NearRange && Tiles.Distance(tile, target) < now)
                return true;
        return false;
    }

    private void OnAttackScored(PatchInfo info) => Try("attack", () =>
    {
        var profile = Picked(info);
        if (profile is Profile.Hunt or Profile.Vanilla)
            SendHound(info);
        else if (profile == Profile.Suppress)
            Weigh(info, (info.Instance as Il2CppObjectBase)?.TryCast<SuppressBehavior>() != null ? SuppressFireMult : SuppressAttackMult);
    });

    // Sends the squad's hound after an opponent out of sight. Vanilla sends it only at one in sight.
    private static void SendHound(PatchInfo info)
    {
        if ((info.Instance as Il2CppObjectBase)?.TryCast<HoundBehavior>() is not { m_Skill: { } skill } behavior
            || skill.GetTemplate()?.GetID() != Hound || (info.Args[0] as Il2CppObjectBase)?.TryCast<Actor>() is not { } squad
            || squad.GetTile() is not { } from || !skill.IsUsable() || !skill.IsAffordable())
            return;
        var opponents = MangiAdvanceSystem.Seen(squad, unseen: true);
        if (opponents.Count == 0 || MangiAdvanceSystem.Front(from, opponents) is not { Visible: false } target
            || Tiles.Distance(from, target.Tile) > HoundRange || IsHoundNear(squad, target.Tile))
            return;
        var reach = skill.GetMaxRange();
        Tile best = null;
        var nearest = int.MaxValue;
        for (var x = from.GetX() - reach; x <= from.GetX() + reach; x++)
            for (var z = from.GetZ() - reach; z <= from.GetZ() + reach; z++)
            {
                if (!Tiles.InBounds(x, z) || Tiles.At(x, z) is not { } tile || !tile.IsEmpty())
                    continue;
                var distance = Tiles.Distance(tile, target.Tile);
                if (distance >= nearest || !skill.IsUsableOn(tile, null))
                    continue;
                best = tile;
                nearest = distance;
            }
        if (best == null)
            return;
        behavior.m_TargetTile = best;
        info.Result = HoundScore;
    }

    private static bool IsHoundNear(Actor squad, Tile target)
    {
        var units = squad.m_Agent?.m_Faction?.GetActors();
        for (var i = 0; i < (units?.Count ?? 0); i++)
            if (units[i] is { } unit && unit.GetTemplate()?.GetID() == HoundUnit && unit.IsAlive()
                && unit.GetTile() is { } tile && Tiles.Distance(tile, target) <= HoundNear)
                return true;
        return false;
    }

    private void OnMoveScored(PatchInfo info) => Try("move", () =>
    {
        if (Picked(info) is not { } profile || profile == Profile.Vanilla || info.Result is not int score || score <= 0)
            return;
        Weigh(info, (profile == Profile.Suppress ? SuppressMoveMult : AssaultMoveMult) * (EndsWorse(info) ? CutShortMult : 1f));
    });

    // Whether the walk the game has picked stops short of where it leads, with less cover than here.
    private bool EndsWorse(PatchInfo info)
    {
        if ((info.Instance as Il2CppObjectBase)?.TryCast<MoveBehavior>()?.GetTargetTile() is not { Tile: { } stop, UltimateTile: { } goal }
            || stop.Pointer == goal.Pointer || (info.Args[0] as Il2CppObjectBase)?.TryCast<Actor>() is not { } squad || squad.GetTile() is not { } from)
            return false;
        _cutShort[(squad.Pointer, from.GetX(), from.GetZ(), goal.GetX(), goal.GetZ())] = true;
        var opponents = MangiAdvanceSystem.Seen(squad, unseen: true);
        if (opponents.Count == 0)
            return false;
        var target = MangiAdvanceSystem.Front(from, opponents);
        return MangiAdvanceSystem.CoverShare(stop, opponents, target) < MangiAdvanceSystem.CoverShare(from, opponents, target) + LeastCoverGain
            && Tiles.Distance(stop, target.Tile) <= NearRange;
    }

    private Profile? Picked(PatchInfo info) =>
        info.Args is { Count: > 0 } && info.Args[0] is Il2CppObjectBase actor && _picks.TryGetValue(actor.Pointer, out var pick) ? pick.Profile : null;

    private static void Weigh(PatchInfo info, float mult)
    {
        if (info.Result is int score && score > 0)
            info.Result = (int)Math.Clamp(score * mult, 1f, MostScore);
    }

    private void Try(string what, Action act)
    {
        try { act(); }
        catch (Exception ex) { Context.Log.Error($"mangi profile: {what}: {ex.GetType().Name}: {ex.Message}"); }
    }
}
