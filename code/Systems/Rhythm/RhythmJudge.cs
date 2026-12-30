namespace WOMENACE.Code;

internal enum RhythmGrade
{
    Miss,
    Good,
    Great,
    Perfect,
}

// How far from its note a press may be for each grade, in milliseconds either side.
internal readonly record struct RhythmWindows(int Perfect, int Great, int Good)
{
    // The same on every song, so what a player learns of the timing on one holds on all of them.
    internal static readonly RhythmWindows Standard = new(35, 70, 130);

    internal RhythmGrade Grade(double error)
    {
        var off = Math.Abs(error);
        return off <= Perfect ? RhythmGrade.Perfect
            : off <= Great ? RhythmGrade.Great
            : off <= Good ? RhythmGrade.Good
            : RhythmGrade.Miss;
    }
}

// One judgement, for the field to show. Error is how late the press was in milliseconds, and is
// only meant for a head that was pressed.
internal readonly record struct RhythmMark(int Lane, int Note, RhythmGrade Grade, bool Tail, bool Pressed, double Error);

// Judges one run of a chart. It is told what each lane's key did and when in the song, in the order
// it happened, and knows nothing of clocks, keys or drawing.
//
// Each press uses up one note, so a press can never earn two, and a press with no note in reach is a
// stray that costs life. That is what makes mashing fail: whoever presses all the time runs out of
// life long before the end, however many notes the presses land on.
internal sealed class RhythmJudge
{
    // A press this much earlier than Good still takes its note, as a miss. Without it a player
    // pressing at random would lose nothing by being early.
    internal const int EarlyMiss = 50;
    // A press this soon after a note was given up as missed was meant for it, and is not a stray.
    private const int LateGrace = 50;
    // How early a hold may be let go of. Letting go late never costs anything.
    internal const int ReleaseSlack = 150;
    // How long a hold that was being held at a pause waits for its key once the song goes on.
    private const int ResumeGrace = 500;
    // Presses further than this from any note are free, so a player can tap along in a quiet part.
    private const int StrayReach = 1000;

    // Set by the simulated players in tests/Rhythm: a masher fails whatever the chart, and a player
    // who hits four notes in five gets through. A beginner song forgives more, for someone who has never
    // played one of these, who gets through on two notes in three.
    internal const double FullLife = 100;
    private const double MissCost = 2, BeginnerMissCost = 1;
    private const double StrayCost = 1;
    private const double HitGain = 0.72;
    private const double NearGain = 0.36;

    private sealed class Lane
    {
        internal readonly List<int> Notes = new();
        internal int Next;
        // The hold whose head has been judged and whose end has not, or -1.
        internal int Hold = -1;
        internal bool Held;
        internal bool Broken;
        internal bool HeadMissed;
        internal double GraceUntil = double.NaN;
        // When the last note given up as missed was due, until a late press has been excused by it.
        internal double Given = double.NaN;
    }

    private readonly RhythmChart _chart;
    // The fewest hits that say anything of the player's offset, and the least it is worth changing by.
    private const int OffsetHits = 30;
    private const double OffsetWorth = 5;
    // The furthest either offset can be set, in milliseconds.
    internal const int OffsetReach = 500;

    private readonly Lane[] _lanes = new Lane[RhythmChart.Lanes];
    private readonly int[] _counts = new int[4];
    private int _near;
    private double _earned;
    private readonly List<double> _errors = new();

    internal event Action<RhythmMark> Marked;
    // A press that had no note, with whether it cost life.
    internal event Action<int, bool> Strayed;

    internal double Life { get; private set; } = FullLife;
    internal bool Failed { get; private set; }
    internal int Combo { get; private set; }
    internal int BestCombo { get; private set; }
    internal int Judged { get; private set; }
    internal int Strays { get; private set; }
    // The life each has cost over the run, whatever was won back since.
    internal double LostToMisses { get; private set; }
    internal double LostToStrays { get; private set; }
    internal bool Finished => Judged == _chart.Judgements;
    // The combo ran from the first note to the last. Letting go of a hold ends it, even one picked up again.
    internal bool FullCombo => Finished && BestCombo == _chart.Judgements;
    internal int Count(RhythmGrade grade) => _counts[(int)grade];

    // The run's score so far out of the whole chart, and out of what has been judged, both 0 to 100.
    internal double Score => _chart.Judgements == 0 ? 0 : _earned / _chart.Judgements;
    // The score as it is shown and kept, which never says more than was earned.
    internal double ShownScore => Math.Floor(Score * 100) / 100;
    internal double Accuracy => Judged == 0 ? 100 : _earned / Judged;
    // How late the hits were on average, in milliseconds. A player whose press offset is right
    // sits near zero.
    internal double AverageError => _errors.Count == 0 ? 0 : _errors.Average();
    // The press offset that would have had the run's hits on time, given the one it was played with.
    // Null when it is as good as right, or cannot be set any further, or too few notes were hit to say.
    internal int? BetterOffset(double offset)
    {
        if (_errors.Count < OffsetHits || Math.Abs(AverageError) < OffsetWorth)
            return null;
        var better = Math.Clamp((int)Math.Round(offset + AverageError), -OffsetReach, OffsetReach);
        return better == offset ? null : better;
    }
    // How late each hit was, for the results to draw.
    internal IReadOnlyList<double> Errors => _errors;

    internal RhythmJudge(RhythmChart chart)
    {
        _chart = chart;
        for (var i = 0; i < _lanes.Length; i++)
            _lanes[i] = new Lane();
        for (var i = 0; i < chart.Notes.Count; i++)
            _lanes[chart.Notes[i].Lane].Notes.Add(i);
    }

    // What a note of this grade adds to the score, of 100.
    internal static double Worth(RhythmGrade grade) => grade switch
    {
        RhythmGrade.Perfect => 100,
        RhythmGrade.Great => 90,
        RhythmGrade.Good => 50,
        _ => 0,
    };

    // The hold a lane is on, or -1, and whether its key is down on it.
    internal int HoldIn(int lane) => _lanes[lane].Hold;
    internal bool Holding(int lane) => _lanes[lane].Hold >= 0 && _lanes[lane].Held;

    // Brings the run up to a moment: notes that can no longer be hit are missed, and holds that
    // have reached their end are done.
    internal void Advance(double now)
    {
        for (var i = 0; i < _lanes.Length && !Failed; i++)
        {
            var lane = _lanes[i];
            while (!Failed)
            {
                if (lane.Hold >= 0)
                {
                    var end = _chart.Notes[lane.Hold].End;
                    if (lane.Held && lane.GraceUntil < Math.Min(now, end - ReleaseSlack))
                        Drop(lane);
                    if (now < end)
                        break;
                    EndHold(i, lane);
                    continue;
                }
                if (lane.Next >= lane.Notes.Count)
                    break;
                var index = lane.Notes[lane.Next];
                var note = _chart.Notes[index];
                if (now <= note.Start + RhythmWindows.Standard.Good)
                    break;
                lane.Given = note.Start;
                TakeHead(i, lane, RhythmGrade.Miss, pressed: false, error: 0);
            }
        }
    }

    internal void Press(int laneIndex, double now)
    {
        Advance(now);
        if (Failed)
            return;
        var lane = _lanes[laneIndex];
        var target = Target(lane, now);
        if (lane.Hold >= 0)
        {
            // Back onto a hold that was let go of, unless the press is good for the note after it.
            if (target < 0 || Math.Abs(now - _chart.Notes[lane.Notes[target]].Start) > RhythmWindows.Standard.Good)
            {
                lane.Held = true;
                lane.GraceUntil = double.NaN;
                return;
            }
            EndHold(laneIndex, lane);
            if (Failed)
                return;
        }
        if (target >= 0)
        {
            while (lane.Next < target && !Failed)
            {
                TakeHead(laneIndex, lane, RhythmGrade.Miss, pressed: false, error: 0);
                if (lane.Hold >= 0)
                    EndHold(laneIndex, lane);
            }
            if (Failed)
                return;
            var error = now - _chart.Notes[lane.Notes[target]].Start;
            var grade = RhythmWindows.Standard.Grade(error);
            TakeHead(laneIndex, lane, grade, pressed: true, error);
            return;
        }
        if (now <= lane.Given + RhythmWindows.Standard.Good + LateGrace)
        {
            lane.Given = double.NaN;
            return;
        }
        var costs = NoteWithin(now, StrayReach);
        Strays++;
        Strayed?.Invoke(laneIndex, costs);
        if (!costs)
            return;
        LostToStrays += StrayCost;
        Lose(StrayCost);
    }

    internal void Release(int laneIndex, double now)
    {
        Advance(now);
        var lane = _lanes[laneIndex];
        if (Failed || lane.Hold < 0 || !lane.Held)
            return;
        if (now >= _chart.Notes[lane.Hold].End - ReleaseSlack)
            EndHold(laneIndex, lane);
        else
            Drop(lane);
    }

    // The song goes on after a pause. Keys were let go of for it, so a hold that was being held
    // waits a moment for its key.
    internal void Resume(double now, Func<int, bool> isDown)
    {
        for (var i = 0; i < _lanes.Length; i++)
            if (_lanes[i].Hold >= 0 && _lanes[i].Held && !isDown(i))
                _lanes[i].GraceUntil = now + ResumeGrace;
    }

    // The note a press is for, as a place in the lane's list, or -1. It is the first one in reach.
    // The exception is a press that is late for that one and exactly on the next, which happens
    // when a fast repeat goes by with one note missed. Taking the late one there would leave every
    // press after it one note behind.
    private int Target(Lane lane, double now)
    {
        if (lane.Next >= lane.Notes.Count)
            return -1;
        var error = now - _chart.Notes[lane.Notes[lane.Next]].Start;
        if (error < -(RhythmWindows.Standard.Good + EarlyMiss))
            return -1;
        if (error > RhythmWindows.Standard.Great && lane.Next + 1 < lane.Notes.Count
            && Math.Abs(now - _chart.Notes[lane.Notes[lane.Next + 1]].Start) <= RhythmWindows.Standard.Perfect)
            return lane.Next + 1;
        return lane.Next;
    }

    private void TakeHead(int laneIndex, Lane lane, RhythmGrade grade, bool pressed, double error)
    {
        var index = lane.Notes[lane.Next++];
        if (_chart.Notes[index].IsHold)
        {
            lane.Hold = index;
            lane.Held = pressed;
            lane.HeadMissed = lane.Broken = grade == RhythmGrade.Miss;
            lane.GraceUntil = double.NaN;
        }
        if (pressed)
        {
            lane.Given = double.NaN;
            if (grade != RhythmGrade.Miss)
                _errors.Add(error);
        }
        Mark(new RhythmMark(laneIndex, index, grade, Tail: false, pressed, error), costs: true);
    }

    private void Drop(Lane lane)
    {
        lane.Held = false;
        lane.Broken = true;
        lane.GraceUntil = double.NaN;
        Combo = 0;
    }

    // A hold kept to its end is worth full marks whatever its head was judged. One that was let go
    // of and picked up again is worth a Good, and one that was not is a miss. A hold missed whole
    // has already paid for it with its head.
    private void EndHold(int laneIndex, Lane lane)
    {
        var index = lane.Hold;
        var grade = !lane.Held ? RhythmGrade.Miss : lane.Broken ? RhythmGrade.Good : RhythmGrade.Perfect;
        var costs = !lane.HeadMissed;
        lane.Hold = -1;
        lane.Held = false;
        Mark(new RhythmMark(laneIndex, index, grade, Tail: true, Pressed: false, Error: 0), costs);
    }

    private void Mark(RhythmMark mark, bool costs)
    {
        Judged++;
        _counts[(int)mark.Grade]++;
        _earned += Worth(mark.Grade);
        if (mark.Grade == RhythmGrade.Miss)
            Combo = 0;
        else
            BestCombo = Math.Max(BestCombo, ++Combo);
        Marked?.Invoke(mark);
        if (mark.Grade == RhythmGrade.Miss)
        {
            if (!costs)
                return;
            var cost = _chart.Difficulty == RhythmDifficulty.Beginner ? BeginnerMissCost : MissCost;
            LostToMisses += cost;
            Lose(cost);
        }
        else
            Life = Math.Min(FullLife, Life + (mark.Grade == RhythmGrade.Good ? NearGain : HitGain));
    }

    private void Lose(double life)
    {
        Life = Math.Max(0, Life - life);
        Failed |= Life <= 0;
    }

    // Whether any note of any lane is played within reach of a moment. Time only goes forward, so
    // the search carries on from where the last one ended.
    private bool NoteWithin(double now, int reach)
    {
        var notes = _chart.Notes;
        while (_near < notes.Count && notes[_near].End < now - reach)
            _near++;
        for (var i = _near; i < notes.Count && notes[i].Start <= now + reach; i++)
            if (notes[i].End >= now - reach)
                return true;
        return false;
    }
}
