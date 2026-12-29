using Il2CppInterop.Runtime.InteropTypes;
using Il2CppMenace.Tactical;
using Il2CppMenace.Tactical.AI;
using Il2CppMenace.Tactical.AI.Data;
using Jiangyu.Game.Tactical;
using Jiangyu.Sdk;

namespace WOMENACE.Code;

// Has a Spotter on foot shoot from the far part of its rifle's range. Left to vanilla's AI it backs
// off until it is out of range and only marks targets, as the designator reaches further than the
// rifle. It has no concealment to lose, so being seen there does not matter.
//
// The AI thinks on a worker thread, so this keeps no state and touches no Unity object.
public sealed class MangiSpotterSystem : JiangyuSystem
{
    private const string Spotter = "enemy.wmgfl_mangi_spotter";

    // The rifle is at its best up to 8 tiles and reaches 11.
    internal const int Min = 8;
    internal const int Max = 11;
    // Tiles further off than this are not looked at.
    private const int Reach = 12;
    // What the tile it already stands on is worth against another as good, so it shoots and stays.
    private const float StayMult = 1.5f;

    public override void OnInit() =>
        Context.Patches.Postfix("Il2CppMenace.Tactical.AI.Agent", "PostProcessTileScores", OnTilesScored);

    private void OnTilesScored(PatchInfo info)
    {
        try
        {
            if ((info.Instance as Il2CppObjectBase)?.TryCast<Agent>() is not { m_Actor: { } actor } agent
                || actor.GetTemplate()?.GetID() != Spotter || !actor.IsAlive() || actor.IsContainedWithinAnotherEntity())
                return;
            var opponents = MangiAdvanceSystem.Seen(actor, unseen: true);
            var known = opponents.ConvertAll(o => o.Tile);
            if (known.Count == 0 || actor.GetTile() is not { } from || agent.GetTiles() is not { } tiles)
                return;

            // One who is known of but out of sight cannot be shot at, and only sets how near is too near.
            var seen = opponents.FindAll(o => o.Visible).ConvertAll(o => o.Tile);
            var targets = seen.Count > 0 ? seen : known;

            var posts = new List<(TileScore Score, float Rate)>();
            var highest = 0f;
            for (var x = from.GetX() - Reach; x <= from.GetX() + Reach; x++)
                for (var z = from.GetZ() - Reach; z <= from.GetZ() + Reach; z++)
                {
                    if (!Tiles.InBounds(x, z) || Tiles.At(x, z) is not { } tile || !tiles.TryGetValue(tile, out var score) || score == null)
                        continue;
                    highest = Math.Max(highest, Math.Abs(score.GetScore()));
                    var nearest = known.Min(k => Tiles.Distance(tile, k));
                    if (nearest < Min)
                        score.UtilityScore = Math.Min(score.UtilityScore, 0f);
                    var here = x == from.GetX() && z == from.GetZ();
                    if (nearest >= Min && (here || tile.IsEmpty()) && HasShot(tile, targets))
                        posts.Add((score, here ? StayMult : 1f));
                }
            // Which of them it takes is left to vanilla's own scores, cover among them.
            foreach (var (score, rate) in posts)
                score.UtilityScore += (highest + 50f) * rate;
        }
        catch (Exception ex)
        {
            Context.Log.Error($"mangi spotter: {ex.GetType().Name}: {ex.Message}");
        }
    }

    // Any opponent in the rifle's range with nothing in between.
    internal static bool HasShot(Tile tile, List<Tile> opponents)
    {
        foreach (var opponent in opponents)
            if (Tiles.Distance(tile, opponent) <= Max && tile.HasLineOfSightTo(opponent, Il2CppTactical.LineOfSightFlags.Default))
                return true;
        return false;
    }
}
