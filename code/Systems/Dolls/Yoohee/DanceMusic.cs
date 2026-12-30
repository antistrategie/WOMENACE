using Il2CppMenace.Audio;
using Il2CppStem;
using Jiangyu.Sdk;
using UnityEngine;

namespace WOMENACE.Code;

// Plays the song of a dance over a mission in place of the mission's music, which fades out, waits, and
// goes on from where it was once the song is over.
//
// The mission's music is held by its own sound instance, whose volume and pause are the only things
// touched. Closing the pause menu asks the game for the mission's track again, which starts it, so it is
// looked at every frame while a song is on. When another track is playing than the one that is held, the
// mission is over or something else needs to be heard, and the song makes way for it.
internal sealed class DanceMusic
{
    // The mission's tracks are measured at -19.3 LUFS and the songs are levelled to -14, so a song at this
    // much of a track's volume is as loud as the track.
    private const float ToTrack = 0.543f;
    // The volumes the game gives its missions' tracks, and the one taken when none is playing.
    private const float QuietestTrack = 0.2f, LoudestTrack = 0.4f, UsualTrack = 0.3f;
    private const float FadeSeconds = 0.8f;

    private readonly ModContext _context;
    private AudioSource _source;
    private AudioClip _clip;
    private RhythmSong _song, _next;
    private bool _started, _leaving;
    private float _level;
    private SoundInstance _held;
    private float _heldVolume, _hush;

    internal DanceMusic(ModContext context) => _context = context;

    // How loud the mission's own track is, under the player's master and music volume as the song is.
    private float TrackVolume => _held != null ? Mathf.Clamp(_heldVolume, QuietestTrack, LoudestTrack) : UsualTrack;

    internal bool Busy => _song != null || _next != null || _held != null;
    // Whether a song is on, or about to be.
    internal bool Playing => (_song != null && !_leaving) || _next != null;
    internal float Seconds => _started && _source != null ? _source.time : 0f;
    internal float Length => _next == null && _clip != null ? _clip.length : 0f;

    internal void Play(RhythmSong song)
    {
        _next = song;
        if (_song != null)
            _leaving = true;
    }

    internal void Leave()
    {
        _next = null;
        _leaving = _song != null;
    }

    // Once a frame while Busy.
    internal void Tick()
    {
        if (_song == null && _next != null)
            Begin();
        if (_song != null && !_started)
            StartWhenLoaded();
        var step = Time.unscaledDeltaTime / FadeSeconds;
        if (_started)
        {
            _level = Mathf.MoveTowards(_level, _leaving ? 0f : 1f, step);
            if (_source == null || !_source.isPlaying || (_leaving && _level <= 0f))
                End();
            else
                _source.volume = _song.Volume * ToTrack * TrackVolume * RhythmAudio.PlayerVolume() * _level;
        }
        Hush(step);
    }

    // The scene took the source with it. The game keeps a paused track to resume later, so the one held
    // gets its volume back.
    internal void Forget()
    {
        LetGo();
        _next = null;
        End();
        _source = null;
        _hush = 0f;
    }

    private void Begin()
    {
        (_song, _next, _leaving, _level) = (_next, null, false, 0f);
        _clip = _context.Assets.Load<AudioClip>(RhythmSongs.ClipName(_song));
        if (_clip == null)
        {
            _context.Log.Warn($"dance: {RhythmSongs.ClipName(_song)} is not in the mod bundles");
            End();
        }
    }

    private void StartWhenLoaded()
    {
        if (_leaving || _clip.loadState == AudioDataLoadState.Failed)
        {
            End();
            return;
        }
        if (_clip.loadState == AudioDataLoadState.Unloaded)
            _clip.LoadAudioData();
        if (_clip.loadState != AudioDataLoadState.Loaded)
            return;
        if (_source == null)
        {
            _source = new GameObject("wm-dance-music").AddComponent<AudioSource>();
            _source.playOnAwake = false;
            _source.spatialBlend = 0f;
            _source.priority = 0;
        }
        _source.clip = _clip;
        _source.volume = 0f;
        _source.Play();
        _started = true;
    }

    private void End()
    {
        if (_source != null)
            _source.Stop();
        (_song, _clip, _started, _leaving, _level) = (null, null, false, false, 0f);
    }

    private void Hush(float step)
    {
        _hush = Mathf.MoveTowards(_hush, Playing ? 1f : 0f, step);
        var playing = AudioManager.Get()?.m_CurrentMusicInstance;
        if (_held == null)
        {
            if (playing == null || !Playing)
                return;
            _held = playing;
            _heldVolume = playing.Volume;
        }
        else if (playing != null && playing.Pointer != _held.Pointer)
        {
            LetGo();
            Leave();
            return;
        }
        _held.Volume = _heldVolume * (1f - _hush);
        if (_hush >= 1f)
        {
            if (!_held.Paused)
                _held.Pause();
        }
        else if (_held.Paused)
            _held.UnPause();
        if (_hush <= 0f)
            LetGo();
    }

    private void LetGo()
    {
        if (_held != null)
            _held.Volume = _heldVolume;
        _held = null;
    }
}
