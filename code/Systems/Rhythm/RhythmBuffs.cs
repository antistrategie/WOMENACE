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
    // How much of it at each strength: action points for that one, and percent for the rest.
    private static readonly Dictionary<RhythmBuff, double[]> Amounts = new()
    {
        [RhythmBuff.Accuracy] = new[] { 5, 7.5, 10, 12.5, 15 },
        [RhythmBuff.Damage] = new[] { 5, 7.5, 10, 12.5, 15 },
        [RhythmBuff.DamageReduction] = new[] { 10, 12.5, 15, 17.5, 20 },
        [RhythmBuff.ArmourPenetration] = new[] { 10.0, 15, 20, 25, 30 },
        [RhythmBuff.Suppression] = new[] { 20.0, 30, 40, 50, 60 },
        [RhythmBuff.ActionPoints] = new[] { 5.0, 8, 12, 16, 20 },
        [RhythmBuff.CriticalChance] = new[] { 10.0, 15, 20, 25, 30 },
    };

    // Strength goes from 1.
    internal static double Amount(RhythmBuff buff, int strength) => Amounts[buff][strength - 1];
}
