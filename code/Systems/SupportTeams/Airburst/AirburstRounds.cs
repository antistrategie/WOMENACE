namespace WOMENACE.Code;

// A fire skill whose shell bursts in the air over its target and rains its submunitions from
// there. The skill's own repetitions are the submunitions, so its ProjectileData is what falls,
// with OffmapOrigin None so each one starts at the burst rather than off the map.
//
// Skill: the fire skill whose projectiles burst.
// ShellFrom: a skill whose ProjectileData is the shell carried up to the burst.
// BurstHeight: how far above the aimed tile the shell bursts, in world units.
// Disc: how many tiles out from the aimed tile the submunitions land, as a filled disc that
// replaces the skill's AOETiles. 0 keeps the skill's own area.
internal readonly record struct AirburstRound(string Skill, string ShellFrom, float BurstHeight, int Disc = 0);

internal static class AirburstRounds
{
    public static readonly AirburstRound[] All =
    [
        // Team Fabric's NL-IDFM Round: the mortar's frag shell bursts into 14 flashbangs over a
        // disc around the aimed tile.
        new("active.fabric_nl_idfm_round", "active.launch_medium_mortar_frag", 10f, Disc: 3),
        // Team Porcelain's SPARCS Round: the launcher's grenade opens 20 units over the aimed tile
        // into a hovering camera pod (PorcelainRoundsSystem), which reveals and marks the disc.
        new("active.porcelain_sparcs_round", "active.porcelain_launch_frag_grenade_salvo", 20f, Disc: 3),
    ];
}
