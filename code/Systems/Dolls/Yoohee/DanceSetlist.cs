namespace WOMENACE.Code;

// Yoohee's setlist, and how far through it she is in a mission. It is kept with the campaign, so a save
// made partway through a mission holds both.
public sealed class DanceState
{
    // The songs cleared in this campaign, by id. The scores are the player's own and go with them to every
    // campaign, but each campaign asks for a song to be cleared once before she dances it there.
    public List<string> Cleared { get; set; } = [];
    // Song ids. Empty until the player changes it, and the songs are picked for them until then.
    public List<string> Setlist { get; set; } = [];
    // The songs danced since the setlist last started over.
    public List<string> Danced { get; set; } = [];
    // How many times the setlist has been gone through.
    public int TimesThrough { get; set; }
    // The last dance of either kind, and the last one that was not Best Dancer's, which she rests from.
    public string Last { get; set; }
    public int? LastRound { get; set; }
    public int? RestsFrom { get; set; }
    // Whether Best Dancer has been used.
    public bool Repeated { get; set; }
    // The dances that guard everyone until her turn comes round, and the round each is over in.
    public Dictionary<string, int> Guards { get; set; } = [];
}

// The turns she rests after a dance, and the times a mission the setlist can be gone through.
internal readonly record struct DanceLimits(int Cooldown, int Times);

// Why a song cannot be put in the setlist, or taken out of it.
internal enum DanceRefusal
{
    None,
    NotCleared,
    NotLearned,
    Full,
    OnlyOne,
}

// The rules of the setlist. It holds up to five songs in no order, each for another dance. In a mission
// she dances whichever the player picks and then rests. Each is danced once until all of them have been,
// and the setlist can only be gone through so many times.
internal sealed class DanceSetlist
{
    internal const int Most = 5;

    private readonly DanceState _state;
    private readonly RhythmScores _scores;
    private readonly Func<RhythmBuff, bool> _knows;
    private readonly DanceLimits _limits;

    // The limits are a mission's, and choosing the songs takes no notice of them.
    internal DanceSetlist(DanceState state, RhythmScores scores, Func<RhythmBuff, bool> knows, DanceLimits limits = default)
        => (_state, _scores, _knows, _limits) = (state, scores, knows, limits);

    // What she can dance, in the order the dances are listed in.
    internal IReadOnlyList<RhythmSong> Songs
    {
        get
        {
            var chosen = RhythmSongs.All.Where(song => _state.Setlist.Contains(song.Id) && CanDance(song)).ToArray();
            return chosen.Length > 0 ? chosen : Picked();
        }
    }

    private bool CanDance(RhythmSong song) => IsCleared(song) && _knows(RhythmSongs.BuffOf(song));

    // Whether a song has been cleared in this campaign. She knows the first one from the start, so she has
    // a dance for her first mission.
    internal bool IsCleared(RhythmSong song) => song == RhythmSongs.All[0] || _state.Cleared.Contains(song.Id);

    // Any score will do, and she dances to the player's best. One of the player's own songs is no dance.
    internal void Clear(RhythmSong song)
    {
        if (song.Map == null && !_state.Cleared.Contains(song.Id))
            _state.Cleared.Add(song.Id);
    }

    // The setlist of a player who has not changed it: the strongest dances she has, each by its better song.
    private RhythmSong[] Picked()
    {
        var best = RhythmSongs.All.Where(CanDance).OrderByDescending(Worth).DistinctBy(RhythmSongs.BuffOf).Take(Most).ToHashSet();
        return RhythmSongs.All.Where(best.Contains).ToArray();
    }

    private (int, int) Worth(RhythmSong song) => (_scores.Strength(song), _scores.Turns(song));

    // The song that stands for a dance: the one in the setlist, or else the better of those cleared.
    internal RhythmSong SongFor(RhythmPair pair)
    {
        var songs = Songs;
        return pair.Songs.FirstOrDefault(songs.Contains) ?? pair.Songs.MaxBy(song => (IsCleared(song), Worth(song)));
    }

    // The song she would dance a dance to, or null before one of its songs is cleared.
    internal RhythmSong DancedTo(RhythmPair pair) => SongFor(pair) is var song && IsCleared(song) ? song : null;

    // ---- choosing ------------------------------------------------------------

    internal DanceRefusal Refusal(RhythmSong song)
    {
        var songs = Songs;
        if (songs.Contains(song))
            return songs.Count == 1 ? DanceRefusal.OnlyOne : DanceRefusal.None;
        if (!_knows(RhythmSongs.BuffOf(song)))
            return DanceRefusal.NotLearned;
        if (!IsCleared(song))
            return DanceRefusal.NotCleared;
        return songs.Count == Most && !songs.Any(other => SameDance(other, song)) ? DanceRefusal.Full : DanceRefusal.None;
    }

    private static bool SameDance(RhythmSong one, RhythmSong other) => RhythmSongs.BuffOf(one) == RhythmSongs.BuffOf(other);

    // Puts a song in, in place of the other song of its dance, or takes it out.
    internal void Toggle(RhythmSong song)
    {
        if (Refusal(song) != DanceRefusal.None)
            return;
        var songs = Songs;
        _state.Setlist = songs.Where(other => !SameDance(other, song)).Concat(songs.Contains(song) ? [] : [song])
            .Select(kept => kept.Id).ToList();
    }

    // ---- in a mission --------------------------------------------------------

    internal void Start()
    {
        _state.Danced.Clear();
        _state.Guards.Clear();
        (_state.TimesThrough, _state.Last, _state.LastRound, _state.RestsFrom, _state.Repeated) = (0, null, null, null, false);
    }

    internal bool IsOpen(RhythmSong song) => !_state.Danced.Contains(song.Id);

    internal bool CanDance(int round)
        => _state.LastRound != round && !(round <= _state.RestsFrom + _limits.Cooldown) && _state.TimesThrough < _limits.Times;

    // Whether the setlist does not start over again after this.
    internal bool IsLastTime => _state.TimesThrough >= _limits.Times - 1;

    internal void Dance(RhythmSong song, int round)
    {
        _state.Danced.Add(song.Id);
        if (!Songs.Any(IsOpen))
        {
            _state.Danced.Clear();
            _state.TimesThrough++;
        }
        (_state.Last, _state.LastRound, _state.RestsFrom) = (song.Id, round, round);
    }

    // The song Best Dancer would repeat now, or null. It takes the round's dance and nothing else.
    internal RhythmSong Repeatable(int round)
        => _state.LastRound != round && !_state.Repeated && _state.Last != null ? RhythmSongs.Find(_state.Last) : null;

    internal void Repeat(int round) => (_state.LastRound, _state.Repeated) = (round, true);

    // A dance that guards everyone holds through the enemies' turns until hers comes round again.
    internal void Guard(RhythmBuff buff, int until) => _state.Guards[buff.ToString()] = until;

    // The guards that are over by this round, which are forgotten.
    internal IReadOnlyList<RhythmBuff> TakeOver(int round)
    {
        var over = _state.Guards.Where(guard => guard.Value <= round).Select(guard => guard.Key).ToArray();
        foreach (var name in over)
            _state.Guards.Remove(name);
        return over.Select(Enum.Parse<RhythmBuff>).ToArray();
    }
}
