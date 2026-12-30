using System.Collections;
using Il2CppMenace.PlayerSettings;
using Il2CppMenace.UI;
using Jiangyu.Game.Ui;
using Jiangyu.Sdk;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace WOMENACE.Code;

// Takes the player into the rhythm game and out of it again, behind a curtain. What stops the picture for
// a moment is done while the curtain is shut and still: building the game's screens, and starting the
// engine's audio again. A click, Enter, Space or Escape goes on to the opening.
//
// It has the layout for as long as the game is open, and holds the game's key bindings while the curtain
// moves.
internal sealed class RhythmEntrance
{
    // The most of the staging one frame may take, so that a slow frame does not skip any of it.
    private const double LongestStep = 0.05;
    // Frames the curtain has been seen shut for before anything is done behind it.
    private const int ShutFrames = 2;
    // How far into the opening the player can use what is behind the curtain, and how long the game's
    // own sound takes to come back.
    private const double LetThroughAt = 0.45, SoundSeconds = 0.9;

    private static RhythmEntrance _current;

    private readonly ModContext _context;
    private readonly DanceSetlist _setlist;
    private readonly VisualElement _container;
    private readonly RhythmCurtain _curtain;
    private readonly bool _inputFocus;
    private RhythmAudio _audio;
    private RhythmView _view;
    private RhythmStaging _staging;
    private double _last, _soundSince;
    private float? _sound;
    private int _shut;
    private bool _gone;

    internal static RhythmEntrance Current => _current;

    internal static void Enter(ModContext context, DanceSetlist setlist) => Make(context, setlist)?.Draw(entering: true);

    // Opens the game at once, or gives the one that is open.
    internal static RhythmView Open(ModContext context, DanceSetlist setlist)
    {
        Make(context, setlist)?.OpenView();
        return RhythmView.Current;
    }

    // Null when the game is open, or cannot be.
    private static RhythmEntrance Make(ModContext context, DanceSetlist setlist)
    {
        if (_current is { _container.panel: not null })
            return null;
        _current?.Drop();
        var host = UIManager.Get()?.GetLayer(PermanentUILayers.Dialogs);
        var tree = context.Assets.Load<VisualTreeAsset>("rhythm/rhythm");
        if (host == null || tree == null || RhythmSongs.All.Count == 0)
        {
            context.Log.Warn($"rhythm: cannot open. layer {host != null}, layout {tree != null}, songs {RhythmSongs.All.Count}");
            return null;
        }
        try
        {
            return _current = new RhythmEntrance(context, host, tree, setlist);
        }
        catch (Exception ex)
        {
            context.Log.Warn($"rhythm: opening failed: {ex.GetType().Name}: {ex.Message}");
            return null;
        }
    }

    private RhythmEntrance(ModContext context, VisualElement host, VisualTreeAsset tree, DanceSetlist setlist)
    {
        _context = context;
        _setlist = setlist;
        _inputFocus = KeyBinding.IsInputFocused;
        _container = tree.Instantiate();
        UI.Localise(_container);
        _container.pickingMode = PickingMode.Ignore;
        _container.style.position = Position.Absolute;
        _container.style.left = _container.style.top = _container.style.right = _container.style.bottom = 0f;
        Find("wm-rhythm").SetVisible(false);
        _curtain = new RhythmCurtain(context, Find("wm-rhythm-curtain"), () => _staging?.Hurry());
        host.Add(_container);
        _audio = new RhythmAudio();
    }

    private VisualElement Find(string name)
        => UI.Find(_container, UiSelector.Name(name)) ?? throw new InvalidOperationException($"no element {name}");

    // The game takes the audio, and the bindings as they were before the curtain held them.
    private void OpenView()
    {
        KeyBinding.IsInputFocused = _inputFocus;
        var audio = _audio;
        _audio = null;
        _view = RhythmView.Open(_context, Find("wm-rhythm"), audio, _setlist, held: _staging != null, Leave, Left);
        // The curtain opens on what was there before if the game did not.
        if (_view == null && _staging == null)
            Drop();
    }

    internal void Leave()
    {
        if (_view != null && _staging == null)
            Draw(entering: false);
    }

    // The game has shut, behind the curtain or by itself.
    private void Left()
    {
        _view = null;
        if (_staging == null)
            Drop();
    }

    // ---- the curtain ---------------------------------------------------------

    private void Draw(bool entering)
    {
        _staging = new RhythmStaging(entering);
        _shut = 0;
        _last = RhythmAudio.Now;
        if (_view != null)
            _view.Held = true;
        if (_audio != null)
        {
            _audio.MayRestart = false;
            _audio.HoldSound(true);
        }
        _curtain.Begin(_staging);
        _curtain.Show(double.NaN, 0);
        _context.Coroutines.Start(Drive());
    }

    private IEnumerator Drive()
    {
        while (!_gone && Step())
            yield return null;
        // Vanilla goes back when Escape comes up, so a key that is still down is waited for.
        while (!_gone && _view == null && Keyboard.current is { } keyboard && (keyboard.escapeKey.isPressed || keyboard.escapeKey.wasReleasedThisFrame))
        {
            KeyBinding.IsInputFocused = true;
            yield return null;
        }
        if (!_gone && _view == null)
            Drop();
    }

    // One frame of it, and whether there is another. Whatever goes wrong, the curtain does not stay shut.
    private bool Step()
    {
        try
        {
            if (_container.panel == null)
            {
                Drop();
                return false;
            }
            Move();
            if (_staging.Now != RhythmStaging.Part.Done)
                return true;
            _staging = null;
            _curtain.End();
            if (_view != null)
                _view.Held = false;
            return false;
        }
        catch (Exception ex)
        {
            _context.Log.Warn($"rhythm: the curtain failed: {ex}");
            Drop();
            return false;
        }
    }

    private void Move()
    {
        KeyBinding.IsInputFocused = true;
        var now = RhythmAudio.Now;
        _staging.Tick(Math.Min(now - _last, LongestStep));
        _last = now;
        _audio?.Sample();
        if (Keyboard.current is { } keyboard && (keyboard.enterKey.wasPressedThisFrame || keyboard.spaceKey.wasPressedThisFrame || keyboard.escapeKey.wasPressedThisFrame))
            _staging.Hurry();
        if (_view != null && !_staging.Entering)
            _view.Audio.Level = 1f - (float)RhythmStaging.Smooth(_staging.Seconds / RhythmStaging.CloseSeconds);
        if (_staging.Now == RhythmStaging.Part.Shut && ++_shut > ShutFrames)
        {
            Change();
            _staging.Changed();
            _last = RhythmAudio.Now;
        }
        if (_sound is { } loud)
            AudioListener.volume = loud * (float)RhythmStaging.Smooth((now - _soundSince) / SoundSeconds);
        if (_view != null && _staging.Now == RhythmStaging.Part.Opening && _staging.Seconds > LetThroughAt)
        {
            _view.Held = false;
            _curtain.LetThrough();
        }
        _curtain.Show(_view?.Beat ?? double.NaN, _view?.Bpm ?? 0);
    }

    // Behind the shut curtain: puts the game there, or takes it away and brings the game's own sound back
    // from silence.
    private void Change()
    {
        if (_staging.Entering)
        {
            _audio.MayRestart = true;
            _audio.Sample();
            OpenView();
            return;
        }
        _view.Close();
        _sound = AudioListener.volume;
        _soundSince = RhythmAudio.Now;
        AudioListener.volume = 0f;
    }

    // Takes all of it down at once, wherever it is.
    internal void Drop()
    {
        if (_gone)
            return;
        _gone = true;
        if (_current == this)
            _current = null;
        _staging = null;
        _view?.Close();
        _audio?.Dispose();
        _audio = null;
        if (_sound is { } loud)
            AudioListener.volume = loud;
        KeyBinding.IsInputFocused = _inputFocus;
        _container.RemoveFromHierarchy();
    }
}
