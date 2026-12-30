namespace WOMENACE.Code;

// What a run of a song is worth to its dance: how strong it is, in steps, and how many turns it lasts. An
// easier song stops short of the strongest steps, which is what there is to gain from a harder one with
// the same dance.
internal static class RhythmStrength
{
    // The score each step takes. The first is any run that was cleared.
    private static readonly double[] Steps = { 0, 75, 85, 92, 97 };

    internal static int Most => Steps.Length;

    internal static double Needed(int strength) => Steps[strength - 1];

    // The strongest a song of this difficulty can make its dance.
    internal static int Cap(RhythmDifficulty difficulty) => difficulty switch
    {
        RhythmDifficulty.Easy => 3,
        RhythmDifficulty.Normal => 4,
        _ => Most,
    };

    // Score is out of 100, of a run that was cleared.
    internal static int Of(double score, RhythmDifficulty difficulty) => Math.Min(Steps.Count(step => score >= step), Cap(difficulty));

    internal static int Turns(bool fullCombo) => fullCombo ? 2 : 1;
}
