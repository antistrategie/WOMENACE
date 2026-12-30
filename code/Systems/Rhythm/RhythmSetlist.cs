using Jiangyu.Game.Ui;
using Jiangyu.Sdk;
using UnityEngine.UIElements;

namespace WOMENACE.Code;

// The setlist under the song list's title: a place for each song it can hold, with a cross that takes the
// song out. It is only there when the game is opened for a campaign with Yoohee.
internal sealed class RhythmSetlist
{
    private sealed class Place
    {
        internal VisualElement Root, Glyph;
        internal RhythmSong Song;
        internal string GlyphClass;
    }

    private readonly ModContext _context;
    private readonly DanceSetlist _setlist;
    private readonly RhythmSongList _songs;
    private readonly Action<RhythmSong> _picked;
    private readonly Action _changed;
    private readonly Label _count, _say;
    private readonly Place[] _places = new Place[DanceSetlist.Most];

    // Picked is called with the song of a place the player clicks, and changed after the setlist has been
    // changed here.
    internal RhythmSetlist(ModContext context, VisualElement root, DanceSetlist setlist, RhythmSongList songs, Action<RhythmSong> picked, Action changed)
    {
        _context = context;
        _setlist = setlist;
        _songs = songs;
        _picked = picked;
        _changed = changed;
        _count = UI.Find(root, UiSelector.Name("wm-rhythm-setlist-count")).Cast<Label>();
        _say = UI.Find(root, UiSelector.Name("wm-rhythm-setlist-say")).Cast<Label>();
        var row = UI.Find(root, UiSelector.Name("wm-rhythm-setlist-places"));
        row.Clear();
        for (var i = 0; i < _places.Length; i++)
        {
            _places[i] = MakePlace();
            row.Add(_places[i].Root);
        }
        Refresh();
    }

    private Place MakePlace()
    {
        var place = new Place { Root = new VisualElement(), Glyph = new VisualElement { pickingMode = PickingMode.Ignore } };
        place.Root.AddToClassList("wm-rhythm-setlist-place");
        place.Glyph.AddToClassList("wm-rhythm-setlist-glyph");
        place.Root.Add(place.Glyph);
        var remove = new VisualElement();
        remove.AddToClassList("wm-rhythm-setlist-remove");
        var cross = new VisualElement { pickingMode = PickingMode.Ignore };
        cross.AddToClassList("wm-rhythm-setlist-cross");
        remove.Add(cross);
        place.Root.Add(remove);
        remove.RegisterCallback<ClickEvent>((Action<ClickEvent>)(evt =>
        {
            evt.StopPropagation();
            Remove(place.Song);
        }));
        place.Root.RegisterCallback<ClickEvent>((Action<ClickEvent>)(_ =>
        {
            if (place.Song != null)
                _picked(place.Song);
        }));
        return place;
    }

    internal bool CanToggle => _setlist.Refusal(_songs.Song) == DanceRefusal.None;

    internal void Toggle()
    {
        _setlist.Toggle(_songs.Song);
        _changed();
    }

    // The last song of a setlist stays, and choosing it shows why.
    private void Remove(RhythmSong song)
    {
        if (song == null)
            return;
        if (_setlist.Refusal(song) != DanceRefusal.None)
        {
            _picked(song);
            return;
        }
        _setlist.Toggle(song);
        _changed();
    }

    // After the setlist, the chosen song or a score has changed.
    internal void Refresh()
    {
        var (songs, chosen) = (_setlist.Songs, _songs.Song);
        _count.text = $"{songs.Count}/{DanceSetlist.Most}";
        for (var i = 0; i < _places.Length; i++)
            Show(_places[i], i < songs.Count ? songs[i] : null, chosen);
        var refusal = _setlist.Refusal(chosen);
        _say.text = refusal switch
        {
            DanceRefusal.NotCleared => Locale.Text("WOMENACE::ui/rhythm/setlist_not_cleared", "Clear this song in this campaign to add it."),
            DanceRefusal.NotLearned => Locale.Format("WOMENACE::ui/rhythm/setlist_not_learned", "Yoohee needs the {0} perk for this dance.",
                RhythmSongList.PerkName(RhythmSongs.BuffOf(chosen))),
            DanceRefusal.Full => Locale.Text("WOMENACE::ui/rhythm/setlist_full", "The setlist is full."),
            DanceRefusal.OnlyOne => Locale.Text("WOMENACE::ui/rhythm/setlist_only_one", "The setlist needs at least one song."),
            _ => Locale.Text("WOMENACE::ui/rhythm/setlist_say", "The dances Yoohee can use in missions."),
        };
        _say.EnableInClassList("wm-rhythm-setlist-say--refused", refusal != DanceRefusal.None);
    }

    private void Show(Place place, RhythmSong song, RhythmSong chosen)
    {
        place.Root.EnableInClassList("wm-rhythm-setlist-place--on", song != null && song == chosen);
        if (place.Song == song)
            return;
        place.Song = song;
        place.Root.EnableInClassList("wm-rhythm-setlist-place--taken", song != null);
        place.Root.style.backgroundImage = song != null && RhythmSongList.Cover(_context, song) is { } cover
            ? new StyleBackground(cover) : new StyleBackground(StyleKeyword.Null);
        if (place.GlyphClass != null)
            place.Glyph.RemoveFromClassList(place.GlyphClass);
        place.GlyphClass = song == null ? null : RhythmSongList.GlyphClass(RhythmSongs.BuffOf(song));
        if (place.GlyphClass != null)
            place.Glyph.AddToClassList(place.GlyphClass);
    }
}
