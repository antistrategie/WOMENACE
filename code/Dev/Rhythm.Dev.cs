using Il2CppMenace.PlayerSettings;
using Jiangyu.Sdk;
using UnityEngine;
using UnityEngine.InputSystem;

namespace WOMENACE.Code;

// Dev verbs for the rhythm game, over the dev-loader bridge:
//
//   {"verb":"Rhythm.Open","mutate":true}                                  the song list
//   {"verb":"Rhythm.Enter","mutate":true} and Rhythm.Leave                in and out behind the curtain
//   {"verb":"Rhythm.HowTo","args":[2],"mutate":true}                      a page of how to play, the first by itself
//   {"verb":"Rhythm.Settings","mutate":true}
//   {"verb":"Rhythm.Scores","mutate":true}                                the player's best on every song
//   {"verb":"Rhythm.Play","args":["what_am_i_fighting_for"],"mutate":true}
//   {"verb":"Rhythm.Auto","args":["what_am_i_fighting_for",110000,10,0.98],"mutate":true}
//       plays itself from 110 s in, with a 10 ms spread, hitting 98 notes in 100. A fifth argument of true
//       keeps the score as the player's
//   {"verb":"Rhythm.Maps","mutate":true}                                  the player's own songs, and what is in their folder
//   {"verb":"Rhythm.ChooseMap","args":[0,1],"mutate":true}                the second map of the first file
//   {"verb":"Rhythm.ScrollMaps","args":[200],"mutate":true}
//   {"verb":"Rhythm.AutoMap","args":[0,1,60000,10,0.98],"mutate":true}    plays that map by itself, as Auto does a song
//   {"verb":"Rhythm.UnlockAll","mutate":true}                             every song can be played until the game is shut
//   {"verb":"Rhythm.Partner","args":["belka"],"mutate":true}              who dances beside Yoohee
//   {"verb":"Rhythm.State"}                                               the run, the clock and the frame rate
//   {"verb":"Rhythm.Pause","mutate":true} and Rhythm.Resume, Rhythm.Close
//   {"verb":"Rhythm.WatchKeys","mutate":true} then Rhythm.Keys            the time each key press is given
[DevVerb]
public static class Rhythm
{
    private static readonly List<string> KeyLog = new();
    private static RhythmInput _watch;
    private static bool _watching;

    [MutatingVerb]
    public static object Open() => new { ok = RhythmSystem.Instance?.Open() != null };

    [MutatingVerb]
    public static object Enter()
    {
        RhythmSystem.Instance?.Enter();
        return new { ok = RhythmEntrance.Current != null };
    }

    [MutatingVerb]
    public static object Leave()
    {
        RhythmEntrance.Current?.Leave();
        return new { ok = true };
    }

    [MutatingVerb]
    public static object HowTo(int page = 1)
    {
        var view = RhythmSystem.Instance?.Open();
        switch (page)
        {
            case 2: view?.ShowTiming(); break;
            case 3: view?.ShowScoring(); break;
            default: view?.ShowHowTo(); break;
        }
        return new { ok = view != null, screen = view?.Screen };
    }

    [MutatingVerb]
    public static object Settings()
    {
        var view = RhythmSystem.Instance?.Open();
        view?.ShowSettings();
        return new { ok = view != null, screen = view?.Screen };
    }

    [MutatingVerb]
    public static object Scores()
    {
        var view = RhythmSystem.Instance?.Open();
        view?.ShowScores();
        return new { ok = view != null, screen = view?.Screen };
    }

    [MutatingVerb]
    public static object Close()
    {
        RhythmView.Current?.Close();
        return new { ok = RhythmView.Current == null };
    }

    [MutatingVerb]
    public static object Play(string song, double from = 0) => Start(song, from, null);

    [MutatingVerb]
    public static object Auto(string song, double from = 0, double spread = 0, double skill = 1, bool counts = false)
        => Start(song, from, (chart, run) => new AutoPlayer(chart, run, spread, skill), counts);

    private static object Start(string song, double from, Func<RhythmChart, RhythmRun, IRhythmKeys> player, bool counts = false)
    {
        if (RhythmSongs.Find(song) is not { } found)
            return new { error = $"no song '{song}'" };
        var view = RhythmSystem.Instance?.Open();
        if (view == null)
            return new { error = "the rhythm game did not open, see the log" };
        view.Play(found, from, player, counts);
        return new { ok = true, phase = view.Run.Phase.ToString() };
    }

    // The folder is read behind the frames, so a second call shows what has been found since the first.
    [MutatingVerb]
    public static string Maps()
    {
        var view = RhythmSystem.Instance?.Open();
        if (view == null)
            return "the rhythm game did not open, see the log";
        view.ShowTab(maps: true);
        var lines = new List<string> { $"{OsuList.FolderPath}, chosen {view.Maps.Song?.Map.Name ?? "-"}" };
        foreach (var file in OsuList.Files)
        {
            lines.Add($"{file.Name}: {file.Trouble}");
            foreach (var map in file.Maps)
                lines.Add(FormattableString.Invariant($"  {map.Title} / {map.Artist} / {map.Name}: {map.NotesPerSecond:F2} notes a second, {map.LastEnd / 1000.0:F0} s, {map.Speed.Slowest:F1} to {map.Speed.Fastest:F1} BPM, shift {map.Shift:F2}, volume {map.Heard?.Volume:F2}, colour {map.Look?.Colour}"));
        }
        return string.Join('\n', lines);
    }

    [MutatingVerb]
    public static object ChooseMap(int file, int map)
    {
        if (RhythmView.Current is not { } view || file >= OsuList.Files.Count || map >= OsuList.Files[file].Maps.Count)
            return new { error = "not open, or there is no such map" };
        view.ShowTab(maps: true);
        view.Maps.Choose(OsuList.Files[file].Maps[map]);
        return new { ok = true, song = view.Maps.Song?.Title };
    }

    [MutatingVerb]
    public static object ScrollMaps(float by)
    {
        RhythmView.Current?.Maps.Scroll(by);
        return new { ok = true };
    }

    [MutatingVerb]
    public static object AutoMap(int file, int map, double from = 0, double spread = 0, double skill = 1, bool counts = false)
    {
        var chosen = ChooseMap(file, map);
        if (RhythmView.Current is not { Maps.Song: { } song } view)
            return chosen;
        view.Play(song, from, (chart, run) => new AutoPlayer(chart, run, spread, skill), counts);
        return new { ok = true, song = song.Title, map = song.Map.Name };
    }

    [MutatingVerb]
    public static object UnlockAll(bool on = true)
    {
        RhythmScores.AllUnlocked = on;
        RhythmView.Current?.ShowUnlocks();
        return new { ok = true, on };
    }

    [MutatingVerb]
    public static object Partner(string name)
    {
        if (RhythmView.Current is not { } view || !RhythmDancers.Partners.Contains(name))
            return new { error = "not open, or not one of " + string.Join(", ", RhythmDancers.Partners) };
        view.Backdrop.ChangePartner(name);
        return new { ok = true };
    }

    // Shortens the game's sound buffer, or gives it its own back, without opening the rhythm game.
    [MutatingVerb]
    public static object Buffer(bool shorten)
    {
        var from = RhythmAudio.Now;
        var ok = true;
        if (shorten)
            ok = RhythmBuffer.Shorten();
        else
            RhythmBuffer.Restore();
        return new { ok, took = (RhythmAudio.Now - from) * 1000 };
    }

    // What the game's audio is doing: the buffer, the mixer's levels, and every sound that is playing.
    public static string Sound()
    {
        AudioSettings.GetDSPBufferSize(out var length, out var count);
        var lines = new List<string>
        {
            FormattableString.Invariant($"{length} x {count} at {AudioSettings.outputSampleRate}, clock {AudioSettings.dspTime:F2}, listener {AudioListener.volume:F2}, master {IntPlayerSettingTemplate.GetMasterVolumeInPct():F3}, music {IntPlayerSettingTemplate.GetMusicVolume():F3}"),
        };
        foreach (var source in UnityEngine.Object.FindObjectsOfType<AudioSource>())
            if (source.isPlaying)
                lines.Add(FormattableString.Invariant($"{source.gameObject.name}: {(source.clip != null ? source.clip.name : "-")} at {source.time:F2} s, volume {source.volume:F2}, {(source.loop ? "loop" : "once")}, group {(source.outputAudioMixerGroup != null ? source.outputAudioMixerGroup.name : "-")}"));
        return string.Join('\n', lines);
    }

    [MutatingVerb]
    public static object Pause()
    {
        RhythmView.Current?.Pause();
        return State();
    }

    [MutatingVerb]
    public static object Resume()
    {
        RhythmView.Current?.Resume();
        return State();
    }

    public static object State()
    {
        var view = RhythmView.Current;
        if (view == null)
            return new { open = false, listener = AudioListener.volume, focus = KeyBinding.IsInputFocused, cursor = UnityEngine.Cursor.visible };
        var run = view.Run;
        var source = view.Audio.Source;
        AudioSettings.GetDSPBufferSize(out var length, out var count);
        return new
        {
            open = true,
            screen = view.Screen,
            partner = view.Backdrop.Partner,
            stageScreen = view.Backdrop.Screen.Power,
            panel = $"{view.Root.layout.width} x {view.Root.layout.height}",
            frame = Time.unscaledDeltaTime * 1000,
            vsync = QualitySettings.vSyncCount,
            target = Application.targetFrameRate,
            buffers = $"{length} x {count} at {AudioSettings.outputSampleRate}",
            latency = RhythmAudio.GuessedLatency(),
            listener = AudioListener.volume,
            volume = source.volume,
            focused = Application.isFocused,
            events = view.Input?.EventsSeen,
            stateReads = view.Input?.StateReads,
            phase = run?.Phase.ToString(),
            time = run?.Time,
            // Where Unity says the clip is. It moves a buffer at a time, so it trails the clock by
            // up to one and never leads it.
            behind = source.isPlaying ? view.Audio.At(RhythmAudio.Now) - source.timeSamples * 1000.0 / source.clip.frequency : (double?)null,
            life = run?.Judge.Life,
            accuracy = run?.Judge.Accuracy,
            score = run?.Judge.Score,
            combo = run?.Judge.Combo,
            judged = run?.Judge.Judged,
            of = run?.Chart.Judgements,
            counts = run == null ? null : string.Join(" ", Enum.GetValues<RhythmGrade>().Select(grade => $"{grade} {run.Judge.Count(grade)}")),
            strays = run?.Judge.Strays,
            fullCombo = run?.Judge.FullCombo,
            average = run?.Judge.AverageError,
        };
    }

    // Logs every press of the four lane keys with the time it is judged by, on the stopwatch, next to
    // the frame it came in on. The stopwatch runs at a fixed distance from the system's monotonic
    // clock, so keys sent from outside at known times show how exact the times are.
    [MutatingVerb]
    public static object WatchKeys(bool on = true)
    {
        _watch?.Dispose();
        _watch = null;
        _watching = false;
        KeyLog.Clear();
        if (!on)
            return new { ok = true };
        var context = RhythmSystem.Instance.Context;
        _watch = new RhythmInput(context, new[] { Key.D, Key.F, Key.J, Key.K });
        _watching = true;
        context.Coroutines.Start(Watch(_watch));
        return new { ok = true, now = RhythmAudio.Now };
    }

    private static System.Collections.IEnumerator Watch(RhythmInput input)
    {
        var events = new List<RhythmKeyEvent>();
        var last = RhythmAudio.Now;
        while (_watching && input == _watch)
        {
            events.Clear();
            input.Read(events);
            var now = RhythmAudio.Now;
            foreach (var key in events)
                KeyLog.Add(FormattableString.Invariant($"{key.Slot} {(key.Down ? 1 : 0)} {key.At:F6} {now:F6} {last:F6}"));
            last = now;
            yield return null;
        }
    }

    // A line for each change: lane, down, the time it is given, the frame it was read in and the one before.
    public static string Keys() => $"events {_watch?.EventsSeen} stateReads {_watch?.StateReads}\n" + string.Join('\n', KeyLog);

    // Writes the two clocks and the clip's own place to a file, a line for each frame for a while:
    // stopwatch, audio clock, the clip in seconds, and where the song clock puts it.
    [MutatingVerb]
    public static object LogClock(string path, float seconds = 10f)
    {
        var view = RhythmView.Current;
        if (view == null)
            return new { error = "not open" };
        RhythmSystem.Instance.Context.Coroutines.Start(WriteClock(view, path, RhythmAudio.Now + seconds));
        return new { ok = true };
    }

    private static System.Collections.IEnumerator WriteClock(RhythmView view, string path, double until)
    {
        var lines = new List<string>();
        while (RhythmAudio.Now < until && RhythmView.Current == view)
        {
            yield return null;
            var source = view.Audio.Source;
            if (source == null)
                break;
            var clip = source.clip;
            var now = RhythmAudio.Now;
            lines.Add(FormattableString.Invariant(
                $"{now:F6},{AudioSettings.dspTime:F6},{(clip != null ? source.timeSamples / (double)clip.frequency : -1):F6},{view.Audio.At(now) / 1000:F6}"));
        }
        System.IO.File.WriteAllLines(path, lines);
    }

    // Plays a chart by itself: each note at its time, give or take a spread, and some of them not
    // at all.
    private sealed class AutoPlayer : IRhythmKeys
    {
        private readonly RhythmRun _run;
        private readonly Queue<(double At, int Lane, bool Down)> _keys;
        private readonly bool[] _down = new bool[RhythmChart.Lanes];

        internal AutoPlayer(RhythmChart chart, RhythmRun run, double spread, double skill)
        {
            _run = run;
            var random = new System.Random(1);
            var keys = new List<(double At, int Lane, bool Down)>();
            foreach (var note in chart.Notes)
            {
                if (random.NextDouble() >= skill)
                    continue;
                var off = spread * Math.Sqrt(-2 * Math.Log(1 - random.NextDouble())) * Math.Cos(2 * Math.PI * random.NextDouble());
                keys.Add((note.Start + off, note.Lane, true));
                keys.Add((note.IsHold ? note.End : note.Start + off + 45, note.Lane, false));
            }
            _keys = new Queue<(double, int, bool)>(keys.OrderBy(key => key.At));
        }

        public bool IsDown(int slot) => _down[slot];

        public void Read(List<RhythmKeyEvent> into)
        {
            var now = RhythmAudio.Now;
            var song = _run.SongTime(now);
            if (_run.Phase != RhythmPhase.Playing || double.IsNaN(song))
                return;
            while (_keys.Count > 0 && _keys.Peek().At <= song)
            {
                var (at, lane, down) = _keys.Dequeue();
                _down[lane] = down;
                into.Add(new RhythmKeyEvent(lane, down, now - (song - at) / 1000));
            }
        }
    }
}
