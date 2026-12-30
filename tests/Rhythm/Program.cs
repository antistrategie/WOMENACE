using System.Text;
using WOMENACE.Code;

var checks = 0;
void Assert(bool value, string message)
{
    if (!value) throw new Exception(message);
    checks++;
}

RhythmNote Tap(int lane, int at) => new(lane, at, at);
RhythmNote Hold(int lane, int at, int end) => new(lane, at, end);
RhythmChart Chart(params RhythmNote[] notes) => new(RhythmDifficulty.Normal, notes);
(RhythmJudge Judge, List<RhythmMark> Marks) Run(RhythmChart chart)
{
    var judge = new RhythmJudge(chart);
    var marks = new List<RhythmMark>();
    judge.Marked += marks.Add;
    return (judge, marks);
}

// Every edge of every window, early and late.
const int perfect = 35, great = 70, good = 130;
foreach (var difficulty in Enum.GetValues<RhythmDifficulty>())
    foreach (var (error, grade) in new (int, RhythmGrade?)[]
    {
        (0, RhythmGrade.Perfect), (perfect, RhythmGrade.Perfect), (-perfect, RhythmGrade.Perfect),
        (perfect + 1, RhythmGrade.Great), (-perfect - 1, RhythmGrade.Great), (great, RhythmGrade.Great), (-great, RhythmGrade.Great),
        (great + 1, RhythmGrade.Good), (-great - 1, RhythmGrade.Good), (good, RhythmGrade.Good), (-good, RhythmGrade.Good),
        (-good - 1, RhythmGrade.Miss), (-good - 50, RhythmGrade.Miss), (-good - 51, null),
    })
    {
        var (judge, marks) = Run(new RhythmChart(difficulty, new[] { Tap(1, 5000) }));
        judge.Press(1, 5000 + error);
        Assert(marks.Count == (grade == null ? 0 : 1) && (grade == null || marks[0].Grade == grade),
            $"{difficulty}: a press {error} ms off must be {grade?.ToString() ?? "a stray"}");
        Assert(judge.Strays == (grade == null ? 1 : 0), $"{difficulty}: a press {error} ms off must only be a stray when it takes no note");
    }

{
    var (judge, marks) = Run(Chart(Tap(0, 1000), Tap(0, 1400)));
    judge.Press(0, 1000);
    judge.Press(0, 1010);
    Assert(marks.Count == 1 && judge.Strays == 1, "A press must use its note up, so a second press has none");
    judge.Press(1, 1400);
    Assert(marks.Count == 1, "A press must only take a note of its own lane");
    judge.Advance(1530);
    Assert(marks.Count == 1, "A note must stay open to the end of its Good window");
    judge.Advance(1531);
    Assert(marks.Count == 2 && marks[1].Grade == RhythmGrade.Miss && !marks[1].Pressed, "A note past its Good window must be missed");
    var life = judge.Life;
    var strays = judge.Strays;
    judge.Press(0, 1570);
    Assert(judge.Life == life && judge.Strays == strays, "A press just after its note was given up must not cost a second time");
    judge.Press(0, 1575);
    Assert(judge.Strays == strays + 1, "Only one press may be excused by a missed note");
}
{
    // A line 80 too long waits, goes to its end, waits there and comes back, and never leaves its place.
    const double over = 80, way = over / RhythmMarquee.Speed, wait = RhythmMarquee.Wait;
    foreach (var (at, along) in new[] { (0, 0), (wait, 0), (wait + way / 2, over / 2), (wait + way, over), (2 * wait + way, over),
        (2 * wait + way * 1.5, over / 2), (2 * (wait + way), 0), (3 * wait + 2.5 * way, over / 2) })
        Assert(Math.Abs(RhythmMarquee.Along(at, over) - along) < 1e-6, $"A long line must be {along} along after {at} s");
}
// A held arrow key takes a step at once, waits, and then goes on at one pace however fast the frames are.
foreach (var rate in new[] { 30, 60, 240 })
{
    var keys = new RhythmRepeat();
    var steps = new List<double>();
    int Frame(int frame, int pressed, bool less, bool more) => keys.Tick(pressed, less, more, frame / (double)rate);
    for (var frame = 0; frame < 2 * rate; frame++)
        if (Frame(frame, frame == 0 ? 1 : 0, false, true) is var way && way != 0)
        {
            Assert(way == 1, "A held key must keep to its way");
            steps.Add(frame / (double)rate);
        }
    var slack = 1.0 / rate + 1e-9;
    Assert(steps.Count > 9 && steps[0] == 0 && steps[1] >= RhythmRepeat.After && steps[1] <= RhythmRepeat.After + slack, $"The second step at {rate} fps must come after the wait");
    for (var i = 2; i < steps.Count; i++)
        Assert(steps[i] - steps[i - 1] >= RhythmRepeat.Every - 1e-9 && steps[i] - steps[i - 1] <= RhythmRepeat.Every + slack, $"The steps at {rate} fps must be evenly apart");
    var at = 2 * rate;
    Assert(Frame(at, 0, false, false) == 0 && Frame(at + rate, 0, false, true) == 0, "A key that came up must be pressed to go on");
    Assert(Frame(at + rate, -1, true, true) == -1 && Frame(at + 2 * rate, 0, true, true) == -1, "The key that went down last must count");
    Assert(Frame(at + 3 * rate, 0, false, true) == 0, "Letting go of it must stop the steps");
    Assert(Frame(at + 3 * rate, 1, false, true) == 1, "A key must step again when it is pressed again");
    keys.Rest();
    Assert(Frame(at + 4 * rate, 0, false, true) == 0, "A key held onto another screen must do nothing there");
}
{
    // A repeat 86 ms apart, as sixteenths at 175 BPM are.
    var (judge, marks) = Run(Chart(Tap(0, 1000), Tap(0, 1086), Tap(0, 1172)));
    judge.Press(0, 1084);
    judge.Press(0, 1174);
    Assert(marks.Select(mark => mark.Grade).SequenceEqual(new[] { RhythmGrade.Miss, RhythmGrade.Perfect, RhythmGrade.Perfect }),
        "Missing one note of a fast repeat must not put the rest a note behind");
    (judge, marks) = Run(Chart(Tap(0, 1000), Tap(0, 1171)));
    judge.Press(0, 1090);
    judge.Press(0, 1171);
    Assert(marks.Select(mark => mark.Grade).SequenceEqual(new[] { RhythmGrade.Good, RhythmGrade.Perfect }),
        "A late press must keep its own note when the next is not due yet");
}
{
    var hold = Chart(Hold(2, 1000, 2000), Tap(2, 3000));
    RhythmGrade[] Play(params (bool Down, double At)[] keys)
    {
        var (judge, marks) = Run(hold);
        foreach (var (down, at) in keys)
            if (down) judge.Press(2, at);
            else judge.Release(2, at);
        judge.Advance(2500);
        return marks.Select(mark => mark.Grade).ToArray();
    }
    Assert(Play((true, 1000)).SequenceEqual(new[] { RhythmGrade.Perfect, RhythmGrade.Perfect }), "A hold kept past its end must be full marks");
    Assert(Play((true, 1000), (false, 1850)).SequenceEqual(new[] { RhythmGrade.Perfect, RhythmGrade.Perfect }), "Letting go 150 ms early must cost nothing");
    Assert(Play((true, 1000), (false, 1849)).SequenceEqual(new[] { RhythmGrade.Perfect, RhythmGrade.Miss }), "Letting go sooner must lose the tail");
    Assert(Play((true, 1000), (false, 1300), (true, 1500)).SequenceEqual(new[] { RhythmGrade.Perfect, RhythmGrade.Good }), "A hold picked up again must be worth a Good");
    Assert(Play((true, 1080)).SequenceEqual(new[] { RhythmGrade.Good, RhythmGrade.Perfect }), "A late head must not mark the tail down");
    Assert(Play().SequenceEqual(new[] { RhythmGrade.Miss, RhythmGrade.Miss }), "A hold left alone must be missed twice over");
    Assert(Play((true, 1400)).SequenceEqual(new[] { RhythmGrade.Miss, RhythmGrade.Good }), "A hold picked up late must be worth a Good");

    double LifeAfter(params (bool Down, double At)[] keys)
    {
        var (judge, _) = Run(hold);
        foreach (var (down, at) in keys)
            if (down) judge.Press(2, at);
            else judge.Release(2, at);
        judge.Advance(2500);
        return judge.Life;
    }
    var whole = RhythmJudge.FullLife - LifeAfter();
    Assert(whole > 0 && RhythmJudge.FullLife - LifeAfter((true, 1000), (false, 1300)) == whole, "A hold must cost life once, however it is missed");
}
{
    var (judge, _) = Run(Chart(Tap(0, 1000), Tap(0, 60000)));
    judge.Press(3, 30000);
    Assert(judge.Life == RhythmJudge.FullLife - 2, "A press in a quiet part must be free");
    judge.Press(3, 59500);
    Assert(judge.Life == RhythmJudge.FullLife - 3, "A press near a note must cost life when it takes none");
}
{
    var (judge, marks) = Run(Chart(Hold(0, 1000, 5000), Tap(1, 1000)));
    judge.Press(0, 1000);
    judge.Press(1, 1000);
    judge.Resume(2000, _ => false);
    judge.Press(0, 2400);
    judge.Advance(6000);
    Assert(marks[^1].Grade == RhythmGrade.Perfect, "A hold taken up again after a pause must be whole");
    (judge, marks) = Run(Chart(Hold(0, 1000, 5000)));
    judge.Press(0, 1000);
    judge.Resume(2000, _ => false);
    judge.Advance(6000);
    Assert(marks[^1].Grade == RhythmGrade.Miss, "A hold not taken up after a pause must be lost");
}

{
    // A full combo is every note and every end of a hold, with no hold let go of on the way.
    bool Full(params (bool Down, double At)[] keys)
    {
        var (judge, _) = Run(Chart(Hold(0, 1000, 2000), Tap(0, 3000)));
        foreach (var (down, at) in keys)
            if (down) judge.Press(0, at);
            else judge.Release(0, at);
        judge.Advance(4000);
        return judge.FullCombo;
    }
    Assert(Full((true, 1000), (false, 2000), (true, 3080)), "Every note hit must be a full combo, however exactly");
    Assert(!Full((true, 1000), (false, 2000)), "A missed note must end a full combo");
    Assert(!Full((true, 1000), (false, 1300), (true, 1500), (false, 2000), (true, 3000)), "A hold let go of and picked up again must end a full combo");
    Assert(RhythmStrength.Turns(true) == 2 && RhythmStrength.Turns(false) == 1, "A full combo must make the dance last two turns");
}
{
    // The player's bests, through the file they are kept in.
    var path = Path.Combine(Path.GetTempPath(), "womenace-rhythm-scores-" + Guid.NewGuid());
    var song = RhythmSongs.All[0];
    RhythmBest? Kept() => new RhythmScores(path).Of(song);
    var scores = new RhythmScores(path);
    Assert(scores.Of(song) == null, "A song never cleared must have no best");
    Assert(scores.Add(song, new RhythmBest(81.25, false)), "The first clear must be a new best");
    Assert(!scores.Add(song, new RhythmBest(80, true)), "A lower score must not be a new best");
    Assert(Kept() == new RhythmBest(81.25, true), "A full combo must be kept with a better score from another run");
    Assert(scores.Add(song, new RhythmBest(93.07, false)) && Kept() == new RhythmBest(93.07, true),
        "A better score must not take the full combo away");
    Assert(new RhythmScores(path).Of(RhythmSongs.All[1]) == null, "One song's best must not be another's");
    File.WriteAllBytes(path, RhythmScores.Pack(new[] { "nonsense", "", song.Id + " 50.00 full", song.Id + " half" }));
    Assert(Kept() == new RhythmBest(50, true), "Lines that cannot be read must be passed over");
    // The file is not for a text editor, and one that was changed is not taken and not lost.
    var file = File.ReadAllBytes(path);
    Assert(!Encoding.Latin1.GetString(file).Contains(song.Id) && !Encoding.Latin1.GetString(file).Contains("50.00"), "The file must not say what is in it");
    foreach (var changed in Enumerable.Range(0, file.Length).Select(at => file.Select((part, i) => i == at ? (byte)(part ^ 1) : part).ToArray())
        .Append(file[..^3]).Append(Array.Empty<byte>()).Append(Encoding.UTF8.GetBytes(song.Id + " 100.00 full")))
    {
        if (RhythmScores.Unpack(changed) is { } same)
        {
            Assert(same.SequenceEqual(RhythmScores.Unpack(file)!), "A file that is taken must say what was written");
            continue;
        }
        File.WriteAllBytes(path, changed);
        var refused = new RhythmScores(path);
        Assert(refused.Of(song) == null && !File.Exists(path) && File.ReadAllBytes(refused.SetAside).SequenceEqual(changed), "A file that was changed must be put aside");
        File.Delete(refused.SetAside);
    }
    Assert(new RhythmScores(path).SetAside == null, "There is nothing to put aside before the first score");
    // What the Scores screen adds up is the dances' songs, and not a map of the player's own.
    Assert(new RhythmScores(path).Totals() == (0, 0, 0), "There is nothing to add up before the first score");
    File.WriteAllBytes(path, RhythmScores.Pack(new[] { song.Id + " 80.00 full", RhythmSongs.All[1].Id + " 91.00", "osu:0123 100.00 full" }));
    Assert(new RhythmScores(path).Totals() == (85.5, 1, 2), "The average must be of the songs that were cleared");
}

{
    // Every song gives the player as long to get ready, however soon its first note comes.
    foreach (var song in RhythmSongs.All)
    {
        var opening = song.Chart.Opening(0);
        Assert(song.Chart.Notes[0].Start - opening >= RhythmChart.LeadIn && opening <= -RhythmChart.Quiet, $"{song.Id} must not start before the player is ready");
        Assert(song.Chart.Opening(60000) <= 60000 - RhythmChart.Quiet, $"{song.Id} must open before the place it is played from");
    }
    Assert(new RhythmChart(RhythmDifficulty.Beginner, Array.Empty<RhythmNote>()).Opening(1000) == 1000 - RhythmChart.Quiet, "A chart with no notes must open before its music");
}

{
    // Every dance has two songs, the harder of them locked until the player gets 85% on the easier.
    double Pace(RhythmSong song) => song.Chart.Notes.Count * 1000.0 / (song.Chart.LastEnd - song.Chart.Notes[0].Start);
    Assert(RhythmSongs.Pairs.Select(pair => pair.Buff).Order().SequenceEqual(Enum.GetValues<RhythmBuff>()), "Every buff must have one pair of songs");
    Assert(RhythmSongs.All.Distinct().Count() == RhythmSongs.Pairs.Count * 2, "No song may be in two pairs");
    foreach (var (buff, easier, harder) in RhythmSongs.Pairs)
    {
        Assert(easier.Chart.Difficulty < harder.Chart.Difficulty && Pace(easier) < Pace(harder), $"{easier.Id} must be easier than {harder.Id}");
        Assert(RhythmSongs.EasierThan(harder) == easier && RhythmSongs.HarderThan(easier) == harder, $"{easier.Id} and {harder.Id} must lead to each other");
        Assert(RhythmSongs.EasierThan(easier) == null && RhythmSongs.HarderThan(harder) == null, $"{buff} must have only two songs");
        foreach (var (score, unlocked) in new (double?, bool)[] { (null, false), (84.99, false), (85, true), (100, true) })
        {
            var path = Path.Combine(Path.GetTempPath(), "womenace-rhythm-scores-" + Guid.NewGuid());
            var scores = new RhythmScores(path);
            if (score is { } done)
                scores.Add(easier, new RhythmBest(done, true));
            Assert(scores.Unlocked(easier), $"{easier.Id} must be open from the start");
            Assert(scores.Unlocked(harder) == unlocked, $"{harder.Id} must be {(unlocked ? "open" : "locked")} at {score}% on {easier.Id}");
            Assert(scores.Strength(harder) == 0, "A full combo or a score on one song must not count for the other");
            File.Delete(path);
        }
        Assert(Enumerable.Range(2, RhythmStrength.Most - 1).All(strength => RhythmBuffs.Amount(buff, strength) > RhythmBuffs.Amount(buff, strength - 1)),
            $"{buff} must give more at each strength");
    }
    Console.WriteLine("Notes a second: " + string.Join(", ", RhythmSongs.All.OrderBy(Pace).Select(song => FormattableString.Invariant($"{song.Id} {Pace(song):F1}"))));
    Assert(RhythmSongs.All.MaxBy(Pace) == RhythmSongs.All[^1], "The last song must be the hardest");
}

{
    // Yoohee's setlist, and the songs of it she can still dance.
    var path = Path.Combine(Path.GetTempPath(), "womenace-rhythm-scores-" + Guid.NewGuid());
    var scores = new RhythmScores(path);
    var state = new DanceState();
    var learned = new HashSet<RhythmBuff> { RhythmBuff.Accuracy, RhythmBuff.Damage, RhythmBuff.DamageReduction };
    var setlist = new DanceSetlist(state, scores, learned.Contains, new DanceLimits(Cooldown: 1, Times: 2));
    RhythmSong Easier(RhythmBuff buff) => RhythmSongs.Pairs.First(pair => pair.Buff == buff).Easier;
    RhythmSong Harder(RhythmBuff buff) => RhythmSongs.Pairs.First(pair => pair.Buff == buff).Harder;
    void Clear(RhythmSong song, double score, bool fullCombo = false)
    {
        scores.Add(song, new RhythmBest(score, fullCombo));
        setlist.Clear(song);
    }
    void Holds(string when, params RhythmSong[] songs) => Assert(setlist.Songs.SequenceEqual(songs),
        $"{when}, the setlist must be {string.Join(", ", songs.Select(song => song.Id))}, not {string.Join(", ", setlist.Songs.Select(song => song.Id))}");
    var (accuracy, damage, guard) = (Easier(RhythmBuff.Accuracy), Easier(RhythmBuff.Damage), Easier(RhythmBuff.DamageReduction));

    Holds("Before any song is cleared", accuracy);
    Assert(scores.Strength(accuracy) == 1 && scores.Turns(accuracy) == 1, "The first song must be worth the weakest dance before it is cleared");
    Assert(scores.Strength(damage) == 0 && scores.DanceStrength(damage) == 1, "A song without a score must be worth the weakest dance where it is danced");
    Assert(setlist.Refusal(accuracy) == DanceRefusal.OnlyOne, "The only song must stay");
    Assert(setlist.Refusal(damage) == DanceRefusal.NotCleared, "A song must be cleared to be added");
    Clear(damage, 60);
    Clear(Easier(RhythmBuff.ActionPoints), 99);
    Holds("Unchanged, with a dance she has not learned", accuracy, damage);
    Assert(setlist.Refusal(Easier(RhythmBuff.ActionPoints)) == DanceRefusal.NotLearned, "A dance must be learned to be added");
    Clear(accuracy, 90);
    Clear(Harder(RhythmBuff.Accuracy), 98);
    Holds("Unchanged, with a stronger song for a dance", Harder(RhythmBuff.Accuracy), damage);
    setlist.Toggle(accuracy);
    Holds("With a song added in place of its dance's other", accuracy, damage);
    setlist.Toggle(damage);
    Holds("With a song taken out", accuracy);
    var accuracies = RhythmSongs.Pairs.First(pair => pair.Buff == RhythmBuff.Accuracy);
    Assert(setlist.SongFor(accuracies) == accuracy, "The song in the setlist must stand for its dance, before a better one that is not");
    Assert(setlist.DancedTo(accuracies) == accuracy, "A dance must be worth what the song in the setlist makes it");
    Assert(setlist.SongFor(RhythmSongs.Pairs.First(pair => pair.Buff == RhythmBuff.Damage)) == damage, "The better song must stand for a dance that is not in the setlist");
    Assert(setlist.DancedTo(RhythmSongs.Pairs.First(pair => pair.Buff == RhythmBuff.CriticalChance)) == null, "A dance with no song cleared must be worth nothing");
    Clear(guard, 60);
    Holds("Once the player has changed it, with another song cleared", accuracy);

    learned.UnionWith(Enum.GetValues<RhythmBuff>());
    foreach (var pair in RhythmSongs.Pairs)
        Clear(pair.Easier, 60);
    foreach (var buff in new[] { RhythmBuff.Damage, RhythmBuff.DamageReduction, RhythmBuff.ArmourPenetration, RhythmBuff.Suppression })
        setlist.Toggle(Easier(buff));
    Assert(setlist.Songs.Count == DanceSetlist.Most && setlist.Refusal(Easier(RhythmBuff.ActionPoints)) == DanceRefusal.Full, "A sixth dance must be refused");
    Assert(setlist.Refusal(Harder(RhythmBuff.Accuracy)) == DanceRefusal.None, "A full setlist must still take the other song of a dance it has");
    foreach (var song in setlist.Songs.Skip(3))
        setlist.Toggle(song);
    Holds("With three left", accuracy, damage, guard);

    // Any order, a round's rest after each, and none twice until all of them have been danced.
    setlist.Start();
    Assert(setlist.CanDance(1) && setlist.Repeatable(1) == null, "She must be able to dance in the first round, with nothing to repeat");
    setlist.Dance(guard, 1);
    Assert(!setlist.CanDance(1) && !setlist.CanDance(2) && setlist.CanDance(3), "She must rest for a round after a dance");
    Assert(setlist.Songs.Where(setlist.IsOpen).SequenceEqual(new[] { accuracy, damage }), "A song must be used up by its dance");
    Assert(setlist.Repeatable(1) == null && setlist.Repeatable(2) == guard, "Best Dancer must repeat the last dance while she rests, and not in the same round");
    setlist.Repeat(2);
    Assert(!setlist.CanDance(2) && setlist.CanDance(3) && setlist.Repeatable(3) == null, "Best Dancer must not make her rest longer, and be used once a mission");
    Assert(!setlist.IsOpen(guard) && setlist.IsOpen(accuracy), "Best Dancer must leave the setlist as it was");
    setlist.Dance(accuracy, 3);
    Assert(!setlist.IsLastTime, "The setlist must start over after the first time through");
    setlist.Dance(damage, 5);
    Assert(setlist.Songs.All(setlist.IsOpen) && setlist.IsLastTime, "The setlist must start over once every song has been danced, for the last time");
    setlist.Dance(damage, 7);
    var saved = System.Text.Json.JsonSerializer.Deserialize<DanceState>(System.Text.Json.JsonSerializer.Serialize(state));
    var loaded = new DanceSetlist(saved, scores, learned.Contains, new DanceLimits(Cooldown: 1, Times: 2));
    Assert(loaded.Songs.SequenceEqual(setlist.Songs), "A save must hold the songs cleared and chosen");
    Assert(!loaded.IsOpen(damage) && loaded.IsOpen(guard) && !loaded.CanDance(8) && loaded.CanDance(9) && loaded.IsLastTime && loaded.Repeatable(8) == null,
        "A save must hold how far through she is");
    setlist.Dance(guard, 9);
    setlist.Dance(accuracy, 11);
    Assert(!setlist.CanDance(13) && !setlist.CanDance(40), "She must be done once the setlist has been gone through twice");
    setlist.Start();
    foreach (var (song, round) in new[] { accuracy, damage, guard, guard, damage, accuracy }.Select((song, i) => (song, 1 + 2 * i)))
    {
        Assert(setlist.CanDance(round) && setlist.IsOpen(song), $"She must be able to dance {song.Id} in round {round}");
        setlist.Dance(song, round);
    }
    Assert(!setlist.CanDance(13) && setlist.Repeatable(12) == accuracy, "Best Dancer must still be there once the setlist is done");
    setlist.Guard(RhythmBuff.DamageReduction, 6);
    setlist.Guard(RhythmBuff.Suppression, 7);
    Assert(setlist.TakeOver(5).Count == 0 && setlist.TakeOver(6).SequenceEqual(new[] { RhythmBuff.DamageReduction }) && setlist.TakeOver(6).Count == 0,
        "A guard must be over once, in its round");
    // Another campaign keeps the scores and asks for the songs again, at any score.
    var fresh = new DanceSetlist(new DanceState(), scores, learned.Contains);
    var strongest = Harder(RhythmBuff.Accuracy);
    Assert(fresh.Songs.SequenceEqual(new[] { accuracy }) && fresh.Refusal(strongest) == DanceRefusal.NotCleared, "A new campaign must start with the first song alone");
    Assert(scores.Strength(strongest) == RhythmStrength.Most && scores.Unlocked(strongest), "A new campaign must not take a score or a harder song away");
    Assert(fresh.SongFor(accuracies) == accuracy, "A song that can be danced must stand for its dance before a better one that cannot");
    fresh.Clear(strongest);
    Assert(fresh.Songs.SequenceEqual(new[] { strongest }), "A song cleared again must be as good as the player's best makes it");
    setlist.Start();
    Assert(setlist.CanDance(5) && setlist.IsOpen(damage) && setlist.Repeatable(5) == null && setlist.TakeOver(9).Count == 0, "A new mission must start afresh");
    Holds("In a new mission", accuracy, damage, guard);
    File.Delete(path);
}

{
    // What floats in the air is where it can be drawn at any time of a song, and the paper comes down.
    var air = new RhythmAir();
    var quads = new List<RhythmAir.Quad>();
    foreach (var scene in Enum.GetValues<RhythmScene>())
        for (var at = 0.0; at < 12; at += 0.21)
            foreach (var beat in new[] { double.NaN, at * 2.3 - 4 })
            {
                var weather = new RhythmWeather
                {
                    Scene = scene,
                    Width = 1280,
                    Height = 720,
                    Seconds = 90000 + at,
                    Beat = beat,
                    Colour = new(150, 96, 255),
                    Heat = 1,
                    Thrown = at - 1,
                    Pieces = RhythmAir.MostPieces,
                    Gold = true,
                };
                foreach (var far in new[] { true, false })
                {
                    if (far) air.Far(weather, quads); else air.Near(weather, quads);
                    Assert(quads.All(quad => float.IsFinite(quad.At.X + quad.At.Y + quad.Size.X + quad.Size.Y + quad.Angle) && quad.Alpha is >= 0 and <= 1),
                        $"What floats in {scene} must be somewhere {at:F1} s in");
                    Assert(quads.Count * 4 <= ushort.MaxValue, "What floats must fit one mesh");
                    Assert(at < 8.1 || quads.All(quad => quad.Cell != RhythmAir.Cell.Paper), "The paper must come down");
                }
            }
    Assert(Enum.GetValues<RhythmAir.Cell>().Length == RhythmAir.Cells.Length && RhythmAir.Cells.All(cell => cell.X + cell.Z <= 1 && cell.Y + cell.W <= 1),
        "Every kind must have its place on the sheet");
}

{
    // What a hit throws off stays in one mesh in the busiest song, goes out by itself, is different from hit
    // to hit, falls on both sides of the note, and is more the better the hit is.
    const float line = 586;
    var quads = new List<RhythmAir.Quad>();
    int At(RhythmSparks from, double now)
    {
        from.Fill(now, line, quads);
        Assert(quads.All(quad => float.IsFinite(quad.At.X + quad.At.Y + quad.Size.X + quad.Size.Y + quad.Angle) && quad.Size.X > 0 && quad.Size.Y > 0 && quad.Alpha is >= 0 and <= 1),
            "What a hit throws off must be somewhere");
        return quads.Count;
    }
    foreach (var song in RhythmSongs.All)
    {
        var sparks = new RhythmSparks();
        var (next, most) = (0, 0);
        var notes = song.Chart.Notes;
        for (var now = 0.0; now < song.Chart.LastEnd / 1000.0 + 1; now += 1 / 60.0)
        {
            for (; next < notes.Count && notes[next].Start <= now * 1000; next++)
                sparks.Strike(notes[next].Lane, RhythmGrade.Perfect, now);
            for (var lane = 0; lane < RhythmChart.Lanes; lane++)
                sparks.Hold(lane, notes.Skip(Math.Max(0, next - 12)).Take(12).Any(note => note.IsHold && note.Lane == lane && note.Start <= now * 1000 && note.End > now * 1000), now);
            most = Math.Max(most, At(sparks, now));
        }
        Assert(most is > 40 and < 1500, $"{song.Title} throws off {most} at once");
        Assert(At(sparks, song.Chart.LastEnd / 1000.0 + 3) == 0, $"The sparks of {song.Title} must go out");
    }
    var counts = new List<int>();
    foreach (var grade in new[] { RhythmGrade.Miss, RhythmGrade.Good, RhythmGrade.Great, RhythmGrade.Perfect })
    {
        var one = new RhythmSparks();
        one.Strike(1, grade, 5);
        counts.Add(At(one, 5.1));
    }
    Assert(counts[0] == 0 && counts.Zip(counts.Skip(1)).All(pair => pair.First < pair.Second), "A better hit must throw off more");
    var twice = new RhythmSparks();
    List<System.Numerics.Vector2> Thrown(double when)
    {
        twice.Strike(1, RhythmGrade.Perfect, when);
        At(twice, when + 0.1);
        return quads.Where(quad => quad.Cell == RhythmAir.Cell.Spark).Select(quad => quad.At).ToList();
    }
    var (first, second) = (Thrown(10), Thrown(20));
    var middle = RhythmLane.Width * 1.5f;
    Assert(first.Count > 10 && !first.SequenceEqual(second), "No two hits may throw the same sparks");
    Assert(new[] { first, second }.All(thrown => Math.Abs(thrown.Count(at => at.X < middle) * 2 - thrown.Count) <= 2), "The sparks must go to both sides alike");
}

// The audio clock steps by a whole buffer, a few milliseconds late each time, and drifts against the
// stopwatch. Once it has settled the reading must stay within 2 ms of itself over a song, never go
// backwards, and get over a stall.
foreach (var (name, drift, buffer, frame) in new[]
{
    ("60 fps", 1.0001, 1024 / 48000.0, 1 / 60.0), ("60 fps", 0.9999, 1024 / 48000.0, 1 / 60.0), ("60 fps", 1, 1024 / 48000.0, 1 / 60.0),
    ("240 fps", 1.0001, 1024 / 48000.0, 1 / 240.0), ("240 fps", 0.9999, 512 / 44100.0, 1 / 240.0), ("240 fps", 1.0001, 256 / 48000.0, 1 / 240.0), ("60 fps", 0.9999, 256 / 48000.0, 1 / 60.0), ("30 fps", 1.00003, 1024 / 44100.0, 1 / 30.0),
})
{
    var clock = new RhythmAudioClock();
    var random = new Random(7);
    double Truth(double at) => 40 + at * drift;
    var (now, last, low, high, step, nextStep) = (0.0, 0.0, double.MaxValue, double.MinValue, 0L, 0.0);
    while (now < 300)
    {
        now += random.NextDouble() < 0.0005 ? 0.3 : frame * (0.95 + random.NextDouble() * 0.1);
        while (nextStep <= now)
        {
            step++;
            nextStep = (step * buffer - 40) / drift + random.NextDouble() * 0.006;
            if (nextStep < 0) nextStep = 0;
        }
        clock.Sample(now, (step - 1) * buffer);
        if (now < 2)
        {
            clock.Settle();
            continue;
        }
        var read = clock.At(now);
        Assert(read > last, "The song clock must never go backwards");
        last = read;
        if (now < 20)
            continue;
        low = Math.Min(low, read - Truth(now));
        high = Math.Max(high, read - Truth(now));
    }
    Assert(high - low < 0.0025, $"The song clock must keep to the sound within 2.5 ms, wandered {(high - low) * 1000:F2} ms");
    Console.WriteLine($"Song clock, {name}, drift {(drift - 1) * 1e6,4:F0} ppm, {buffer * 1000:F1} ms buffers: wandered {(high - low) * 1000:F2} ms");
}

// The sound stopping for a moment, as it can while the sound card starts: the clock is right again
// within a second and a half, and stays so.
foreach (var (stall, buffer, frame) in new[] { (0.06, 256 / 48000.0, 1 / 240.0), (0.3, 256 / 48000.0, 1 / 240.0), (0.3, 1024 / 48000.0, 1 / 60.0), (2, 1024 / 44100.0, 1 / 30.0) })
{
    var clock = new RhythmAudioClock();
    double Sound(double at) => at < 1 ? at : Math.Max(1, at - stall);
    for (var now = 0.0; now < 30; now += frame)
    {
        clock.Sample(now, Math.Floor(Sound(now) / buffer) * buffer);
        if (now > 1 + stall + 1.5)
            Assert(Math.Abs(clock.At(now) - Sound(now)) < buffer + 0.002, $"The song clock must follow a stall of {stall * 1000} ms, off by {(clock.At(now) - Sound(now)) * 1000:F1} ms");
    }
}

// A song played steadily early or late offers the offset that puts it right. One played on time, or
// with too few hits to say, offers none.
foreach (var (error, notes, better) in new (int, int, int?)[] { (-37, 60, 18), (40, 60, 95), (-3, 60, null), (-37, 20, null) })
{
    var (judge, _) = Run(new RhythmChart(RhythmDifficulty.Easy, Enumerable.Range(1, notes).Select(i => Tap(i % 4, i * 500))));
    for (var i = 1; i <= notes; i++)
        judge.Press(i % 4, i * 500 + error + (i % 2 == 0 ? 4 : -4));
    Assert(judge.BetterOffset(55) == better, $"{notes} hits {error} ms late must offer {better}, offered {judge.BetterOffset(55)}");
    if (better > 55)
        Assert(judge.BetterOffset(480) == RhythmJudge.OffsetReach && judge.BetterOffset(RhythmJudge.OffsetReach) == null, "No more than can be set must be offered");
}

// Someone who plays by eye presses as early or late whatever the notes are set to, so the offer has to put
// it right the first time and then have nothing more to say.
foreach (var habit in new[] { -45, -20, 12, 60 })
{
    int? Offer(int press)
    {
        var (judge, _) = Run(new RhythmChart(RhythmDifficulty.Easy, Enumerable.Range(1, 60).Select(i => Tap(i % 4, i * 500))));
        for (var i = 1; i <= 60; i++)
            judge.Press(i % 4, i * 500 + habit - press);
        return judge.BetterOffset(press);
    }
    Assert(Offer(0) == habit && Offer(habit) == null, $"A habit of {habit} ms must be put right by one offer");
}

// Faster notes are offered on the songs that are too busy to read at the speed they were played at, a step at
// a time until they are not, after a run that was good enough. The beginner songs never need them.
foreach (var song in RhythmSongs.All)
{
    var speeds = new List<double> { 2 };
    while (RhythmAdvice.FasterNotes(song.Chart, speeds[^1], 90) is { } faster)
    {
        Assert(faster > speeds[^1] && faster <= speeds[^1] + 0.5, $"{song.Id}: the notes must go up a step at a time, not from {speeds[^1]} to {faster}");
        speeds.Add(faster);
    }
    Console.WriteLine($"{song.Id}: {song.Chart.Difficulty}, note speed {string.Join(", ", speeds)}");
    Assert(song.Chart.Difficulty switch
    {
        RhythmDifficulty.Beginner => speeds.Count == 1,
        RhythmDifficulty.Easy => speeds[^1] is >= 2.5 and <= 3,
        _ => speeds[^1] is >= 3 and <= 4,
    }, $"{song.Id}: faster notes are offered up to {speeds[^1]}");
    Assert(RhythmAdvice.FasterNotes(song.Chart, 2, 74.99) == null, $"{song.Id}: a poor run must not be told to go faster");
}
Assert(RhythmAdvice.FasterNotes(Chart(), 1, 100) == null && RhythmAdvice.FasterNotes(Chart(Tap(0, 1000)), 1, 100) == null, "A chart with next to nothing in it needs no speed");

// Why a run failed: someone who leaves the notes alone, one who presses all the time, and one who presses
// in time but late, or early.
{
    var notes = Enumerable.Range(1, 400).Select(i => Tap(i % 4, i * 300)).ToArray();
    RhythmTrouble Fail(RhythmDifficulty difficulty, Action<RhythmJudge, int> play)
    {
        var (judge, _) = Run(new RhythmChart(difficulty, notes));
        for (var i = 1; i <= notes.Length && !judge.Failed; i++)
            play(judge, i);
        Assert(judge.Failed, "The run must fail to say why it did");
        Assert(Math.Abs(judge.LostToMisses - judge.Count(RhythmGrade.Miss) * (difficulty == RhythmDifficulty.Beginner ? 1 : 2)) < 1e-9 && judge.LostToStrays <= judge.Strays,
            "The life lost must be of the misses and the extra presses there were");
        return RhythmAdvice.TroubleIn(judge);
    }
    foreach (var difficulty in Enum.GetValues<RhythmDifficulty>())
    {
        Assert(Fail(difficulty, (judge, i) => judge.Advance(i * 300)) == RhythmTrouble.Misses, $"{difficulty}: notes left alone must be misses");
        Assert(Fail(difficulty, (judge, i) =>
        {
            for (var press = 0; press < 8; press++)
                judge.Press(press % 4, i * 300 - 150 + press * 37);
        }) == RhythmTrouble.ExtraPresses, $"{difficulty}: pressing all the time must be extra presses");
        // The wrong key each time is a note missed, though it is an extra press as well.
        Assert(Fail(difficulty, (judge, i) => judge.Press((i + 1) % 4, i * 300)) == RhythmTrouble.Misses, $"{difficulty}: the wrong keys must be misses");
        foreach (var error in new[] { 100, -100 })
            Assert(Fail(difficulty, (judge, i) =>
            {
                if (i % 3 == 0)
                    judge.Press(i % 4, i * 300 + error);
            }) == RhythmTrouble.OffTime, $"{difficulty}: presses {error} ms out must be off time");
    }
}

Assert(RhythmSongs.Embedded.Order().SequenceEqual(RhythmSongs.All.Select(song => song.Id).Order()), "Every song file must be in the list of songs, and every song listed must have its file");

// A song's tempo: the beats go on evenly over a change, there and back, and a change that is not on a bar
// line is refused. Every song's notes are on its beat, in quarters, thirds or eighths of one.
{
    var tempo = new RhythmTempo(new (double, double)[] { (500, 120), (8500, 60), (12500, 240) });
    foreach (var (at, beat) in new (double, double)[] { (0, -1), (500, 0), (1000, 1), (8250, 15.5), (8500, 16), (9500, 17), (12500, 20), (12750, 21) })
        Assert(Math.Abs(tempo.BeatAt(at) - beat) < 1e-9 && Math.Abs(tempo.TimeOf(beat) - at) < 1e-9, $"{at} ms must be beat {beat}, not {tempo.BeatAt(at)}, and back, not {tempo.TimeOf(beat)}");
    foreach (var wrong in new[] { Array.Empty<(double, double)>(), new (double, double)[] { (0, 0) }, new (double, double)[] { (0, 120), (1900, 60) }, new (double, double)[] { (0, 120), (0, 60) } })
    {
        var refused = false;
        try { _ = new RhythmTempo(wrong); }
        catch (FormatException) { refused = true; }
        Assert(refused, "A tempo that does not start on a bar line must be refused");
    }
    // 16 bars at 100, one bar on the way, then 150 to the end.
    Assert(new RhythmTempo(new (double, double)[] { (0, 100), (38400, 120), (40400, 150) }).Range() == (100, 150), "A song's range must be of the tempos it settles at");
    Assert(tempo.Range() == (240, 240), "A song that settles at one tempo must have only that");
    foreach (var song in RhythmSongs.All)
    {
        var last = song.Tempo.BeatAt(-2004);
        for (var at = -2000.0; at < song.Chart.LastEnd + 2000; at += 4)
        {
            var beat = song.Tempo.BeatAt(at);
            Assert(beat > last && beat - last < 0.05, $"{song.Id}: the beat goes from {last:F3} to {beat:F3} at {at} ms");
            last = beat;
        }
        var off = song.Chart.Notes.Select(note => new[] { 4, 3, 8, 6 }.Min(parts =>
            Math.Abs(song.Tempo.TimeOf(Math.Round(song.Tempo.BeatAt(note.Start) * parts) / parts) - note.Start))).ToArray();
        Console.WriteLine($"{song.Id}: {song.Tempo.Changes} changes of tempo, {off.Count(ms => ms > 10)} of {off.Length} notes off the beat, the furthest {off.Max():F0} ms");
        Assert(off.Count(ms => ms > 10) <= off.Length / 50, $"{song.Id}: too many notes are off the beat");
    }
}

// The stage's screen: every song has bars that last as long as its notes, each moves over its whole height, and
// they go up as the notes land, which they would not if the music had been changed since they were worked out.
foreach (var song in RhythmSongs.All)
{
    var screen = RhythmSongs.LoadScreen(song);
    var chart = song.Chart;
    Assert(screen.Bars == 15 && screen.Milliseconds > chart.LastEnd, $"{song.Id}: the bars last {screen.Milliseconds:F0} ms and the notes {chart.LastEnd}");
    foreach (var stopped in new[] { double.NaN, -1, screen.Milliseconds, double.PositiveInfinity })
        Assert(screen.Level(0, stopped) == 0, $"{song.Id}: a bar must be on the floor at {stopped}");
    for (var bar = 0; bar < screen.Bars; bar++)
    {
        var heights = Enumerable.Range(0, screen.Frames).Select(frame => screen.Level(bar, frame * 1000 / 30.0)).ToArray();
        Assert(heights.Min() == 0 && heights.Max() == 1, $"{song.Id}: bar {bar} goes from {heights.Min():F2} to {heights.Max():F2}");
    }
    double Rise(int late) => chart.Notes.Select(note => note.Start).Distinct().Sum(start => Enumerable.Range(0, screen.Bars)
        .Sum(bar => Math.Max(0, screen.Level(bar, start + late + 30) - screen.Level(bar, start + late - 30))));
    var best = Enumerable.Range(-10, 21).Select(step => step * 15).MaxBy(Rise);
    Console.WriteLine($"{song.Id}: the bars go up most {best} ms after the notes");
    Assert(Math.Abs(best) <= 45, $"{song.Id}: the bars are {best} ms from the notes. Run scripts/rhythm/make_screen.py for it again");
    for (var down = 0; down < screen.Down; down++)
        for (var across = 0; across < screen.Across; across++)
        {
            var place = screen.ColourAt(across / (screen.Across - 1f), down / (screen.Down - 1f));
            Assert((place - screen.Colour(across, down)).Length() < 0.01f, $"{song.Id}: the colour at {across}, {down} is not its own");
            Assert(place.X + place.Y + place.Z < 3 * 110, $"{song.Id}: the screen is too bright behind the words at {across}, {down}");
        }
}

foreach (var (score, strength) in new[] { (0.0, 1), (74.99, 1), (75, 2), (84.99, 2), (85, 3), (92, 4), (96.99, 4), (97, 5), (100, 5) })
    foreach (var (difficulty, cap) in new[] { (RhythmDifficulty.Beginner, 3), (RhythmDifficulty.Easy, 3), (RhythmDifficulty.Normal, 5) })
        Assert(RhythmStrength.Of(score, difficulty) == Math.Min(strength, cap) && RhythmStrength.Cap(difficulty) == cap,
            $"A score of {score} on {difficulty} must give strength {Math.Min(strength, cap)}, not {RhythmStrength.Of(score, difficulty)}");

// Every frame of every dance: she keeps the size of a chibi, and stays about where she stands. In a
// fall she sits down in front of her mark, which is lower on the screen, and long hair hangs lower still.
// The panel draws only triangles that go clockwise, so none may be left the other way when she turns round,
// and she turns from one frame to the next without going thin between them.
foreach (var name in RhythmDancers.Partners.Prepend(RhythmDancers.Lead))
{
    var dance = RhythmDancers.Load(name);
    var points = new System.Numerics.Vector2[dance.Vertices];
    var corners = new ushort[dance.Corners];
    ushort[] all = null;
    var orders = new HashSet<string>();
    float left = 0, right = 0, low = 0, fall = 0, high = 0, least = float.MaxValue, thin = float.MaxValue;
    foreach (var wanted in Enumerable.Range(1, 8).Select(round => $"round{round:00}").Append("idle").Append("fail"))
    {
        Assert(dance.Clips.TryGetValue(wanted, out var clip), $"{name} must have the dance {wanted}");
        for (var at = 0.0; at <= clip!.Seconds; at += 1 / 60.0)
        {
            dance.Pose(clip, at, points, corners);
            if (orders.Add(string.Join(' ', corners)))
            {
                all ??= corners.Order().ToArray();
                Assert(all.Length % 3 == 0 && all[^1] < dance.Vertices, $"{name}: a triangle has a corner that is not there");
                Assert(corners.Order().SequenceEqual(all), $"{name} {wanted}: a piece is left out, or drawn twice, at {at:F2} s");
            }
            for (var i = 0; i < corners.Length; i += 3)
            {
                var (a, b, c) = (points[corners[i]], points[corners[i + 1]], points[corners[i + 2]]);
                if ((b.X - a.X) * (c.Y - a.Y) > (b.Y - a.Y) * (c.X - a.X))
                    throw new Exception($"{name} {wanted}: a triangle is the wrong way round at {at:F2} s");
            }
            Assert(points.All(point => float.IsFinite(point.X) && float.IsFinite(point.Y)), $"{name} {wanted}: a point is nowhere at {at:F2} s");
            (left, right) = (Math.Min(left, points.Min(point => point.X)), Math.Max(right, points.Max(point => point.X)));
            var lowest = points.Min(point => point.Y);
            (low, fall) = wanted == "fail" ? (low, Math.Min(fall, lowest)) : (Math.Min(low, lowest), fall);
            var top = points.Max(point => point.Y);
            thin = Math.Min(thin, points.Max(point => point.X) - points.Min(point => point.X));
            (high, least) = (Math.Max(high, top), Math.Min(least, top));
        }
    }
    Console.WriteLine($"{name}: x {left:F0} to {right:F0}, y {low:F0} to {high:F0}, {fall:F0} in a fall, top never under {least:F0}, never thinner than {thin:F0}, {dance.Vertices} vertices");
    Assert(left > -170 && right < 170 && low > -45 && fall > -70 && high < 260 && least > 60 && thin > 90, $"{name}: she is not the size of a chibi");
}

// The partners take turns at random: everyone comes, about as often as anyone else, and never twice in a row.
Assert(RhythmDancers.Partners.Count > 1 && !RhythmDancers.Partners.Contains(RhythmDancers.Lead), "Yoohee must have partners to choose between");
var came = RhythmDancers.Partners.ToDictionary(name => name, _ => 0);
var chance = new Random(1);
string partner = null;
for (var song = 0; song < 900 * came.Count; song++)
{
    var next = RhythmDancers.Next(partner, chance);
    Assert(next != partner, $"{next} must not come twice in a row");
    came[partner = next]++;
}
Assert(came.Values.All(times => times is > 750 and < 1050), "Every partner must come about as often: " + string.Join(", ", came));

// The curtain closes with no gap, waits for what is behind it, and is gone at the end with nothing left on
// the screen, whenever the player hurries it. Nothing jumps from one frame to the next, and the cloth is
// never folded over itself, which would draw it inside out.
foreach (var entering in new[] { true, false })
{
    var whole = 0.0;
    for (var hurry = -1; hurry < 260; hurry += hurry < 0 ? 1 : 3)
    {
        var staging = new RhythmStaging(entering);
        var drape = new RhythmDrape();
        var (shut, frames, before) = (0, 0, (Dark: 0.0, Floor: 0.0, Title: 1.0));
        float[] places = null;
        for (; staging.Now != RhythmStaging.Part.Done && frames < 1000; frames++)
        {
            if (frames == hurry)
                staging.Hurry();
            staging.Tick(1 / 60.0);
            var closed = staging.Now is RhythmStaging.Part.Shut or RhythmStaging.Part.Spot;
            foreach (var wide in new[] { 480, 640, 1280 })
            {
                drape.Pose(wide, 720, staging.Opening, staging.Seconds);
                for (var row = 0; row <= RhythmDrape.Rows; row++)
                {
                    var line = drape.Places.AsSpan(row * (RhythmDrape.Columns + 1), RhythmDrape.Columns + 1);
                    for (var i = 1; i < line.Length; i++)
                        if (!(line[i].X > line[i - 1].X))
                            throw new Exception($"the cloth is folded over at row {row}, {staging.Now} {staging.Seconds:F2}");
                    if (closed && (line[^1].X < wide || line[0].X > 0.01f))
                        throw new Exception($"the shut curtain has a gap at row {row}: {line[0].X} to {line[^1].X} of {wide}");
                }
                if (wide != 640)
                    continue;
                var now = drape.Places.Select(place => place.X).ToArray();
                Assert(places == null || now.Zip(places, (a, b) => Math.Abs(a - b)).Max() < 60, $"The cloth must not jump at {staging.Now} {staging.Seconds:F2}, hurried at {hurry}");
                places = now;
            }
            Assert(Math.Abs(staging.Dark - before.Dark) < 0.09 && Math.Abs(staging.Floor - before.Floor) < 0.17 && Math.Abs(staging.Title - before.Title) < 0.17,
                $"Nothing may jump at {staging.Now} {staging.Seconds:F2}, hurried at {hurry}");
            before = (staging.Dark, staging.Floor, staging.Title);
            if (staging.Now == RhythmStaging.Part.Shut && ++shut == 20)
                staging.Changed();
        }
        Assert(shut == 20, "The curtain must stay shut until what is behind it is there");
        Assert(staging.Now == RhythmStaging.Part.Done && staging.Dark == 0 && staging.Floor == 0 && staging.Title == 0, $"Nothing may be left on the screen, hurried at {hurry}");
        Assert(places.All(x => x < 0), "The cloth must be off the screen at the end");
        whole = hurry < 0 ? frames : whole;
        Assert(frames <= whole, "Hurrying must not make it longer");
    }
    Console.WriteLine($"{(entering ? "in" : "out")} behind the curtain: {whole / 60:F1} s, with a third of a second shut");
}

Console.WriteLine($"Checks passed: {checks}");
OsuSongs.Run();
return Simulation.Run();
