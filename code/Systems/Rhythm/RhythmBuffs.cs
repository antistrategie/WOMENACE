namespace WOMENACE.Code;

// What a dance gives every ally. Suppression is how much less of it they take.
internal enum RhythmBuff
{
    Accuracy,
    Damage,
    DamageReduction,
    ArmourPenetration,
    Suppression,
    ActionPoints,
    CriticalChance,
}

internal static class RhythmBuffs
{
    // How much of it at each strength: action points for that one, and percent for the rest. The first three
    // are what most players reach, and the last two climb the fastest to reward a top score.
    private static readonly Dictionary<RhythmBuff, double[]> Amounts = new()
    {
        [RhythmBuff.Accuracy] = new[] { 5.0, 8, 12, 20, 30 },
        [RhythmBuff.Damage] = new[] { 5.0, 8, 12, 20, 30 },
        [RhythmBuff.DamageReduction] = new[] { 10.0, 12, 15, 20, 25 },
        [RhythmBuff.ArmourPenetration] = new[] { 10.0, 15, 20, 30, 50 },
        [RhythmBuff.Suppression] = new[] { 20.0, 30, 40, 60, 80 },
        [RhythmBuff.ActionPoints] = new[] { 5.0, 8, 12, 20, 30 },
        [RhythmBuff.CriticalChance] = new[] { 10.0, 16, 24, 40, 60 },
    };

    // Strength goes from 1.
    internal static double Amount(RhythmBuff buff, int strength) => Amounts[buff][strength - 1];
}
