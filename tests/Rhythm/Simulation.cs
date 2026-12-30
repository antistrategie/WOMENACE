using WOMENACE.Code;

// Plays every song with made-up players, to hold the life numbers to what they are for: pressing
// without listening always fails, someone who hits four notes in five gets through, and on a beginner
// song so does someone who hits two in three.
internal static class Simulation
{
    private const int Runs = 40;

    private readonly record struct Key(double At, int Lane, bool Down);

    public static int Run()
    {
        var failures = new List<string>();
        foreach (var song in RhythmSongs.All)
        {
            var chart = song.Chart;
            Console.WriteLine($"{song.Title}, {chart.Difficulty}: {chart.Notes.Count} notes");
            void Player(string name, Func<Random, IEnumerable<Key>> keys, double least, double most)
            {
                var results = Enumerable.Range(0, Runs).AsParallel().Select(seed => Play(chart, keys(new Random(seed)))).ToArray();
                var through = results.Count(run => !run.Failed) / (double)Runs;
                var survivors = results.Where(run => !run.Failed).ToArray();
                Console.WriteLine($"  {name,-34} through {through,4:P0}  score {(survivors.Length > 0 ? survivors.Average(run => run.Score).ToString("F1") : "-"),5}"
                    + $"  lasted {results.Average(run => run.Lasted) / 1000,5:F0} s  lowest life {results.Average(run => run.Lowest),4:F0}");
                if (through < least || through > most)
                    failures.Add($"{song.Id}: {name} got through {through:P0} of the time, wanted {least:P0} to {most:P0}");
            }
            Player("nobody at the keys", _ => Array.Empty<Key>(), 0, 0);
            foreach (var rate in new[] { 4, 8, 12 })
                Player($"mashes all four, {rate} a second", random => Mash(chart, Every(chart, random, 1000.0 / rate)), 0, 0);
            Player("rolls one lane at a time, 16/s", random => Roll(chart, random, 1000.0 / 16), 0, 0);
            Player("all four on every beat", random => Mash(chart, OnBeats(song, random, 1)), 0, 0);
            Player("all four on every half beat", random => Mash(chart, OnBeats(song, random, 2)), 0, 0);
            Player("right rhythm, random lane", random => WrongLanes(chart, random), 0, 0);
            // Someone new, whose timing is loose as well.
            var beginner = chart.Difficulty == RhythmDifficulty.Beginner;
            Player("hits 67%, spread 60 ms", random => Hands(chart, random, 0.67, 60), beginner ? 0.85 : 0, beginner ? 1 : 0.1);
            Player("hits 80%, spread 35 ms", random => Hands(chart, random, 0.80, 35), 0.7, 1);
            Player("hits 88%, spread 30 ms", random => Hands(chart, random, 0.88, 30), 0.97, 1);
            Player("hits 97%, spread 18 ms", random => Hands(chart, random, 0.97, 18), 1, 1);
            Player("hits everything, spread 10 ms", random => Hands(chart, random, 1, 10), 1, 1);
        }
        foreach (var failure in failures)
            Console.WriteLine("FAILED " + failure);
        return failures.Count == 0 ? 0 : 1;
    }

    private static (bool Failed, double Score, double Lasted, double Lowest) Play(RhythmChart chart, IEnumerable<Key> keys)
    {
        var judge = new RhythmJudge(chart);
        var lowest = judge.Life;
        foreach (var key in keys.OrderBy(key => key.At))
        {
            if (key.Down) judge.Press(key.Lane, key.At);
            else judge.Release(key.Lane, key.At);
            lowest = Math.Min(lowest, judge.Life);
            if (judge.Failed)
                return (true, judge.Score, key.At, 0);
        }
        // Without a key to stop at, the moment life ran out is found by stepping.
        for (var at = 0; at <= chart.LastEnd + 1000 && !judge.Failed; at += 100)
        {
            judge.Advance(at);
            lowest = Math.Min(lowest, judge.Life);
            if (judge.Failed)
                return (true, judge.Score, at, 0);
        }
        return (false, judge.Score, chart.LastEnd, lowest);
    }

    private static double Normal(Random random)
        => Math.Sqrt(-2 * Math.Log(1 - random.NextDouble())) * Math.Cos(2 * Math.PI * random.NextDouble());

    // All four lanes at once, each time held for half of the way to the next.
    private static IEnumerable<Key> Mash(RhythmChart chart, IEnumerable<double> times)
    {
        var at = times.TakeWhile(time => time < chart.LastEnd).ToArray();
        for (var i = 0; i < at.Length - 1; i++)
            for (var lane = 0; lane < RhythmChart.Lanes; lane++)
            {
                yield return new Key(at[i], lane, true);
                yield return new Key((at[i] + at[i + 1]) / 2, lane, false);
            }
    }

    private static IEnumerable<double> Every(RhythmChart chart, Random random, double milliseconds)
    {
        for (var at = random.NextDouble() * milliseconds; at < chart.LastEnd + milliseconds; at += milliseconds)
            yield return at;
    }

    // Along with the song's own beat, over any change of tempo, by someone who is about 12 ms out.
    private static IEnumerable<double> OnBeats(RhythmSong song, Random random, int parts)
    {
        for (var i = 0; ; i++)
            yield return song.Tempo.TimeOf(i / (double)parts) + Math.Clamp(Normal(random), -3, 3) * 12;
    }

    private static IEnumerable<Key> Roll(RhythmChart chart, Random random, double every)
    {
        var lane = 0;
        for (var at = random.NextDouble() * every; at < chart.LastEnd; at += every, lane = (lane + 1) % RhythmChart.Lanes)
        {
            yield return new Key(at, lane, true);
            yield return new Key(at + every, lane, false);
        }
    }

    private static IEnumerable<Key> WrongLanes(RhythmChart chart, Random random)
    {
        foreach (var note in chart.Notes)
        {
            var lane = random.Next(RhythmChart.Lanes);
            var at = note.Start + Normal(random) * 15;
            yield return new Key(at, lane, true);
            yield return new Key(at + 40, lane, false);
        }
    }

    // Someone playing properly. A missed note is half the time not pressed and half the time pressed
    // in the lane beside it, and misses bunch up where the notes do.
    private static IEnumerable<Key> Hands(RhythmChart chart, Random random, double skill, double spread)
    {
        var notes = chart.Notes;
        var pace = new double[notes.Count];
        for (int i = 0, from = 0, to = 0; i < notes.Count; i++)
        {
            while (notes[from].Start < notes[i].Start - 1000) from++;
            while (to < notes.Count && notes[to].Start <= notes[i].Start + 1000) to++;
            pace[i] = to - from;
        }
        var mean = pace.Average();
        for (var i = 0; i < notes.Count; i++)
        {
            var note = notes[i];
            var lane = note.Lane;
            if (random.NextDouble() < (1 - skill) * pace[i] / mean)
            {
                if (random.NextDouble() < 0.5)
                    continue;
                lane = lane == 0 ? 1 : lane - 1;
            }
            var at = note.Start + Normal(random) * spread;
            yield return new Key(at, lane, true);
            yield return new Key(note.IsHold ? Math.Max(at + 30, note.End - 60 + Normal(random) * spread) : at + 50, lane, false);
        }
    }
}
