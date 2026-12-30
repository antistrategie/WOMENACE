namespace WOMENACE.Code;

// What went wrong in a run that failed.
internal enum RhythmTrouble
{
    // Notes that were let past, or pressed much too early.
    Misses,
    // Keys pressed with no note to take them.
    ExtraPresses,
    // Every press about as early or as late as the last.
    OffTime,
}

// What a run says the player could do about it: why it failed, and whether the notes are too close
// together on the screen to be read.
internal static class RhythmAdvice
{
    // A note takes this long from the top of the lanes to the line at speed 1, in milliseconds.
    internal const double FallAtSpeedOne = 3000;

    // The notes that can be on their way at once and still be told apart, in the busier parts of a song.
    private const double NotesInSight = 6;
    // How much of the song counts as its busier parts, and the stretch they are measured over.
    private const double Busier = 0.25;
    private const int Stretch = 1500, Step = 250;
    // Past this it is only what the player likes.
    private const double Enough = 4;
    private const double SpeedUp = 0.5;
    // The score of a run that was held back by nothing worse than how it reads.
    private const double GoodScore = 75;

    // Presses this far out on average cost more notes than anything else does. A run can fail within a minute,
    // and this many of them show it by then.
    private const double FarOut = 60;
    private const int FarOutHits = 15;

    // How fast the notes of a song should come for them to be told apart, in steps of a half.
    internal static double SpeedFor(RhythmChart chart)
    {
        var notes = chart.Notes;
        if (notes.Count == 0)
            return 0;
        var counts = new List<int>();
        for (int at = notes[0].Start, first = 0, end = 0; at < notes[^1].Start; at += Step)
        {
            while (notes[first].Start < at)
                first++;
            while (end < notes.Count && notes[end].Start < at + Stretch)
                end++;
            counts.Add(end - first);
        }
        if (counts.Count == 0)
            return 0;
        counts.Sort();
        var busy = counts[(int)(counts.Count * (1 - Busier))];
        var speed = busy * FallAtSpeedOne / Stretch / NotesInSight;
        return Math.Min(Enough, Math.Round(speed / SpeedUp) * SpeedUp);
    }

    // The note speed to go up to after a run at this one, a step at a time, or null when it is fast enough
    // for the song or the run was not a good one.
    internal static double? FasterNotes(RhythmChart chart, double speed, double score)
    {
        var better = SpeedFor(chart);
        return score < GoodScore || speed >= better ? null : Math.Min(speed + SpeedUp, better);
    }

    internal static RhythmTrouble TroubleIn(RhythmJudge judge)
        => judge.Errors.Count >= FarOutHits && Math.Abs(judge.AverageError) >= FarOut ? RhythmTrouble.OffTime
            : judge.LostToStrays > judge.LostToMisses ? RhythmTrouble.ExtraPresses
            : RhythmTrouble.Misses;
}
