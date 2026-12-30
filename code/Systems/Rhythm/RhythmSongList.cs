using Jiangyu.Game.Ui;
using Jiangyu.Sdk;
using UnityEngine;
using UnityEngine.UIElements;
using static WOMENACE.Code.RhythmField;

namespace WOMENACE.Code;

// The dances, one above the other, each with what it gives now and the songs it is danced to. The dance
// of the chosen song is open to both of its songs, the easier one first, and the chosen one shows the most.
// With a setlist to choose, every closed dance and every song of the open one has a button that puts it in
// or takes it out.
internal sealed class RhythmSongList
{
    private sealed class Dance
    {
        internal RhythmPair Pair;
        internal VisualElement Root;
        internal Label Amount, Turns, Learn;
        internal Steps Strength;
        internal Card[] Cards;
        internal SetButton Button;
    }

    // One of a dance's two songs. Its cover is shown twice: small on the closed dance, and on the song itself.
    private sealed class Card
    {
        internal RhythmSong Song;
        internal VisualElement Root, Thumb, Cover;
        internal RhythmMarquee Title, Artist;
        internal Label Unlock, Best, FullCombo;
        internal Steps Strength;
        internal Ladder Ladder;
        internal SetButton Button;
    }

    // A plus for a song that can go in the setlist, dim for one that cannot, and a tick for one that is in.
    private sealed class SetButton
    {
        private readonly VisualElement _root;

        internal SetButton(VisualElement parent, bool named, Action pressed)
        {
            _root = Add("wm-rhythm-set", parent);
            Add(new VisualElement { pickingMode = PickingMode.Ignore }, "wm-rhythm-set-glyph", _root);
            if (named)
                Write(Locale.Text("WOMENACE::ui/rhythm/setlist", "Setlist"), "wm-rhythm-set-name", _root);
            // What it stands on is clicked to choose a song.
            _root.RegisterCallback<ClickEvent>((Action<ClickEvent>)(evt =>
            {
                evt.StopPropagation();
                pressed();
            }));
        }

        internal void Show(bool taken, bool refused)
        {
            _root.EnableInClassList("wm-rhythm-set--in", taken);
            _root.EnableInClassList("wm-rhythm-set--refused", refused && !taken);
        }
    }

    // A block for each strength there is, lit up to the one that was reached.
    private sealed class Steps
    {
        private readonly VisualElement _root;
        private readonly VisualElement[] _steps = new VisualElement[RhythmStrength.Most];

        internal Steps(VisualElement parent)
        {
            _root = Add("wm-rhythm-pips", parent);
            for (var i = 0; i < _steps.Length; i++)
                _steps[i] = Add("wm-rhythm-pip", _root);
        }

        internal void Show(int strength, int cap, bool fullCombo)
        {
            _root.EnableInClassList("wm-rhythm-pips--full", fullCombo);
            for (var i = 0; i < _steps.Length; i++)
            {
                _steps[i].EnableInClassList("wm-rhythm-pip--on", i < strength);
                _steps[i].EnableInClassList("wm-rhythm-pip--shut", i >= cap);
            }
        }
    }

    // What a song can make its dance worth: a rung for each strength, with how much it gives over it and
    // the score it takes under it, and one for a full combo. A rung the song is too easy for says nothing.
    private sealed class Ladder
    {
        private readonly VisualElement _root;
        private readonly VisualElement[] _rungs = new VisualElement[RhythmStrength.Most];
        private readonly VisualElement _full;

        internal Ladder(VisualElement parent, RhythmSong song)
        {
            _root = Add("wm-rhythm-ladder", parent);
            Write(Locale.Text("WOMENACE::ui/rhythm/scoring_score", "Score"), "wm-rhythm-ladder-score", _root);
            for (var i = 0; i < _rungs.Length; i++)
            {
                var shut = i >= RhythmStrength.Cap(song.Chart.Difficulty);
                _rungs[i] = shut ? Rung("", "") : Rung(AmountOf(RhythmSongs.BuffOf(song), i + 1), RhythmScoring.Needed(i + 1));
                _rungs[i].EnableInClassList("wm-rhythm-rung--shut", shut);
            }
            _full = Rung(TurnsText(RhythmStrength.Turns(true)), RhythmResult.FullComboName());
            _full.AddToClassList("wm-rhythm-rung--full");
        }

        private VisualElement Rung(string gives, string takes)
        {
            var rung = Add("wm-rhythm-rung", _root);
            Write(gives, "wm-rhythm-rung-gives", rung);
            Add("wm-rhythm-rung-block", rung);
            Write(takes, "wm-rhythm-rung-takes", rung);
            return rung;
        }

        internal void Show(int strength, bool fullCombo)
        {
            for (var i = 0; i < _rungs.Length; i++)
            {
                _rungs[i].EnableInClassList("wm-rhythm-rung--on", i < strength);
                _rungs[i].EnableInClassList("wm-rhythm-rung--at", i == strength - 1);
            }
            _full.EnableInClassList("wm-rhythm-rung--on", fullCombo);
            _full.EnableInClassList("wm-rhythm-rung--at", fullCombo);
        }
    }

    // Kept while the game is closed, so it opens on what was last played.
    private static int _at;

    private readonly ModContext _context;
    private readonly Dance[] _dances;
    private readonly RhythmScores _scores;
    // Null when there is no Yoohee to choose one for.
    private readonly DanceSetlist _setlist;
    private readonly Action _changed, _set;

    internal RhythmSong Song => RhythmSongs.All[_at];

    // Changed is called when the player picks another song here, and set when they change the setlist.
    internal RhythmSongList(ModContext context, VisualElement parent, RhythmScores scores, DanceSetlist setlist, Action changed, Action set)
    {
        _context = context;
        _scores = scores;
        _setlist = setlist;
        _changed = changed;
        _set = set;
        parent.Clear();
        _dances = RhythmSongs.Pairs.Select(pair => MakeDance(parent, pair)).ToArray();
        Refresh();
    }

    private Dance MakeDance(VisualElement parent, RhythmPair pair)
    {
        var dance = new Dance { Pair = pair, Root = Add("wm-rhythm-dance", parent) };
        var row = Add("wm-rhythm-dance-row", dance.Root);
        var head = Add("wm-rhythm-dance-head", row);
        head.RegisterCallback<ClickEvent>((Action<ClickEvent>)(_ => Pick(pair.Easier)));
        var icon = Add("wm-rhythm-dance-icon", head);
        Add("wm-rhythm-dance-glyph " + GlyphClass(pair.Buff), icon);
        var words = Add("wm-rhythm-dance-words", head);
        var line = Add("wm-rhythm-dance-line", words);
        Write(BuffName(pair.Buff), "wm-rhythm-dance-name wm-rhythm-display", line);
        dance.Amount = Write("", "wm-rhythm-dance-amount wm-rhythm-display", line);
        dance.Turns = Write(TurnsText(RhythmStrength.Turns(true)), "wm-rhythm-dance-turns", line);
        dance.Learn = Write("", "wm-rhythm-dance-learn", words);
        var worth = Add("wm-rhythm-dance-worth", head);
        dance.Strength = new Steps(worth);
        Write(Locale.Format("WOMENACE::ui/rhythm/up_to", "Up to {0}", AmountOf(pair.Buff, RhythmStrength.Most)), "wm-rhythm-dance-most", worth);
        dance.Cards = pair.Songs.Select(song => MakeCard(row, dance.Root, song)).ToArray();
        if (_setlist != null)
            dance.Button = new SetButton(row, named: false, () => Set(_setlist.SongFor(pair)));
        return dance;
    }

    private Card MakeCard(VisualElement row, VisualElement parent, RhythmSong song)
    {
        var card = new Card { Song = song };
        card.Thumb = MakeCover(_context, row, song, "wm-rhythm-thumb");
        card.Root = Add("wm-rhythm-song", parent);
        foreach (var element in new[] { card.Thumb, card.Root })
            element.RegisterCallback<ClickEvent>((Action<ClickEvent>)(_ => Pick(song)));
        card.Cover = MakeCover(_context, card.Root, song, "wm-rhythm-song-cover");
        var words = Add("wm-rhythm-song-words", card.Root);
        var title = Add("wm-rhythm-song-line wm-rhythm-song-name", words);
        card.Title = new RhythmMarquee(title, song.Title, "wm-rhythm-song-title wm-rhythm-display");
        card.FullCombo = Write(RhythmResult.FullComboName(), "wm-rhythm-song-full", title);
        var by = Add("wm-rhythm-song-line wm-rhythm-song-by", words);
        card.Artist = new RhythmMarquee(by, song.Artist, "wm-rhythm-song-artist");
        card.Unlock = Write("", "wm-rhythm-song-unlock", by);
        Write(MapperText(song.Mapper), "wm-rhythm-song-mapper", by);
        var facts = Add("wm-rhythm-song-line wm-rhythm-song-facts", words);
        Write(Clock(song.Chart.LastEnd), "wm-rhythm-song-length", facts);
        Write(SpeedText(song.Tempo.Range()), "wm-rhythm-song-bpm", facts);
        card.Best = Write("", "wm-rhythm-song-score wm-rhythm-display", words);
        var side = Add("wm-rhythm-song-side", card.Root);
        Write(DifficultyName(song), "wm-rhythm-song-level wm-rhythm-display wm-rhythm-level-" + song.Chart.Difficulty.ToString().ToLowerInvariant(), side);
        var worth = Add("wm-rhythm-song-worth", side);
        card.Strength = new Steps(worth);
        card.Ladder = new Ladder(worth, song);
        if (_setlist != null)
            card.Button = new SetButton(card.Root, named: true, () => Set(song));
        return card;
    }

    // Puts a song in the setlist or takes it out. One that is refused is chosen instead, and the setlist
    // says why.
    private void Set(RhythmSong song)
    {
        if (_setlist.Refusal(song) != DanceRefusal.None)
        {
            Pick(song);
            return;
        }
        _setlist.Toggle(song);
        _set();
    }

    internal static VisualElement MakeCover(ModContext context, VisualElement parent, RhythmSong song, string classes)
    {
        var cover = Add("wm-rhythm-cover " + classes, parent);
        if (Cover(context, song) is { } picture)
            cover.style.backgroundImage = new StyleBackground(picture);
        Add(new VisualElement { pickingMode = PickingMode.Ignore }, "wm-rhythm-lock", cover);
        return cover;
    }

    // Null when a song has none, as one of the player's own may not.
    internal static Texture2D Cover(ModContext context, RhythmSong song)
    {
        if (song.Map is { } map)
            return OsuPictures.Whole(context, map);
        var picture = context.Assets.Load<Texture2D>("rhythm__cover_" + song.Id);
        if (picture == null)
            context.Log.Warn($"rhythm: texture rhythm__cover_{song.Id} is not in the mod bundles");
        return picture;
    }

    // One of the player's own goes by what its maker called the map.
    internal static string DifficultyName(RhythmSong song) => song.Map?.Name ?? DifficultyName(song.Chart.Difficulty);

    internal static string DifficultyName(RhythmDifficulty difficulty) => difficulty switch
    {
        RhythmDifficulty.Beginner => Locale.Text("WOMENACE::ui/rhythm/beginner", "Beginner"),
        RhythmDifficulty.Easy => Locale.Text("WOMENACE::ui/rhythm/easy", "Easy"),
        _ => Locale.Text("WOMENACE::ui/rhythm/normal", "Normal"),
    };

    internal static string GlyphClass(RhythmBuff buff) => "wm-rhythm-glyph-" + buff.ToString().ToLowerInvariant();

    internal static string BuffName(RhythmBuff buff) => buff switch
    {
        RhythmBuff.Accuracy => Locale.Text("WOMENACE::ui/rhythm/accuracy", "Accuracy"),
        RhythmBuff.Damage => Locale.Text("WOMENACE::ui/rhythm/damage", "Damage"),
        RhythmBuff.DamageReduction => Locale.Text("WOMENACE::ui/rhythm/damage_reduction", "Damage Reduction"),
        RhythmBuff.ArmourPenetration => Locale.Text("WOMENACE::ui/rhythm/armour_penetration", "Armour Penetration"),
        RhythmBuff.Suppression => Locale.Text("WOMENACE::ui/rhythm/suppression", "Suppression"),
        RhythmBuff.ActionPoints => Locale.Text("WOMENACE::ui/rhythm/action_points", "Action Points"),
        _ => Locale.Text("WOMENACE::ui/rhythm/critical_chance", "Critical Chance"),
    };

    // The perk that teaches her a dance.
    internal static string PerkName(RhythmBuff buff) => Templates.DefaultText(DanceBook.PerkFor(buff)?.Title, "");

    internal static string AmountOf(RhythmBuff buff, int strength)
    {
        var amount = RhythmBuffs.Amount(buff, strength).ToString("0.#");
        return buff switch
        {
            RhythmBuff.ActionPoints => $"+{amount}",
            RhythmBuff.Suppression => $"-{amount}%",
            _ => $"+{amount}%",
        };
    }

    internal static string TurnsText(int turns) => Locale.Format("WOMENACE::ui/rhythm/two_turns", "{0} turns", turns);

    internal static string Clock(double milliseconds)
    {
        var seconds = (int)Math.Max(0, milliseconds / 1000);
        return $"{seconds / 60}:{seconds % 60:00}";
    }

    internal static string SpeedText((double Slowest, double Fastest) speed)
    {
        var (slowest, fastest) = ($"{speed.Slowest:0.#}", $"{speed.Fastest:0.#}");
        return Locale.Format("WOMENACE::ui/rhythm/bpm", "{0} BPM", slowest == fastest ? slowest : $"{slowest}–{fastest}");
    }

    // Nothing for a map that does not say.
    internal static string MapperText(string mapper) => string.IsNullOrEmpty(mapper) ? "" : Locale.Format("WOMENACE::ui/rhythm/map_by", "Map by {0}", mapper);

    internal static string BestText(RhythmBest? best) => best is { } done
        ? Locale.Format("WOMENACE::ui/rhythm/best", "Best {0}%", done.Score.ToString("0.00"))
        : Locale.Text("WOMENACE::ui/rhythm/not_cleared", "Not cleared");

    // The next song down, or up.
    internal void Step(int by) => Pick(RhythmSongs.All[Math.Clamp(_at + by, 0, RhythmSongs.All.Count - 1)]);

    internal void Pick(RhythmSong song)
    {
        if (song == Song)
            return;
        Choose(song);
        _changed();
    }

    internal void Choose(RhythmSong song)
    {
        for (var i = 0; i < RhythmSongs.All.Count; i++)
            if (RhythmSongs.All[i] == song)
                _at = i;
        Refresh();
    }

    // Moves the chosen song's name and artist along where they are too long for their place.
    internal void Tick(double now)
    {
        foreach (var dance in _dances)
            foreach (var card in dance.Cards)
                if (card.Song == Song)
                {
                    card.Title.Tick(now);
                    card.Artist.Tick(now);
                }
    }

    // Opens the chosen song, and shows the player's best on every song and what it is worth to its dance.
    internal void Refresh()
    {
        foreach (var dance in _dances)
        {
            dance.Root.EnableInClassList("wm-rhythm-dance--open", dance.Cards.Any(card => card.Song == Song));
            // What she would dance in a mission, which is not always the better of the two songs.
            var danced = _setlist != null ? _setlist.DancedTo(dance.Pair) : BestOf(dance.Pair);
            var strength = danced == null ? 0 : _scores.DanceStrength(danced);
            var fullCombo = danced != null && _scores.Of(danced) is { FullCombo: true };
            dance.Amount.text = strength > 0 ? AmountOf(dance.Pair.Buff, strength) : "";
            dance.Turns.SetVisible(fullCombo);
            // Any song can be played, so what a dance still needs is said here.
            var learned = _setlist == null || dance.Pair.Songs.All(song => _setlist.Refusal(song) != DanceRefusal.NotLearned);
            dance.Root.EnableInClassList("wm-rhythm-dance--unlearned", !learned);
            dance.Learn.EnableInClassList("wm-rhythm-dance-learn--on", strength == 0);
            dance.Learn.text = learned
                ? Locale.Text("WOMENACE::ui/rhythm/learn", "Clear a song in this campaign to unlock")
                : Locale.Format("WOMENACE::ui/rhythm/learn_perk", "Needs the {0} perk", PerkName(dance.Pair.Buff));
            dance.Strength.Show(strength, RhythmStrength.Most, fullCombo);
            Refresh(dance.Button, _setlist?.SongFor(dance.Pair));
            foreach (var card in dance.Cards)
                Refresh(card);
        }
    }

    // With no setlist to say which song a dance is danced to, it is the better of those with a score.
    private RhythmSong BestOf(RhythmPair pair)
        => pair.Songs.Where(song => _scores.Of(song) != null).MaxBy(song => (_scores.Strength(song), _scores.Turns(song)));

    private void Refresh(SetButton button, RhythmSong song)
        => button?.Show(_setlist.Songs.Contains(song), _setlist.Refusal(song) != DanceRefusal.None);

    private void Refresh(Card card)
    {
        Refresh(card.Button, card.Song);
        var (song, best, locked) = (card.Song, _scores.Of(card.Song), !_scores.Unlocked(card.Song));
        var fullCombo = best is { FullCombo: true };
        card.Root.EnableInClassList("wm-rhythm-song--on", song == Song);
        if (song != Song)
        {
            card.Title.Rest();
            card.Artist.Rest();
        }
        card.Root.EnableInClassList("wm-rhythm-song--locked", locked);
        foreach (var cover in new[] { card.Thumb, card.Cover })
            cover.EnableInClassList("wm-rhythm-cover--locked", locked);
        card.Thumb.EnableInClassList("wm-rhythm-thumb--full", fullCombo);
        card.Unlock.text = locked && RhythmSongs.EasierThan(song) is { } easier
            ? Locale.Format("WOMENACE::ui/rhythm/locked", "Get {0}% on {1} to unlock", RhythmScores.UnlockScore, easier.Title)
            : "";
        card.Best.text = BestText(best);
        card.Best.EnableInClassList("wm-rhythm-song-score--none", best == null);
        card.FullCombo.EnableInClassList("wm-rhythm-song-full--on", fullCombo);
        card.Strength.Show(_scores.Strength(song), RhythmStrength.Cap(song.Chart.Difficulty), fullCombo);
        card.Ladder.Show(_scores.Strength(song), fullCombo);
    }
}
