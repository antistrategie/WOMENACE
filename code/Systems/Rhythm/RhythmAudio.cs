using System.Diagnostics;
using Il2CppMenace.PlayerSettings;
using UnityEngine;

namespace WOMENACE.Code;

// Plays one clip against the song clock and says where in it the sound card is at any moment. The
// clip is scheduled on the audio clock instead of played at once, so where it starts is known to the
// sample, and everything else in the game is silent while it holds the sound.
//
// The source plays outside the game's mixer. The listener's volume is what silences the rest, and a
// source in the mixer goes silent with it even when it is told to ignore the listener. The player's
// volume settings, which the mixer would apply, are applied here by hand.
internal sealed class RhythmAudio : IDisposable
{
    // How long before a clip starts it is scheduled, for the sound card to have it ready.
    private const double Lead = 0.12;
    // How long the clock is read before it is trusted, long enough to have caught a step.
    private const double Warmup = 0.4;
    private const float MuteSeconds = 0.25f;
    private const int SystemLatency = 20;
    private const int NoteVoices = 4;

    private RhythmAudioClock _clock = new();
    private double _settled = double.NaN;
    private readonly float _listenerVolume;
    private GameObject _host;
    private AudioSource _source;
    private AudioSource _ticks;
    private readonly AudioSource[] _notes = new AudioSource[NoteVoices];
    private int _nextNote;
    private double _zero = double.NaN;
    private double _holdSince = double.NaN;
    private float _volume = 1f;

    internal static double Now => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;

    internal bool Ready => Now - _settled > Warmup;
    // Whether the engine's audio has been started again, which drops what was loaded before.
    internal bool Settled => !double.IsNaN(_settled);
    internal AudioSource Source => _source;

    // Whether the engine's audio may be started again yet, which stops the picture for a moment.
    internal bool MayRestart { get; set; } = true;
    // How loud the clip is as a share of itself, for it to go down as the game is left.
    internal float Level { get; set; } = 1f;

    internal RhythmAudio()
    {
        _listenerVolume = AudioListener.volume;
        _host = new GameObject("wm-rhythm-audio");
        UnityEngine.Object.DontDestroyOnLoad(_host);
        _source = AddSource();
        _ticks = AddSource();
        for (var i = 0; i < _notes.Length; i++)
            _notes[i] = AddSource();
    }

    private AudioSource AddSource()
    {
        var source = _host.AddComponent<AudioSource>();
        source.playOnAwake = false;
        source.loop = false;
        source.spatialBlend = 0f;
        source.priority = 0;
        source.ignoreListenerVolume = true;
        source.bypassListenerEffects = true;
        return source;
    }

    // Whether a clip can be played, which it is loaded for. Starting the engine's audio again drops what
    // was loaded, so nothing is loaded until that has been done, and this asks again if it has to.
    internal bool Load(AudioClip clip)
    {
        if (!Settled)
            return false;
        if (clip.loadState == AudioDataLoadState.Unloaded)
            clip.LoadAudioData();
        return clip.loadState == AudioDataLoadState.Loaded;
    }

    // The sound of a button. The game's own is silent with everything else.
    internal void Tick(AudioClip clip, float volume = 1f)
    {
        if (clip == null || _ticks == null)
            return;
        _ticks.clip = clip;
        _ticks.volume = volume * Gain(IntPlayerSetting.AudioMasterVolume);
        _ticks.Play();
    }

    // The player's own master and music volume, as the game's mixer would apply them.
    internal static float PlayerVolume()
        => Gain(IntPlayerSetting.AudioMasterVolume) * Gain(IntPlayerSetting.AudioMusicVolume);

    private static float Gain(IntPlayerSetting setting)
        => Mathf.Pow(10f, IntPlayerSettingTemplate.PercentageToDecibel(setting.Get()) / 20f);

    // The rhythm game's own setting for its music, over the player's volume.
    private static float MusicVolume => PlayerSettingsSystem.RhythmMusicVolume / 100f;

    // The same for the sound of a key, which is half as loud as it was recorded at the most.
    private static float HitVolume => 0.5f * PlayerSettingsSystem.RhythmHitVolume / 100f;

    // Once a frame for as long as the game is open.
    internal void Sample()
    {
        _clock.Sample(Now, AudioSettings.dspTime);
        if (double.IsNaN(_holdSince))
            return;
        var quiet = Mathf.Clamp01((float)(Now - _holdSince) / MuteSeconds);
        AudioListener.volume = _listenerVolume * (1f - quiet);
        if (quiet < 1f || !MayRestart || Settled)
            return;
        // Shortening the buffer stops every sound for a moment, which is only heard if it is done sooner.
        // The audio clock is another one after it.
        RhythmBuffer.Shorten();
        _clock = new RhythmAudioClock();
        _settled = Now;
    }

    // Silences the rest of the game, or gives it its volume back.
    internal void HoldSound(bool hold)
    {
        if (hold == !double.IsNaN(_holdSince))
            return;
        _holdSince = hold ? Now : double.NaN;
        if (!hold)
            AudioListener.volume = _listenerVolume;
    }

    // Starts the clip at a place in its song, in seconds. A place before its start is silence first. Begins is
    // where in the song the clip itself begins, for one that is only a stretch of it.
    internal void Play(AudioClip clip, double from, float volume, double begins = 0)
    {
        Stop();
        _clock.Settle();
        _source.clip = clip;
        _source.pitch = 1f;
        _volume = volume * PlayerVolume();
        _source.volume = _volume * MusicVolume * Level;
        _source.timeSamples = from > begins ? (int)Math.Round((from - begins) * clip.frequency) : 0;
        var start = Math.Max(AudioSettings.dspTime, _clock.At(Now)) + Lead;
        _source.PlayScheduled(start - Math.Min(0, from - begins));
        _zero = start - from;
    }

    // The sound of a key, at once. Each has a voice of its own, so a fast run does not cut itself short.
    internal void Strike(AudioClip sound)
    {
        var source = _notes[_nextNote++ % NoteVoices];
        source.clip = sound;
        source.volume = HitVolume * PlayerVolume();
        source.Play();
    }

    // Turns the clip down as it winds up, from 0 to 1, slowing it as well when it has failed.
    internal void Fade(float gone, float slow)
    {
        _source.volume = _volume * MusicVolume * Level * (1f - gone);
        _source.pitch = 1f - slow * gone;
    }

    internal void Stop()
    {
        _zero = double.NaN;
        if (_source != null)
            _source.Stop();
    }

    // Where the clip is at a moment of the stopwatch, in milliseconds.
    internal double At(double stopwatch) => (_clock.At(stopwatch) - _zero) * 1000;

    // The time from a sound being mixed to it being heard, as a guess until the player has set an
    // offset: the buffers Unity keeps between the two, and what the system adds after them. The
    // system's part was about 40 ms through Proton, and is less on Windows.
    internal static int GuessedLatency()
    {
        AudioSettings.GetDSPBufferSize(out var length, out var count);
        var rate = AudioSettings.outputSampleRate;
        return rate <= 0 ? 0 : (int)Math.Round(1000.0 * length * count / rate) + SystemLatency;
    }

    public void Dispose()
    {
        Stop();
        if (_host != null)
            UnityEngine.Object.Destroy(_host);
        // The game's sounds are started again before they can be heard.
        RhythmBuffer.Restore();
        HoldSound(false);
        _host = null;
        _source = _ticks = null;
        Array.Clear(_notes);
    }
}
