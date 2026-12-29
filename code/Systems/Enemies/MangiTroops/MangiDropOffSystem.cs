using System.Collections.Concurrent;
using Il2CppInterop.Runtime.InteropTypes;
using Il2CppMenace.Tactical;
using Il2CppMenace.Tactical.AI;
using Il2CppMenace.Tactical.AI.Data;
using Jiangyu.Game.Tactical;
using Jiangyu.Sdk;
using TransportBehavior = Il2CppMenace.Tactical.AI.Behaviors.TransportEntity;

namespace WOMENACE.Code;

// Decides when a Mangi jeep unloads. Vanilla's transport AI also unloads with no opponent anywhere
// near, which leaves the squad to walk across the map. Here a squad stays aboard until a known opponent
// is within 7 tiles, where its rifles reach from beside the jeep, or the jeep is badly hurt. The roof
// gun reaches 10, so a loaded jeep is drawn to such a stop and holds its fire until it has moved. The
// squad then gets out first, and the emptied jeep can lead it on in the same turn (MangiVanguardSystem).
//
// That is too near for a sniper, so the Spotter's jeep stops where the nearest opponent is 8 to 10 tiles
// away instead, and keeps the Spotter aboard while it is nearer.
//
// The AI scores tiles and behaviours on worker threads, so what is kept between them is concurrent
// and no Unity object is touched.
public sealed class MangiDropOffSystem : JiangyuSystem
{
    // The Spotter gets out a tile away from the jeep, which still has to be in its rifle's range.
    internal const int Min = MangiSpotterSystem.Min;
    internal const int Max = MangiSpotterSystem.Max - 1;
    // The same for the other squads. Their rifles reach 8 tiles, and they get out a tile from the jeep.
    private const int SquadMin = 5;
    private const int SquadMax = 7;
    // What a stop is worth that no known opponent can be seen from.
    private const float NoSightMult = 0.6f;
    // The same for one with no cover near it. A squad has a tile or two to walk once it is out.
    private const float NoCoverMult = 0.6f;
    private const int CoverReach = 2;
    // Unloading costs no action points, and vanilla scores it at 300 against 1,000 to 4,000 for a burst.
    private const int UnloadScore = 20000;
    // Below this whoever is aboard gets out wherever the jeep is, rather than go down with it.
    private const float BailOutHitpoints = 0.5f;
    // Tiles further off than a turn's drive are not looked at.
    private const int Reach = 16;

    // Jeeps that are too near with nowhere to back off to, by the actor's pointer.
    private readonly ConcurrentDictionary<IntPtr, bool> _cornered = new();
    // Loaded jeeps that have a stop to drive to, so that they do not spend the turn firing from afar.
    private readonly ConcurrentDictionary<IntPtr, bool> _approaching = new();
    // Where and when each first held its fire. One still there a round later has no way on, and fires.
    private readonly ConcurrentDictionary<IntPtr, (int X, int Z, int Round)> _waited = new();

    public override void OnInit()
    {
        Context.Patches.Postfix("Il2CppMenace.Tactical.AI.Agent", "PostProcessTileScores", OnTilesScored);
        // The behaviour has a second OnEvaluate with two parameters.
        Context.Patches.Prefix("Il2CppMenace.Tactical.AI.Behaviors.TransportEntity", "OnEvaluate", 1, OnUnloadScored);
        Context.Patches.Postfix("Il2CppMenace.Tactical.AI.Behaviors.TransportEntity", "OnEvaluate", 1, OnUnloadRated);
        Context.Patches.Postfix("Il2CppMenace.Tactical.AI.Behaviors.Attack", "OnEvaluate", 1, OnAttackScored);
    }

    public override void OnSceneLoaded(int buildIndex, string sceneName)
    {
        _cornered.Clear();
        _approaching.Clear();
        _waited.Clear();
    }

    private void OnTilesScored(PatchInfo info) => Try("stop", () =>
    {
        if ((info.Instance as Il2CppObjectBase)?.TryCast<Agent>() is not { m_Actor: { } jeep } agent || !MangiVanguardSystem.IsJeep(jeep))
            return;
        _approaching.TryRemove(jeep.Pointer, out _);
        if (!jeep.IsAlive() || !jeep.IsContainingAnotherEntity())
            return;
        var spotter = CarriesSpotter(jeep);
        var known = Known(jeep);
        if (jeep.GetTile() is not { } from || known.Count == 0 || agent.GetTiles() is not { } tiles)
            return;

        var covered = new Dictionary<(int, int), bool>();
        var stops = new List<(TileScore Score, float Rate)>();
        var highest = 0f;
        for (var x = from.GetX() - Reach; x <= from.GetX() + Reach; x++)
            for (var z = from.GetZ() - Reach; z <= from.GetZ() + Reach; z++)
            {
                if (!Tiles.InBounds(x, z) || Tiles.At(x, z) is not { } tile || !tiles.TryGetValue(tile, out var score) || score == null)
                    continue;
                highest = Math.Max(highest, Math.Abs(score.GetScore()));
                var nearest = Nearest(x, z, known);
                if (spotter && nearest < Min)
                    score.UtilityScore = Math.Min(score.UtilityScore, 0f);
                else if ((spotter ? Rate(nearest) : SquadRate(nearest)) is > 0f and var rate && (tile.IsEmpty() || (x == from.GetX() && z == from.GetZ())))
                    stops.Add((score, spotter ? rate
                        : rate * (Sees(tile, known) ? 1f : NoSightMult) * (IsCoverNear(x, z, known, covered) ? 1f : NoCoverMult)));
            }
        if (spotter)
            _cornered[jeep.Pointer] = stops.Count == 0;
        else if (stops.Count > 0 && jeep.TilesMovedThisTurn == 0 && Nearest(from.GetX(), from.GetZ(), known) > SquadMax)
        {
            var round = TacticalManager.Get()?.GetRound() ?? 0;
            if (!_waited.TryGetValue(jeep.Pointer, out var waited) || waited.X != from.GetX() || waited.Z != from.GetZ())
                _waited[jeep.Pointer] = waited = (from.GetX(), from.GetZ(), round);
            if (waited.Round == round)
                _approaching[jeep.Pointer] = true;
        }
        foreach (var (score, rate) in stops)
            score.UtilityScore += (highest + 50f) * rate;
    });

    private void OnUnloadScored(PatchInfo info) => Try("unloading", () =>
    {
        if ((info.Instance as Il2CppObjectBase)?.TryCast<TransportBehavior>() is not { } behavior || info.Args is not { Count: > 0 }
            || (info.Args[0] as Il2CppObjectBase)?.TryCast<Actor>() is not { } jeep || !MangiVanguardSystem.IsJeep(jeep)
            || !jeep.IsAlive() || !jeep.IsContainingAnotherEntity() || jeep.GetTile() is not { } from)
            return;
        var known = Known(jeep);
        var nearest = known.Count == 0 ? int.MaxValue : Nearest(from.GetX(), from.GetZ(), known);
        behavior.m_IsTargetReached = CarriesSpotter(jeep)
            ? SpotterUnloads(nearest, _cornered.TryGetValue(jeep.Pointer, out var cornered) && cornered, jeep.GetHitpointsPct())
            : SquadUnloads(nearest, jeep.GetHitpointsPct());
    });

    private void OnUnloadRated(PatchInfo info) => Try("unload score", () =>
    {
        if (info.Result is int score && score > 0 && info.Args is { Count: > 0 }
            && (info.Args[0] as Il2CppObjectBase)?.TryCast<Actor>() is { } jeep && MangiVanguardSystem.IsJeep(jeep))
            info.Result = UnloadScore;
    });

    private void OnAttackScored(PatchInfo info) => Try("fire", () =>
    {
        if (info.Result is int score && score > 0 && info.Args is { Count: > 0 } && info.Args[0] is Il2CppObjectBase actor
            && _approaching.ContainsKey(actor.Pointer))
            info.Result = 0;
    });

    // The nearest stop is worth the most, as the rifle loses 3 accuracy a tile past 8.
    internal static float Rate(int nearest) => nearest is >= Min and <= Max ? 1f - 0.1f * (nearest - Min) : 0f;

    // The furthest stop is worth the most, as the squad can fire from it.
    internal static float SquadRate(int nearest) => nearest is >= SquadMin and <= SquadMax ? 1f - 0.15f * (SquadMax - nearest) : 0f;

    internal static bool SpotterUnloads(int nearest, bool cornered, float hitpoints) =>
        hitpoints < BailOutHitpoints || (nearest <= Max && (nearest >= Min || cornered));

    internal static bool SquadUnloads(int nearest, float hitpoints) => hitpoints < BailOutHitpoints || nearest <= SquadMax;

    private static bool CarriesSpotter(Actor actor) =>
        actor.GetTemplate()?.GetID() == VehicleModels.MangiJeepSpotter && actor.IsAlive() && actor.IsContainingAnotherEntity();

    private static bool Sees(Tile tile, List<(int X, int Z)> known) => known.Exists(k =>
        MangiVanguardSystem.Distance(tile.GetX(), tile.GetZ(), k.X, k.Z) <= SquadMax && Tiles.At(k.X, k.Z) is { } at
        && tile.HasLineOfSightTo(at, Il2CppTactical.LineOfSightFlags.Default));

    // Whether a free tile this near the stop has cover from the opponent nearest to the stop. `covered`
    // keeps what is worked out, since the stops lie side by side.
    private static bool IsCoverNear(int x, int z, List<(int X, int Z)> known, Dictionary<(int, int), bool> covered)
    {
        var opponent = known.MinBy(k => MangiVanguardSystem.Distance(x, z, k.X, k.Z));
        if (!Tiles.InBounds(opponent.X, opponent.Z) || Tiles.At(opponent.X, opponent.Z) is not { } target)
            return false;
        for (var toX = x - CoverReach; toX <= x + CoverReach; toX++)
            for (var toZ = z - CoverReach; toZ <= z + CoverReach; toZ++)
            {
                if (!covered.TryGetValue((toX, toZ), out var has))
                    covered[(toX, toZ)] = has = Tiles.InBounds(toX, toZ) && Tiles.At(toX, toZ) is { } tile && tile.IsEmpty()
                        && MangiAdvanceSystem.HasCover(tile, target);
                if (has)
                    return true;
            }
        return false;
    }

    private static int Nearest(int x, int z, List<(int X, int Z)> known) => known.Min(k => MangiVanguardSystem.Distance(x, z, k.X, k.Z));

    private static List<(int X, int Z)> Known(Actor actor) =>
        MangiAdvanceSystem.Seen(actor, unseen: true).ConvertAll(o => (o.Tile.GetX(), o.Tile.GetZ()));

    private void Try(string what, Action act)
    {
        try { act(); }
        catch (Exception ex) { Context.Log.Error($"mangi drop-off: {what}: {ex.GetType().Name}: {ex.Message}"); }
    }
}
