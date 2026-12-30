using Il2CppMenace.Strategy;

namespace WOMENACE.Code;

// What each dance is in a mission: the perk that teaches it, the effect it leaves on every ally and what
// Yoohee says as she starts. A dance that guards works in the enemies' turns, so it holds until her next
// turn, and the others last through each ally's own.
internal readonly record struct DanceEntry(string Perk, string Effect, string Voice, bool Guards = false);

internal static class DanceBook
{
    private const string SoulOfDance = "perk.yoohee_soul_of_dance", SparklingFinale = "perk.yoohee_sparkling_finale";

    // Her starting perk's dances need no perk named, since she always has it.
    private static readonly Dictionary<RhythmBuff, DanceEntry> Entries = new()
    {
        [RhythmBuff.Accuracy] = new(null, "effect.yoohee_dance_accuracy", "Series_Up_002"),
        [RhythmBuff.Damage] = new(null, "effect.yoohee_dance_damage", "Series_Skill01_Single_Skill_001"),
        [RhythmBuff.DamageReduction] = new(null, "effect.yoohee_dance_damage_reduction", "Series_Tone_Positive_001", Guards: true),
        [RhythmBuff.ArmourPenetration] = new(SoulOfDance, "effect.yoohee_dance_armour_penetration", "Series_Up_005"),
        [RhythmBuff.Suppression] = new(SoulOfDance, "effect.yoohee_dance_suppression", "Series_Chosen_Auto_Series_Tone_Positive_007", Guards: true),
        [RhythmBuff.ActionPoints] = new(SparklingFinale, "effect.yoohee_dance_action_points", "Series_Ultimate_Single_Ultimate_SSR_001"),
        [RhythmBuff.CriticalChance] = new(SparklingFinale, "effect.yoohee_dance_critical_chance", "Series_Attack_Series_Tone_Positive_003"),
    };

    internal static DanceEntry Of(RhythmBuff buff) => Entries[buff];

    internal static PerkTemplate PerkFor(RhythmBuff buff) => Of(buff).Perk is { } id ? Templates.ById<PerkTemplate>(id) : null;

    // Whether a leader has learned a dance. With no leader to ask, every one counts as learned.
    internal static bool Knows(BaseUnitLeader leader, RhythmBuff buff)
        => leader == null || Of(buff).Perk == null || PerkFor(buff) is { } perk && leader.HasPerk(perk);
}
