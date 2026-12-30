using Jiangyu.Sdk;
using UnityEngine;

namespace WOMENACE.Code;

internal enum RhythmPhase
{
    Loading,
    Playing,
    // The song is on its way back to where it was paused.
    Returning,
    Paused,
    // Life ran out, and the music is winding down.
    Failing,
    // Every note is judged, and the music is fading.
    Ending,
    Done,
}

// One go at a chart: the song, the clock, the keys and the judge, brought together once a frame.
internal sealed class RhythmRun
{
    // How far back the song goes after a pause.
    internal const double Rewind = 3000;
    // Presses count from a little before the place it was paused, for a note that was due there.
    private const double ReturnSlack = 200;
    private const double Outro = 1200;
    private const double FadeSeconds = 1.2;
    // The most the music is slowed as it winds down.
    private const float WindDown = 0.6f;
    internal const float SoundVolume = 0.5f;

    private readonly ModContext _context;
    private readonly RhythmAudio _audio;
    private readonly IRhythmKeys _keys;
    private readonly AudioClip _clip;
    private readonly AudioClip _sound;
    private readonly double _opening;
    private readonly List<RhythmKeyEvent> _events = new();
    private double _paused;
    private double _fadeFrom;
    private bool _missing;

    internal RhythmSong Song { get; }
    internal RhythmChart Chart { get; }
    internal RhythmJudge Judge { get; }
    // How much later than the sound card the player hears and answers, in milliseconds.
    internal double Offset { get; }
    // How late the player's presses usually are, below nought for early, which they are judged without.
    internal double PressOffset { get; }
    internal RhythmPhase Phase { get; private set; } = RhythmPhase.Loading;
    internal int Pauses { get; private set; }
    // Where the song is as the player hears it, in milliseconds.
    internal double Time { get; private set; }
    // The same in beats, from the song's first.
    internal double Beat => Song.Tempo.BeatAt(Time);
    internal double PausedAt => _paused;
    internal bool Missing => _missing;

    // Lane keys as they go down and up, for the field to light.
    internal event Action<int, bool> KeyChanged;

    // Sound is what a press plays, or null for none.
    internal RhythmRun(ModContext context, RhythmAudio audio, IRhythmKeys keys, RhythmSong song, RhythmChart chart, double offset,
        double pressOffset, double from = 0, AudioClip sound = null)
    {
        _context = context;
        _audio = audio;
        _keys = keys;
        Offset = offset;
        PressOffset = pressOffset;
        _sound = sound;
        Song = song;
        Chart = chart;
        Judge = new RhythmJudge(chart);
        Time = _opening = chart.Opening(from);
        _clip = context.Assets.Load<AudioClip>(RhythmSongs.ClipName(song));
        if (_clip == null)
        {
            context.Log.Warn($"rhythm: clip {RhythmSongs.ClipName(song)} is not in the mod bundles");
            _missing = true;
            Phase = RhythmPhase.Done;
        }
    }

    internal void Tick()
    {
        _events.Clear();
        _keys.Read(_events);
        var now = RhythmAudio.Now;
        switch (Phase)
        {
            case RhythmPhase.Loading:
                if (_clip.loadState == AudioDataLoadState.Failed)
                {
                    _context.Log.Warn($"rhythm: {_clip.name} did not load");
                    _missing = true;
                    Phase = RhythmPhase.Done;
                    return;
                }
                if (!_audio.Load(_clip) || !_audio.Ready)
                    return;
                Start(Time);
                Phase = RhythmPhase.Playing;
                break;
            case RhythmPhase.Paused:
            case RhythmPhase.Done:
                return;
        }

        Time = SongTime(now);
        if (Phase == RhythmPhase.Returning && Time >= _paused - ReturnSlack)
        {
            Judge.Resume(_paused - PressOffset, _keys.IsDown);
            Phase = RhythmPhase.Playing;
        }
        // Keys that go down together make one sound between them.
        if (_sound != null && _events.Any(key => key.Down))
            _audio.Strike(_sound, SoundVolume * PlayerSettingsSystem.RhythmHitVolume / 100f);
        foreach (var key in _events)
        {
            KeyChanged?.Invoke(key.Slot, key.Down);
            if (Phase != RhythmPhase.Playing)
                continue;
            var at = SongTime(key.At) - PressOffset;
            if (key.Down)
                Judge.Press(key.Slot, at);
            else
                Judge.Release(key.Slot, at);
        }

        switch (Phase)
        {
            case RhythmPhase.Playing:
                Judge.Advance(Time - PressOffset);
                if (Judge.Failed)
                    BeginFade(RhythmPhase.Failing, now);
                else if (Judge.Finished && Time > Chart.LastEnd + Outro)
                    BeginFade(RhythmPhase.Ending, now);
                break;
            case RhythmPhase.Failing:
            case RhythmPhase.Ending:
                var gone = Mathf.Clamp01((float)((now - _fadeFrom) / FadeSeconds));
                _audio.Fade(gone, Phase == RhythmPhase.Failing ? WindDown : 0f);
                if (gone >= 1f)
                {
                    _audio.Stop();
                    Phase = RhythmPhase.Done;
                }
                break;
        }
    }

    // Where the song is, as the player hears it, at a moment of the stopwatch.
    internal double SongTime(double stopwatch) => _audio.At(stopwatch) - Offset;

    private void Start(double at) => _audio.Play(_clip, (at + Offset) / 1000, Song.Volume);

    private void BeginFade(RhythmPhase phase, double now)
    {
        _fadeFrom = now;
        Phase = phase;
    }

    internal bool CanPause => Phase is RhythmPhase.Playing or RhythmPhase.Returning;

    internal void Pause()
    {
        if (!CanPause)
            return;
        // Paused again on the way back, the place to come back to is still the first one.
        if (Phase == RhythmPhase.Playing)
            _paused = Math.Max(Time, _opening);
        Pauses++;
        _audio.Stop();
        Time = _paused;
        Phase = RhythmPhase.Paused;
    }

    internal void Resume()
    {
        if (Phase != RhythmPhase.Paused)
            return;
        Time = _paused - Rewind;
        Start(Time);
        Phase = RhythmPhase.Returning;
    }

    internal void Abandon()
    {
        if (Phase == RhythmPhase.Done)
            return;
        _audio.Stop();
        Phase = RhythmPhase.Done;
    }
}
