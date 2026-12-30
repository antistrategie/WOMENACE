using Il2CppMenace.Tactical;
using Il2CppMenace.Tactical.Skills;
using Jiangyu.Sdk;

namespace WOMENACE.Code;

// Dance Rehearsal, Yoohee's starting perk, whose skill dances the song picked on the dance panel. The
// panel, the songs and what a dance does to the allies are DanceSystem's.
[JiangyuType("DanceRehearsal")]
public sealed partial class DanceRehearsal : SkillEventHandlerTemplate
{
    // How many turns she rests after a dance, and how many times a mission she can go through the setlist.
    public int Cooldown = 1;
    public int Times = 3;

    public override SkillEventHandler Create() => new DanceRehearsalHandler { Cooldown = Cooldown, Times = Times };
}

[JiangyuType("DanceRehearsalHandler")]
public sealed partial class DanceRehearsalHandler : SkillEventHandler
{
    public int Cooldown = 1;
    public int Times = 3;

    private bool _ready;

    public override void OnMissionStarted() => DanceSystem.Instance?.StartMission();

    // GetActor can be null when the perk is added at mission start, so she is made ready on the first
    // update with a live actor, which also comes after a save made partway through a mission is loaded.
    public override void OnUpdate(EntityProperties _properties)
    {
        if (_ready || GetActor() is not { } actor || !actor.IsAlive())
            return;
        _ready = true;
        DanceSystem.Instance?.Prepare(actor, new DanceLimits(Cooldown, Times));
    }

    public override bool IsUsable() => DanceSystem.Instance?.CanDance() ?? false;

    public override void OnTurnStart() => DanceSystem.Instance?.EndGuards(GetActor());

    public override void OnUse(Actor _user, Tile _targetTile, UsageParameter _usageParams, ref bool _applyToTile)
        => DanceSystem.Instance?.DanceChosen(_user ?? GetActor());
}

// Best Dancer, her tier 3 perk: once a mission she repeats her last dance, whatever is left of the setlist
// and whether or not she is resting.
[JiangyuType("BestDancer")]
public sealed partial class BestDancer : SkillEventHandlerTemplate
{
    public override SkillEventHandler Create() => new BestDancerHandler();
}

[JiangyuType("BestDancerHandler")]
public sealed partial class BestDancerHandler : SkillEventHandler
{
    public override bool IsUsable() => DanceSystem.Instance?.CanRepeat() ?? false;

    public override void OnUse(Actor _user, Tile _targetTile, UsageParameter _usageParams, ref bool _applyToTile)
        => DanceSystem.Instance?.RepeatLast(_user ?? GetActor());
}
