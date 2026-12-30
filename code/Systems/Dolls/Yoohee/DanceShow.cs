using System.Collections;
using Il2CppMenace.Tactical;
using Il2CppMenace.Tactical.Skills;
using Jiangyu.Sdk;
using UnityEngine;

namespace WOMENACE.Code;

// What is seen and heard of a dance in a mission: her effects, the song, and the card that shows it. The
// song plays to its end, through everyone's turns, unless the player skips it or she dances another. The
// effects keep to what the dance gives and take no notice of the song.
//
// With "Always skip" on there is no music. The card then comes up in a small form for a few seconds, so
// the setting can be found and changed in the place it was made.
internal sealed class DanceShow
{
    private const float QuietSeconds = 5f;

    private readonly ModContext _context;
    private readonly DanceEffects _effects;
    private readonly DanceMusic _music;
    private readonly DanceMusicCard _card;
    private RhythmSong _song;
    // When a dance without music is over.
    private float _quietUntil = float.NaN;
    private bool _running;

    internal DanceShow(ModContext context)
    {
        _context = context;
        _effects = new DanceEffects(context);
        _music = new DanceMusic(context);
        _card = new DanceMusicCard(context) { Skipped = End, Played = Play, AlwaysSkipSet = SetAlwaysSkip };
    }

    internal RhythmSong Song => _song;
    internal float Seconds => _music.Seconds;

    // What a dance gives has been given by now, so nothing that goes wrong here undoes it.
    internal void Start(Actor dancer, IEnumerable<Actor> allies, RhythmSong song, SkillTemplate effect, bool guards)
    {
        try
        {
            _song = song;
            _effects.Start(dancer, allies, effect, guards);
            if (PlayerSettingsSystem.DanceMusicSkipped)
                BeQuiet();
            else
                Play();
        }
        catch (Exception ex)
        {
            _context.Log.Warn($"dance: the show did not start: {ex.GetType().Name}: {ex.Message}");
        }
        if (_running)
            return;
        _running = true;
        _context.Coroutines.Start(Run());
    }

    // Ends the song and its card.
    internal void End()
    {
        _song = null;
        _quietUntil = float.NaN;
        _music.Leave();
        _card.Close();
    }

    // The scene took everything with it.
    internal void Forget()
    {
        _song = null;
        _quietUntil = float.NaN;
        _music.Forget();
        _card.Forget();
        _effects.Forget();
    }

    private void Play()
    {
        if (_song == null)
            return;
        _quietUntil = float.NaN;
        _music.Play(_song);
        _card.Open(_song, playing: true);
    }

    private void BeQuiet()
    {
        _music.Leave();
        _quietUntil = Time.unscaledTime + QuietSeconds;
        _card.Open(_song, playing: false);
    }

    private void SetAlwaysSkip(bool skip)
    {
        PlayerSettingsSystem.DanceMusicSkipped = skip;
        if (_song == null)
            return;
        if (skip)
            BeQuiet();
        else if (!_music.Playing)
            Play();
    }

    private IEnumerator Run()
    {
        while (_song != null || _music.Busy || _effects.Busy)
        {
            try
            {
                Tick();
            }
            catch (Exception ex)
            {
                _context.Log.Warn($"dance: the show broke off: {ex.GetType().Name}: {ex.Message}");
                _effects.EndAura();
                _card.Close();
                Forget();
            }
            yield return null;
        }
        _running = false;
    }

    private void Tick()
    {
        _effects.Tick();
        _music.Tick();
        if (_song == null)
            return;
        // A card about to be clicked stays, or the click would land on the map under it.
        var over = float.IsNaN(_quietUntil) ? !_music.Playing : Time.unscaledTime >= _quietUntil && !_card.Hovered;
        if (over)
            End();
        else
            _card.Refresh(_music.Seconds, _music.Length);
    }
}
