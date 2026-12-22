using Il2CppMenace.Tactical;
using Il2CppMenace.Tactical.Skills;
using Jiangyu.Game.Tactical;
using Jiangyu.Sdk;

namespace WOMENACE.Code;

// A disc of tiles around either the user (a pulse) or the aimed tile (a blast),
// measured with the game's own tile distance so it matches the range circles.
// Occupied tiles only count when the occupant is hostile to the user, so the
// Titan never catches itself or its allies. Empty tiles stay in, which is what
// lets a blast's SpawnTileEffect set fire across the whole disc.
[JiangyuType("TitanRadiusAoEShape", Interfaces = new[] { typeof(ICustomAoEShape) })]
public sealed partial class TitanRadiusAoEShape : Il2CppSystem.Object
{
    public int Radius = 1;
    public bool AroundUser;

    // The shape carries its own reach. A non-zero radius draws the generic red
    // ring around the hovered tile on top of it.
    public int GetAoERadius() => 0;

    public Tile GetOverrideTargetTile(Tile _origin, Tile _target) => AroundUser ? _origin : _target;

    public void GetAffectedTiles(Tile _origin, Tile _target, Il2CppSystem.Collections.Generic.List<Tile> _into, bool _lineOfFireNeeded, bool _skipEmptyTiles)
    {
        try
        {
            var centre = AroundUser ? _origin : _target;
            if (centre == null || _into == null)
                return;
            // The AI scores tiles it has not moved to yet, so the origin can be empty.
            // The acting unit is then the one being planned for.
            var user = _origin?.GetEntity()?.TryCast<Actor>() ?? TacticalManager.Get()?.GetActiveActor();
            for (var x = centre.GetX() - Radius; x <= centre.GetX() + Radius; x++)
                for (var z = centre.GetZ() - Radius; z <= centre.GetZ() + Radius; z++)
                {
                    if (!Tiles.InBounds(x, z))
                        continue;
                    var tile = Tiles.At(x, z);
                    if (tile == null || Tiles.Distance(centre, tile) > Radius)
                        continue;
                    var occupant = tile.GetEntity()?.TryCast<Actor>();
                    // With no known attacker every occupant counts, so planning never
                    // scores a reachable stomp as hitting nobody.
                    if (occupant != null && user != null && !Pierce.IsHostileTo(user, occupant))
                        continue;
                    if (occupant == null && (_skipEmptyTiles || AroundUser))
                        continue;
                    _into.Add(tile);
                }
        }
        catch (Exception ex)
        {
            Log.Error($"[TitanShape] GetAffectedTiles failed: {ex.GetType().Name}: {ex.Message}");
        }
    }
}

// Lets Thermal Overload be dropped on open ground beside a target, like a grenade. The template
// takes its Attack targets from the grenade it clones, and KDL sets a single SkillTarget member, so
// the EmptyTile flag is added here. The Titans' shapes and AI weights are in their KDL.
public sealed class TitanAoESystem : JiangyuSystem
{
    private const string ThermalOverloadId = "active.wmgfl_titan_thermal_overload";

    public override void OnTemplatesApplied() => AllowEmptyTile();

    public override void OnSceneLoaded(int buildIndex, string sceneName)
    {
        if (Templates.ReadyIn(sceneName))
            AllowEmptyTile();
    }

    private void AllowEmptyTile()
    {
        try
        {
            if (Templates.ById<SkillTemplate>(ThermalOverloadId) is { } template)
                template.TargetsAllowed |= SkillTarget.EmptyTile;
        }
        catch (Exception ex)
        {
            Context.Log.Error($"titan: allowing open ground for '{ThermalOverloadId}' failed: {ex.GetType().Name}: {ex.Message}");
        }
    }
}
