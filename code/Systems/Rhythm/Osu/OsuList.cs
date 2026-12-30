using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using Il2CppInterop.Runtime;
using Jiangyu.Game.Ui;
using Jiangyu.Sdk;
using UnityEngine;
using UnityEngine.UIElements;
using static WOMENACE.Code.RhythmField;

namespace WOMENACE.Code;

// The player's own songs, in the place of the dances: a row for each file in their folder, open to its maps
// where one of them is chosen, and what to do while there is none. Somebody may have hundreds, so only the rows
// in sight are there, on a sheet that moves behind a window. OsuRows knows where they are.
internal sealed class OsuList
{
    // How far a notch of the wheel goes, and the shortest the bar beside the rows gets.
    private const float Notch = 112, PerDelta = 37;
    private const float LeastBar = 30;
    // The most time that one frame moves the rows on by, in seconds. The picture of a song is unpacked as it is
    // chosen, which can hold up a frame for longer than the row takes to open.
    private const double LongestStep = 0.025;
    // How long a song has to be chosen before its whole picture is unpacked, in seconds, so that going past it
    // with a key held does not hold up the frame.
    private const double Settle = 0.2;
    // When the answer to a rescan comes and when it goes, in seconds. A folder is read at once, and an answer
    // that came at once as well would not be seen to be a new one.
    private const double AnswerAfter = 0.3, AnswerUntil = 5;

    // A file's row. It is there for as long as it is in sight, and its maps for as long as they are.
    private sealed class Item
    {
        internal OsuFile File;
        internal VisualElement Root, Card, Cover, Maps;
        internal RhythmMarquee Title, Artist;
        internal Label Mapper, Length, Speed, Best;
        internal Line[] Lines = Array.Empty<Line>();
        // The map its picture is of, and whether that is still to come.
        internal OsuMap Pictured;
        internal bool Bare;
    }

    private sealed class Line
    {
        internal OsuMap Map;
        internal VisualElement Root;
        internal Label Best;
    }

    // What the folder had in it and which map was chosen are kept while the game is closed.
    private static OsuFolder _folder;
    private static string _chosen;

    private readonly ModContext _context;
    private readonly RhythmScores _scores;
    private readonly Action _changed;
    private readonly VisualElement _root, _window, _sheet, _bar, _empty, _panel;
    private readonly Label _reading;
    private readonly Label[] _found;
    private readonly OsuRows _rows = new();
    private readonly Dictionary<int, Item> _items = new();
    private OsuMap _map;
    private double _last, _since, _asked = double.NaN;
    private bool _settled = true;
    private string _answer = "";

    // The chosen map with its notes, or null when there is none that can be played.
    internal RhythmSong Song { get; private set; }

    internal static IReadOnlyList<OsuFile> Files => _folder.Files ?? Array.Empty<OsuFile>();

    internal static string FolderPath => Path.GetFullPath(Path.Combine(Application.dataPath, "..", "UserData", "WomenaceSongs"));

    // The folder is there before the player looks for it, because the page of the mod tells them of it.
    internal static void MakeFolder(ModContext context)
    {
        try
        {
            Directory.CreateDirectory(FolderPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            context.Log.Warn($"rhythm: {FolderPath} was not made: {ex.Message}");
        }
    }

    // Changed is called when another map is chosen, by the player or because the one that was is gone.
    internal OsuList(ModContext context, Func<string, VisualElement> find, RhythmScores scores, Action changed)
    {
        (_context, _scores, _changed) = (context, scores, changed);
        _folder ??= new OsuFolder(FolderPath);
        _root = find("maps");
        _empty = find("maps-empty");
        _panel = find("folder");
        _found = new[] { find("folder-found").Cast<Label>(), find("maps-found").Cast<Label>() };
        _root.Clear();
        _window = Add("wm-rhythm-maps-window", _root);
        _sheet = Add("wm-rhythm-maps-sheet", _window);
        _bar = Add("wm-rhythm-maps-bar", _root);
        _reading = Write(Locale.Text("WOMENACE::ui/rhythm/reading_folder", "Reading the songs folder."), "wm-rhythm-maps-reading", _root);
        find("folder-path").Cast<Label>().text = Path.Combine(Path.GetFileName(Path.GetDirectoryName(Path.GetDirectoryName(FolderPath))) ?? "", "UserData", Path.GetFileName(FolderPath));
        _window.RegisterCallback<WheelEvent>(DelegateSupport.ConvertDelegate<EventCallback<WheelEvent>>(
            (Action<WheelEvent>)(evt => _rows.Scroll(Math.Clamp(evt.delta.y * PerDelta, -Notch, Notch)))));
        Build();
    }

    // Opens the folder in whatever the player's system shows folders with. Under Proton the engine's call for it
    // ends at Wine's own file browser. Wine's helper for links hands a folder on to the desktop, and it is given
    // the path as it is, because it misreads some letters of one written as a link. Windows has no such helper.
    internal void OpenFolder()
    {
        MakeFolder(_context);
        var helper = Path.Combine(Environment.SystemDirectory, "winebrowser.exe");
        if (File.Exists(helper))
        {
            try
            {
                using var opened = Process.Start(new ProcessStartInfo(helper) { ArgumentList = { FolderPath }, UseShellExecute = false });
                return;
            }
            catch (Win32Exception ex)
            {
                _context.Log.Warn($"rhythm: {helper} did not start: {ex.Message}");
            }
        }
        Application.OpenURL(new Uri(FolderPath).AbsoluteUri);
    }

    // The folder is looked through every so often by itself. This is for the player to know that it is, and that
    // the game need not be started again for a new song.
    internal void Rescan()
    {
        _folder.Rescan();
        _asked = _last;
    }

    // Says how many songs there are and not how many are new, because those may be in the list already.
    private void Answer(double since)
    {
        var answer = _folder.Rescanning || !(since >= AnswerAfter && since < AnswerUntil) ? "" : Files.Count(file => file.Maps.Count > 0) switch
        {
            0 => Locale.Text("WOMENACE::ui/rhythm/no_songs_found", "No songs found"),
            1 => Locale.Text("WOMENACE::ui/rhythm/one_song_found", "1 song found"),
            var songs => Locale.Format("WOMENACE::ui/rhythm/songs_found", "{0} songs found", songs),
        };
        if (answer == _answer)
            return;
        _answer = answer;
        foreach (var label in _found)
            label.text = answer;
    }

    // It has the place of the dances while it is shown.
    internal bool Visible { get; private set; }

    internal void Show(bool visible)
    {
        Visible = visible;
        _root.SetVisible(visible);
        ShowParts();
    }

    private void ShowParts()
    {
        var known = _folder.Files != null;
        _reading.SetVisible(!known);
        _empty.SetVisible(Visible && known && Files.Count == 0);
        _panel.SetVisible(Visible && Files.Count > 0);
    }

    internal void Tick(double now)
    {
        var step = Math.Min(now - _last, LongestStep);
        _last = now;
        if (_folder.Tick(now))
            Build();
        Answer(now - _asked);
        if (_rows.Fit(_window.layout.height) | _rows.Tick(step))
            Place();
        var another = OsuPictures.Tick(_context);
        var settles = !_settled && now - _since >= Settle;
        _settled |= settles;
        foreach (var item in _items.Values)
        {
            var chosen = item.File == _map?.File;
            if (item.Bare && another || chosen && settles)
                Paint(item);
            if (!chosen)
                continue;
            item.Title.Tick(now);
            item.Artist.Tick(now);
        }
    }

    // ---- choosing ------------------------------------------------------------

    // The next map down or up, on into the next file.
    internal void Step(int by)
    {
        if (_map == null)
            return;
        var maps = _map.File.Maps;
        var at = LineOf(_map) + by;
        if (at >= 0 && at < maps.Count)
            Choose(maps[at]);
        else if (Beside(by) is { } file)
            Choose(by > 0 ? file.Maps[0] : file.Maps[^1]);
    }

    // The next file down or up, at its easiest map.
    internal void StepFile(int by)
    {
        if (_map != null && Beside(by) is { } file)
            Choose(file.Maps[0]);
    }

    private OsuFile Beside(int by)
    {
        var at = IndexOf(_map.File) + by;
        return at >= 0 && at < Files.Count && Files[at].Maps.Count > 0 ? Files[at] : null;
    }

    private static int IndexOf(OsuFile file)
    {
        for (var i = 0; i < Files.Count; i++)
            if (Files[i] == file)
                return i;
        return -1;
    }

    internal void Choose(OsuMap map)
    {
        if (map == _map)
            return;
        Take(map);
        (_since, _settled) = (_last, false);
        _rows.Choose(IndexOf(map.File), LineOf(map));
        Place();
        Refresh();
        _changed();
    }

    internal void Scroll(float by) => _rows.Scroll(by);

    private static int LineOf(OsuMap map) => Array.IndexOf(map.File.Maps.ToArray(), map);

    private void Take(OsuMap map)
    {
        _map = map;
        Song = null;
        if (map == null)
            return;
        _chosen = map.Id;
        try
        {
            Song = OsuFile.Song(map);
        }
        catch (Exception ex)
        {
            _context.Log.Warn($"rhythm: {map.Entry} in {map.File.Name} cannot be played: {ex.GetType().Name}: {ex.Message}");
        }
    }

    // ---- rows ----------------------------------------------------------------

    // After what is in the folder has changed. The chosen map stays chosen if it is still there.
    private void Build()
    {
        var maps = Files.SelectMany(MapsOf);
        var map = maps.FirstOrDefault(one => one == _map) ?? maps.FirstOrDefault(one => one.Id == _chosen) ?? maps.FirstOrDefault();
        var other = map != _map;
        if (other)
            Take(map);
        foreach (var item in _items.Values)
            item.Root.RemoveFromHierarchy();
        _items.Clear();
        _rows.Set(Files.Select(file => file.Maps.Count).ToArray(), _map == null ? -1 : IndexOf(_map.File), _map == null ? 0 : LineOf(_map));
        Place();
        ShowParts();
        if (other)
            _changed();
    }

    // Named, because the compiler cannot write a lambda that gives a list against the game's assemblies.
    private static IEnumerable<OsuMap> MapsOf(OsuFile file) => file.Maps;

    // Shows what is chosen, and the player's best on every map in sight.
    internal void Refresh()
    {
        foreach (var item in _items.Values)
            Refresh(item);
    }

    // Puts the rows where they are now, and sees that those in sight are there and no others.
    private void Place()
    {
        if (_rows.High <= 0)
            return;
        _sheet.style.translate = new StyleTranslate(new Translate(0f, -_rows.Shown));
        var (high, over) = (_rows.High, _rows.Whole - _rows.High);
        _bar.SetVisible(over > 0);
        if (over > 0)
        {
            var length = Math.Max(LeastBar, high * high / _rows.Whole);
            _bar.style.height = length;
            _bar.style.top = (high - length) * Math.Clamp(_rows.Shown / over, 0, 1);
        }
        foreach (var index in _items.Keys.Where(index => !_rows.InSight(index)).ToArray())
        {
            _items.Remove(index, out var gone);
            gone.Root.RemoveFromHierarchy();
            if (gone.Bare)
                OsuPictures.Forget(gone.Pictured);
        }
        for (var i = 0; i < _rows.Count; i++)
        {
            if (!_rows.InSight(i))
                continue;
            if (_items.TryGetValue(i, out var item))
            {
                Place(item, i);
                continue;
            }
            item = _items[i] = Make(Files[i]);
            _sheet.Add(item.Root);
            Place(item, i);
            Refresh(item);
        }
    }

    private void Place(Item item, int index)
    {
        item.Root.style.top = _rows.Top(index);
        if (item.Maps == null)
            return;
        var height = _rows.CardHeight(index);
        item.Card.style.height = item.Cover.style.width = item.Cover.style.height = height;
        item.Maps.style.height = _rows.MapsHeight(index);
        if (_rows.IsOpen(index) == item.Lines.Length > 0)
            return;
        item.Maps.Clear();
        item.Lines = _rows.IsOpen(index) ? MakeLines(item) : Array.Empty<Line>();
    }

    private Item Make(OsuFile file)
    {
        var item = new Item { File = file, Root = new VisualElement() };
        item.Root.AddToClassList("wm-rhythm-map-file");
        if (file.Trouble != OsuTrouble.None)
            MakeBroken(item.Root, file);
        else
            MakeSong(item);
        return item;
    }

    private static void MakeBroken(VisualElement root, OsuFile file)
    {
        var row = Add("wm-rhythm-dance-row wm-rhythm-map-broken", root);
        Write("!", "wm-rhythm-map-mark wm-rhythm-display", Add("wm-rhythm-dance-icon", row));
        var words = Add("wm-rhythm-map-words", row);
        Write(file.Name, "wm-rhythm-map-title wm-rhythm-display", words);
        Write(file.Trouble == OsuTrouble.NoMaps
            ? Locale.Text("WOMENACE::ui/rhythm/no_maps", "There is no 4-key osu!mania map in this file.")
            : Locale.Text("WOMENACE::ui/rhythm/bad_file", "This file cannot be read."), "wm-rhythm-map-artist", words);
    }

    private void MakeSong(Item item)
    {
        var (file, first) = (item.File, item.File.Maps[0]);
        item.Card = Add("wm-rhythm-song wm-rhythm-map-card", item.Root);
        item.Card.RegisterCallback<ClickEvent>((Action<ClickEvent>)(_ =>
        {
            if (_map?.File != file)
                Choose(first);
        }));
        item.Cover = Add("wm-rhythm-cover wm-rhythm-song-cover", item.Card);
        var words = Add("wm-rhythm-song-words", item.Card);
        item.Title = new RhythmMarquee(Add("wm-rhythm-song-line wm-rhythm-song-name", words), first.Title, "wm-rhythm-song-title wm-rhythm-display");
        var by = Add("wm-rhythm-song-line wm-rhythm-song-by", words);
        item.Artist = new RhythmMarquee(by, first.Artist, "wm-rhythm-song-artist");
        item.Mapper = Write("", "wm-rhythm-song-mapper", by);
        var facts = Add("wm-rhythm-song-line wm-rhythm-song-facts", words);
        item.Length = Write("", "wm-rhythm-song-length", facts);
        item.Speed = Write("", "wm-rhythm-song-bpm", facts);
        item.Best = Write("", "wm-rhythm-song-score wm-rhythm-display", words);
        Write(file.Maps.Count == 1 ? Locale.Text("WOMENACE::ui/rhythm/one_map", "1 map") : Locale.Format("WOMENACE::ui/rhythm/maps", "{0} maps", file.Maps.Count), "wm-rhythm-map-count", item.Card);
        item.Maps = Add("wm-rhythm-map-list", item.Root);
    }

    private Line[] MakeLines(Item item)
    {
        var heads = Add("wm-rhythm-map-heads", item.Maps);
        Write(Locale.Text("WOMENACE::ui/rhythm/map", "Map"), "wm-rhythm-map-name", heads);
        Write(Locale.Text("WOMENACE::ui/rhythm/notes_per_second", "Notes per second"), "wm-rhythm-map-pace", heads);
        Write(Locale.Text("WOMENACE::ui/rhythm/map_best", "Best"), "wm-rhythm-map-best", heads);
        return item.File.Maps.Select(map => MakeLine(item.Maps, map)).ToArray();
    }

    private Line MakeLine(VisualElement parent, OsuMap map)
    {
        var line = new Line { Map = map, Root = Add("wm-rhythm-map", parent) };
        line.Root.RegisterCallback<ClickEvent>((Action<ClickEvent>)(_ => Choose(map)));
        Write(map.Name, "wm-rhythm-map-name", line.Root);
        Write(map.NotesPerSecond.ToString("0.0"), "wm-rhythm-map-pace wm-rhythm-display", line.Root);
        line.Best = Write("", "wm-rhythm-map-best wm-rhythm-display", line.Root);
        Refresh(line);
        return line;
    }

    private void Refresh(Item item)
    {
        if (item.Maps == null)
            return;
        var chosen = item.File == _map?.File;
        item.Card.EnableInClassList("wm-rhythm-song--on", chosen);
        Paint(item);
        if (chosen)
        {
            var best = _scores.Of(_map.Id);
            item.Mapper.text = RhythmSongList.MapperText(_map.Mapper);
            item.Length.text = RhythmSongList.Clock(_map.LastEnd);
            item.Speed.text = RhythmSongList.SpeedText(_map.Speed);
            item.Best.text = RhythmSongList.BestText(best);
            item.Best.EnableInClassList("wm-rhythm-song-score--none", best == null);
        }
        else
        {
            item.Title.Rest();
            item.Artist.Rest();
        }
        foreach (var line in item.Lines)
            Refresh(line);
    }

    private void Refresh(Line line)
    {
        var best = _scores.Of(line.Map.Id);
        line.Root.EnableInClassList("wm-rhythm-map--on", line.Map == _map);
        line.Best.text = best is { } run ? $"{run.Score:0.00}%" : "–";
        line.Best.EnableInClassList("wm-rhythm-map-best--full", best is { FullCombo: true });
    }

    // The chosen song has its picture whole and the others a small copy. A row that closes goes on showing the
    // picture it had, because each map of a file can have its own, and so does the chosen one until it settles.
    private void Paint(Item item)
    {
        var chosen = item.File == _map?.File;
        var whole = chosen && (_settled || OsuPictures.HasWhole(_map));
        if (chosen && !whole && item.Pictured != null && !item.Bare)
            return;
        item.Bare = false;
        if (whole)
        {
            if (OsuPictures.Whole(_context, _map) is not { } picture)
                return;
            item.Pictured = _map;
            item.Cover.style.backgroundImage = new StyleBackground(picture);
        }
        else if (OsuPictures.Small(item.Pictured ??= item.File.Maps[0]) is { } small)
            item.Cover.style.backgroundImage = new StyleBackground(Background.FromRenderTexture(small));
        else
            item.Bare = true;
    }
}
