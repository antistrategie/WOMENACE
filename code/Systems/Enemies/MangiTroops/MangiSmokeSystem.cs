using System.Collections.Concurrent;
using Il2CppInterop.Runtime.InteropTypes;
using Il2CppMenace.Tactical;
using Il2CppMenace.Tactical.AI;
using Jiangyu.Game.Tactical;
using Jiangyu.Sdk;
using AssistBehavior = Il2CppMenace.Tactical.AI.Behaviors.Assist;

namespace WOMENACE.Code;

// Has the Strike Captain open an advance with smoke. Vanilla's smoke AI only shields an ally who is
// already threatened. Here, when several opponents around the nearest one are free to fire, the
// Captain acts first and lands the smoke on them, on the tile that cuts the most sight lines to the
// Mangi squads. In any other case vanilla decides.
//
// Smoke that is still up has cut those lines already, so the same place is not smoked twice.
//
// The AI thinks on a worker thread, so what is kept is concurrent and no Unity object is touched.
public sealed class MangiSmokeSystem : JiangyuSystem
{
    private const string Smoke = "active.wmgfl_mangi_launch_smoke";

    // How many opponents have to be free to fire, and how near the closest one the others count.
    internal const int Many = 3;
    private const int GroupRange = 5;
    // How far from that opponent the smoke may land, and a squad may be for it to need cover.
    private const int LandingRange = 2;
    private const int CoverRange = 12;
    // The fewest sight lines worth a round.
    private const int LeastLines = 2;
    // The game caps a behaviour's score at 21,474.
    private const int OpeningScore = 20000;

    private static readonly ConcurrentDictionary<IntPtr, bool> Openers = new();

    // Whether this Captain is about to open with smoke, so that it acts before the jeeps and squads.
    internal static bool Opens(Actor actor) => Openers.ContainsKey(actor.Pointer);

    public override void OnInit() =>
        Context.Patches.Postfix("Il2CppMenace.Tactical.AI.Behaviors.Assist", "OnEvaluate", 1, OnAssistScored);

    public override void OnSceneLoaded(int buildIndex, string sceneName) => Openers.Clear();

    private void OnAssistScored(PatchInfo info)
    {
        try
        {
            if ((info.Instance as Il2CppObjectBase)?.TryCast<AssistBehavior>() is not { m_Skill: { } skill } behavior
                || skill.GetTemplate()?.GetID() != Smoke || info.Args is not { Count: > 0 }
                || (info.Args[0] as Il2CppObjectBase)?.TryCast<Actor>() is not { } captain)
                return;
            Openers.TryRemove(captain.Pointer, out _);
            if (captain.IsContainedWithinAnotherEntity() || !skill.IsUsable() || !skill.IsAffordable() || Pick(skill, captain) is not { } tile)
                return;
            behavior.m_TargetTile = tile;
            info.Result = OpeningScore;
            Openers[captain.Pointer] = true;
        }
        catch (Exception ex)
        {
            Context.Log.Error($"mangi smoke: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private static Tile Pick(Il2CppMenace.Tactical.Skills.Skill skill, Actor captain)
    {
        var from = captain.GetTile();
        var opponents = MangiAdvanceSystem.Seen(captain);
        if (from == null || opponents.Count < Many)
            return null;
        var target = opponents.MinBy(o => Tiles.Distance(from, o.Tile)).Tile;
        var free = opponents.FindAll(o => o.State == SuppressionState.None && Tiles.Distance(o.Tile, target) <= GroupRange);
        if (free.Count < Many)
            return null;

        var lines = new List<(Tile From, Tile To)>();
        var units = captain.m_Agent?.m_Faction?.GetActors();
        for (var i = 0; i < (units?.Count ?? 0); i++)
        {
            if (units[i] is not { } unit || !MangiVanguardSystem.IsSquad(unit) || !unit.IsAlive() || unit.IsContainedWithinAnotherEntity()
                || unit.GetTile() is not { } at || Tiles.Distance(at, target) > CoverRange)
                continue;
            foreach (var opponent in free)
                if (opponent.Tile.HasLineOfSightTo(at, Il2CppTactical.LineOfSightFlags.Default))
                    lines.Add((opponent.Tile, at));
        }

        Tile best = null;
        var most = LeastLines - 1;
        var nearest = int.MaxValue;
        for (var x = target.GetX() - LandingRange; x <= target.GetX() + LandingRange; x++)
            for (var z = target.GetZ() - LandingRange; z <= target.GetZ() + LandingRange; z++)
            {
                if (!Tiles.InBounds(x, z) || Tiles.At(x, z) is not { } tile)
                    continue;
                var cut = lines.Count(l => Cuts(x, z, l.From.GetX(), l.From.GetZ(), l.To.GetX(), l.To.GetZ()));
                var off = Tiles.Distance(tile, target);
                if (cut < most || (cut == most && off >= nearest) || cut < LeastLines || !skill.IsUsableOn(tile, null))
                    continue;
                best = tile;
                most = cut;
                nearest = off;
            }
        return best;
    }

    // Whether smoke a tile across cuts the line between two tiles.
    internal static bool Cuts(int x, int z, int fromX, int fromZ, int toX, int toZ)
    {
        float dx = toX - fromX, dz = toZ - fromZ;
        var length = dx * dx + dz * dz;
        var along = length == 0f ? 0f : Math.Clamp(((x - fromX) * dx + (z - fromZ) * dz) / length, 0f, 1f);
        float offX = fromX + along * dx - x, offZ = fromZ + along * dz - z;
        return offX * offX + offZ * offZ <= 1f;
    }
}
