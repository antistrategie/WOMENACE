using System.Collections;
using System.IO;
using Il2CppMenace.PlayerSettings;
using Il2CppMenace.Strategy;
using Il2CppMenace.UI;
using Jiangyu.Game.Ui;
using Jiangyu.Sdk;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace WOMENACE.Code;

// The rhythm game's screens, laid over whatever the game is showing: the songs, how to play and
// how it is scored, the settings, the play itself with its pause, and how it went. The layout is rhythm/rhythm.
//
// While it is open it holds three things of the game's: its key bindings, its sound and, during a
// song, the cursor. Close gives them all back, and every way out goes through it. RhythmEntrance opens
// it and takes the player out of it.
internal sealed class RhythmView
{
    private const float SlowestNotes = 1f, FastestNotes = 12f, SpeedStep = 0.1f;
    private const int OffsetStep = 1;
    // A step button that is held down goes on by itself, in milliseconds.
    private const long RepeatAfter = 350, RepeatEvery = 45;
    // The least time between two sounds of the buttons, in seconds.
    private const double ClickEvery = 0.12;
    private const int PlayFrameRate = 240;
    // How long the song's name is up before the lanes come on.
    private const double IntroSeconds = 1.6;
    // The combo that brings the stage's lamps all the way up.
    private const double FullHeat = 120;
    private const float ClickVolume = 0.5f, ConeVolume = 0.35f;
    private const int VolumeStep = 5, LoudestMusic = 150, LoudestHits = 200;
    private static readonly string[] HitSounds = { "click", "clap", "tick", "rim" };

    private static RhythmView _open;

    private readonly ModContext _context;
    private readonly RhythmAudio _audio;
    private readonly VisualElement _root;
    private readonly Action _leave, _left;
    private readonly RhythmBackdrop _backdrop;
    private readonly RhythmPreview _preview;
    private readonly RhythmSongList _songs;
    // The player's own songs, in the dances' place while their tab is up.
    private readonly OsuList _maps;
    private readonly AudioClip _click;
    private readonly Dictionary<string, AudioClip> _hits = new(StringComparer.Ordinal);
    private readonly RhythmScores _scores;
    // Null when there is no Yoohee to choose one for.
    private readonly DanceSetlist _dances;
    private readonly RhythmSetlist _setlist;
    private readonly Dictionary<string, VisualElement> _screens = new(StringComparer.Ordinal);
    // The buttons the arrow keys go between on a screen, and what each does.
    private readonly Dictionary<string, List<(Button Button, Action Act)>> _menus = new(StringComparer.Ordinal);
    private readonly Button[] _keyButtons = new Button[RhythmChart.Lanes];
    private readonly bool _inputFocus;
    private readonly bool _cursor;
    private RhythmInput _input;
    private RhythmRun _run;
    private RhythmMusic _music;
    private RhythmField _field;
    private RhythmResult _result;
    private RhythmHowTo _howTo;
    private RhythmTiming _timing;
    private RhythmSample _sample;
    private Func<RhythmChart, RhythmRun, IRhythmKeys> _player;
    private string _screen;
    private readonly RhythmRepeat _down = new(), _across = new();
    private int _listening = -1, _menuAt;
    private double _introUntil = double.NaN, _clicked, _struck;
    private bool _closed, _escapeTaken, _soundsLoaded;
    // Whether the run is the player's own and goes the whole way, and so may be their best.
    private bool _counts = true;
    private (int VSync, int Target)? _frames;

    internal static RhythmView Current => _open;
    internal RhythmRun Run => _run;
    internal RhythmAudio Audio => _audio;
    internal RhythmInput Input => _input;
    internal string Screen => _screen;
    internal VisualElement Root => _root;
    internal RhythmBackdrop Backdrop => _backdrop;

    // Whether the curtain is still in front of it, and what the player presses is not for it.
    internal bool Held { get; set; }
    // Where the song that plays in the list is, in beats, and NaN when none does.
    internal double Beat => _preview.Beat;
    internal double Bpm => Shown.Tempo.Bpm;
    // The chosen song, which is none while the player has no songs of their own to choose.
    private RhythmSong Song => _maps is { Visible: true } ? _maps.Song : _songs.Song;
    // The song whose colours and notes are shown, which there always is.
    private RhythmSong Shown => Song ?? _songs.Song;
    internal OsuList Maps => _maps;

    // Opens the game in its place in the layout. It takes the audio, and shuts that as well if it cannot
    // open. Leave is asked for when the player wants to go, and left is called once it is shut.
    internal static RhythmView Open(ModContext context, VisualElement root, RhythmAudio audio, DanceSetlist setlist, bool held, Action leave, Action left)
    {
        RhythmView view = null;
        try
        {
            view = new RhythmView(context, root, audio, setlist, leave, left) { Held = held };
            _open = view;
            context.Coroutines.Start(view.Drive());
        }
        catch (Exception ex)
        {
            context.Log.Warn($"rhythm: opening failed: {ex.GetType().Name}: {ex.Message}");
            if (view != null)
                view.Close();
            else
                audio.Dispose();
        }
        return _open;
    }

    private RhythmView(ModContext context, VisualElement root, RhythmAudio audio, DanceSetlist setlist, Action leave, Action left)
    {
        _context = context;
        _audio = audio;
        _root = root;
        _leave = leave;
        _left = left;
        _inputFocus = KeyBinding.IsInputFocused;
        _cursor = UnityEngine.Cursor.visible;
        _click = context.Assets.Load<AudioClip>("rhythm__tick");
        foreach (var name in HitSounds)
        {
            _hits[name] = context.Assets.Load<AudioClip>("rhythm__hit_" + name);
            if (_hits[name] == null)
                context.Log.Warn($"rhythm: clip rhythm__hit_{name} is not in the mod bundles");
        }
        _scores = RhythmScores.Player;
        if (_scores.SetAside is { } aside)
            context.Log.Warn($"rhythm: the scores were not as the game wrote them, and were put in {aside}");
        _dances = setlist;
        foreach (var name in new[] { "songs", "scores", "howto", "timing", "scoring", "settings", "stage", "pause", "failed", "result" })
            _screens[name] = Find("wm-rhythm-" + name);
        _backdrop = new RhythmBackdrop(context, _root);
        _preview = new RhythmPreview(context, audio);
        _songs = new RhythmSongList(context, Find("wm-rhythm-list"), _scores, setlist, SongChanged, SetlistChanged);
        RhythmMusic.Sweep();
        _maps = new OsuList(context, name => Find("wm-rhythm-" + name), _scores, SongChanged);
        if (setlist != null)
            _setlist = new RhythmSetlist(context, _root, setlist, _songs, _songs.Pick, SetlistChanged);
        Bind();
        ShowSongs();
        if (!PlayerSettingsSystem.RhythmHowToSeen)
            ShowHowTo();
        _root.SetVisible(true);
        _audio.HoldSound(true);
    }

    private VisualElement Find(string name)
        => UI.Find(_root, UiSelector.Name(name)) ?? throw new InvalidOperationException($"no element {name}");

    // Another song or map has been chosen, or there is none any more.
    private void SongChanged()
    {
        if (_screen != "songs")
            return;
        Click();
        _preview.Play(Song);
        _setlist?.Refresh();
        ShowPlayable();
    }

    private void SetlistChanged()
    {
        Click();
        _songs.Refresh();
        _setlist?.Refresh();
    }

    private Label Text(string name) => Find(name).Cast<Label>();

    private void Click()
    {
        if (RhythmAudio.Now - _clicked < ClickEvery)
            return;
        _clicked = RhythmAudio.Now;
        _audio.Tick(_click, ClickVolume);
    }

    // The chosen sound of a hit, or null when it is off.
    private AudioClip HitSound => _hits.GetValueOrDefault(PlayerSettingsSystem.RhythmHitSound);

    // Lets the player hear the hit sound as they set it.
    private void TryHit()
    {
        if (HitSound is not { } sound || RhythmAudio.Now - _struck < ClickEvery)
            return;
        _struck = RhythmAudio.Now;
        _audio.Strike(sound);
    }

    private void OnClick(string name, string text, Action act, bool quiet = false)
        => Wire(Find("wm-rhythm-" + name).Cast<Button>(), text, act, quiet);

    // A button that took the keyboard would answer to Space and Enter in the middle of a song.
    // A quiet one makes a sound of its own.
    private Button Wire(Button button, string text, Action act, bool quiet = false)
    {
        button.focusable = false;
        if (text != null)
            button.text = text;
        button.clickable.clicked += (Action)(() =>
        {
            if (!quiet)
                Click();
            act();
        });
        return button;
    }

    // A button that takes a step, and goes on taking them while it is held.
    private void OnHold(string name, Action act, bool quiet = false)
    {
        var button = Find("wm-rhythm-" + name).Cast<Button>();
        button.clickable = new Clickable((Action)(() => { }), RepeatAfter, RepeatEvery);
        Wire(button, null, act, quiet);
    }

    // A screen's buttons, which the arrow keys and Enter work as well.
    private void Menu(string screen, params (string Name, string Text, Action Act)[] buttons)
    {
        var menu = _menus[screen] = new List<(Button, Action)>();
        foreach (var (name, text, act) in buttons)
            menu.Add((Wire(Find($"wm-rhythm-{screen}-{name}").Cast<Button>(), text, act), act));
    }

    private void Bind()
    {
        var close = Locale.Text("WOMENACE::ui/rhythm/close", "Close");
        var back = Locale.Text("WOMENACE::ui/rhythm/back", "Back");
        var settings = Locale.Text("WOMENACE::ui/rhythm/settings", "Settings");
        var songs = Locale.Text("WOMENACE::ui/rhythm/songs", "Song list");
        var retry = Locale.Text("WOMENACE::ui/rhythm/retry", "Retry");
        var next = Locale.Text("WOMENACE::ui/rhythm/next", "Next");
        OnClick("close", close, _leave);
        OnClick("tab-dances", Locale.Text("WOMENACE::ui/rhythm/dances", "Dances"), () => ShowTab(maps: false));
        OnClick("tab-maps", Locale.Text("WOMENACE::ui/rhythm/osu_maps", "osu! maps"), () => ShowTab(maps: true));
        var folder = Locale.Text("WOMENACE::ui/rhythm/open_folder", "Open folder");
        OnClick("folder-open", folder, () => _maps.OpenFolder());
        OnClick("maps-open", folder, () => _maps.OpenFolder());
        var rescan = Locale.Text("WOMENACE::ui/rhythm/rescan_folder", "Rescan folder");
        OnClick("folder-rescan", rescan, () => _maps.Rescan());
        OnClick("maps-rescan", rescan, () => _maps.Rescan());
        OnClick("play", Locale.Text("WOMENACE::ui/rhythm/play", "Play"), PlayChosen);
        OnClick("scores-open", Locale.Text("WOMENACE::ui/rhythm/scores", "Scores"), ShowScores);
        OnClick("howto-open", Locale.Text("WOMENACE::ui/rhythm/howto", "How to play"), ShowHowTo);
        OnClick("settings-open", settings, ShowSettings);
        OnClick("settings-back", back, ShowSongs);
        OnHold("speed-less", () => ChangeSpeed(-SpeedStep));
        OnHold("speed-more", () => ChangeSpeed(SpeedStep));
        OnHold("offset-less", () => ChangeMusicOffset(-OffsetStep));
        OnHold("offset-more", () => ChangeMusicOffset(OffsetStep));
        OnHold("press-less", () => ChangePressOffset(-OffsetStep));
        OnHold("press-more", () => ChangePressOffset(OffsetStep));
        OnHold("music-less", () => ChangeMusicVolume(-VolumeStep));
        OnHold("music-more", () => ChangeMusicVolume(VolumeStep));
        OnClick("sound-off", Locale.Text("WOMENACE::ui/rhythm/off", "Off"), () => ChangeHitSound("off"));
        OnClick("sound-click", Locale.Text("WOMENACE::ui/rhythm/click", "Click"), () => ChangeHitSound("click"), quiet: true);
        OnClick("sound-clap", Locale.Text("WOMENACE::ui/rhythm/clap", "Clap"), () => ChangeHitSound("clap"), quiet: true);
        OnClick("sound-tick", Locale.Text("WOMENACE::ui/rhythm/tick", "Tick"), () => ChangeHitSound("tick"), quiet: true);
        OnClick("sound-rim", Locale.Text("WOMENACE::ui/rhythm/rim", "Rim"), () => ChangeHitSound("rim"), quiet: true);
        OnHold("hits-less", () => ChangeHitVolume(-VolumeStep), quiet: true);
        OnHold("hits-more", () => ChangeHitVolume(VolumeStep), quiet: true);
        OnClick("screen-off", Locale.Text("WOMENACE::ui/rhythm/off", "Off"), () => ShowStageScreen(false));
        OnClick("screen-on", Locale.Text("WOMENACE::ui/rhythm/on", "On"), () => ShowStageScreen(true));
        OnClick("keys-reset", Locale.Text("WOMENACE::ui/rhythm/reset", "Reset"), () =>
        {
            PlayerSettingsSystem.RhythmKeys = PlayerSettingsSystem.RhythmKeysDefault;
            ShowSettings();
            ShowSample();
        });
        OnClick("result-offset", null, TakeOffset);
        OnClick("result-speed", null, TakeSpeed);
        Menu("scores",
            ("back", back, ShowSongs));
        Menu("howto",
            ("close", close, ShowSongs),
            ("next", next, ShowTiming));
        Menu("timing",
            ("back", back, ShowHowTo),
            ("next", next, ShowScoring));
        Menu("scoring",
            ("back", back, ShowTiming),
            ("close", close, ShowSongs));
        Menu("pause",
            ("resume", Locale.Text("WOMENACE::ui/rhythm/resume", "Resume"), Resume),
            ("again", Locale.Text("WOMENACE::ui/rhythm/restart", "Restart"), () => Play()),
            ("leave", songs, ShowSongs));
        Menu("failed",
            ("again", retry, () => Play()),
            ("leave", songs, ShowSongs));
        Menu("result",
            ("leave", Locale.Text("WOMENACE::ui/rhythm/continue", "Continue"), ShowSongs),
            ("again", retry, () => Play()));
        for (var i = 0; i < _keyButtons.Length; i++)
        {
            var lane = i;
            var button = new Button();
            button.AddToClassList("wm-rhythm-button");
            button.AddToClassList("wm-rhythm-key-button");
            _keyButtons[i] = Wire(button, "", () => { _listening = lane; ShowKeys(); });
            Find("wm-rhythm-keys").Add(button);
        }
    }

    private void Show(string screen)
    {
        _screen = screen;
        foreach (var (name, element) in _screens)
            element.SetVisible(name == screen || name == "stage" && screen == "pause");
        _backdrop.Show(screen switch
        {
            "stage" or "pause" => RhythmScene.Stage,
            "failed" => RhythmScene.Failed,
            "result" => RhythmScene.Result,
            _ => RhythmScene.Backstage,
        }, figure: screen is not ("settings" or "scores"));
        _listening = -1;
        _down.Rest();
        _across.Rest();
        PointAt(0);
        UnityEngine.Cursor.visible = screen != "stage";
    }

    private void PointAt(int index)
    {
        if (!_menus.TryGetValue(_screen, out var menu))
            return;
        _menuAt = Math.Clamp(index, 0, menu.Count - 1);
        for (var i = 0; i < menu.Count; i++)
            menu[i].Button.EnableInClassList("wm-rhythm-button--at", i == _menuAt);
    }

    // The keyboard is read once a frame, so a song runs at a high frame rate for the presses to be
    // timed by. The player's own frame settings come back afterwards.
    private void HoldFrameRate(bool hold)
    {
        if (hold == _frames.HasValue)
            return;
        if (hold)
        {
            _frames = (QualitySettings.vSyncCount, Application.targetFrameRate);
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = PlayFrameRate;
            return;
        }
        (QualitySettings.vSyncCount, Application.targetFrameRate) = _frames.Value;
        _frames = null;
    }

    // Leaves whatever is playing.
    private void StopPlaying()
    {
        _run?.Abandon();
        _run = null;
        _field = null;
        _result = null;
        _introUntil = double.NaN;
        _input?.Dispose();
        _input = null;
        HoldFrameRate(false);
    }

    // ---- songs ---------------------------------------------------------------

    private void ShowSongs()
    {
        // The next song's title comes up on an empty stage.
        _field?.Raise(false);
        _backdrop.ShowDancers(false);
        StopPlaying();
        DropMusic();
        Show("songs");
        ShowTab(_maps.Visible);
    }

    // The dances, or the player's own songs. The setlist is of the dances, and the folder has its place.
    internal void ShowTab(bool maps)
    {
        _maps.Show(maps);
        Find("wm-rhythm-tab-dances").EnableInClassList("wm-rhythm-button--at", !maps);
        Find("wm-rhythm-tab-maps").EnableInClassList("wm-rhythm-button--at", maps);
        Find("wm-rhythm-list").SetVisible(!maps);
        Find("wm-rhythm-dances-hint").SetVisible(!maps);
        Find("wm-rhythm-maps-hint").SetVisible(maps);
        Find("wm-rhythm-setlist").SetVisible(!maps && _dances != null);
        Find("wm-rhythm-setlist-hint").SetVisible(!maps && _dances != null);
        Find("wm-rhythm-scores-open").SetVisible(!maps);
        ShowUnlocks();
        _preview.Play(Song);
    }

    // The songs again, after something that may have unlocked one.
    internal void ShowUnlocks()
    {
        _songs.Refresh();
        _maps.Refresh();
        _setlist?.Refresh();
        ShowPlayable();
    }

    // A locked song can be looked at and heard, but not played.
    private bool Playable => Song is { } song && _scores.Unlocked(song);

    private void ShowPlayable() => Find("wm-rhythm-play").SetEnabled(Playable);

    internal void ShowScores()
    {
        Show("scores");
        RhythmScoreboard.Draw(_context, name => Find("wm-rhythm-scores-" + name), _scores);
    }

    // ---- how to play ---------------------------------------------------------

    // It comes up by itself the first time the game is opened.
    internal void ShowHowTo()
    {
        PlayerSettingsSystem.RhythmHowToSeen = true;
        Show("howto");
        PointAt(1);
        _howTo = new RhythmHowTo(Find("wm-rhythm-howto-notes"), Find("wm-rhythm-howto-holds"), Find("wm-rhythm-howto-meters"), KeyNames(), _backdrop.Sheet);
    }

    // Its second page: the hands, the timing bar and headphones that play late.
    internal void ShowTiming()
    {
        Show("timing");
        PointAt(1);
        _timing = new RhythmTiming(Find("wm-rhythm-timing-hands"), Find("wm-rhythm-timing-presses"), Find("wm-rhythm-timing-music"), KeyNames());
    }

    // Its third page: how a run is scored and what the score is for.
    internal void ShowScoring()
    {
        Show("scoring");
        PointAt(1);
        RhythmScoring.DrawGrades(Find("wm-rhythm-scoring-grades"));
        RhythmScoring.DrawStrength(Find("wm-rhythm-scoring-strength"));
        RhythmScoring.DrawDances(Find("wm-rhythm-scoring-dances"));
        Text("wm-rhythm-scoring-dances-say").text = RhythmScoring.DancesSay();
    }

    // ---- settings ------------------------------------------------------------

    // Where the notes are against the music, which has nothing to do with how the player presses. If it
    // followed their presses, someone who plays by eye would be the same few milliseconds out after each
    // change, and the notes would go further from the music every time. The press offset is for that.
    private static int MusicOffset => PlayerSettingsSystem.RhythmMusicOffset ?? RhythmAudio.GuessedLatency();

    private static Key[] Keys()
    {
        var keys = PlayerSettingsSystem.RhythmKeys.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(name => Enum.TryParse<Key>(name, ignoreCase: true, out var key) ? key : Key.None).ToArray();
        return keys.Length == RhythmChart.Lanes && keys.All(key => key != Key.None) && keys.Distinct().Count() == keys.Length
            ? keys : new[] { Key.D, Key.F, Key.J, Key.K };
    }

    private static string[] KeyNames() => Keys().Select(VanillaBinds.Label).ToArray();

    internal void ShowSettings()
    {
        StopPlaying();
        if (_screen != "settings")
            ShowSample();
        Show("settings");
        Text("wm-rhythm-speed").text = Speed(PlayerSettingsSystem.RhythmSpeed);
        Text("wm-rhythm-offset").text = Milliseconds(MusicOffset);
        Text("wm-rhythm-press").text = Milliseconds(PlayerSettingsSystem.RhythmPressOffset);
        Text("wm-rhythm-music").text = Percent(PlayerSettingsSystem.RhythmMusicVolume);
        Text("wm-rhythm-hits-volume").text = Percent(PlayerSettingsSystem.RhythmHitVolume);
        foreach (var name in HitSounds)
            Find("wm-rhythm-sound-" + name).EnableInClassList("wm-rhythm-button--at", PlayerSettingsSystem.RhythmHitSound == name);
        Find("wm-rhythm-sound-off").EnableInClassList("wm-rhythm-button--at", HitSound == null);
        Find("wm-rhythm-screen-off").EnableInClassList("wm-rhythm-button--at", !PlayerSettingsSystem.RhythmStageScreen);
        Find("wm-rhythm-screen-on").EnableInClassList("wm-rhythm-button--at", PlayerSettingsSystem.RhythmStageScreen);
        ShowKeys();
    }

    private void ShowSample() => _sample = new RhythmSample(Find("wm-rhythm-sample"), Shown.Chart, KeyNames(), _backdrop.Sheet);

    private void ShowStageScreen(bool show)
    {
        PlayerSettingsSystem.RhythmStageScreen = show;
        ShowSettings();
    }

    private void ShowKeys()
    {
        var keys = Keys();
        for (var i = 0; i < keys.Length; i++)
        {
            _keyButtons[i].text = i == _listening ? "..." : VanillaBinds.Label(keys[i]);
            _keyButtons[i].EnableInClassList("wm-rhythm-button--at", i == _listening);
        }
        Text("wm-rhythm-settings-note").text = _listening >= 0 ? Locale.Text("WOMENACE::ui/rhythm/press_key", "Press a key, or Escape to cancel.") : "";
    }

    private void ChangeSpeed(float by)
    {
        var speed = Mathf.Round((PlayerSettingsSystem.RhythmSpeed + by) / SpeedStep) * SpeedStep;
        PlayerSettingsSystem.RhythmSpeed = Mathf.Clamp(speed, SlowestNotes, FastestNotes);
        ShowSettings();
    }

    private void ChangeMusicOffset(int by)
    {
        PlayerSettingsSystem.RhythmMusicOffset = Math.Clamp(MusicOffset + by, -RhythmJudge.OffsetReach, RhythmJudge.OffsetReach);
        ShowSettings();
    }

    private void ChangePressOffset(int by)
    {
        PlayerSettingsSystem.RhythmPressOffset = Math.Clamp(PlayerSettingsSystem.RhythmPressOffset + by, -RhythmJudge.OffsetReach, RhythmJudge.OffsetReach);
        ShowSettings();
    }

    internal static string Milliseconds(int time) => Locale.Format("WOMENACE::ui/rhythm/milliseconds", "{0} ms", time);

    private static string Percent(int volume) => Locale.Format("WOMENACE::ui/rhythm/percent", "{0}%", volume);

    private void ChangeMusicVolume(int by)
    {
        PlayerSettingsSystem.RhythmMusicVolume = Math.Clamp(PlayerSettingsSystem.RhythmMusicVolume + by, 0, LoudestMusic);
        ShowSettings();
    }

    private void ChangeHitSound(string name)
    {
        PlayerSettingsSystem.RhythmHitSound = name;
        ShowSettings();
        TryHit();
    }

    private void ChangeHitVolume(int by)
    {
        PlayerSettingsSystem.RhythmHitVolume = Math.Clamp(PlayerSettingsSystem.RhythmHitVolume + by, 0, LoudestHits);
        ShowSettings();
        TryHit();
    }

    private void Rebind(Keyboard keyboard)
    {
        foreach (var control in keyboard.allKeys)
        {
            if (control == null || !control.wasPressedThisFrame || control.keyCode is Key.Escape or Key.None)
                continue;
            var keys = Keys();
            // A key that another lane has swaps with it, so no lane is ever left without one.
            var other = Array.IndexOf(keys, control.keyCode);
            if (other >= 0)
                keys[other] = keys[_listening];
            keys[_listening] = control.keyCode;
            PlayerSettingsSystem.RhythmKeys = string.Join(' ', keys);
            _listening = -1;
            ShowKeys();
            ShowSample();
            return;
        }
    }

    // ---- play ----------------------------------------------------------------

    private void PlayChosen()
    {
        _player = null;
        _counts = true;
        // Each song has its own partner, who stays for as long as it is played again.
        _backdrop.ChangePartner();
        Play();
        _backdrop.ShowDancers(false);
        Find("wm-rhythm-intro").EnableInClassList("wm-rhythm-intro--in", true);
        _introUntil = RhythmAudio.Now + IntroSeconds;
    }

    // Player stands in for the keyboard, and from starts partway, for testing. Neither can be the player's
    // best, unless counts says so.
    internal void Play(RhythmSong other = null, double from = 0, Func<RhythmChart, RhythmRun, IRhythmKeys> player = null, bool counts = false)
    {
        StopPlaying();
        _preview.Stop();
        if (other != null)
        {
            _player = player;
            _counts = counts || player == null && from <= 0;
            if (other.Map == null)
            {
                _maps.Show(false);
                _songs.Choose(other);
            }
        }
        var song = Song;
        var chart = song.Chart;
        if (from > 0)
            chart = new RhythmChart(chart.Difficulty, chart.Notes.Where(note => note.Start >= from));
        Show("stage");
        _backdrop.ShowDancers(true);
        _backdrop.ShowSong(song);
        HoldFrameRate(true);
        var keys = Keys();
        _input = new RhythmInput(_context, keys);
        var source = new KeySource { Keys = _input };
        _run = new RhythmRun(_audio, source, MusicOf(song), chart, MusicOffset, _player == null ? PlayerSettingsSystem.RhythmPressOffset : 0, from, HitSound);
        if (_player != null)
            source.Keys = _player(chart, _run);
        _field = new RhythmField(_root, _run, PlayerSettingsSystem.RhythmSpeed, KeyNames(), _backdrop.Sheet);
        Text("wm-rhythm-stage-song").text = Text("wm-rhythm-intro-title").text = song.Title;
        Text("wm-rhythm-intro-level").text = RhythmSongList.DifficultyName(song);
        Text("wm-rhythm-stage-artist").text = Text("wm-rhythm-intro-artist").text = song.Artist;
        var cover = Find("wm-rhythm-intro-cover");
        var picture = RhythmSongList.Cover(_context, song);
        cover.SetVisible(picture != null);
        if (picture != null)
            cover.style.backgroundImage = new StyleBackground(picture);
        _root.EnableInClassList("wm-rhythm--practice", song.Map != null);
        Find("wm-rhythm-intro").EnableInClassList("wm-rhythm-intro--in", false);
    }

    // The music of a song, which is kept for as long as it is played again.
    private RhythmMusic MusicOf(RhythmSong song)
    {
        if (_music is { Missing: false } && _music.Song == song)
            return _music;
        DropMusic();
        return _music = new RhythmMusic(_context, song);
    }

    private void DropMusic()
    {
        _music?.Dispose();
        _music = null;
    }

    // The song's name goes, and the lanes come up. One of the player's own songs is made ready behind it.
    private void TickIntro()
    {
        var ready = _music.Ready(_audio) || _music.Missing;
        if (RhythmAudio.Now < _introUntil || !ready)
            return;
        _introUntil = double.NaN;
        _backdrop.ShowDancers(true);
        Find("wm-rhythm-intro").EnableInClassList("wm-rhythm-intro--in", false);
    }

    private sealed class KeySource : IRhythmKeys
    {
        internal IRhythmKeys Keys;
        public bool IsDown(int slot) => Keys.IsDown(slot);
        public void Read(List<RhythmKeyEvent> into) => Keys.Read(into);
    }

    internal void Pause()
    {
        if (_run is not { CanPause: true })
            return;
        _run.Pause();
        Show("pause");
    }

    internal void Resume()
    {
        if (_run is not { Phase: RhythmPhase.Paused })
            return;
        Show("stage");
        _run.Resume();
    }

    private void ShowOutcome()
    {
        var run = _run;
        if (run.Judge.Failed || run.Missing)
        {
            Show("failed");
            Text("wm-rhythm-failed-title").text = run.Missing
                ? Locale.Text("WOMENACE::ui/rhythm/unavailable", "No music")
                : Locale.Text("WOMENACE::ui/rhythm/failed", "Failed");
            Text("wm-rhythm-failed-say").text = run.Missing
                ? Locale.Text("WOMENACE::ui/rhythm/no_music", "This song's music file is missing.")
                : TroubleSay(run.Judge);
            var rows = Find("wm-rhythm-failed-rows");
            rows.Clear();
            rows.SetVisible(!run.Missing);
            RhythmResult.Row(rows, Locale.Text("WOMENACE::ui/rhythm/failed_time", "Time"),
                Locale.Format("WOMENACE::ui/rhythm/failed_at", "{0} / {1}", RhythmSongList.Clock(run.Time), RhythmSongList.Clock(run.Chart.LastEnd)));
            RhythmResult.Row(rows, RhythmField.GradeName(RhythmGrade.Miss), run.Judge.Count(RhythmGrade.Miss).ToString());
            RhythmResult.Row(rows, RhythmResult.StraysName(), run.Judge.Strays.ToString());
            return;
        }
        Show("result");
        var harder = RhythmSongs.HarderThan(run.Song);
        var locked = harder != null && !_scores.Unlocked(harder);
        var best = Keep(run);
        var unlocked = locked && _scores.Unlocked(harder) ? harder : null;
        _result = new RhythmResult(_root, run, best, unlocked, () => _audio.Tick(_click, ConeVolume));
        _backdrop.Celebrate(_result.Strength, run.Judge.FullCombo, _result.LastCone);
        _preview.Play(run.Song);
        var better = run.Judge.BetterOffset(run.PressOffset);
        var button = Find("wm-rhythm-result-offset").Cast<Button>();
        button.SetVisible(better != null);
        button.SetEnabled(true);
        if (better is { } offset)
            button.text = Locale.Format("WOMENACE::ui/rhythm/set_press_offset", "Set press offset to {0} ms", offset);
        var faster = FasterNotes(run);
        Find("wm-rhythm-result-faster").SetVisible(faster != null);
        var speed = Find("wm-rhythm-result-speed").Cast<Button>();
        speed.SetEnabled(true);
        if (faster is { } notes)
            speed.text = Locale.Format("WOMENACE::ui/rhythm/set_speed", "Set note speed to {0}", Speed(notes));
    }

    // Why a run failed, and what to do about it.
    private static string TroubleSay(RhythmJudge judge)
    {
        var off = (int)Math.Round(judge.AverageError);
        return RhythmAdvice.TroubleIn(judge) switch
        {
            RhythmTrouble.OffTime when off > 0 => Locale.Format("WOMENACE::ui/rhythm/failed_late", "You pressed {0} ms late on average. Press offset in Settings can correct this.", off),
            RhythmTrouble.OffTime => Locale.Format("WOMENACE::ui/rhythm/failed_early", "You pressed {0} ms early on average. Press offset in Settings can correct this.", -off),
            RhythmTrouble.ExtraPresses => Locale.Text("WOMENACE::ui/rhythm/failed_strays", "Too many extra presses. Only press when a note reaches the line."),
            _ => Locale.Text("WOMENACE::ui/rhythm/failed_misses", "You missed too many notes."),
        };
    }

    private static double? FasterNotes(RhythmRun run)
        => RhythmAdvice.FasterNotes(run.Chart, Math.Round(PlayerSettingsSystem.RhythmSpeed, 1), run.Judge.ShownScore);

    private static string Speed(double speed) => speed.ToString("0.0");

    // Takes the note speed the song just played would have been easier to read at.
    private void TakeSpeed()
    {
        if (_run == null || FasterNotes(_run) is not { } speed)
            return;
        PlayerSettingsSystem.RhythmSpeed = (float)speed;
        var button = Find("wm-rhythm-result-speed").Cast<Button>();
        button.text = Locale.Format("WOMENACE::ui/rhythm/speed_set", "Note speed set to {0}", Speed(speed));
        button.SetEnabled(false);
    }

    // Takes the offset the song just played would have been on time with.
    private void TakeOffset()
    {
        if (_run?.Judge.BetterOffset(_run.PressOffset) is not { } offset)
            return;
        PlayerSettingsSystem.RhythmPressOffset = offset;
        var button = Find("wm-rhythm-result-offset").Cast<Button>();
        button.text = Locale.Format("WOMENACE::ui/rhythm/press_offset_set", "Press offset set to {0} ms", offset);
        button.SetEnabled(false);
    }

    // Keeps a cleared run for the campaign and with the player's bests, and says whether it beat their best
    // score.
    private bool Keep(RhythmRun run)
    {
        if (!_counts)
            return false;
        _dances?.Clear(run.Song);
        try
        {
            return _scores.Add(run.Song, new RhythmBest(run.Judge.ShownScore, run.Judge.FullCombo));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _context.Log.Warn($"rhythm: the score was not saved: {ex.Message}");
            return false;
        }
    }

    // ---- frame ---------------------------------------------------------------

    private IEnumerator Drive()
    {
        try
        {
            while (!_closed)
            {
                Tick();
                yield return null;
            }
        }
        finally
        {
            Close();
        }
    }

    private void Tick()
    {
        if (_root.panel == null)
        {
            Close();
            return;
        }
        KeyBinding.IsInputFocused = true;
        _audio.Sample();
        _soundsLoaded = _soundsLoaded || _hits.Values.Append(_click).All(clip => clip == null || _audio.Load(clip));
        var keyboard = Keyboard.current;
        if (_listening >= 0 && keyboard != null)
            Rebind(keyboard);
        if (_run != null && _screen == "stage")
            TickStage();
        if (_screen == "songs" && !_maps.Visible)
            _songs.Tick(RhythmAudio.Now);
        if (_screen == "songs" && _maps.Visible)
            _maps.Tick(RhythmAudio.Now);
        if (_screen == "howto")
            _howTo.Tick();
        if (_screen == "timing")
            _timing.Tick();
        _preview.Tick();
        if (_screen == "settings")
            _sample.Tick(_preview.Time - MusicOffset, _preview.Level, PlayerSettingsSystem.RhythmSpeed);
        _result?.Tick(_preview.Beat);
        TickBackdrop();
        if (keyboard == null)
            return;
        if (Held)
        {
            // A key that is down when the curtain has gone was not meant for the songs.
            _escapeTaken = keyboard.escapeKey.isPressed;
            return;
        }
        MenuKeys(keyboard);
        Escape(keyboard.escapeKey);
    }

    private void TickStage()
    {
        if (!double.IsNaN(_introUntil))
        {
            TickIntro();
            return;
        }
        if (_run.Phase == RhythmPhase.Loading)
            _field.Raise(true);
        _run.Tick();
        _field.Tick();
        if (_run.Phase == RhythmPhase.Done)
            ShowOutcome();
        else if (!Application.isFocused)
            Pause();
    }

    // The stage's lamps follow the combo, and go down with the player's life.
    private void TickBackdrop()
    {
        if (_run == null || _screen is not ("stage" or "pause"))
        {
            var on = _screen == "result" ? 1 : 0;
            _backdrop.Tick(_preview.Beat, Shown, on, on);
            return;
        }
        var life = _run.Judge.Life / RhythmJudge.FullLife;
        var heat = Math.Min(1, _run.Judge.Combo / FullHeat);
        _backdrop.Tick(_screen == "pause" ? double.NaN : _run.Beat, _run.Song,
            (0.22 + 0.78 * heat) * Math.Clamp(life * 2.2 - 0.1, 0, 1), heat * Math.Clamp(life * 2, 0, 1));
    }

    // The arrow keys and Enter, on the songs and wherever there is a row of buttons. Held arrow keys go on
    // through the songs.
    private void MenuKeys(Keyboard keyboard)
    {
        if (!_menus.TryGetValue(_screen, out var menu) && _screen != "songs")
            return;
        int Along(Key less, Key more) => (keyboard[more].wasPressedThisFrame ? 1 : 0) - (keyboard[less].wasPressedThisFrame ? 1 : 0);
        int down = Along(Key.UpArrow, Key.DownArrow), across = Along(Key.LeftArrow, Key.RightArrow);
        var enter = keyboard[Key.Enter].wasPressedThisFrame || keyboard[Key.NumpadEnter].wasPressedThisFrame;
        if (_screen == "songs")
        {
            var now = RhythmAudio.Now;
            down = _down.Tick(down, keyboard[Key.UpArrow].isPressed, keyboard[Key.DownArrow].isPressed, now);
            across = _across.Tick(across, keyboard[Key.LeftArrow].isPressed, keyboard[Key.RightArrow].isPressed, now);
            if (_maps.Visible)
            {
                if (down != 0)
                    _maps.Step(down);
                if (across != 0)
                    _maps.StepFile(across);
            }
            else
            {
                if (down != 0)
                    _songs.Step(down);
                if (keyboard[Key.Space].wasPressedThisFrame && _setlist is { CanToggle: true })
                    _setlist.Toggle();
            }
            if (enter && Playable)
            {
                Click();
                PlayChosen();
            }
            return;
        }
        if (down + across != 0)
        {
            Click();
            PointAt(_menuAt + Math.Sign(down + across));
        }
        if (enter)
        {
            Click();
            menu[_menuAt].Act();
        }
    }

    // A song pauses as Escape goes down. Everything else waits for it to come up: vanilla goes back
    // on the release, and it has read this frame's keys by now with its bindings still held off.
    private void Escape(UnityEngine.InputSystem.Controls.KeyControl key)
    {
        if (_screen == "stage")
        {
            _escapeTaken = key.isPressed;
            if (!key.wasPressedThisFrame)
                return;
            if (double.IsNaN(_introUntil))
                Pause();
            else
                ShowSongs();
            return;
        }
        if (!key.wasReleasedThisFrame)
            return;
        if (_escapeTaken)
        {
            _escapeTaken = false;
            return;
        }
        if (_listening >= 0)
        {
            _listening = -1;
            ShowKeys();
            return;
        }
        switch (_screen)
        {
            case "songs": _leave(); break;
            case "pause": Resume(); break;
            default: ShowSongs(); break;
        }
    }

    internal void Close()
    {
        if (_closed)
            return;
        _closed = true;
        if (_open == this)
            _open = null;
        StopPlaying();
        _preview.Stop();
        DropMusic();
        _audio.Dispose();
        KeyBinding.IsInputFocused = _inputFocus;
        UnityEngine.Cursor.visible = _cursor;
        _root.RemoveFromHierarchy();
        OsuPictures.Clear();
        RhythmMusic.Sweep();
        _left();
    }
}

// Shuts the rhythm game when the scene under it goes.
public sealed class RhythmSystem : JiangyuSystem
{
    internal static RhythmSystem Instance { get; private set; }

    public override void OnInit()
    {
        Instance = this;
        OsuList.MakeFolder(Context);
    }

    public override void OnSceneLoaded(int buildIndex, string sceneName) => RhythmEntrance.Current?.Drop();

    public override void OnUnload() => RhythmEntrance.Current?.Drop();

    // Takes the player in, for the Yoohee on the roster when no leader is given and with no setlist when
    // there is none.
    internal void Enter(BaseUnitLeader leader = null) => RhythmEntrance.Enter(Context, SetlistOf(leader));

    // The game at once, without the curtain.
    internal RhythmView Open() => RhythmEntrance.Open(Context, SetlistOf(null));

    private static DanceSetlist SetlistOf(BaseUnitLeader leader)
        => (leader ?? DanceSystem.HiredLeader()) is { } yoohee ? DanceSystem.Instance?.SetlistOf(yoohee) : null;
}
