using Jiangyu.Sdk;

namespace WOMENACE.Code;

// Plays a stretch of a song over and over while it is chosen in the list, coming up and going down
// at its ends.
internal sealed class RhythmPreview
{
    private const double Seconds = 24, Up = 0.8, Down = 1.6;
    private const float Loudness = 0.8f;
    // One of the player's own songs is only loaded once the player has stopped on it, in seconds.
    private const double Settle = 0.25;

    private readonly ModContext _context;
    private readonly RhythmAudio _audio;
    private RhythmSong _song;
    private RhythmMusic _music;
    private double _since;
    private bool _playing;

    internal RhythmPreview(ModContext context, RhythmAudio audio)
    {
        _context = context;
        _audio = audio;
    }

    // Where the song is as it leaves the sound card, in milliseconds and in beats, and NaN when nothing plays.
    internal double Time => _playing ? _audio.At(RhythmAudio.Now) : double.NaN;
    internal double Beat => _playing ? _song.Tempo.BeatAt(Time) : double.NaN;
    // How far the sound is up at the ends of the stretch, 0 to 1.
    internal double Level { get; private set; }

    internal void Play(RhythmSong song)
    {
        // The maps of one song have the same music, which goes on from one to the next.
        if (_music != null && RhythmMusic.Same(song, _song))
        {
            _song = song;
            return;
        }
        Stop();
        _song = song;
        _since = RhythmAudio.Now;
    }

    internal void Stop()
    {
        if (_playing)
            _audio.Stop();
        _playing = false;
        _song = null;
        _music?.Dispose();
        _music = null;
    }

    internal void Tick()
    {
        if (_song == null || _song.Map != null && RhythmAudio.Now - _since < Settle)
            return;
        _music ??= new RhythmMusic(_context, _song, Seconds);
        if (_music.Missing)
            return;
        var at = _playing ? _audio.At(RhythmAudio.Now) / 1000 - _music.From : Seconds;
        if (at >= Seconds)
        {
            if (!_music.Ready(_audio) || !_audio.Ready)
                return;
            _audio.Play(_music.Clip, _music.From, _song.Volume * Loudness, _music.Begins);
            _playing = true;
            at = 0;
        }
        Level = RhythmStaging.Smooth(Math.Min(at / Up, (Seconds - at) / Down));
        _audio.Fade(1f - (float)Level, 0f);
    }
}
