using Il2CppMenace.Tactical;
using Il2CppMenace.Tactical.Skills;
using Il2CppMenace.Tactical.Skills.Effects;
using Jiangyu.Game.Tactical;
using Jiangyu.Sdk;

namespace WOMENACE.Code;

// Team Limonad's Load Out rounds need a condition and an AoE shape of the mod's own, which KDL
// cannot author into their Odin fields, so this system sets them once templates are applied. It
// also keeps the Thermobaric Rocket's fire off the ground around a building.
//
// Thermobaric Rocket (active.limonad_thermobaric_rocket): its ChangePropertyConditional handler
// raises ElementsHit for this skill alone, and the handler's Condition is an
// InsideBuildingCondition, so the extra elements are hit only when the target is inside a building
// or tower. The handler hands its condition the unit hit, or the building when the rocket is aimed
// at one. A rocket aimed at a building bursts inside it, so its SpawnTileEffect lays no fire on the
// tiles around. SpawnTileEffectHandler.OnApply spawns the effect on each tile of the AoE, with the
// aimed tile as its centre, and is skipped for this skill when the aimed tile holds a building.
//
// Beehive Round (active.limonad_beehive_round): its AoE is a ConeAoEShape, the flechettes spreading
// out from the launcher towards the aimed tile.
public sealed class LimonadRoundsSystem : JiangyuSystem
{
    private const string ThermobaricId = "active.limonad_thermobaric_rocket";
    private const string BeehiveId = "active.limonad_beehive_round";

    // The Beehive's cone: 6 tiles long and 45 degrees either side of the line to the aimed tile.
    private const int ConeLength = 6;
    private const float ConeHalfAngle = 45f;

    public override void OnInit()
    {
        Context.Patches.Prefix("Il2CppMenace.Tactical.Skills.Effects.SpawnTileEffectHandler", "OnApply", OnSpawnTileEffect);
    }

    public override void OnTemplatesApplied()
    {
        InstallThermobaricCondition();
        InstallBeehiveCone();
    }

    private void InstallThermobaricCondition()
    {
        try
        {
            var handlers = Templates.ById<SkillTemplate>(ThermobaricId)?.EventHandlers;
            for (var i = 0; handlers != null && i < handlers.Count; i++)
            {
                if (handlers[i]?.TryCast<ChangePropertyConditional>() is not { } change)
                    continue;
                change.Condition = new InsideBuildingCondition().Cast<ITacticalCondition>();
                return;
            }
            Context.Log.Warn($"limonad rounds: {ThermobaricId} has no ChangePropertyConditional handler");
        }
        catch (Exception ex)
        {
            Context.Log.Warn($"limonad rounds: thermobaric condition failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    // Args: Actor user, Tile userTile, Tile targetTile, Tile centerTargetTile, Element, bool isHit.
    private void OnSpawnTileEffect(PatchInfo info)
    {
        try
        {
            if (info.Instance is not SpawnTileEffectHandler handler
                || handler.ParentSkill?.GetTemplate()?.GetID() != ThermobaricId
                || info.Args is not { Count: > 3 })
                return;
            var centre = TileArg(info, 3) ?? TileArg(info, 2);
            if (Buildings.IsBuildingOrInside(centre?.GetEntity()))
                info.Skip = true;
        }
        catch (Exception ex)
        {
            Context.Log.Warn($"limonad rounds: thermobaric fire check failed: {ex.GetType().Name}: {ex.Message}");
        }
    }

    private static Tile TileArg(PatchInfo info, int index) => (info.Args[index] as Il2CppSystem.Object)?.TryCast<Tile>();

    private void InstallBeehiveCone()
    {
        try
        {
            var template = Templates.ById<SkillTemplate>(BeehiveId);
            if (template == null)
            {
                Context.Log.Warn($"limonad rounds: {BeehiveId} not found");
                return;
            }
            template.CustomAoEShape = new ConeAoEShape { Length = ConeLength, HalfAngle = ConeHalfAngle }.Cast<ICustomAoEShape>();
            template.UseCustomAoEShape = true;
            template.AoEType = SkillAoEType.AllTiles;
        }
        catch (Exception ex)
        {
            Context.Log.Warn($"limonad rounds: beehive cone failed: {ex.GetType().Name}: {ex.Message}");
        }
    }
}

// A building, by the game's own StructureType, which takes in watchtowers (ContainerType Tower) as
// well as bunkers and houses. A forest is a structure too, of StructureType Vegetation, and does
// not count. Neither does a vehicle.
internal static class Buildings
{
    public static bool IsBuilding(Entity entity) => entity?.TryCast<Structure>()?.IsBuilding() == true;

    // A building, or a unit inside one.
    public static bool IsBuildingOrInside(Entity entity) =>
        entity != null && (IsBuilding(entity) || (entity.IsContainedWithinAnotherEntity() && IsBuilding(entity.GetContainerEntity())));
}

// True when the target stands inside a building or tower, and also when the target is a building
// with a unit inside, since a hit on an occupied building tile reaches the unit within.
[JiangyuType("InsideBuildingCondition", Interfaces = new[] { typeof(ITacticalCondition) })]
public sealed partial class InsideBuildingCondition : Il2CppSystem.Object
{
    public bool Check(Actor _user, Entity _target, Skill _skill)
    {
        try
        {
            if (_target == null)
                return false;
            if (Buildings.IsBuilding(_target))
                return _target.IsContainingAnotherEntity();
            return _target.IsContainedWithinAnotherEntity() && Buildings.IsBuilding(_target.GetContainerEntity());
        }
        catch
        {
            return false;
        }
    }
}

// Every tile within Length of the user, by the game's own tile distance, whose bearing from the
// user is within HalfAngle of the bearing to the aimed tile. Allies of the user are left out, as
// the Titan's blast leaves them out. Empty tiles stay in unless the caller skips them.
[JiangyuType("ConeAoEShape", Interfaces = new[] { typeof(ICustomAoEShape) })]
public sealed partial class ConeAoEShape : Il2CppSystem.Object
{
    public int Length = 6;
    public float HalfAngle = 45f;

    // The cone carries its own reach. A non-zero radius draws the generic red ring as well.
    public int GetAoERadius() => 0;

    public Tile GetOverrideTargetTile(Tile _origin, Tile _originalTarget) => _originalTarget;

    public void GetAffectedTiles(Tile _origin, Tile _target, Il2CppSystem.Collections.Generic.List<Tile> _into, bool _lineOfFireNeeded, bool _skipEmptyTiles)
    {
        try
        {
            if (_origin == null || _target == null || _into == null)
                return;
            int ox = _origin.GetX(), oz = _origin.GetZ();
            float aimX = _target.GetX() - ox, aimZ = _target.GetZ() - oz;
            var aimLength = MathF.Sqrt(aimX * aimX + aimZ * aimZ);
            if (aimLength < 0.5f)
                return;
            var minCos = MathF.Cos(HalfAngle * MathF.PI / 180f);
            // The AI scores tiles it has not moved to yet, so the origin can be empty.
            // The acting unit is then the one being planned for.
            var user = _origin.GetEntity()?.TryCast<Actor>() ?? TacticalManager.Get()?.GetActiveActor();
            for (var x = ox - Length; x <= ox + Length; x++)
                for (var z = oz - Length; z <= oz + Length; z++)
                {
                    if ((x == ox && z == oz) || !Tiles.InBounds(x, z))
                        continue;
                    float dx = x - ox, dz = z - oz;
                    var cos = (dx * aimX + dz * aimZ) / (MathF.Sqrt(dx * dx + dz * dz) * aimLength);
                    if (cos < minCos - 0.0001f)
                        continue;
                    var tile = Tiles.At(x, z);
                    if (tile == null || Tiles.Distance(_origin, tile) > Length)
                        continue;
                    var occupant = tile.GetEntity()?.TryCast<Actor>();
                    // With no known attacker every occupant counts, so planning never scores a
                    // reachable cone as hitting nobody.
                    if (occupant != null && user != null && !Pierce.IsHostileTo(user, occupant))
                        continue;
                    if (occupant == null && _skipEmptyTiles)
                        continue;
                    _into.Add(tile);
                }
        }
        catch (Exception ex)
        {
            Log.Error($"[ConeShape] GetAffectedTiles failed: {ex.GetType().Name}: {ex.Message}");
        }
    }
}
