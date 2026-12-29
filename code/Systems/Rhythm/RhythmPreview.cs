using Jiangyu.Sdk;
using UnityEngine;

namespace WOMENACE.Code;

// Plays a stretch of a song over and over while it is chosen in the list, coming up and going down
// at its ends.
internal sealed class RhythmPreview
{
    private const double Seconds = 24, Up = 0.8, Down = 1.6;
    private const float Loudness = 0.8f;

    private readonly ModContext _context;
    private readonly RhythmAudio _audio;
    private RhythmSong _song;
    private AudioClip _clip;
    private bool _playing;

    internal RhythmPreview(ModContext context, RhythmAudio audio)
    {
        _context = context;
        _audio = audio;
    }

    // Where the song is, in beats.
    internal double Beat => _playing ? _song.Tempo.BeatAt(_audio.At(RhythmAudio.Now)) : double.NaN;

    internal void Play(RhythmSong song)
    {
        if (song == _song)
            return;
        Stop();
        _song = song;
        _clip = _context.Assets.Load<AudioClip>(RhythmSongs.ClipName(song));
        if (_clip != null && _clip.loadState == AudioDataLoadState.Unloaded)
            _clip.LoadAudioData();
    }

    internal void Stop()
    {
        if (_playing)
            _audio.Stop();
        _playing = false;
        _song = null;
        _clip = null;
    }

    internal void Tick()
    {
        if (_clip == null)
            return;
        var at = _playing ? _audio.At(RhythmAudio.Now) / 1000 - _song.Preview / 1000 : Seconds;
        if (at >= Seconds)
        {
            if (!_audio.Ready || _clip.loadState != AudioDataLoadState.Loaded)
                return;
            _audio.Play(_clip, _song.Preview / 1000, _song.Volume * Loudness);
            _playing = true;
            at = 0;
        }
        var level = Math.Clamp(Math.Min(at / Up, (Seconds - at) / Down), 0, 1);
        _audio.Fade(1f - (float)(level * level * (3 - 2 * level)), 0f);
    }
}
