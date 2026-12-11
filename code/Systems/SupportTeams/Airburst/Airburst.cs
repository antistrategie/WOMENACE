using Il2CppMenace.Tactical.Skills;
using Jiangyu.Sdk;

namespace WOMENACE.Code;

// A fire skill whose shell bursts in the air over its target and rains its submunitions from
// there (AirburstSystem). The skill's own repetitions are the submunitions, so its ProjectileData
// is what falls, with OffmapOrigin None so each one starts at the burst rather than off the map.
// The handler only carries the round. AirburstSystem and PorcelainRoundsSystem read it off the
// skill's template.
//
// Shell: the skill whose ProjectileData is the shell carried up to the burst.
// BurstHeight: how far above the aimed tile the shell bursts, in world units.
// Disc: how many tiles out from the aimed tile the submunitions land, as a filled disc that
// replaces the skill's AOETiles. 0 keeps the skill's own area.
[JiangyuType("Airburst")]
public sealed partial class Airburst : SkillEventHandlerTemplate
{
    public SkillTemplate Shell;
    public float BurstHeight = 10f;
    public int Disc;

    public override SkillEventHandler Create() => new AirburstHandler();

    // The skill's round, or null when it has none.
    public static Airburst Of(SkillTemplate skill)
    {
        var handlers = skill?.EventHandlers;
        for (var i = 0; handlers != null && i < handlers.Count; i++)
            if (handlers[i]?.TryCast<Airburst>() is { } round)
                return round;
        return null;
    }
}

[JiangyuType("AirburstHandler")]
public sealed partial class AirburstHandler : SkillEventHandler
{
}
